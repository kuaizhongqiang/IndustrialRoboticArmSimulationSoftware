/**
 * 告警分级与去重纯逻辑测试（M10 §9，issue #33）。
 *
 * 测试只覆盖纯函数（分级映射、2 s 去重、200 条上限、info 3 s 过期、定位状态机），
 * 不触碰 DOM —— `tests/vitest.config.ts` 的 environment 是 node。
 */

import { describe, expect, it } from 'vitest';

import {
  DEDUPE_WINDOW_MS,
  INFO_TTL_MS,
  MAX_ALERTS,
  alertKey,
  classifySeverity,
  dedupeAlerts,
  dismissAlert,
  hasFatalAlert,
  nextExpiryDelayMs,
  nextFocusState,
  normalizeAlert,
  selectFatalAlert,
  selectInfoAlert,
  selectPanelAlerts,
  type AlertEntry,
} from '../src/views/alerts';

/** 组装一条入站告警载荷。 */
function payload(
  code: string,
  severity: string,
  objectId: string | null = null,
  message = `${code} 消息`,
): Record<string, unknown> {
  return { code, severity, objectId, message };
}

/** 推入一条告警并返回新列表。 */
function push(
  list: readonly AlertEntry[],
  raw: unknown,
  nowMs: number,
): readonly AlertEntry[] {
  return dedupeAlerts(list, raw, nowMs);
}

/** 取第 i 条，空列表或越界直接失败（避免每处都写 undefined 判断）。 */
function at(list: readonly AlertEntry[], index: number): AlertEntry {
  const entry = list[index];
  if (entry === undefined) {
    throw new Error(`列表长度 ${String(list.length)}，无处取索引 ${String(index)}`);
  }
  return entry;
}

describe('classifySeverity 级别映射', () => {
  it('四个合法级别原样映射', () => {
    expect(classifySeverity('info')).toBe('info');
    expect(classifySeverity('warning')).toBe('warning');
    expect(classifySeverity('error')).toBe('error');
    expect(classifySeverity('fatal')).toBe('fatal');
  });

  it('接受常见别名并统一大小写与空白', () => {
    expect(classifySeverity('warn')).toBe('warning');
    expect(classifySeverity('  WARNING ')).toBe('warning');
    expect(classifySeverity('ERR')).toBe('error');
    expect(classifySeverity('Critical')).toBe('fatal');
    expect(classifySeverity('debug')).toBe('info');
  });

  it('未知或非字符串级别回落到 error（不静默丢弃、不误触发 fatal 遮罩）', () => {
    expect(classifySeverity('banana')).toBe('error');
    expect(classifySeverity(undefined)).toBe('error');
    expect(classifySeverity(null)).toBe('error');
    expect(classifySeverity(42)).toBe('error');
    expect(classifySeverity({ severity: 'fatal' })).toBe('error');
  });
});

describe('normalizeAlert 载荷归一化', () => {
  it('缺 code 或畸形载荷返回 null', () => {
    expect(normalizeAlert(null)).toBeNull();
    expect(normalizeAlert(undefined)).toBeNull();
    expect(normalizeAlert('alert')).toBeNull();
    expect(normalizeAlert([1, 2, 3])).toBeNull();
    expect(normalizeAlert({})).toBeNull();
    expect(normalizeAlert({ code: '   ', severity: 'error' })).toBeNull();
  });

  it('objectId 允许缺失，message 缺失时回落到 code', () => {
    const normalized = normalizeAlert({ code: 'ERR_X', severity: 'error' });
    expect(normalized).not.toBeNull();
    expect(normalized?.objectId).toBeNull();
    expect(normalized?.message).toBe('ERR_X');
    expect(normalized?.key).toBe('ERR_X|');
  });

  it('alert.raise 与 error.report 同构字段都能归一化', () => {
    const raised = normalizeAlert({ code: 'WARN_NEAR_LIMIT', severity: 'warning', objectId: 'J3', message: '接近限位' });
    const reported = normalizeAlert({ code: 'ERR_COLLISION', message: '碰撞中止', severity: 'error' });
    expect(raised?.objectId).toBe('J3');
    expect(raised?.severity).toBe('warning');
    expect(reported?.severity).toBe('error');
    expect(reported?.message).toBe('碰撞中止');
  });
});

describe('alertKey 去重键', () => {
  it('无 objectId 与有 objectId 不共用键', () => {
    expect(alertKey('ERR_X', null)).toBe('ERR_X|');
    expect(alertKey('ERR_X', 'link_3')).not.toBe(alertKey('ERR_X', null));
  });
});

