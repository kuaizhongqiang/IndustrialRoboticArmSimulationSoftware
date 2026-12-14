/**
 * 关节表限位判据测试（issue #59 判据收敛 + issue #88 逐方向越限 / 周期性轴）。
 *
 * 视图本身要建 DOM（`tests/vitest.config.ts` 是 node 环境，未引入 jsdom），
 * 故这里只测纯逻辑：
 * 1. `hasAxisLimit` 四态（静态判据，只看配置事实）；
 * 2. `degUsage` 分方向占用比 + 越限档位（含恰好等于限位、周期性轴、单向 0 下限）；
 * 3. `jointUsage` 角度与力矩合成（周期性轴 deg 不参与、力矩仍生效）；
 * 4. `limitRatio(value, undefined|0)` 的既有安全语义不因收敛而改变。
 */
import { describe, expect, it } from 'vitest';

import {
  OVER_LIMIT_TEXT,
  PERIODIC_TRAVEL_DEG,
  degUsage,
  hasAxisLimit,
  jointUsage,
  limitText,
  type JointLimits,
} from '../src/views/jointTable';
import { PLACEHOLDER, limitRatio } from '../src/ui/format';

/** 六轴角度限位样本（每轴 ±170°）。 */
const JOINT_DEG = [170, 170, 170, 170, 170, 170] as const;

/** 六轴力矩限位样本，J1 缺项（IRB 系列 J1 竖直轴无静态重力矩，未配置）。 */
const TORQUE_NM = [undefined, 244.72, 74.93, 9.89, 9.68, 7.36] as const;

/** IRB1200 J2 的真实非对称行程（度）。 */
const MIN_DEG = -99.98113525032866;
const MAX_DEG = 130.0041237151838;

/** IRB1200 J4 的真实行程（±269.98°，行程 539.96° > 360 → 周期性）。 */
const PERIODIC_MIN = -269.9777130656439;
const PERIODIC_MAX = 269.9777130656439;

describe('hasAxisLimit', () => {
  it('仅角度限位时，该轴视为有限位', () => {
    const limits: JointLimits = { jointDeg: JOINT_DEG };
    for (let i = 0; i < 6; i += 1) {
      expect(hasAxisLimit(limits, i)).toBe(true);
    }
  });

  it('仅力矩限位时，除 J1 缺项外均视为有限位', () => {
    const limits: JointLimits = { torqueNm: TORQUE_NM };
    expect(hasAxisLimit(limits, 0)).toBe(false);
    for (let i = 1; i < 6; i += 1) {
      expect(hasAxisLimit(limits, i)).toBe(true);
    }
  });

  it('min/max 双形态与对称单值形态都能识别为有限位', () => {
    expect(hasAxisLimit({ jointMinDeg: [MIN_DEG], jointMaxDeg: [MAX_DEG] }, 0)).toBe(true);
    // 单侧残缺也算「配置了」——是否参与由 degUsage 的退化路径决定，静态判据只看事实。
    expect(hasAxisLimit({ jointMinDeg: [MIN_DEG] }, 0)).toBe(true);
  });

  it('未注入 limits、空对象或下标越界/稀疏时均为 false（等价性关键路径）', () => {
    expect(hasAxisLimit(undefined, 0)).toBe(false);
    expect(hasAxisLimit({}, 3)).toBe(false);
    expect(hasAxisLimit({ jointDeg: [170] }, 5)).toBe(false);
    expect(hasAxisLimit({ torqueNm: [] }, 0)).toBe(false);
  });
});

describe('degUsage 分方向与越限档位', () => {
  it('未配置 / 单侧残缺 / 反向区间 → 不参与，且与 deg 无关', () => {
    expect(degUsage(0, undefined, undefined)).toEqual({ ratio: 0, tone: 'ok' });
    expect(degUsage(0, MIN_DEG, undefined)).toEqual({ ratio: 0, tone: 'ok' });
    expect(degUsage(0, undefined, MAX_DEG)).toEqual({ ratio: 0, tone: 'ok' });
    expect(degUsage(0, MAX_DEG, MIN_DEG)).toEqual({ ratio: 0, tone: 'ok' });
  });

  it('恰好等于限位 → ratio 1 / error（保持 barTone(1)=error 的零行为变更）', () => {
    expect(degUsage(MIN_DEG, MIN_DEG, MAX_DEG)).toEqual({ ratio: 1, tone: 'error' });
    expect(degUsage(MAX_DEG, MIN_DEG, MAX_DEG)).toEqual({ ratio: 1, tone: 'error' });
  });

  it('越限 → ratio 1（clamp）/ error', () => {
    expect(degUsage(MIN_DEG - 0.001, MIN_DEG, MAX_DEG).tone).toBe('error');
    expect(degUsage(140, MIN_DEG, MAX_DEG)).toEqual({ ratio: 1, tone: 'error' });
  });

  it('未越限但贴近限位 → warn（不是 error：−99.978 与 −100 必须分开）', () => {
    const usage = degUsage(-99.978, MIN_DEG, MAX_DEG);
    expect(usage.tone).toBe('warn');
    expect(usage.ratio).toBeCloseTo(0.9999686, 6);
    expect(degUsage(-100, MIN_DEG, MAX_DEG).tone).toBe('error');
  });

  it('非对称轴合法区间内按方向取限位（−50 ≈ 50%、+65 ≈ 50%）', () => {
    const negative = degUsage(-50, MIN_DEG, MAX_DEG);
    expect(negative.tone).toBe('ok');
    expect(negative.ratio).toBeCloseTo(0.5000943, 4);

    const positive = degUsage(65, MIN_DEG, MAX_DEG);
    expect(positive.tone).toBe('ok');
    expect(positive.ratio).toBeCloseTo(0.4999840, 4);
  });

  it('周期性关节不参与（行程 > 360°，与 deg 无关）', () => {
    expect(PERIODIC_MAX - PERIODIC_MIN).toBeGreaterThan(PERIODIC_TRAVEL_DEG);
    for (const deg of [-350, -100, 0, 100, 350]) {
      expect(degUsage(deg, PERIODIC_MIN, PERIODIC_MAX)).toEqual({ ratio: 0, tone: 'ok' });
    }
  });

  it('单向下限（min === 0）负侧直接判越限，正侧按 max 占位', () => {
    expect(degUsage(-1, 0, 90).tone).toBe('error');
    expect(degUsage(0, 0, 90).tone).toBe('error');
    expect(degUsage(45, 0, 90)).toEqual({ ratio: 0.5, tone: 'ok' });
    expect(degUsage(90, 0, 90).tone).toBe('error');
  });
});

