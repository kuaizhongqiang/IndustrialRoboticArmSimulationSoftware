/**
 * 渲染节流器（M10 §5：引擎上行 ≥50 ms 合并，面板自身再降频）。
 *
 * 语义：调用方随时 `schedule()` 告知「数据变了」，节流器只在达到目标频率时
 * 真正调用 `paint`。空闲时不持有 rAF / 定时器，不产生后台空转。
 */

/** 每帧最长间隔（30 Hz 上限 ⇒ 33.4 ms）。 */
export const MAX_HZ = 30;

/** 节流器接口。 */
export interface RateScheduler {
  /** 目标刷新频率（Hz，已被 `MAX_HZ` 钳制）。 */
  readonly hz: number;
  /** 标记有更新，等待节流窗口到达后绘制。 */
  schedule(): void;
  /** 立即绘制（若有待绘制更新），用于失焦前收尾。 */
  flush(now?: number): void;
  /** 取消挂起的绘制。 */
  stop(): void;
  /** 修改频率（超上限自动钳制）。 */
  setHz(hz: number): void;
}

/** 调度依赖（便于测试替换时钟）。 */
export interface SchedulerOptions {
  readonly maxHz?: number;
  readonly now?: () => number;
  readonly raf?: (cb: (time: number) => void) => number;
  readonly cancelRaf?: (handle: number) => void;
}

/**
 * 把频率钳到 (0, maxHz]。
 *
 * @param hz 期望频率
 * @param maxHz 上限（默认 30）
 * @returns 合法频率
 */
export function clampHz(hz: number, maxHz = MAX_HZ): number {
  if (!Number.isFinite(hz) || hz <= 0) return maxHz;
  return Math.min(hz, Math.max(1, maxHz));
}

/**
 * 创建按频率节流的绘制器。
 *
 * @param hz 目标频率（1–30）
 * @param paint 绘制回调，入参为单调时钟毫秒
 * @param options 时钟 / rAF 注入
 * @returns RateScheduler
 */
export function createRateScheduler(
  hz: number,
  paint: (now: number) => void,
  options: SchedulerOptions = {},
): RateScheduler {
  const maxHz = options.maxHz ?? MAX_HZ;
  const nowFn = options.now ?? ((): number => performance.now());
  const raf = options.raf ?? ((cb: (time: number) => void): number => requestAnimationFrame(cb));
  const cancelRaf = options.cancelRaf ?? ((handle: number): void => cancelAnimationFrame(handle));

  let targetHz = clampHz(hz, maxHz);
  let frame: number | null = null;
  let pending = false;
  let lastPaint = Number.NEGATIVE_INFINITY;

  const pump = (time: number): void => {
    frame = null;
    const now = Number.isFinite(time) ? time : nowFn();
    const interval = 1000 / targetHz;
    if (!pending) return;
    if (now - lastPaint >= interval) {
      pending = false;
      lastPaint = now;
      paint(now);
      return;
    }
    frame = raf(pump);
  };

  const schedule = (): void => {
    pending = true;
    if (frame === null) frame = raf(pump);
  };

  return {
    get hz(): number {
      return targetHz;
    },
    schedule,
    flush(now?: number): void {
      if (!pending) return;
      pending = false;
      const at = now ?? nowFn();
      lastPaint = at;
      if (frame !== null) {
        cancelRaf(frame);
        frame = null;
      }
      paint(at);
    },
    stop(): void {
      pending = false;
      if (frame !== null) {
        cancelRaf(frame);
        frame = null;
      }
    },
    setHz(next: number): void {
      targetHz = clampHz(next, maxHz);
    },
  };
}
