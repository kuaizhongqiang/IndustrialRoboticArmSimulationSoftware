import { describe, expect, it } from 'vitest';

import {
  TIME_SCALE_OPTIONS,
  formatTimeScale,
  timeScaleButtonStates,
  timeScaleReadout,
} from '../src/views/simRate';

describe('simRate 倍率展示与按钮状态（#126）', () => {
  it('档位为 1×/2×/4×/8×', () => {
    expect([...TIME_SCALE_OPTIONS]).toEqual([1, 2, 4, 8]);
  });

  it('formatTimeScale 格式化为整数倍率并拒绝非法值', () => {
    expect(formatTimeScale(1)).toBe('1×');
    expect(formatTimeScale(2)).toBe('2×');
    expect(formatTimeScale(0.5)).toBe('0.5×');
    expect(formatTimeScale(8)).toBe('8×');
    expect(formatTimeScale(0)).toBe('—');
    expect(formatTimeScale(Number.NaN)).toBe('—');
  });

  it('未收到快照时读数为占位符，不拿 0 冒充', () => {
    expect(timeScaleReadout(undefined)).toBe('实际 — · 子步 — · 丢帧 —');
  });

  it('读到快照时显示实际倍率、每帧子步数与丢帧计数', () => {
    const text = timeScaleReadout({ timeScale: 4, lastSubSteps: 16, droppedFrames: 2 });
    expect(text).toContain('实际 4×');
    expect(text).toContain('子步 16');
    expect(text).toContain('丢帧 2');
  });

  it('按钮 active 只来自快照实际倍率；pending 时禁用并标记 busy', () => {
    const noSnapshot = timeScaleButtonStates(undefined, null, true);
    expect(noSnapshot.every((item) => item.active === false)).toBe(true);
    expect(noSnapshot.every((item) => item.disabled === false)).toBe(true);

    const actual4 = timeScaleButtonStates(4, null, true);
    expect(actual4.filter((item) => item.active).map((item) => item.scale)).toEqual([4]);

    const pending2 = timeScaleButtonStates(1, 2, false);
    expect(pending2.filter((item) => item.busy).map((item) => item.scale)).toEqual([2]);
    expect(pending2.every((item) => item.disabled)).toBe(true);
    expect(pending2.filter((item) => item.active).map((item) => item.scale)).toEqual([1]);
  });
});
