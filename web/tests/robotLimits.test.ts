/**
 * 机型限位装配映射测试（`robot.limits`，#87 / Q-25）。
 *
 * 覆盖契约 `note` 的四条约束在消费端的落实：
 * 1. `ratedTorqueNm` 缺失 = 正常（J1），非法（`0`/负/`null`/非数值）= warn + `undefined`；
 * 2. `index` 越界/重复 → 丢弃并 warn；
 * 3. `minDeg/maxDeg` 成对、有限、非反序（允许定点 `minDeg === maxDeg`）；
 * 4. 映射**不回填 `jointDeg`**（避免与 `degUsage` 形成两套口径 → 非对称轴漏警）。
 *
 * 判据语义（`hasAxisLimit`/`degUsage`）由 torque2 的 `jointTable.test.ts` 覆盖，这里不重复。
 */
import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  LIMITS_LOG_PREFIX,
  applyRobotLimits,
  clearJointLimits,
  createJointLimitsHolder,
  readRobotLimits,
  readScenarioRobotId,
  toJointLimits,
} from '../src/app/robotLimits';

/** IRB1200-5/0.9 实测限位（deg / N·m；J1 竖直轴无 rated_torque，字段缺失）。 */
const IRB1200_JOINTS = [
  { index: 0, minDeg: -169.99657781531525, maxDeg: 169.99657781531525 },
  { index: 1, minDeg: -99.98113525032866, maxDeg: 130.0041237151838, ratedTorqueNm: 244.72 },
  { index: 2, minDeg: -200.0195662801704, maxDeg: 70.0154425649866, ratedTorqueNm: 74.93 },
  { index: 3, minDeg: -269.9777130656439, maxDeg: 269.9777130656439, ratedTorqueNm: 9.89 },
  { index: 4, minDeg: -130.0041237151838, maxDeg: 130.0041237151838, ratedTorqueNm: 9.68 },
  { index: 5, minDeg: -359.9893826806963, maxDeg: 359.9893826806963, ratedTorqueNm: 7.36 },
];

const VALID_PAYLOAD = { robotId: 2, joints: IRB1200_JOINTS };

let warn: ReturnType<typeof vi.spyOn>;

beforeEach(() => {
  warn = vi.spyOn(console, 'warn').mockImplementation(() => undefined);
});

/** 构造单条目载荷（便于逐个非法值验证）。 */
function payloadWith(joints: readonly unknown[], robotId: unknown = 2): unknown {
  return { robotId, joints };
}

