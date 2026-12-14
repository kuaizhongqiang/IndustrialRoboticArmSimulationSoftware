/**
 * 遥测时序图绘制辅助（M10 §5：Canvas 2D 自绘，零图表库）。
 *
 * 纯逻辑（环形缓冲、窗口裁剪、坐标映射、刻度、抽稀）与绘制分离，
 * 纯逻辑可被 Vitest 直接覆盖（`web/tests/chart.test.ts`），绘制通过
 * 结构化的 `ChartContext` 注入，node 环境下用桩即可验证调用序列。
 */

/** 单次采样：`t` 为仿真时间（s），`a` = 力矩（N·m），`b` = 角速度（deg·s⁻¹）。 */
export interface ChartSample {
  readonly t: number;
  readonly a: number;
  readonly b: number;
}

/** 定容环形缓冲：容量满后覆盖最旧采样，顺序恒为「旧 → 新」。 */
export interface Series {
  readonly capacity: number;
  readonly size: number;
  push(sample: ChartSample): void;
  clear(): void;
  toArray(): readonly ChartSample[];
  latest(): ChartSample | undefined;
}

/** 数值区间。 */
export interface Range {
  readonly min: number;
  readonly max: number;
}

/** 双通道颜色。 */
export interface ChartColors {
  readonly a: string;
  readonly b: string;
  readonly grid: string;
  readonly text: string;
}

/** 绘制上下文最小子集（`CanvasRenderingContext2D` 天然满足，便于测试注入桩）。 */
export type ChartContext = Pick<
  CanvasRenderingContext2D,
  | 'clearRect'
  | 'fillRect'
  | 'beginPath'
  | 'moveTo'
  | 'lineTo'
  | 'stroke'
  | 'fillText'
  | 'setLineDash'
  | 'save'
  | 'restore'
  | 'strokeStyle'
  | 'fillStyle'
  | 'lineWidth'
  | 'font'
  | 'textAlign'
  | 'textBaseline'
>;

/** 绘制参数。 */
export interface DrawChartOptions {
  readonly width: number;
  readonly height: number;
  readonly samples: readonly ChartSample[];
  /** 窗口右端（通常是最新采样的 `t`）；窗口 = [endT - windowSec, endT]。 */
  readonly endT: number;
  readonly windowSec: number;
  readonly rangeA: Range;
  readonly rangeB: Range;
  readonly colors: ChartColors;
  /** 通道图例文字（如 `J1 力矩 N·m`）。 */
  readonly labelA: string;
  readonly labelB: string;
  /** 无数据时的居中提示；缺省 `暂无遥测数据`。 */
  readonly emptyText?: string;
  /** 停更 / 滞后水印（有值时叠加在右上角）。 */
  readonly staleText?: string;
  /** 横轴刻度数（默认 4）。 */
  readonly xTicks?: number;
}

/** 绘制结果统计（供测试断言两通道都画了）。 */
export interface DrawChartResult {
  readonly drawnA: number;
  readonly drawnB: number;
  readonly empty: boolean;
}

/**
 * 创建定容环形缓冲。
 *
 * @param capacity 容量（采样点上限，最小 2）
 * @returns Series
 */
export function createSeries(capacity: number): Series {
  const cap = Math.max(2, Math.trunc(Number.isFinite(capacity) ? capacity : 2));
  const items: (ChartSample | undefined)[] = new Array<ChartSample | undefined>(cap).fill(undefined);
  let head = 0;
  let count = 0;

  return {
    capacity: cap,
    get size(): number {
      return count;
    },
    push(sample: ChartSample): void {
      items[head] = sample;
      head = (head + 1) % cap;
      if (count < cap) count += 1;
    },
    clear(): void {
      items.fill(undefined);
      head = 0;
      count = 0;
    },
    toArray(): readonly ChartSample[] {
      const out: ChartSample[] = [];
      const start = (head - count + cap) % cap;
      for (let i = 0; i < count; i += 1) {
        const item = items[(start + i) % cap];
        if (item !== undefined) out.push(item);
      }
      return out;
    },
    latest(): ChartSample | undefined {
      if (count === 0) return undefined;
      return items[(head - 1 + cap) % cap];
    },
  };
}

