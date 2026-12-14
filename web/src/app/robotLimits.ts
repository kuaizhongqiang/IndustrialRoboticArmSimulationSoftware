/**
 * 机型限位事实（`robot.limits`，契约 #87 / Q-25）：载荷类型、运行时校验与装配映射。
 *
 * **为什么手写**：`contracts/bridge.json` 的 `types{}` 不参与代码生成
 * （`Tools/generate-contract.mjs` 只产消息常量 / `MESSAGE_META` / `Envelope`），
 * 故载荷类型与校验必须在 Web 侧手写，与 `WaypointItemLike`、`CameraWirePayload`、
 * `readWaypointItems` 同待遇（AR-14：不手改生成物，也不指望它生成业务类型）。
 *
 * 契约约束（以 `bridge.json` 该消息的 `note` 为准）：
 * - `ratedTorqueNm` **缺失即省略字段、仅 > 0 合法**。写 `0` / 负数 / `null` 会被
 *   `hasAxisLimit` 判成「已配置」→ 该轴显示 `0%` 且永不告警（J1 竖直轴正是这种轴），
 *   因此这里一律 `warn` 并映射为 `undefined`；
 * - `minDeg` / `maxDeg` 必须成对、有限且 `minDeg <= maxDeg`（允许定点限位）；
 * - 非法条目（index 越界或重复、非有限值、反序）→ 丢弃该条并 `warn`，引擎不回执；
 * - 不发速度限位；`periodic` 由 `maxDeg - minDeg > 360` 在 `jointTable` 内派生
 *   （**映射层不计算、也不许计算**，否则换策略要改两个文件）。
 *
 * 已知边界（#88，非 bug）：`periodic` 且无 `ratedTorqueNm` 的轴，deg 侧不参与 →
 * 显示 `0%` 且不画条（`hasAxisLimit` 纯静态的代价）。现实两机型 4 个 periodic 轴
 * 都有额定力矩，故当前不可达。
 *
 * **禁止回填 `jointDeg`**：`jointTable.ts` 的 `jointUsage` 同时支持「对称单值 `jointDeg`」
 * 与「原始 min/max」两种形态，且 `degUsage` 依赖 `deg` 符号。若把 `max(|min|,|max|)`
 * 塞进 `jointDeg`，两套口径并存会取到偏小者 → 非对称轴漏警（IRB1200 J2 到负侧限位
 * 只报 77%）。故映射只填 `jointMinDeg` / `jointMaxDeg`。
 */
import { JOINT_COUNT } from '../ui/types';
import type { JointLimits } from '../views/index';

/** 日志前缀（app 层不计入 `BridgeStats.malformed`，用固定前缀便于检索）。 */
export const LIMITS_LOG_PREFIX = '[robot.limits]';

/** 单轴限位条目（契约 `JointLimitItem`；单位 deg / N·m）。 */
export interface JointLimitItem {
  /** 关节下标 0–5（J1–J6）。 */
  readonly index: number;
  /** 行程下界（deg，可为负）。 */
  readonly minDeg: number;
  /** 行程上界（deg）。 */
  readonly maxDeg: number;
  /** 额定力矩（N·m）；未配置为 `undefined`（契约要求省略字段，不得写 0）。 */
  readonly ratedTorqueNm: number | undefined;
}

/** `robot.limits` 载荷。 */
export interface RobotLimitsPayload {
  /** 该表所属机型实例 id（用于丢弃迟到的旧表）。 */
  readonly robotId: number;
  /** 关节限位条目（按 `index` 升序输出）。 */
  readonly joints: readonly JointLimitItem[];
}

/** 可变限位容器：`JointTableOptions.limits` 是只读初值，靠同一引用原地覆写。 */
export type MutableJointLimits = { -readonly [K in keyof JointLimits]: JointLimits[K] };

/** 创建空的可变限位容器（喂给 `createJointTable`，随后由事实消息填充）。 */
export function createJointLimitsHolder(): MutableJointLimits {
  return {};
}

/**
 * 把限位表写入可变容器（覆盖式：新表缺失的轴会被清成 `undefined`，不残留上一台机型）。
 *
 * @param holder 可变容器（同一引用已交给关节表）
 * @param payload 已校验的限位表
 */
export function applyRobotLimits(holder: MutableJointLimits, payload: RobotLimitsPayload): void {
  const next = toJointLimits(payload);
  holder.jointMinDeg = next.jointMinDeg;
  holder.jointMaxDeg = next.jointMaxDeg;
  holder.torqueNm = next.torqueNm;
}

/** 清空限位（换机型时立即失效，避免显示上一台的限位）。 */
export function clearJointLimits(holder: MutableJointLimits): void {
  holder.jointMinDeg = undefined;
  holder.jointMaxDeg = undefined;
  holder.torqueNm = undefined;
}

/**
 * 从 `scenario.loaded` 载荷取机型实例 id（`robotId: int`）。
 *
 * 不依赖视图回调的参数：`views/scenarios.ts` 的 `readLoadedRobotId` 返回 `string | number | null`
 * （兼容早期字符串形态，类型被宽化）；本模块按契约只接受 `int`，用于严格比较。
 *
 * @param payload 入站载荷
 * @returns 整数 robotId 或 null
 */
