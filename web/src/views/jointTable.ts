/**
 * 关节表（M10 §5：6 行 × 角度 / 角速度 / 力矩 + 限位进度条 + 越限高亮，10 Hz）。
 *
 * - 数据来源：`state.snapshot.robot`（jointsDeg / velocities / torques），
 *   内部按 `refreshHz`（默认 10，上限 30）节流重绘，**引擎不得逐帧上行**。
 * - 限位来自机型配置（AR-10，禁止硬编码）：未注入限位时限位列显示 `—` 且不画条。
 * - 未收到快照不填 0：loading 用骨架屏，空态显示「等待 state.snapshot」。
 */
import { createFloatPanel, type FloatPanelHandle } from '../ui/floatPanel';
import { createTable, type Cell } from '../ui/table';
import { createRateScheduler, clampHz, MAX_HZ, type RateScheduler } from '../ui/scheduler';
import { PLACEHOLDER, barTone, formatNumber, formatPercent, limitRatio } from '../ui/format';
import { h } from '../ui/dom';
import { isEditableTarget } from '../ui/dom';
import { JOINT_COUNT, type PanelState, type ViewStatus } from '../ui/types';

/** 默认刷新频率（Hz）。 */
export const DEFAULT_JOINT_REFRESH_HZ = 10;
/** 数据滞后判定阈值（ms）：超过则标「滞后」并停止动画式刷新。 */
export const DEFAULT_STALE_MS = 2000;

/**
 * 关节限位（来自机型配置 JSON；缺项表示未提供，不猜数值）。
 *
 * 下标即 J1..J6，**缺项用 `undefined` 表示**（或数组短于 6 项）。例如 IRB 系列的 J1
 * 竖直轴无静态重力矩、机型配置里没有 `rated_torque_nm`，映射端必须给 `undefined`
 * 而不是 `0`：`0` 会被 `limitRatio` 当「无限制」，但语义上会诱发「已配置」的误判。
 *
 * 角度侧两种形态：
 * - `jointMinDeg` + `jointMaxDeg`：**原始非对称行程**（IRB J2 −99.98/+130.00），分方向占用比；
 *   必须成对给出（只给一侧视为未配置，避免行内数值随角度符号抖动）。
 * - `jointDeg`：对称单值（`±limit` 的半行程），仅作对称轴兜底；与 min/max 同时存在时**以 min/max 为准**。
 */
export interface JointLimits {
  readonly jointDeg?: readonly (number | undefined)[];
  readonly jointMinDeg?: readonly (number | undefined)[];
  readonly jointMaxDeg?: readonly (number | undefined)[];
  readonly velocityDegPerSec?: readonly (number | undefined)[];
  readonly torqueNm?: readonly (number | undefined)[];
}

/** 行程（`maxDeg - minDeg`）超过该角度即视为周期性关节：可无限旋转，占用比无意义。 */
export const PERIODIC_TRAVEL_DEG = 360;

/** 占用档位（与 `barTone` 同义，避免调用处各自字符串化）。 */
export type UsageTone = 'ok' | 'warn' | 'error';

/** 角度侧占用结果。 */
export interface DegUsage {
  readonly ratio: number;
  readonly tone: UsageTone;
}

/** 单轴合计占用结果（角度与力矩取最不利）。 */
export interface JointUsage extends DegUsage {
  readonly hasAny: boolean;
}

/** 该侧不参与时的常量结果（避免每次分配对象）。 */
const NO_USAGE: DegUsage = Object.freeze({ ratio: 0, tone: 'ok' });

/**
 * 该轴是否配置了任一限位（角度三种形态或力矩）。
 *
 * **静态判据**：只看配置事实，与实际角度无关 —— 驱动 `is-unavailable` 与百分比占位。
 * 不能改由 `degUsage` 派生：后者依赖 `deg` 符号，单侧残缺时会让整行在「—」与百分比间闪烁。
 * 未配置的轴（如 J1 无 `rated_torque_nm`）必须按 `undefined` 传入，不得用 0 占位。
 *
 * 已知边界（issue #88）：周期性轴若**同时**未配置 `torqueNm`，本判据仍为 true → 该轴显示
 * `0%` 且不画条。现网 4 个周期性轴都配了 `torqueNm`，故不发生；有意不改（掺策略会让占位
 * 判据与绘制判据分裂成两处）。
 *
 * @param limits 关节限位（可缺省）
 * @param index 关节下标 0–5
 * @returns 该轴是否至少有一种限位可用
 */