/**
 * 取滚动窗口内的采样（保留原顺序）。
 *
 * @param samples 旧 → 新排好序的采样
 * @param endT 窗口右端
 * @param windowSec 窗口宽度（秒）
 * @returns 落在 [endT - windowSec, endT] 的采样
 */
export function selectWindow(
  samples: readonly ChartSample[],
  endT: number,
  windowSec: number,
): ChartSample[] {
  if (!Number.isFinite(endT) || !Number.isFinite(windowSec) || windowSec <= 0) return [];
  const from = endT - windowSec;
  return samples.filter((s) => Number.isFinite(s.t) && s.t >= from && s.t <= endT);
}

/**
 * 计算显示区间；所有值相等时按 `minSpan` 居中撑开，避免除零与贴边。
 *
 * @param values 参与计算的数值（非有限值忽略）
 * @param minSpan 最小跨度（默认 1）
 * @returns 区间
 */
export function extentOf(values: readonly number[], minSpan = 1): Range {
  const span = Number.isFinite(minSpan) && minSpan > 0 ? minSpan : 1;
  let min = Number.POSITIVE_INFINITY;
  let max = Number.NEGATIVE_INFINITY;
  for (const v of values) {
    if (!Number.isFinite(v)) continue;
    if (v < min) min = v;
    if (v > max) max = v;
  }
  if (min === Number.POSITIVE_INFINITY || max === Number.NEGATIVE_INFINITY) {
    return { min: -span / 2, max: span / 2 };
  }
  if (max - min < span) {
    const mid = (max + min) / 2;
    min = mid - span / 2;
    max = mid + span / 2;
  }
  return { min, max };
}

/**
 * 时间 → 像素 X（窗口右端对齐右边框）。
 *
 * @param t 采样时间
 * @param endT 窗口右端
 * @param windowSec 窗口宽度
 * @param width 绘图宽度（px）
 * @returns 像素坐标（窗口外可能 <0 或 >width，调用前应先裁剪）
 */
export function mapTimeX(t: number, endT: number, windowSec: number, width: number): number {
  if (!Number.isFinite(windowSec) || windowSec <= 0) return width;
  return width * (1 - (endT - t) / windowSec);
}

/**
 * 数值 → 像素 Y（大值在上）。
 *
 * @param value 数值
 * @param range 值域
 * @param height 绘图高度（px）
 * @returns 像素坐标
 */
export function mapValueY(value: number, range: Range, height: number): number {
  const span = range.max - range.min;
  if (!Number.isFinite(span) || span <= 0) return height / 2;
  const ratio = (value - range.min) / span;
  const clamped = Math.min(1, Math.max(0, ratio));
  return height * (1 - clamped);
}

/**
 * 生成等距刻度（含两端）。
 *
 * @param range 值域
 * @param count 分段数（默认 4，得到 count+1 个刻度）
 * @returns 刻度数组，长度 = count+1
 */
export function ticksOf(range: Range, count = 4): number[] {
  const n = Math.max(1, Math.trunc(Number.isFinite(count) ? count : 1));
  const out: number[] = [];
  for (let i = 0; i <= n; i += 1) {
    out.push(range.min + ((range.max - range.min) * i) / n);
  }
  return out;
}

/**
 * 抽稀到最多 `maxPoints` 个点（保留首尾，等距取样）。
 *
 * @param samples 采样
 * @param maxPoints 上限（<2 时按 2 处理）
 * @returns 抽稀结果
 */
export function decimate(samples: readonly ChartSample[], maxPoints: number): ChartSample[] {
  const limit = Math.max(2, Math.trunc(Number.isFinite(maxPoints) ? maxPoints : 2));
  if (samples.length <= limit) return samples.slice();
  const out: ChartSample[] = [];
  const step = (samples.length - 1) / (limit - 1);
  for (let i = 0; i < limit; i += 1) {
    const idx = Math.round(i * step);
    const item = samples[idx];
    if (item !== undefined) out.push(item);
  }
  return out;
}

