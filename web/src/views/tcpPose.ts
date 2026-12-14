/**
 * 末端位姿面板（M10 §5：x/y/z mm + rx/ry/rz deg + 当前 TCP 名，10 Hz）。
 *
 * - 单位遵循 AR-11：内部 rad，导出边界 deg；这里只显示引擎已换算的 mm / deg。
 * - TCP 名来自机型配置（AR-10），取 `snapshot.robot.tcp.toolName`，不硬编码。
 * - 无快照不填 0：显示「等待快照」；非法数值显示 `—` 并标错误码位置。
 */
import { createFloatPanel, type FloatPanelHandle } from '../ui/floatPanel';
import { createRateScheduler, clampHz, type RateScheduler } from '../ui/scheduler';
import { PLACEHOLDER, formatNumber } from '../ui/format';
import { h } from '../ui/dom';
import { type PanelState } from '../ui/types';

/** 默认刷新频率（Hz）。 */
export const DEFAULT_POSE_REFRESH_HZ = 10;
/** 数据滞后阈值（ms）。 */
export const DEFAULT_POSE_STALE_MS = 2000;

/** 选项。 */
export interface TcpPoseOptions {
  readonly refreshHz?: number;
  readonly staleAfterMs?: number;
}

/** 视图句柄。 */
export interface TcpPoseView {
  readonly el: HTMLElement;
  setState(state: PanelState): void;
  destroy(): void;
}

/** 单行可复用节点。 */
interface RowRefs {
  readonly value: HTMLElement;
}

type PoseKey = 'x' | 'y' | 'z' | 'rx' | 'ry' | 'rz';

const POSE_ROWS: readonly { key: PoseKey; label: string; unit: 'mm' | 'deg'; digits: number }[] = [
  { key: 'x', label: 'x', unit: 'mm', digits: 2 },
  { key: 'y', label: 'y', unit: 'mm', digits: 2 },
  { key: 'z', label: 'z', unit: 'mm', digits: 2 },
  { key: 'rx', label: 'rx', unit: 'deg', digits: 2 },
  { key: 'ry', label: 'ry', unit: 'deg', digits: 2 },
  { key: 'rz', label: 'rz', unit: 'deg', digits: 2 },
];

/**
 * 创建末端位姿面板。
 *
 * @param options 选项
 * @returns 视图句柄
 */
export function createTcpPose(options: TcpPoseOptions = {}): TcpPoseView {
  const panel: FloatPanelHandle = createFloatPanel({
    title: '末端位姿 TCP',
    position: 'tr',
    badge: '未设置 TCP',
    tone: 'ok',
    footer: true,
  });

  const refs = new Map<PoseKey, RowRefs>();
  const rowNodes: HTMLElement[] = [];
  for (const spec of POSE_ROWS) {
    if (spec.key === 'rx') {
      rowNodes.push(h('div', { class: 'kv-group-hd', text: '姿态 deg（RPY Z-Y-X）' }));
    }
    if (spec.key === 'x') {
      rowNodes.push(h('div', { class: 'kv-group-hd', text: '位置 mm' }));
    }
    const value = h('span', { class: 'kv__v num' }, [
      h('span', { text: PLACEHOLDER }),
      h('small', { class: 'readout__unit', text: spec.unit }),
    ]);
    refs.set(spec.key, { value });
    rowNodes.push(
      h('div', { class: 'kv' }, [h('span', { class: 'kv__k', text: spec.label }), value]),
    );
  }

  const empty = h('div', { class: 'empty-state' }, [h('span', { text: '等待快照' })]);
  empty.hidden = true;

  const bodyStack = h('div', { class: 'u-stack' }, rowNodes);
  panel.body.appendChild(bodyStack);
  panel.body.appendChild(empty);

  const updated = h('span', { class: 'control-bar__cmd-hint', text: '等待 state.snapshot' });
  const staleTag = h('span', { class: 'tag tag--warn', text: '滞后' });
  staleTag.hidden = true;
  panel.foot.appendChild(
    h('div', { class: 'u-row' }, [updated, h('span', { class: 'u-grow' }), staleTag]),
  );

  const staleAfterMs = options.staleAfterMs ?? DEFAULT_POSE_STALE_MS;
  let state: PanelState | undefined;
  let lastSnapshotAt = 0;
  let lastSimTime = Number.NaN;

  const scheduler: RateScheduler = createRateScheduler(
    options.refreshHz ?? DEFAULT_POSE_REFRESH_HZ,
    () => paint(),
  );

  const setValue = (key: PoseKey, value: number | undefined): void => {
    const spec = POSE_ROWS.find((item) => item.key === key);
    const ref = refs.get(key);
    if (spec === undefined || ref === undefined) return;
    const text = formatNumber(value, spec.digits);
    const numberNode = ref.value.firstElementChild;
    if (numberNode !== null) numberNode.textContent = text;
    ref.value.classList.toggle('u-muted', text === PLACEHOLDER);
  };

  const paint = (): void => {
    const current = state;
    if (current === undefined) return;
    const snapshot = current.snapshot;

    bodyStack.hidden = snapshot === undefined;
    empty.hidden = snapshot !== undefined;

    if (snapshot === undefined) {
      panel.setBadge('未设置 TCP');
      panel.setStatus(current.status === 'fatal' ? 'error' : 'offline');
      panel.setGreyed(current.status === 'fatal');
      staleTag.hidden = true;
      updated.textContent =
        current.status === 'fatal' ? '引擎未就绪（fatal）' : '等待 state.snapshot';
      return;
    }

    const stale = lastSnapshotAt > 0 && Date.now() - lastSnapshotAt > staleAfterMs;
    staleTag.hidden = !stale;
    panel.setGreyed(stale || current.status !== 'ready');

    const tcp = snapshot.robot.tcp;
    const toolName = tcp.toolName === '' ? '未设置 TCP' : tcp.toolName;
    panel.setBadge(toolName);
    panel.setStatus(stale ? 'warn' : 'ok');

    setValue('x', tcp.xMm);
    setValue('y', tcp.yMm);
    setValue('z', tcp.zMm);

    const degrade = current.status !== 'ready';
    for (const key of ['rx', 'ry', 'rz'] as const) {
      if (degrade) {
        setValue(key, undefined);
        continue;
      }
      setValue(
        key,
        key === 'rx' ? tcp.rxDeg : key === 'ry' ? tcp.ryDeg : tcp.rzDeg,
      );
    }

    updated.textContent = `帧 ${Math.round(snapshot.frameIndex)} · t ${formatNumber(snapshot.simTime, 4)} s`;
  };

  return {
    el: panel.el,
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
    destroy(): void {
      scheduler.stop();
    },
  };
}

/** 供应用层拼装「TCP 名」文案时复用（避免各处重复常量）。 */
export function tcpNameOf(state: PanelState): string {
  const name = state.snapshot?.robot.tcp.toolName;
  return name === undefined || name === '' ? '未设置 TCP' : name;
}

/** 频率上限提示（与关节表一致，均为 30 Hz）。 */
export const POSE_MAX_REFRESH_HZ = clampHz(30);