export function readScenarioRobotId(payload: unknown): number | null {
  const data = asRecord(payload);
  const value = data?.['robotId'];
  return typeof value === 'number' && Number.isInteger(value) ? value : null;
}

/**
 * 校验 `robot.limits` 载荷（严格：任一顶层字段不合法即整条丢弃）。
 *
 * @param payload 入站载荷
 * @returns 合法载荷（条目按 index 升序）或 null
 */
export function readRobotLimits(payload: unknown): RobotLimitsPayload | null {
  const data = asRecord(payload);
  if (data === null) {
    warn('载荷不是对象，整条丢弃');
    return null;
  }
  const robotId = data['robotId'];
  if (typeof robotId !== 'number' || !Number.isInteger(robotId)) {
    warn(`robotId 非整数（${describe(robotId)}），整条丢弃`);
    return null;
  }
  const rawJoints = data['joints'];
  if (!Array.isArray(rawJoints)) {
    warn('joints 不是数组，整条丢弃');
    return null;
  }
  const joints: JointLimitItem[] = [];
  const seen = new Set<number>();
  for (const raw of rawJoints) {
    const item = readJointLimitItem(raw);
    if (item === null) {
      continue;
    }
    if (seen.has(item.index)) {
      warn(`index ${item.index} 重复，丢弃后到条目`);
      continue;
    }
    seen.add(item.index);
    joints.push(item);
  }
  joints.sort((left, right) => left.index - right.index);
  return { robotId, joints };
}

/**
 * 校验后的限位表 → `JointLimits`（**只填 min/max 与力矩，不回填 `jointDeg`**）。
 *
 * @param payload 已校验的限位表
 * @returns 关节表入参（数组长度固定 6，未配置的下标为 `undefined`）
 */
export function toJointLimits(payload: RobotLimitsPayload): JointLimits {
  const jointMinDeg = new Array<number | undefined>(JOINT_COUNT).fill(undefined);
  const jointMaxDeg = new Array<number | undefined>(JOINT_COUNT).fill(undefined);
  const torqueNm = new Array<number | undefined>(JOINT_COUNT).fill(undefined);
  for (const item of payload.joints) {
    if (item.index >= JOINT_COUNT) {
      continue;
    }
    jointMinDeg[item.index] = item.minDeg;
    jointMaxDeg[item.index] = item.maxDeg;
    torqueNm[item.index] = item.ratedTorqueNm;
  }
  return { jointMinDeg, jointMaxDeg, torqueNm };
}

/* ---------------------------------------------------------------------------
 * 内部：逐字段校验
 * ------------------------------------------------------------------------- */

function asRecord(value: unknown): Record<string, unknown> | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return null;
  }
  return value as Record<string, unknown>;
}

function warn(message: string): void {
  console.warn(`${LIMITS_LOG_PREFIX} ${message}`);
}

/** 日志里的值描述（避免 `0` 与 `'0'`、`null` 混同）。 */
function describe(value: unknown): string {
  if (typeof value === 'string') {
    return `"${value}"`;
  }
  return String(value);
}

/** 读取有限数值；`null` / 非数值 / 非有限 → null。 */
function readFinite(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

/**
 * 校验单轴条目。
 *
 * @param raw 原始条目
 * @returns 合法条目或 null（已 warn）
 */
function readJointLimitItem(raw: unknown): JointLimitItem | null {
  const item = asRecord(raw);
  if (item === null) {
    warn('条目不是对象，丢弃');
    return null;
  }
  const index = item['index'];
  if (typeof index !== 'number' || !Number.isInteger(index) || index < 0 || index >= JOINT_COUNT) {
    warn(`index 越界或非整数（${describe(index)}），丢弃该条`);
    return null;
  }
  const minDeg = readFinite(item['minDeg']);
  const maxDeg = readFinite(item['maxDeg']);
  if (minDeg === null || maxDeg === null) {
    warn(`index ${index} 的 minDeg/maxDeg 缺失或非有限，丢弃该条`);
    return null;
  }
  if (minDeg > maxDeg) {
    warn(`index ${index} 的 minDeg(${minDeg}) > maxDeg(${maxDeg})，丢弃该条`);
    return null;
  }
  return { index, minDeg, maxDeg, ratedTorqueNm: readRatedTorque(item['ratedTorqueNm'], index) };
}

/**
 * 读取额定力矩：缺失静默；存在但非法（`<=0` / `null` / 非数值 / 非有限）→ warn + `undefined`。
 *
 * 这条 warn 是「引擎把缺失序列化成 0」的唯一暴露点，不要降级成静默。
 *
 * @param value 原始值
 * @param index 关节下标
 * @returns 合法额定力矩或 undefined
 */
function readRatedTorque(value: unknown, index: number): number | undefined {
  if (value === undefined) {
    return undefined;
  }
  if (typeof value === 'number' && Number.isFinite(value) && value > 0) {
    return value;
  }
  warn(`index ${index} 的 ratedTorqueNm 非法（${describe(value)}，仅 >0 合法），按未配置处理`);
  return undefined;
}