/** 绘图内边距（px）：留给刻度文字。 */
const PAD_LEFT = 44;
const PAD_RIGHT = 8;
const PAD_TOP = 22;
const PAD_BOTTOM = 16;

/**
 * 绘制双通道时序图。
 *
 * @param ctx 2D 上下文（或其结构化桩）
 * @param opts 绘制参数
 * @returns 绘制统计
 */
export function drawChart(ctx: ChartContext, opts: DrawChartOptions): DrawChartResult {
  const { width, height } = opts;
  ctx.clearRect(0, 0, width, height);
  ctx.setLineDash([]);

  const plotW = Math.max(0, width - PAD_LEFT - PAD_RIGHT);
  const plotH = Math.max(0, height - PAD_TOP - PAD_BOTTOM);
  const samples = selectWindow(opts.samples, opts.endT, opts.windowSec);

  // 网格 + 纵轴刻度（以力矩通道为准，角速度刻度只在图例里体现量级）
  ctx.strokeStyle = opts.colors.grid;
  ctx.lineWidth = 1;
  ctx.fillStyle = opts.colors.text;
  ctx.font = '10px ui-monospace, monospace';
  ctx.textAlign = 'right';
  ctx.textBaseline = 'middle';
  ctx.setLineDash([2, 4]);
  const yTicks = ticksOf(opts.rangeA, 4);
  for (const value of yTicks) {
    const y = PAD_TOP + mapValueY(value, opts.rangeA, plotH);
    ctx.beginPath();
    ctx.moveTo(PAD_LEFT, y);
    ctx.lineTo(PAD_LEFT + plotW, y);
    ctx.stroke();
    ctx.fillText(value.toFixed(1), PAD_LEFT - 6, y);
  }
  ctx.setLineDash([]);

  // 横轴：仿真时间刻度（-10s … 0s，相对窗口右端）
  ctx.textAlign = 'center';
  ctx.textBaseline = 'top';
  const xCount = Math.max(1, opts.xTicks ?? 4);
  for (let i = 0; i <= xCount; i += 1) {
    const x = PAD_LEFT + (plotW * i) / xCount;
    const sec = -opts.windowSec + (opts.windowSec * i) / xCount;
    ctx.fillText(`${sec.toFixed(1)}s`, x, PAD_TOP + plotH + 4);
  }

  // 图例
  ctx.textAlign = 'left';
  ctx.textBaseline = 'top';
  ctx.fillStyle = opts.colors.a;
  ctx.fillText(opts.labelA, PAD_LEFT, 4);
  ctx.fillStyle = opts.colors.b;
  ctx.fillText(opts.labelB, PAD_LEFT + plotW * 0.55, 4);

  if (samples.length === 0) {
    ctx.fillStyle = opts.colors.text;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    ctx.fillText(opts.emptyText ?? '暂无遥测数据', PAD_LEFT + plotW / 2, PAD_TOP + plotH / 2);
    ctx.textAlign = 'left';
    return { drawnA: 0, drawnB: 0, empty: true };
  }

  const points = decimate(samples, Math.max(2, Math.trunc(plotW)));
  const trace = (pick: (s: ChartSample) => number, range: Range, color: string): number => {
    ctx.strokeStyle = color;
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    let drawn = 0;
    for (const sample of points) {
      const x = PAD_LEFT + mapTimeX(sample.t, opts.endT, opts.windowSec, plotW);
      const y = PAD_TOP + mapValueY(pick(sample), range, plotH);
      if (drawn === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
      drawn += 1;
    }
    ctx.stroke();
    return drawn;
  };

  const drawnA = trace((s) => s.a, opts.rangeA, opts.colors.a);
  const drawnB = trace((s) => s.b, opts.rangeB, opts.colors.b);

  if (opts.staleText !== undefined && opts.staleText !== '') {
    ctx.fillStyle = opts.colors.text;
    ctx.textAlign = 'right';
    ctx.textBaseline = 'top';
    ctx.fillText(opts.staleText, PAD_LEFT + plotW, 4);
    ctx.textAlign = 'left';
  }

  return { drawnA, drawnB, empty: false };
}