describe('readRobotLimits 校验（契约 note）', () => {
  it('完整表通过：6 轴、按 index 升序、J1 无 ratedTorqueNm 且静默', () => {
    const limits = readRobotLimits(VALID_PAYLOAD);

    expect(limits).not.toBeNull();
    expect(limits?.robotId).toBe(2);
    expect(limits?.joints.map((item) => item.index)).toEqual([0, 1, 2, 3, 4, 5]);
    expect(limits?.joints[0]?.ratedTorqueNm).toBeUndefined();
    expect(limits?.joints[1]?.ratedTorqueNm).toBe(244.72);
    expect(warn).not.toHaveBeenCalled();
  });

  it('乱序输入按 index 升序输出（确定性）', () => {
    const limits = readRobotLimits({ robotId: 2, joints: [...IRB1200_JOINTS].reverse() });

    expect(limits?.joints.map((item) => item.index)).toEqual([0, 1, 2, 3, 4, 5]);
  });

  it.each([
    ['0', 0],
    ['负数', -1],
    ['null', null],
    ['NaN', Number.NaN],
    ['字符串', '9.89'],
  ])('ratedTorqueNm 为 %s → warn 并映射 undefined', (_label, value) => {
    const limits = readRobotLimits(
      payloadWith([{ index: 3, minDeg: -10, maxDeg: 10, ratedTorqueNm: value }]),
    );

    expect(limits?.joints).toHaveLength(1);
    expect(limits?.joints[0]?.ratedTorqueNm).toBeUndefined();
    expect(warn).toHaveBeenCalledTimes(1);
    expect(String(warn.mock.calls[0]?.[0])).toContain(LIMITS_LOG_PREFIX);
    expect(String(warn.mock.calls[0]?.[0])).toContain('index 3');
  });

  it.each([
    ['负数', -1],
    ['等于 6', 6],
    ['非整数', 1.5],
    ['字符串', '1'],
  ])('index 为 %s → 丢弃该条并 warn', (_label, index) => {
    const limits = readRobotLimits(payloadWith([{ index, minDeg: -10, maxDeg: 10 }]));

    expect(limits?.joints).toHaveLength(0);
    expect(warn).toHaveBeenCalledTimes(1);
  });

  it('index 重复 → 保留先到条目，后到丢弃并 warn', () => {
    const limits = readRobotLimits(
      payloadWith([
        { index: 2, minDeg: -1, maxDeg: 1, ratedTorqueNm: 5 },
        { index: 2, minDeg: -99, maxDeg: 99, ratedTorqueNm: 9 },
      ]),
    );

    expect(limits?.joints).toHaveLength(1);
    expect(limits?.joints[0]?.maxDeg).toBe(1);
    expect(warn).toHaveBeenCalledTimes(1);
    expect(String(warn.mock.calls[0]?.[0])).toContain('重复');
  });

  it('minDeg > maxDeg → 丢弃并 warn（反序）', () => {
    const limits = readRobotLimits(payloadWith([{ index: 1, minDeg: 10, maxDeg: -10 }]));

    expect(limits?.joints).toHaveLength(0);
    expect(warn).toHaveBeenCalledTimes(1);
  });

  it('minDeg === maxDeg 的定点限位保留（不按反序误删）', () => {
    const limits = readRobotLimits(payloadWith([{ index: 1, minDeg: 45, maxDeg: 45 }]));

    expect(limits?.joints).toHaveLength(1);
    expect(warn).not.toHaveBeenCalled();
  });

  it('minDeg/maxDeg 缺失或非有限 → 丢弃并 warn', () => {
    const missing = readRobotLimits(payloadWith([{ index: 1 }]));
    const notFinite = readRobotLimits(payloadWith([{ index: 1, minDeg: Number.NaN, maxDeg: 10 }]));
    const asString = readRobotLimits(payloadWith([{ index: 1, minDeg: '-1', maxDeg: '10' }]));

    expect(missing?.joints).toHaveLength(0);
    expect(notFinite?.joints).toHaveLength(0);
    expect(asString?.joints).toHaveLength(0);
    expect(warn).toHaveBeenCalledTimes(3);
  });

  it('条目不是对象 → 丢弃并 warn', () => {
    const limits = readRobotLimits(payloadWith(['J1', null, 42]));

    expect(limits?.joints).toHaveLength(0);
    expect(warn).toHaveBeenCalledTimes(3);
  });

  it('joints 不是数组 / 载荷不是对象 / robotId 非整数 → 整条丢弃并 warn', () => {
    expect(readRobotLimits({ robotId: 2, joints: 'x' })).toBeNull();
    expect(readRobotLimits(null)).toBeNull();
    expect(readRobotLimits([VALID_PAYLOAD])).toBeNull();
    expect(readRobotLimits({ robotId: 1.5, joints: [] })).toBeNull();
    expect(readRobotLimits({ robotId: '2', joints: [] })).toBeNull();
    expect(readRobotLimits({ joints: [] })).toBeNull();

    expect(warn).toHaveBeenCalledTimes(6);
  });

  it('空表合法（= 未配置任何限位），不 warn', () => {
    const limits = readRobotLimits({ robotId: 2, joints: [] });

    expect(limits?.joints).toHaveLength(0);
    expect(warn).not.toHaveBeenCalled();
  });
});