describe('jointUsage 角度与力矩合成', () => {
  const periodicLimits: JointLimits = {
    jointMinDeg: [undefined, undefined, undefined, PERIODIC_MIN],
    jointMaxDeg: [undefined, undefined, undefined, PERIODIC_MAX],
    torqueNm: [undefined, undefined, undefined, 9.89],
  };

  it('周期性轴：deg 不画条但力矩条正常', () => {
    const half = jointUsage(periodicLimits, 3, 200, 4.945);
    expect(half.ratio).toBeCloseTo(0.5, 6);
    expect(half.tone).toBe('ok');
    expect(half.hasAny).toBe(true);

    // 角度任意值都不影响占用比（只由力矩决定）。
    expect(jointUsage(periodicLimits, 3, -400, 0).ratio).toBe(0);
    // 力矩越限仍要报 error（不能因 deg 不参与而连坐）。
    const over = jointUsage(periodicLimits, 3, 0, 9.89);
    expect(over.tone).toBe('error');
    expect(over.ratio).toBe(1);
  });

  it('对称单值 jointDeg 作兜底（无 min/max 时仍可算）', () => {
    const limits: JointLimits = { jointDeg: [undefined, undefined, undefined, undefined, undefined, 170] };
    const half = jointUsage(limits, 5, 85, 0);
    expect(half.ratio).toBeCloseTo(0.5, 6);
    expect(half.tone).toBe('ok');
    expect(jointUsage(limits, 5, 340, 0).tone).toBe('error');
  });

  it('min/max 优先于 jointDeg（同时存在时以分方向为准）', () => {
    const limits: JointLimits = {
      jointDeg: [170],
      jointMinDeg: [MIN_DEG],
      jointMaxDeg: [MAX_DEG],
    };
    // −50 在对称模型下是 29%，在分方向模型下是 50% —— 断言走向后者。
    expect(jointUsage(limits, 0, -50, 0).ratio).toBeCloseTo(0.5000943, 4);
  });

  it('未配置任何限位 → ratio 0 / ok / hasAny false（占位走 —）', () => {
    expect(jointUsage(undefined, 0, 999, 999)).toEqual({
      ratio: 0,
      tone: 'ok',
      hasAny: false,
    });
  });
});

describe('limitText 文本（越限不再显示恒 100%）', () => {
  it('越限轴显示 越限（角度或力矩任一越限都算）', () => {
    expect(limitText({ ratio: 1, tone: 'error', hasAny: true })).toBe(OVER_LIMIT_TEXT);
    expect(OVER_LIMIT_TEXT).toBe('越限');
  });

  it('未越限仍显示占用百分比，未配置显示占位', () => {
    expect(limitText({ ratio: 0.5, tone: 'ok', hasAny: true })).toBe('50%');
    expect(limitText({ ratio: 0.9, tone: 'warn', hasAny: true })).toBe('90%');
    expect(limitText({ ratio: 0, tone: 'ok', hasAny: false })).toBe(PLACEHOLDER);
  });

  it('联合断言：非对称轴贴近限位 = 百分比（warn），恰等于限位 = 越限', () => {
    const near = jointUsage({ jointMinDeg: [MIN_DEG], jointMaxDeg: [MAX_DEG] }, 0, -99.978, 0);
    expect(near.tone).toBe('warn');
    expect(limitText(near)).toBe('100%');

    const atLimit = jointUsage({ jointMinDeg: [MIN_DEG], jointMaxDeg: [MAX_DEG] }, 0, MIN_DEG, 0);
    expect(limitText(atLimit)).toBe(OVER_LIMIT_TEXT);
  });
});

describe('limitRatio 既有语义（收敛未改动）', () => {
  it('对缺省限位仍安全返回 0', () => {
    expect(limitRatio(12.5, undefined)).toBe(0);
    expect(limitRatio(12.5, 0)).toBe(0);
    expect(limitRatio(12.5, 25)).toBeCloseTo(0.5, 12);
  });
});
