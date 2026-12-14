import { describe, expect, it } from 'vitest';

import {
  PLACEHOLDER,
  barTone,
  clampDigits,
  formatElapsedSeconds,
  formatInteger,
  formatNumber,
  formatPercent,
  formatSimTime,
  formatWithUnit,
  limitRatio,
  normalizeNegativeZero,
} from '../src/ui/format';

describe('formatNumber', () => {
  it('固定小数位并补零', () => {
    expect(formatNumber(5, 2)).toBe('5.00');
    expect(formatNumber(1.5, 2)).toBe('1.50');
    expect(formatNumber(-12.8, 1)).toBe('-12.8');
    expect(formatNumber(1234.5678, 2)).toBe('1234.57');
  });

  it('同 digits 下小数位恒定，避免表格抖动', () => {
    for (const value of [1.5, 11.25, -3, 0, 1234.5]) {
      const decimals = formatNumber(value, 2).split('.')[1];
      expect(decimals).toHaveLength(2);
    }
    expect(formatNumber(1.5, 2)).toBe('1.50');
    expect(formatNumber(11.25, 2)).toBe('11.25');
  });

  it('负零与极小负数不显示 -0.00', () => {
    expect(formatNumber(-0, 2)).toBe('0.00');
    expect(formatNumber(-0.001, 2)).toBe('0.00');
    expect(formatNumber(-0.005, 2)).toBe('-0.01');
  });

  it('非法值一律占位，不填 0', () => {
    expect(formatNumber(Number.NaN)).toBe(PLACEHOLDER);
    expect(formatNumber(Number.POSITIVE_INFINITY)).toBe(PLACEHOLDER);
    expect(formatNumber(null)).toBe(PLACEHOLDER);
    expect(formatNumber(undefined)).toBe(PLACEHOLDER);
  });

  it('小数位被钳到 0–10', () => {
    expect(formatNumber(1.23456789012, 99)).toBe('1.2345678901');
    expect(formatNumber(1.6, -3)).toBe('2');
  });
});

describe('clampDigits', () => {
  it('钳制到整数 0–10', () => {
    expect(clampDigits(2.7)).toBe(2);
    expect(clampDigits(-3)).toBe(0);
    expect(clampDigits(Number.NaN)).toBe(0);
    expect(clampDigits(99)).toBe(10);
  });
});

describe('normalizeNegativeZero', () => {
  it('只归一化负零文本', () => {
    expect(normalizeNegativeZero('-0.00')).toBe('0.00');
    expect(normalizeNegativeZero('-0')).toBe('0');
    expect(normalizeNegativeZero('-1.00')).toBe('-1.00');
    expect(normalizeNegativeZero('0.00')).toBe('0.00');
  });
});

describe('formatInteger / formatSimTime', () => {
  it('帧号四舍五入', () => {
    expect(formatInteger(128493.6)).toBe('128494');
    expect(formatInteger(0)).toBe('0');
    expect(formatInteger(Number.NaN)).toBe(PLACEHOLDER);
  });

  it('仿真时间默认 4 位（Δt=1/240 s 可辨）', () => {
    expect(formatSimTime(1.23456)).toBe('1.2346');
    expect(formatSimTime(1)).toBe('1.0000');
    expect(formatSimTime(null)).toBe(PLACEHOLDER);
  });
});

describe('limitRatio / barTone', () => {
  it('占用比钳到 0–1，缺限位返回 0', () => {
    expect(limitRatio(50, 100)).toBe(0.5);
    expect(limitRatio(-50, 100)).toBe(0.5);
    expect(limitRatio(-120, 100)).toBe(1);
    expect(limitRatio(10, 0)).toBe(0);
    expect(limitRatio(10, null)).toBe(0);
    expect(limitRatio(Number.NaN, 100)).toBe(1);
  });

  it('越限分级：≥1 error，≥0.85 warn', () => {
    expect(barTone(0.5)).toBe('ok');
    expect(barTone(0.85)).toBe('warn');
    expect(barTone(0.99)).toBe('warn');
    expect(barTone(1)).toBe('error');
    expect(barTone(Number.NaN)).toBe('error');
  });
});

describe('formatPercent / formatWithUnit / formatElapsedSeconds', () => {
  it('百分比与单位拼接', () => {
    expect(formatPercent(0.856, 0)).toBe('86%');
    expect(formatPercent(0.5, 1)).toBe('50.0%');
    expect(formatPercent(Number.NaN)).toBe(PLACEHOLDER);
    expect(formatWithUnit(512.34, 'mm')).toBe('512.34 mm');
    expect(formatWithUnit(null, 'mm')).toBe(PLACEHOLDER);
  });

  it('命令超时文案（15 s）', () => {
    expect(formatElapsedSeconds(15000)).toBe('15.0 s');
    expect(formatElapsedSeconds(-1)).toBe(PLACEHOLDER);
  });
});
