/**
 * 引擎上下文控制器（阶段 R / W9）：把 `scenario.loaded` 与 `robot.limits` 两条事实
 * 收敛到一处，作为「当前工况 / 当前机型实例 → 关节限位」的唯一应用规则。
 *
 * 为什么单独成模块：
 * - 阶段 R 之后引擎由 `GlobalSimulationMgr` 启动链驱动，`scenario.loaded` 与 `robot.limits`
 *   的先后次序由引擎决定（`boot.ready` 后确实会连续补发）；页面不再依赖旧 `SimulationBootstrap`
 *   的推送时序假设，而由本控制器显式处理「先限位后工况」「先工况后限位」「换机型旧表迟到」。
 * - 纯逻辑（无 DOM / 无 Unity 类型），用注入的 session / store / limits 容器直接单测。
 *
 * 规则（与 M10 §5 / #87 一致，不改语义）：
 * 1. `scenario.loaded` 载荷必须带整数 `robotId`；不合法整条忽略（既不更新基线，也不清表）。
 *    `scenarioId` 非空字符串时写入 `store.scenario`，否则只保留 robotId。
 * 2. 合法的 `scenario.loaded` 更新当前机型实例 id，并清空旧限位（等新表到达）。
 * 3. `robot.limits` 严格校验；`robotId` 与当前基线不符（旧表迟到）或在校验层非法的条目丢弃。
 *    基线尚未建立（引擎先发限位）时先按收到即应用处理，等 `scenario.loaded` 到达后再由引擎补发的
 *    新表兜底——这与阶段 R 引擎 `SimulationGateway.PublishBootReady / PublishScenarioLoaded`
 *    每次都补发 `robot.limits` 的行为一致。
 */
import type { SessionStore } from '../stores/state';
import type { UnitySession } from '../unity/session';
import {
  applyRobotLimits,
  clearJointLimits,
  readRobotLimits,
  readScenarioRobotId,
  type MutableJointLimits,
} from './robotLimits';

/** 会话端口：只要求事实订阅 `on`，便于测试注入假实现。 */
export type SessionFacts = Pick<UnitySession, 'on'>;

/** 依赖。 */
export interface SessionContextOptions {
  readonly session: SessionFacts;
  readonly store: SessionStore;
  /** 关节表消费的可变限位容器（同一引用，原地覆写）。 */
  readonly limits: MutableJointLimits;
  /** 日志口，缺省 `console.warn`（测试可静音）。 */
  readonly warn?: (message: string) => void;
}

/** 上下文控制器句柄。 */
export interface SessionContextController {
  /** 当前基线的机型实例 id；尚未收到合法 `scenario.loaded` 时为 null。 */
  readonly activeRobotId: number | null;
  /** 释放两条事实订阅。 */
  dispose(): void;
}

/**
 * 从 `scenario.loaded` 载荷读取工况 id（契约：string type；不限制为前端已知工况目录）。
 *
 * @param payload 入站载荷
 * @returns 非空字符串或 null
 */
export function readScenarioId(payload: unknown): string | null {
  if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
    return null;
  }
  const value = (payload as Record<string, unknown>)['scenarioId'];
  return typeof value === 'string' && value.length > 0 ? value : null;
}

/**
 * 创建并挂载上下文控制器（构造即订阅，`dispose` 退订）。
 *
 * @param options 依赖
 * @returns 控制器句柄
 */
export function createSessionContext(options: SessionContextOptions): SessionContextController {
  const { session, store, limits } = options;
  const warn = options.warn ?? ((message: string) => console.warn(message));
  let activeRobotId: number | null = null;
  let disposed = false;

  const offScenario = session.on('scenario.loaded', (payload) => {
    if (disposed) {
      return;
    }
    const nextRobotId = readScenarioRobotId(payload);
    if (nextRobotId === null) {
      // 载荷不合法：既不更新判定基线，也不清表（否则可能与「引擎不重推」叠加成永久空白）
      return;
    }
    activeRobotId = nextRobotId;
    clearJointLimits(limits);
    store.set({
      scenario: {
        scenarioId: readScenarioId(payload),
        robotId: nextRobotId,
      },
    });
  });

  const offLimits = session.on('robot.limits', (payload) => {
    if (disposed) {
      return;
    }
    const parsed = readRobotLimits(payload);
    if (parsed === null) {
      return;
    }
    if (activeRobotId !== null && parsed.robotId !== activeRobotId) {
      warn(
        `[robot.limits] 丢弃迟到旧表：payload.robotId=${parsed.robotId} · 当前=${activeRobotId}`,
      );
      return;
    }
    applyRobotLimits(limits, parsed);
  });

  return {
    get activeRobotId(): number | null {
      return activeRobotId;
    },
    dispose(): void {
      if (disposed) {
        return;
      }
      disposed = true;
      offScenario();
      offLimits();
    },
  };
}
