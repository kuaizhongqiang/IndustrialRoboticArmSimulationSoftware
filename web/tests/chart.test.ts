import { describe, expect, it } from 'vitest';

import {
  createSeries,
  decimate,
  drawChart,
  extentOf,
  mapTimeX,
  mapValueY,
  selectWindow,
  ticksOf,
  type ChartContext,
  type ChartSample,
} from '../src/ui/chart';

/** 采样工厂：t 秒，a / b 为两通道。 */
function sample(t: number, a = t, b = -t): ChartSample {
  return { t, a, b };
}

/** 绘制上下文桩：只记录调用，不依赖 DOM / canvas 实现。 */
function createCtxStub(): { ctx: ChartContext; calls: string[] } {
  const calls: string[] = [];
  const stub = {
    clearRect: () => calls.push('clearRect'),
    fillRect: () => calls.push('fillRect'),
    beginPath: () => calls.push('beginPath'),
    moveTo: () => calls.push('moveTo'),
    lineTo: () => calls.push('lineTo'),
    stroke: () => calls.push('stroke'),
    fillText: () => calls.push('fillText'),
    setLineDash: () => calls.push('setLineDash'),
    save: () => calls.push('save'),
    restore: () => calls.push('restore'),
    strokeStyle: '',
    fillStyle: '',
    lineWidth: 1,
    font: '',
    textAlign: 'left',
    textBaseline: 'alphabetic',
  };
  return { ctx: stub as unknown as ChartContext, calls };
}

describe('createSeries（定容环形缓冲）', () => {
  it('容量满后覆盖最旧，顺序恒为旧→新', () => {
    const series = createSeries(3);
    for (let t = 1; t <= 4; t += 1) series.push(sample(t));
    expect(series.size).toBe(3);
    expect(series.toArray().map((s) => s.t)).toEqual([2, 3, 4]);
    expect(series.latest()?.t).toBe(4);
  });

  it('未满时保持插入顺序，clear 后清空', () => {
    const series = createSeries(4);
    series.push(sample(1));
    series.push(sample(2));
    expect(series.toArray().map((s) => s.t)).toEqual([1, 2]);
    series.clear();
    expect(series.size).toBe(0);
    expect(series.toArray()).toEqual([]);
    expect(series.latest()).toBeUndefined();
  });

  it('容量至少为 2', () => {
    expect(createSeries(1).capacity).toBe(2);
    expect(createSeries(Number.NaN).capacity).toBe(2);
  });
});

describe('selectWindow（滚动 10 s 窗口）', () => {
  const samples = Array.from({ length: 21 }, (_, i) => sample(i));

  it('裁剪窗口外采样并保留边界', () => {
    const windowed = selectWindow(samples, 20, 10);
    expect(windowed[0]?.t).toBe(10);
    expect(windowed[windowed.length - 1]?.t).toBe(20);
    expect(windowed).toHaveLength(11);
  });

  it('非法窗口参数返回空', () => {
    expect(selectWindow(samples, 20, 0)).toEqual([]);
    expect(selectWindow(samples, Number.NaN, 10)).toEqual([]);
  });
});

describe('extentOf / 映射 / 刻度', () => {
  it('等值序列按 minSpan 居中撑开，避免除零', () => {
    expect(extentOf([2, 2], 1)).toEqual({ min: 1.5, max: 2.5 });
    expect(extentOf([], 1)).toEqual({ min: -0.5, max: 0.5 });
    expect(extentOf([1, 5], 1)).toEqual({ min: 1, max: 5 });
    expect(extentOf([1, Number.NaN, 5], 1)).toEqual({ min: 1, max: 5 });
  });

  it('时间映射右端对齐窗口右边界', () => {
    expect(mapTimeX(10, 10, 10, 100)).toBe(100);
    expect(mapTimeX(5, 10, 10, 100)).toBe(50);
    expect(mapTimeX(0, 10, 10, 100)).toBe(0);
    expect(mapTimeX(3, 10, 0, 100)).toBe(100);
  });

  it('数值映射大值在上并钳制', () => {
    const range = { min: -1, max: 1 };
    expect(mapValueY(0, range, 100)).toBe(50);
    expect(mapValueY(1, range, 100)).toBe(0);
    expect(mapValueY(-1, range, 100)).toBe(100);
    expect(mapValueY(2, range, 100)).toBe(0);
    expect(mapValueY(-2, range, 100)).toBe(100);
    expect(mapValueY(5, { min: 1, max: 1 }, 100)).toBe(50);
  });

  it('刻度含两端且等距', () => {
    const ticks = ticksOf({ min: 0, max: 100 }, 4);
    expect(ticks).toHaveLength(5);
    expect(ticks[0]).toBe(0);
    expect(ticks[1]).toBe(25);
    expect(ticks[4]).toBe(100);
  });
});

describe('decimate（抽稀）', () => {
  it('保留首尾并限制点数', () => {
    const samples = Array.from({ length: 100 }, (_, i) => sample(i));
    const thinned = decimate(samples, 10);
    expect(thinned).toHaveLength(10);
    expect(thinned[0]?.t).toBe(0);
    expect(thinned[thinned.length - 1]?.t).toBe(99);
  });

  it('点数不足时不改内容', () => {
    const samples = [sample(1), sample(2)];
    expect(decimate(samples, 10)).toEqual(samples);
  });
});

describe('drawChart（双通道绘制）', () => {
  const colors = { a: '#brand', b: '#warn', grid: '#line', text: '#fg3' };

  it('两通道都绘制，并返回顶点数', () => {
    const { ctx, calls } = createCtxStub();
    const samples = [sample(1, 2, 10), sample(2, 4, 20), sample(3, 3, 15)];
    const result = drawChart(ctx, {
      width: 320,
      height: 160,
      samples,
      endT: 3,
      windowSec: 10,
      rangeA: extentOf([2, 4, 3], 4),
      rangeB: extentOf([10, 20, 15], 20),
      colors,
      labelA: 'J1 力矩 N·m',
      labelB: 'J1 角速度 deg·s⁻¹',
    });
    expect(result.empty).toBe(false);
    expect(result.drawnA).toBe(3);
    expect(result.drawnB).toBe(3);
    expect(calls).toContain('clearRect');
    // 网格 + 两条曲线至少 3 次 stroke
    expect(calls.filter((c) => c === 'stroke').length).toBeGreaterThanOrEqual(3);
  });

  it('无采样时画空态文案且不返回曲线点', () => {
    const { ctx, calls } = createCtxStub();
    const result = drawChart(ctx, {
      width: 320,
      height: 160,
      samples: [],
      endT: 0,
      windowSec: 10,
      rangeA: extentOf([], 4),
      rangeB: extentOf([], 20),
      colors,
      labelA: '力矩',
      labelB: '角速度',
      emptyText: '等待 state.snapshot',
    });
    expect(result).toEqual({ drawnA: 0, drawnB: 0, empty: true });
    expect(calls).toContain('fillText');
  });

  it('窗口外采样不参与绘制', () => {
    const { ctx } = createCtxStub();
    const samples = [sample(1), sample(2), sample(20), sample(21)];
    const result = drawChart(ctx, {
      width: 200,
      height: 120,
      samples,
      endT: 21,
      windowSec: 5,
      rangeA: extentOf([1, 2, 20, 21], 4),
      rangeB: extentOf([-1, -2, -20, -21], 20),
      colors,
      labelA: '力矩',
      labelB: '角速度',
    });
    expect(result.drawnA).toBe(2);
  });
});
