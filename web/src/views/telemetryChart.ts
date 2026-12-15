/**
 * 遥测时序图（M10 §5：力矩 / 角速度双通道、滚动窗口 10 s、Canvas 2D 自绘）。
 *
 * - 零图表库（M10 §2），绘制上限 30 Hz（AR-13：WebGL 路径不用线程）。
 * - 采样来自 `state.snapshot`（引擎上行 ≥50 ms 合并），Web 端不再逐帧请求。
 * - 通道跟随「当前关节」（关节表 1–6 选择），默认 J1。
 * - 停更 / 滞后 / 空数据都有显式文案，不留空白也不画假曲线。
 */
import { createFloatPanel, type FloatPanelHandle } from '../ui/floatPanel';
import { createRateScheduler, clampHz, type RateScheduler } from '../ui/scheduler';
import { createSeries, drawChart, extentOf, type ChartColors, type Series } from '../ui/chart';
import { PLACEHOLDER, formatNumber } from '../ui/format';
import { h } from '../ui/dom';
import { JOINT_COUNT, type PanelState } from '../ui/types';

/** 滚动窗口（秒）。 */
export const CHART_WINDOW_SEC = 10;
/** 绘制频率上限（Hz）。 */
export const CHART_MAX_DRAW_HZ = 30;
/** 数据滞后阈值（ms）。 */
export const CHART_STALE_MS = 2000;

/** 选项。 */
export interface TelemetryChartOptions {
  readonly windowSec?: number;
  readonly drawHz?: number;
  readonly staleAfterMs?: number;
  /** 环形缓冲容量（默认窗口秒数 × 60）。 */
  readonly capacity?: number;
}

/** 视图句柄。 */
export interface TelemetryChartView {
  readonly el: HTMLElement;
  readonly activeJoint: number;
  setState(state: PanelState): void;
  setActiveJoint(index: number): void;
  /** 展开 / 尺寸变化后立即重绘。 */
  redraw(): void;
  destroy(): void;
}

/** 从令牌读取颜色（主题切换后需重新读取）。 */
function readColors(host: HTMLElement): ChartColors {
  const style = getComputedStyle(host);
  const pick = (name: string, fallback: string): string => {
    const value = style.getPropertyValue(name).trim();
    return value === '' ? fallback : value;
  };
  return {
    a: pick('--brand', '#1fd1b5'),
    b: pick('--warn', '#e8a33d'),
    grid: pick('--line', '#1d3044'),
    text: pick('--fg-3', '#5b7891'),
  };
}

/**
 * 创建遥测时序面板。
 *
 * @param options 选项
 * @returns 视图句柄
 */
