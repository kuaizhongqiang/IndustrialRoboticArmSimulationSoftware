/**
 * 数值格式化（M10 §5）：所有读数统一走这里，内部 `toFixed` 后补零，保证
 * 同一列小数位数恒定，避免表格抖动；非法值一律显示 `—`，**不填 0 冒充读数**。
 *
 * 纯函数、无 DOM 依赖，便于 Vitest 直接覆盖（`web/tests/format.test.ts`）。
 */

/** 非法 / 缺失数值的占位符（全角破折号，等宽下同宽）。 */
export const PLACEHOLDER = '—';

/** 限位进度条配色档位。 */
export type BarTone = 'ok' | 'warn' | 'error';

/** 默认越限预警阈值：达到限位 85% 转 warn（视觉提示，不改变引擎判定）。 */
export const WARN_RATIO = 0.85;

/**
 * 把小数位数约束到 `toFixed` 可用范围（0–10）。超范围不抛错，避免界面因
 * 配置写错而白屏。
 *
 * @param digits 期望小数位
 * @returns 0–10 的整数
 */
export function clampDigits(digits: number): number {
  if (!Number.isFinite(digits)) return 0;
  return Math.min(10, Math.max(0, Math.trunc(digits)));
}

/**
 * 去掉 `-0.00` 这类负零表示，保留真正的负数。
 *
 * @param text 已定小数位的文本
 * @returns 归一化文本
 */
export function normalizeNegativeZero(text: string): string {
  return /^-(0(?:\.0*)?)$/.test(text) ? text.slice(1) : text;
}

/**
 * 固定小数位格式化。
 *
 * - `null` / `undefined` / `NaN` / `±Infinity` → `—`
 * - `-0` 与 `-0.001`（2 位）→ `0.00`，不显示 `-0.00`
 * - 便于等宽列对齐：同 `digits` 下文本宽度稳定
 *
 * @param value 原始数值
 * @param digits 小数位（默认 2，内部钳到 0–10）
 * @returns 定宽读数文本
 */
export function formatNumber(value: number | null | undefined, digits = 2): string {
  if (typeof value !== 'number' || !Number.isFinite(value)) return PLACEHOLDER;
  const text = value.toFixed(clampDigits(digits));
  return normalizeNegativeZero(text);
}

/**
 * 整数格式化（帧号 / 计数）。
 *
 * @param value 原始数值
 * @returns 四舍五入后的十进制文本，非法值为 `—`
 */
export function formatInteger(value: number | null | undefined): string {
  if (typeof value !== 'number' || !Number.isFinite(value)) return PLACEHOLDER;
  const rounded = Math.round(value);
  return normalizeNegativeZero(String(rounded === 0 ? 0 : rounded));
}

/**
 * 仿真时间格式化：`SimulationTime = FrameIndex × Δt`（AR-01），默认 4 位。
 *
 * @param seconds 仿真秒数
 * @param digits 小数位（默认 4）
 * @returns 定宽文本
 */
export function formatSimTime(seconds: number | null | undefined, digits = 4): string {
  return formatNumber(seconds, digits);
}

/**
 * 限位占用比（|value| / limit），钳到 0–1。
 *
 * @param value 当前值（deg / deg·s⁻¹ / N·m）
 * @param limit 限位绝对值；`null`、非有限或 ≤0 视为「无限制」→ 0
 * @returns 0–1 的比值
 */
export function limitRatio(value: number | null | undefined, limit: number | null | undefined): number {
  if (typeof limit !== 'number' || !Number.isFinite(limit) || limit <= 0) return 0;
  if (typeof value !== 'number' || Number.isNaN(value)) return 1;
  const ratio = Math.abs(value) / limit;
  return Math.min(1, Math.max(0, ratio));
}

/**
 * 由占用比得到配色档位：≥1 → error（越限），≥0.85 → warn，其余 ok。
 *
 * @param ratio 占用比 0–1
 * @param warnAt 预警阈值（默认 0.85）
 * @returns 档位
 */
export function barTone(ratio: number, warnAt = WARN_RATIO): BarTone {
  if (!Number.isFinite(ratio)) return 'error';
  if (ratio >= 1) return 'error';
  if (ratio >= warnAt) return 'warn';
  return 'ok';
}

/**
 * 百分比文本（限位占用、速度档位）。
 *
 * @param ratio 0–1 比值
 * @param digits 小数位（默认 0）
 * @returns 例如 `86%`；非法值 `—`
 */
export function formatPercent(ratio: number | null | undefined, digits = 0): string {
  if (typeof ratio !== 'number' || !Number.isFinite(ratio)) return PLACEHOLDER;
  return `${(ratio * 100).toFixed(clampDigits(digits))}%`;
}

/**
 * 带单位读数（等宽 + 单位后缀由样式区分）。
 *
 * @param value 数值
 * @param unit 单位文本（如 `mm` / `deg` / `N·m`）
 * @param digits 小数位（默认 2）
 * @returns 例如 `512.34 mm`
 */
export function formatWithUnit(
  value: number | null | undefined,
  unit: string,
  digits = 2,
): string {
  const text = formatNumber(value, digits);
  return text === PLACEHOLDER ? text : `${text} ${unit}`;
}

/**
 * 命令耗时 / 超时文案（15 s 超时提示用）。
 *
 * @param ms 毫秒
 * @returns 例如 `15.0 s`
 */
export function formatElapsedSeconds(ms: number): string {
  if (!Number.isFinite(ms) || ms < 0) return PLACEHOLDER;
  return `${(ms / 1000).toFixed(1)} s`;
}
