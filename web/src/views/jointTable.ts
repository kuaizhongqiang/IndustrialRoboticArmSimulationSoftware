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

/** 关节限位（来自机型配置 JSON；缺项表示未提供，不猜数值）。 */
export interface JointLimits {
  readonly jointDeg?: readonly number[];
  readonly velocityDegPerSec?: readonly number[];
  readonly torqueNm?: readonly number[];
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

      const degRatio = limitRatio(deg, options.limits?.jointDeg?.[i]);
      const torqueRatio = limitRatio(torque, options.limits?.torqueNm?.[i]);
      const ratio = Math.max(degRatio, torqueRatio);
      const tone = barTone(ratio);
      if (tone === 'error') worst = 'error';
      else if (tone === 'warn' && worst === 'ok') worst = 'warn';

      const refs = rows[i];
      if (refs === undefined) continue;
      refs.fill.style.width = `${Math.round(ratio * 100)}%`;
      refs.bar.className = tone === 'ok' ? 'bar' : `bar ${tone === 'warn' ? 'warn' : 'error'}`;
      refs.bar.classList.toggle('is-unavailable', options.limits?.jointDeg?.[i] === undefined);
      refs.ratio.textContent =
        options.limits?.jointDeg?.[i] === undefined ? PLACEHOLDER : formatPercent(ratio, 0);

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