export function createTelemetryChart(options: TelemetryChartOptions = {}): TelemetryChartView {
  const windowSec = options.windowSec ?? CHART_WINDOW_SEC;
  const staleAfterMs = options.staleAfterMs ?? CHART_STALE_MS;

  const panel: FloatPanelHandle = createFloatPanel({
    title: '遥测时序（滚动 10 s）',
    position: 'tr2',
    badge: 'Canvas 2D',
    tone: 'brand',
    footer: true,
  });

  const canvas = h('canvas', { class: 'chart-ph__canvas' });
  const chartBox = h('div', { class: 'chart-ph' }, [canvas]);

  const legendA = h('span', { class: 'chart__key' }, [
    h('i', { class: 'chart__swatch' }),
    h('span', { text: '力矩 N·m' }),
  ]);
  const legendB = h('span', { class: 'chart__key' }, [
    h('i', { class: 'chart__swatch chart__swatch--velocity' }),
    h('span', { text: '角速度 deg·s⁻¹' }),
  ]);
  const legendText = h('span', { class: 'chart__legend u-grow', text: 'J1' });

  panel.body.appendChild(
    h('div', { class: 'telemetry' }, [
      chartBox,
      h('div', { class: 'chart__legend' }, [legendA, legendB]),
      h('div', { class: 'u-row' }, [legendText]),
    ]),
  );

  const statusText = h('span', { class: 'control-bar__cmd-hint', text: '等待 state.snapshot' });
  // P-27: absolute torque is an L1 rigid-body estimate (no motor/gearbox inertia); only
  // relative changes are trustworthy. Keep the disclaimer in the Web layer (AGENTS §6.8).
  const fidelityNote = h('span', {
    class: 'control-bar__cmd-hint',
    text: '力矩为 L1 刚体估算：相对变化可信，绝对值仅供参考',
  });
  panel.foot.appendChild(h('div', { class: 'u-row' }, [statusText, fidelityNote]));

  const series: Series = createSeries(options.capacity ?? Math.ceil(windowSec * 60));
  let state: PanelState | undefined;
  let activeJoint = 0;
  let colors: ChartColors | undefined;
  let cssWidth = 0;
  let cssHeight = 0;
  let lastSnapshotAt = 0;
  let lastSimTime = Number.NaN;
  let context: CanvasRenderingContext2D | undefined;

  const scheduler: RateScheduler = createRateScheduler(options.drawHz ?? CHART_MAX_DRAW_HZ, () =>
    render(),
  );

  const ctx = (): CanvasRenderingContext2D | undefined => {
    if (context !== undefined) return context;
    const found = canvas.getContext('2d');
    if (found === null) return undefined;
    context = found;
    return context;
  };

  const applySize = (): void => {
    const rect = chartBox.getBoundingClientRect();
    const width = Math.max(0, Math.round(rect.width));
    const height = Math.max(0, Math.round(rect.height));
    if (width === 0 || height === 0) return;
    if (width === cssWidth && height === cssHeight) return;
    cssWidth = width;
    cssHeight = height;
    const dpr = Math.min(window.devicePixelRatio ?? 1, 2);
    canvas.width = Math.round(width * dpr);
    canvas.height = Math.round(height * dpr);
    canvas.style.width = `${width}px`;
    canvas.style.height = `${height}px`;
    const found = ctx();
    if (found !== undefined) {
      found.setTransform(dpr, 0, 0, dpr, 0, 0);
    }
    colors = readColors(panel.el);
    scheduler.schedule();
  };

  const render = (): void => {
    const found = ctx();
    if (found === undefined || cssWidth === 0 || cssHeight === 0) return;
    const stale = lastSnapshotAt > 0 && Date.now() - lastSnapshotAt > staleAfterMs;
    const samples = series.toArray();
    const latest = series.latest();
    const endT = latest?.t ?? 0;
    if (colors === undefined) colors = readColors(panel.el);

    drawChart(found, {
      width: cssWidth,
      height: cssHeight,
      samples,
      endT,
      windowSec,
      rangeA: extentOf(samples.map((s) => s.a), 4),
      rangeB: extentOf(samples.map((s) => s.b), 20),
      colors,
      labelA: `J${activeJoint + 1} 力矩 N·m`,
      labelB: `J${activeJoint + 1} 角速度 deg·s⁻¹`,
      emptyText: state?.snapshot === undefined ? '等待 state.snapshot' : '暂无遥测数据',
      staleText: stale ? '停更（引擎无响应 / 无快照）' : undefined,
    });

    const paused = state?.paused === true ? ' · 暂停' : '';
    statusText.textContent =
      latest === undefined
        ? '窗口 10 s · 绘制 ≤30 Hz'
        : `窗口 10 s · 绘制 ≤30 Hz · t=${formatNumber(latest.t, 3)} s${paused}`;
  };

  const setActiveJoint = (index: number): void => {
    const clamped = Math.max(0, Math.min(JOINT_COUNT - 1, Math.trunc(index)));
    if (clamped === activeJoint) return;
    activeJoint = clamped;
    legendText.textContent = `J${activeJoint + 1}`;
    scheduler.schedule();
  };

  const resizeObserver =
    typeof ResizeObserver === 'undefined' ? undefined : new ResizeObserver(() => applySize());
  resizeObserver?.observe(chartBox);

  // 首次布局：等一帧拿到真实尺寸（浮层需要先插入 DOM）。
  requestAnimationFrame(applySize);

  const toggleListener = (): void => {
    colors = readColors(panel.el);
    applySize();
  };
  panel.el.addEventListener('transitionend', toggleListener);

  return {
    el: panel.el,
    get activeJoint(): number {
      return activeJoint;
    },
    setState(next: PanelState): void {
      const changedStatus = state === undefined || state.status !== next.status;
      const snapshot = next.snapshot;
      if (snapshot !== undefined && snapshot.simTime !== lastSimTime) {
        const t = snapshot.simTime;
        const previous = series.latest()?.t;
        // 复位（仿真时间回退）→ 清空窗口，避免旧曲线与新工况拼接
        if (previous !== undefined && t < previous - 1) series.clear();
        lastSimTime = t;
        lastSnapshotAt = Date.now();
        series.push({
          t,
          a: snapshot.robot.torques[activeJoint] ?? Number.NaN,
          b: snapshot.robot.velocities[activeJoint] ?? Number.NaN,
        });
      }
      state = next;
      panel.setGreyed(changedStatus && next.status !== 'ready');
      if (changedStatus) {
        panel.setStatus(next.status === 'ready' ? 'brand' : next.status === 'fatal' ? 'error' : 'warn');
        panel.setBadge(next.status === 'ready' ? 'Canvas 2D' : `${next.status} · 降级`);
        scheduler.flush();
      } else {
        scheduler.schedule();
      }
    },
    setActiveJoint,
    redraw(): void {
      colors = readColors(panel.el);
      applySize();
      scheduler.flush();
    },
    destroy(): void {
      scheduler.stop();
      resizeObserver?.disconnect();
      panel.el.removeEventListener('transitionend', toggleListener);
    },
  };
}

/** 图例占位（未选关节时给应用层展示用）。 */
export const CHART_EMPTY_LABEL = PLACEHOLDER;

/** 绘制上限（供设置面板展示）。 */
export const CHART_HZ = clampHz(CHART_MAX_DRAW_HZ);