describe('dedupeAlerts 2 s 去重', () => {
  it('同 code + objectId 在 2 s 内累加次数且只留一条', () => {
    let list = push([], payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 0);
    list = push(list, payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 1200);
    list = push(list, payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 2400);

    expect(list).toHaveLength(1);
    const entry = at(list, 0);
    expect(entry.count).toBe(3);
    expect(entry.firstAtMs).toBe(0);
    expect(entry.lastAtMs).toBe(2400);
    expect(entry.objectId).toBe('J5');
  });

  it('窗口含端点：恰好 2 s 仍合并', () => {
    let list = push([], payload('ERR_COLLISION', 'error', 'link_3'), 0);
    list = push(list, payload('ERR_COLLISION', 'error', 'link_3'), DEDUPE_WINDOW_MS);
    expect(list).toHaveLength(1);
    expect(at(list, 0).count).toBe(2);
  });

  it('超过 2 s 生成新条目（窗口自最后一次命中起算）', () => {
    let list = push([], payload('ERR_COLLISION', 'error', 'link_3'), 0);
    list = push(list, payload('ERR_COLLISION', 'error', 'link_3'), DEDUPE_WINDOW_MS + 1);

    expect(list).toHaveLength(2);
    expect(at(list, 0).count).toBe(1);
    expect(at(list, 0).lastAtMs).toBe(DEDUPE_WINDOW_MS + 1);
    expect(at(list, 1).count).toBe(1);
    expect(at(list, 1).lastAtMs).toBe(0);
  });

  it('滑动窗口：持续命中时窗口顺延，不产生新条目', () => {
    let list = push([], payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 0);
    list = push(list, payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 1500);
    list = push(list, payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 3000);

    expect(list).toHaveLength(1);
    expect(at(list, 0).count).toBe(3);
    expect(at(list, 0).firstAtMs).toBe(0);
    expect(at(list, 0).lastAtMs).toBe(3000);
  });

  it('不同 objectId 不合并（同 code）', () => {
    let list = push([], payload('WARN_NEAR_LIMIT', 'warning', 'J1'), 0);
    list = push(list, payload('WARN_NEAR_LIMIT', 'warning', 'J2'), 10);
    expect(list).toHaveLength(2);
    expect(at(list, 0).objectId).toBe('J2');
    expect(at(list, 1).objectId).toBe('J1');
  });

  it('同 objectId 不同 code 不合并', () => {
    let list = push([], payload('WARN_NEAR_LIMIT', 'warning', 'J1'), 0);
    list = push(list, payload('WARN_NEAR_SINGULAR', 'warning', 'J1'), 10);
    expect(list).toHaveLength(2);
  });

  it('命中合并时保持条目位置（避免列表在点击前跳动）', () => {
    let list = push([], payload('A', 'warning', 'o1'), 0);
    list = push(list, payload('B', 'warning', 'o2'), 10);
    list = push(list, payload('C', 'warning', 'o3'), 20);
    expect(list.map((entry) => entry.code)).toEqual(['C', 'B', 'A']);

    list = push(list, payload('A', 'warning', 'o1'), 30);
    expect(list.map((entry) => entry.code)).toEqual(['C', 'B', 'A']);
    expect(at(list, 2).count).toBe(2);
  });

  it('合并时刷新 message 与 severity（同级升级不产生新条目）', () => {
    let list = push([], payload('ERR_COLLISION', 'info', 'link_3', '旧文案'), 0);
    list = push(list, payload('ERR_COLLISION', 'error', 'link_3', '新文案'), 500);
    expect(list).toHaveLength(1);
    expect(at(list, 0).severity).toBe('error');
    expect(at(list, 0).message).toBe('新文案');
  });

  it(`超过 ${String(MAX_ALERTS)} 条上限时丢弃最旧`, () => {
    let list: readonly AlertEntry[] = [];
    const total = MAX_ALERTS + 25;
    for (let i = 0; i < total; i += 1) {
      list = push(list, payload(`ERR_${String(i)}`, 'error', `obj_${String(i)}`), i);
    }

    expect(list).toHaveLength(MAX_ALERTS);
    expect(at(list, 0).code).toBe(`ERR_${String(total - 1)}`);
    expect(list.some((entry) => entry.code === 'ERR_0')).toBe(false);
    expect(at(list, MAX_ALERTS - 1).code).toBe(`ERR_${String(total - MAX_ALERTS)}`);
  });

  it('非法载荷原样返回入参引用（调用方可跳过重绘）', () => {
    const list = push([], payload('ERR_X', 'error', null), 0);
    expect(dedupeAlerts(list, null, 10)).toBe(list);
    expect(dedupeAlerts(list, { severity: 'error' }, 10)).toBe(list);
    expect(dedupeAlerts(list, 'oops', 10)).toBe(list);
  });

  it('不修改入参数组与条目（不可变）', () => {
    const original = push([], payload('ERR_X', 'error', 'o1'), 0);
    const snapshot = at(original, 0);
    const next = push(original, payload('ERR_X', 'error', 'o1'), 100);

    expect(original).toHaveLength(1);
    expect(at(original, 0)).toBe(snapshot);
    expect(at(original, 0).count).toBe(1);
    expect(next).not.toBe(original);
    expect(at(next, 0).count).toBe(2);
  });

  it('时钟回退（nowMs 小于 lastAtMs）仍按合并处理且不倒退时间戳', () => {
    let list = push([], payload('ERR_X', 'error', 'o1'), 5000);
    list = push(list, payload('ERR_X', 'error', 'o1'), 4000);
    expect(list).toHaveLength(1);
    expect(at(list, 0).count).toBe(2);
    expect(at(list, 0).lastAtMs).toBe(5000);
  });
});