describe('toJointLimits 映射', () => {
  it('只产 min/max/力矩三个字段，**不含 jointDeg**（防两套 deg 口径）', () => {
    const limits = readRobotLimits(VALID_PAYLOAD);
    if (limits === null) {
      throw new Error('样本应通过校验');
    }

    const mapped = toJointLimits(limits);

    expect(Object.keys(mapped)).toEqual(['jointMinDeg', 'jointMaxDeg', 'torqueNm']);
    expect('jointDeg' in mapped).toBe(false);
  });

  it('数组长度固定 6，未配置轴为 undefined；J1 力矩 undefined', () => {
    const limits = readRobotLimits(VALID_PAYLOAD);
    if (limits === null) {
      throw new Error('样本应通过校验');
    }

    const mapped = toJointLimits(limits);

    expect(mapped.jointMinDeg).toHaveLength(6);
    expect(mapped.jointMaxDeg).toHaveLength(6);
    expect(mapped.torqueNm).toHaveLength(6);
    // 六轴两数组都无空洞（成对注入；J1 角度限位有值、只是没有力矩）
    expect(mapped.jointMinDeg?.every((value) => value !== undefined)).toBe(true);
    expect(mapped.jointMaxDeg?.every((value) => value !== undefined)).toBe(true);
    expect(mapped.jointMinDeg?.[0]).toBeCloseTo(-169.99657781531525, 9);
    expect(mapped.jointMaxDeg?.[0]).toBeCloseTo(169.99657781531525, 9);
    expect(mapped.torqueNm?.[0]).toBeUndefined();
    expect(mapped.torqueNm?.slice(1).every((value) => typeof value === 'number')).toBe(true);
  });

  it('非对称轴保真（IRB1200 J2 = −99.981…/+130.004…）', () => {
    const limits = readRobotLimits(VALID_PAYLOAD);
    if (limits === null) {
      throw new Error('样本应通过校验');
    }

    const mapped = toJointLimits(limits);

    expect(mapped.jointMinDeg?.[1]).toBeCloseTo(-99.98113525032866, 9);
    expect(mapped.jointMaxDeg?.[1]).toBeCloseTo(130.0041237151838, 9);
    expect(mapped.torqueNm?.[1]).toBe(244.72);
  });

  it('缺项轴（未出现在表中）保持 undefined，不补 0', () => {
    const limits = readRobotLimits({ robotId: 2, joints: [IRB1200_JOINTS[1]!] });
    if (limits === null) {
      throw new Error('样本应通过校验');
    }

    const mapped = toJointLimits(limits);

    expect(mapped.jointMinDeg?.[0]).toBeUndefined();
    expect(mapped.jointMaxDeg?.[3]).toBeUndefined();
    expect(mapped.torqueNm?.[0]).toBeUndefined();
  });

  it('不修改输入载荷', () => {
    const payload = structuredClone(VALID_PAYLOAD);
    const limits = readRobotLimits(payload);
    if (limits === null) {
      throw new Error('样本应通过校验');
    }

    toJointLimits(limits);

    expect(payload).toEqual(VALID_PAYLOAD);
  });
});

describe('可变容器（jointTable 持有同一引用）', () => {
  it('apply 后填充，clear 后三键都回到 undefined', () => {
    const holder = createJointLimitsHolder();
    const limits = readRobotLimits(VALID_PAYLOAD);
    if (limits === null) {
      throw new Error('样本应通过校验');
    }

    applyRobotLimits(holder, limits);
    expect(holder.jointMinDeg?.[1]).toBeCloseTo(-99.98113525032866, 9);
    expect(holder.torqueNm?.[1]).toBe(244.72);

    clearJointLimits(holder);
    expect(holder.jointMinDeg).toBeUndefined();
    expect(holder.jointMaxDeg).toBeUndefined();
    expect(holder.torqueNm).toBeUndefined();
  });

  it('换机型用空表覆盖：不残留上一台的值', () => {
    const holder = createJointLimitsHolder();
    const first = readRobotLimits(VALID_PAYLOAD);
    if (first === null) {
      throw new Error('样本应通过校验');
    }
    applyRobotLimits(holder, first);

    const empty = readRobotLimits({ robotId: 3, joints: [] });
    if (empty === null) {
      throw new Error('空表应合法');
    }
    applyRobotLimits(holder, empty);

    expect(holder.jointMinDeg?.[1]).toBeUndefined();
    expect(holder.torqueNm?.[1]).toBeUndefined();
  });
});

describe('readScenarioRobotId（换机型迟到表判定）', () => {
  it('整数 robotId 取值', () => {
    expect(readScenarioRobotId({ scenarioId: 'PickAndPlace', robotId: 2 })).toBe(2);
  });

  it.each([
    ['字符串', { robotId: '2' }],
    ['缺失', { scenarioId: 'x' }],
    ['非整数', { robotId: 1.5 }],
    ['非对象', 'robot.limits'],
  ])('%s → null', (_label, payload) => {
    expect(readScenarioRobotId(payload)).toBeNull();
  });
});
