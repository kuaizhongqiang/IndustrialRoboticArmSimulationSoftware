/**
 * 时间倍率（#126）的纯展示与按钮状态逻辑。
 *
 * 控制栏用它在 1×/2×/4×/8× 之间下发 `sim.timeScale`，并显示快照里的**实际倍率**、
 * 每帧实际子步数与丢帧计数；禁止乐观更新 —— active 态只来自引擎快照。
 */
import { formatInteger } from '../ui/format';

/** 交互快进档位（与 SimConstants.MinTimeScale/MaxTimeScale 范围一致）。 */
export const TIME_SCALE_OPTIONS = [1, 2, 4, 8] as const;

/** 单个倍率档位。 */
export type TimeScaleOption = (typeof TIME_SCALE_OPTIONS)[number];

/** 倍率显示：1→1×、2→2×、0.5→0.5×；非法值显示 —。 */
export function formatTimeScale(scale: number): string {
  if (!Number.isFinite(scale) || scale <= 0) {
    return '—';
  }
  return `${Number(scale.toFixed(2))}×`;
}

/** 快照中与倍率/帧预算相关的字段。 */
export interface TimeScaleSnapshotLike {
  readonly timeScale: number;
  readonly lastSubSteps: number;
  readonly droppedFrames: number;
}

/** 控制栏读数：实际倍率 · 每帧实际子步数 · 丢帧计数（未收到快照时用占位符，不拿 0 冒充）。 */
export function timeScaleReadout(snapshot: TimeScaleSnapshotLike | undefined): string {
  if (snapshot === undefined) {
    return '实际 — · 子步 — · 丢帧 —';
  }
  return `实际 ${formatTimeScale(snapshot.timeScale)} · 子步 ${formatInteger(snapshot.lastSubSteps)} · 丢帧 ${formatInteger(snapshot.droppedFrames)}`;
}

/** 单个倍率按钮的展示态。 */
export interface TimeScaleButtonState {
  readonly scale: TimeScaleOption;
  readonly active: boolean;
  readonly busy: boolean;
  readonly disabled: boolean;
}

/**
 * 计算倍率按钮状态。
 *
 * @param actualScale 快照中的实际倍率（未收到快照为 undefined，不得高亮任何档位）
 * @param pendingScale 正在等待回执的目标倍率
 * @param canSend 当前是否允许发送新命令（未就绪/其他命令 pending 时为 false）
 */
export function timeScaleButtonStates(
  actualScale: number | undefined,
  pendingScale: number | null,
  canSend: boolean,
): TimeScaleButtonState[] {
  return TIME_SCALE_OPTIONS.map((scale) => ({
    scale,
    active: actualScale !== undefined && Math.abs(actualScale - scale) < 1e-9,
    busy: pendingScale === scale,
    disabled: !canSend || pendingScale !== null,
  }));
}