describe('分级呈现选择器', () => {
  it('右侧列表只含 warning / error / fatal，info 走底栏', () => {
    let list = push([], payload('INFO_SCENARIO_LOADED', 'info', 'scenario'), 0);
    list = push(list, payload('WARN_NEAR_SINGULAR', 'warning', 'J5'), 1);
    list = push(list, payload('ERR_COLLISION', 'error', 'link_3'), 2);
    list = push(list, payload('ERR_BRIDGE_LOST', 'fatal', 'bridge'), 3);

    const panel = selectPanelAlerts(list);
    expect(panel.map((entry) => entry.severity)).toEqual(['fatal', 'error', 'warning']);
    expect(panel.some((entry) => entry.severity === 'info')).toBe(false);
  });

  it('info 在 3 s 内可读，之后过期', () => {
    const list = push([], payload('INFO_SCENARIO_LOADED', 'info', 'scenario', '工况已载入'), 1000);
    expect(selectInfoAlert(list, 1000 + INFO_TTL_MS - 1)?.message).toBe('工况已载入');
    expect(selectInfoAlert(list, 1000 + INFO_TTL_MS)).toBeNull();
  });

  it('无 info 时底栏为空', () => {
    const list = push([], payload('ERR_COLLISION', 'error', 'link_3'), 0);
    expect(selectInfoAlert(list, 0)).toBeNull();
  });

  it('fatal 决定全屏遮罩，error 不触发', () => {
    const errorsOnly = push([], payload('ERR_COLLISION', 'error', 'link_3'), 0);
    expect(hasFatalAlert(errorsOnly)).toBe(false);
    expect(selectFatalAlert(errorsOnly)).toBeNull();

    const fatal = dedupeAlerts(errorsOnly, payload('ERR_BRIDGE_LOST', 'fatal', 'bridge'), 10);
    expect(hasFatalAlert(fatal)).toBe(true);
    expect(selectFatalAlert(fatal)?.code).toBe('ERR_BRIDGE_LOST');
  });
});

describe('nextExpiryDelayMs 过期定时', () => {
  it('没有 info 时不需要定时器', () => {
    const list = push([], payload('ERR_X', 'error', 'o1'), 0);
    expect(nextExpiryDelayMs(list, 0)).toBeNull();
  });

  it('返回剩余存活时间', () => {
    const list = push([], payload('INFO_1', 'info', null), 1000);
    expect(nextExpiryDelayMs(list, 2000)).toBe(INFO_TTL_MS - 1000);
  });

  it('已过期返回 0', () => {
    const list = push([], payload('INFO_1', 'info', null), 0);
    expect(nextExpiryDelayMs(list, INFO_TTL_MS)).toBe(0);
  });

  it('多条 info 取最早的剩余时间', () => {
    let list = push([], payload('INFO_A', 'info', null), 0);
    list = push(list, payload('INFO_B', 'info', null), 1500);
    expect(nextExpiryDelayMs(list, 1500)).toBe(INFO_TTL_MS - 1500);
  });
});

describe('dismissAlert 手动关闭', () => {
  it('删除指定键的条目并返回新列表', () => {
    let list = push([], payload('ERR_COLLISION', 'error', 'link_3'), 0);
    list = push(list, payload('WARN_NEAR_LIMIT', 'warning', 'J1'), 1);
    const next = dismissAlert(list, 'ERR_COLLISION|link_3');

    expect(next).toHaveLength(1);
    expect(at(next, 0).code).toBe('WARN_NEAR_LIMIT');
    expect(list).toHaveLength(2);
  });

  it('键不存在时原样返回', () => {
    const list = push([], payload('ERR_COLLISION', 'error', 'link_3'), 0);
    expect(dismissAlert(list, 'ERR_NOPE|')).toBe(list);
  });
});

describe('nextFocusState 定位状态机', () => {
  it('request → pending，confirmed → done', () => {
    expect(nextFocusState('idle', 'request')).toBe('pending');
    expect(nextFocusState('pending', 'confirmed')).toBe('done');
  });

  it('pending → failed，可再次 request 重试', () => {
    expect(nextFocusState('pending', 'failed')).toBe('failed');
    expect(nextFocusState('failed', 'request')).toBe('pending');
  });

  it('事实晚于回执到达时可把 done 翻成 failed（以事实为准）', () => {
    expect(nextFocusState('done', 'failed')).toBe('failed');
  });

  it('未发起请求就收到结果不改变状态（迟到事实被忽略）', () => {
    expect(nextFocusState('idle', 'confirmed')).toBe('idle');
    expect(nextFocusState('idle', 'failed')).toBe('idle');
    expect(nextFocusState('done', 'confirmed')).toBe('done');
  });

  it('reset 回到 idle', () => {
    expect(nextFocusState('done', 'reset')).toBe('idle');
    expect(nextFocusState('failed', 'reset')).toBe('idle');
  });
});