export function hasAxisLimit(limits: JointLimits | undefined, index: number): boolean {
  return (
    limits?.jointDeg?.[index] !== undefined ||
    limits?.jointMinDeg?.[index] !== undefined ||
    limits?.jointMaxDeg?.[index] !== undefined ||
    limits?.torqueNm?.[index] !== undefined
  );
}

/**
 * 角度占用比与档位（向量 #88 逐方向判越限）。
 *
 * 规则：
 * - 任一侧缺失或 `maxDeg <= minDeg` → 不参与（`ratio 0 / tone ok`），退化路径与 `deg` 无关；
 * - 周期性关节（`maxDeg - minDeg > 360`）→ 不参与：可无限旋转，占用比无意义，只让力矩侧着色；
 * - `deg <= minDeg || deg >= maxDeg`（**含恰好等于限位**）→ `ratio 1 / tone error`；
 * - 合法区间内 `deg >= 0 ? deg/maxDeg : |deg|/|minDeg|`，沿用 `barTone` 的 0.85 预警阈值。
 *
 * 单向下限（`minDeg === 0`）的负侧由上面第三条直接判越限，不依赖占用比。
 *
 * @param deg 当前关节角（度）；缺省或非有限值时按「无数据 → 越限」处理（沿用 `limitRatio` 既有语义）
 * @param minDeg 行程下界（度）
 * @param maxDeg 行程上界（度）
 */
export function degUsage(deg: number | undefined, minDeg?: number, maxDeg?: number): DegUsage {
  if (minDeg === undefined || maxDeg === undefined || !(maxDeg > minDeg)) {
    return NO_USAGE;
  }
  if (maxDeg - minDeg > PERIODIC_TRAVEL_DEG) {
    return NO_USAGE;
  }
  if (deg === undefined || !Number.isFinite(deg)) {
    return { ratio: 1, tone: 'error' };
  }
  if (deg <= minDeg || deg >= maxDeg) {
    return { ratio: 1, tone: 'error' };
  }
  const limit = deg >= 0 ? maxDeg : Math.abs(minDeg);
  const ratio = limitRatio(deg, limit);
  return { ratio, tone: barTone(ratio) };
}

/**
 * 单轴合计占用（角度 + 力矩取最不利）。`paint()` 只调它一次，避免判据在调用处分叉。
 *
 * @param limits 关节限位（可缺省）
 * @param index 关节下标 0–5
 * @param deg 当前关节角（度）
 * @param torque 当前关节力矩（N·m）
 */
export function jointUsage(
  limits: JointLimits | undefined,
  index: number,
  deg: number | undefined,
  torque: number | undefined,
): JointUsage {
  const symmetric = limits?.jointDeg?.[index];
  const minDeg = limits?.jointMinDeg?.[index] ?? (symmetric === undefined ? undefined : -symmetric);
  const maxDeg = limits?.jointMaxDeg?.[index] ?? symmetric;

  const degPart = degUsage(deg, minDeg, maxDeg);
  const torqueRatio = limitRatio(torque, limits?.torqueNm?.[index]);
  const torqueTone = barTone(torqueRatio);

  let tone: UsageTone = 'ok';
  if (degPart.tone === 'error' || torqueTone === 'error') {
    tone = 'error';
  } else if (degPart.tone === 'warn' || torqueTone === 'warn') {
    tone = 'warn';
  }

  return {
    ratio: Math.max(degPart.ratio, torqueRatio),
    tone,
    hasAny: hasAxisLimit(limits, index),
  };
}

/** 越限轴在限位列显示的文案（替代恒 `100%`，避免看不出超限幅度）。 */
export const OVER_LIMIT_TEXT = '越限';

/**
 * 限位列文本：越限 → `越限`；该轴参与 → 占用百分比；未配置 → `—`。
 *
 * 抽成纯函数便于无 DOM 环境断言（`paint()` 只写 DOM）。
 * 图标宽度仍是 `Math.round(ratio * 100)%`，越限时被 clamp 到 100%，故文本必须另给。
 *
 * @param usage `jointUsage` 的结果
 */
export function limitText(usage: JointUsage): string {
  if (usage.tone === 'error') {
    return OVER_LIMIT_TEXT;
  }
  return usage.hasAny ? formatPercent(usage.ratio, 0) : PLACEHOLDER;
}

/** 选项。 */
export interface JointTableOptions {
  readonly limits?: JointLimits;
  /** 刷新频率，默认 10 Hz，硬上限 30 Hz。 */
  readonly refreshHz?: number;
  readonly staleAfterMs?: number;
  /** 选中关节变化（键盘 1–6 或点击行）。 */
  readonly onActiveJoint?: (index: number) => void;
}

/** 视图句柄。 */
export interface JointTableView {
  readonly el: HTMLElement;
  readonly refreshHz: number;
  readonly activeJoint: number;
  setState(state: PanelState): void;
  setActiveJoint(index: number): void;
  setRefreshHz(hz: number): void;
  /** 绑定 1–6 快捷键；返回解绑函数。 */
  bindShortcuts(target?: EventTarget): () => void;
  destroy(): void;
}

const HEADERS = ['轴', '角度 deg', '速度 deg·s⁻¹', '力矩 N·m', '限位'] as const;

/** 行内可复用节点（避免 10 Hz 重建 DOM）。 */
interface RowRefs {
  readonly bar: HTMLElement;
  readonly fill: HTMLElement;
  readonly ratio: HTMLElement;
}

/**
 * 创建关节表面板。
 *
 * @param options 选项
 * @returns 视图句柄
 */
export function createJointTable(options: JointTableOptions = {}): JointTableView {
  const panel: FloatPanelHandle = createFloatPanel({
    title: '关节状态 J1–J6',
    position: 'tl',
    badge: `${clampHz(options.refreshHz ?? DEFAULT_JOINT_REFRESH_HZ)} Hz`,
    tone: 'ok',
    footer: true,
  });

  const table = createTable(HEADERS, JOINT_COUNT, 'joint-table');
  const rows: RowRefs[] = [];
  const limitCells: HTMLElement[] = [];
  for (let i = 0; i < JOINT_COUNT; i += 1) {
    const fill = h('i');
    const bar = h('div', { class: 'bar' }, [fill]);
    const ratio = h('span', { text: PLACEHOLDER });
    rows.push({ bar, fill, ratio });
    limitCells.push(h('div', { class: 'joint-table__limit' }, [bar, ratio]));
  }

  const skeletonWrap = h('div', { class: 'u-stack' }, [
    h('div', { class: 'skeleton', style: { width: '100%' } }),
    h('div', { class: 'skeleton', style: { width: '92%' } }),
    h('div', { class: 'skeleton', style: { width: '96%' } }),
    h('div', { class: 'skeleton', style: { width: '88%' } }),
    h('div', { class: 'skeleton', style: { width: '94%' } }),
    h('div', { class: 'skeleton', style: { width: '90%' } }),
  ]);
  skeletonWrap.hidden = true;

  const empty = h('div', { class: 'empty-state' }, [
    h('span', { text: '等待 state.snapshot' }),
    h('span', { class: 'u-muted', text: '未收到快照前不显示读数（不填 0）' }),
  ]);
  empty.hidden = true;

  panel.body.appendChild(skeletonWrap);
  panel.body.appendChild(empty);
  panel.body.appendChild(table.el);

  const hint = h('span', { class: 'control-bar__cmd-hint', text: '键盘 1–6 聚焦关节行' });
  const staleTag = h('span', { class: 'tag tag--warn', text: '滞后' });
  staleTag.hidden = true;
  panel.foot.appendChild(
    h('div', { class: 'u-row' }, [hint, h('span', { class: 'u-grow' }), staleTag]),
  );

  const staleAfterMs = options.staleAfterMs ?? DEFAULT_STALE_MS;
  let state: PanelState | undefined;
  let activeJoint = 0;
  let lastSnapshotAt = 0;
  let lastSimTime = Number.NaN;

  const scheduler: RateScheduler = createRateScheduler(
    options.refreshHz ?? DEFAULT_JOINT_REFRESH_HZ,
    () => paint(),
  );

  const applyVisibility = (status: ViewStatus, hasSnapshot: boolean): void => {
    const loading = status === 'loading' || (status === 'idle' && !hasSnapshot);
    skeletonWrap.hidden = !loading;
    empty.hidden = loading || hasSnapshot;
    table.el.hidden = loading || !hasSnapshot;
  };

  const paint = (): void => {
    const current = state;
    if (current === undefined) return;
    const snapshot = current.snapshot;
    applyVisibility(current.status, snapshot !== undefined);

    if (snapshot === undefined) {
      panel.setBadge(`${scheduler.hz} Hz`);
      panel.setStatus(current.status === 'fatal' ? 'error' : 'offline');
      panel.setGreyed(current.status === 'fatal');
      staleTag.hidden = true;
      return;
    }

    const stale = lastSnapshotAt > 0 && Date.now() - lastSnapshotAt > staleAfterMs;
    staleTag.hidden = !stale;
    panel.setGreyed(stale || current.status === 'fatal');

    let worst: 'ok' | 'warn' | 'error' = 'ok';
    const degrade = current.status !== 'ready';

    for (let i = 0; i < JOINT_COUNT; i += 1) {
      const deg = snapshot.robot.jointsDeg[i];
      const vel = snapshot.robot.velocities[i];
      const torque = snapshot.robot.torques[i];

      const usage = jointUsage(options.limits, i, deg, torque);
      const { ratio, tone, hasAny } = usage;
      if (tone === 'error') worst = 'error';
      else if (tone === 'warn' && worst === 'ok') worst = 'warn';

      const refs = rows[i];
      if (refs === undefined) continue;
      refs.fill.style.width = `${Math.round(ratio * 100)}%`;
      refs.bar.className = tone === 'ok' ? 'bar' : `bar ${tone === 'warn' ? 'warn' : 'error'}`;
      refs.bar.classList.toggle('is-unavailable', !hasAny);
      refs.ratio.textContent = limitText(usage);

      const cells: Cell[] = [
        { text: `J${i + 1}`, className: 'axis' },
        { text: formatNumber(deg, 2), className: 'joint-table__num' },
        degrade
          ? { text: PLACEHOLDER, className: 'joint-table__num u-muted', title: '降级：速度列不可用' }
          : { text: formatNumber(vel, 2), className: 'joint-table__num' },
        {
          text: formatNumber(torque, 2),
          className: tone === 'error' ? 'joint-table__num torque-hi' : 'joint-table__num',
        },
        { node: limitCells[i] },
      ];

      const rowClasses: string[] = [];
      if (i === activeJoint) rowClasses.push('is-active');
      if (tone === 'error') rowClasses.push('is-over');
      if (stale) rowClasses.push('is-stale');
      table.setRow(i, cells, rowClasses.join(' '));
    }

    panel.setStatus(worst);
    panel.setBadge(`${scheduler.hz} Hz${stale ? ' · 停更' : ''}`);
  };

  const setActiveJoint = (index: number): void => {
    const clamped = Math.max(0, Math.min(JOINT_COUNT - 1, Math.trunc(index)));
    if (clamped === activeJoint) return;
    activeJoint = clamped;
    options.onActiveJoint?.(activeJoint);
    scheduler.schedule();
  };

  return {
    el: panel.el,
    get refreshHz(): number {
      return scheduler.hz;
    },
    get activeJoint(): number {
      return activeJoint;
    },
    setState(next: PanelState): void {
      const changedStatus = state === undefined || state.status !== next.status;
      const simTime = next.snapshot?.simTime;
      if (next.snapshot !== undefined && simTime !== lastSimTime) {
        lastSimTime = simTime ?? Number.NaN;
        lastSnapshotAt = Date.now();
      }
      state = next;
      if (changedStatus) scheduler.flush();
      else scheduler.schedule();
    },
    setActiveJoint,
    setRefreshHz(hz: number): void {
      scheduler.setHz(Math.min(hz, MAX_HZ));
      panel.setBadge(`${scheduler.hz} Hz`);
    },
    bindShortcuts(target: EventTarget = document): () => void {
      const handler = (ev: Event): void => {
        if (!(ev instanceof KeyboardEvent)) return;
        if (ev.defaultPrevented || ev.ctrlKey || ev.metaKey || ev.altKey) return;
        if (isEditableTarget(ev.target)) return;
        const digit = Number(ev.key);
        if (!Number.isInteger(digit) || digit < 1 || digit > JOINT_COUNT) return;
        ev.preventDefault();
        setActiveJoint(digit - 1);
      };
      target.addEventListener('keydown', handler as EventListener);
      return () => target.removeEventListener('keydown', handler as EventListener);
    },
    destroy(): void {
      scheduler.stop();
    },
  };
}
