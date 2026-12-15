import { describe, expect, it, vi } from 'vitest';
import { createSessionStore } from '../src/stores/state';
import { createJointLimitsHolder } from '../src/app/robotLimits';
import { createSessionContext, readScenarioId, type SessionFacts } from '../src/app/sessionContext';

interface FakeFacts {
  session: SessionFacts;
  emit(type: string, payload: unknown): void;
  handlerCount(): number;
}

/** 假会话端口：只提供 on(type, handler)，按 type 回灌引擎事实。 */
function createFakeFacts(): FakeFacts {
  const handlers = new Map<string, Set<(payload: unknown) => void>>();
  const session: SessionFacts = {
    on(type, handler) {
      const set = handlers.get(type) ?? new Set<(payload: unknown) => void>();
      handlers.set(type, set);
      set.add(handler);
      return () => {
        set.delete(handler);
      };
    },
  };
  return {
    session,
    emit(type, payload) {
      for (const handler of [...(handlers.get(type) ?? [])]) {
        handler(payload);
      }
    },
    handlerCount() {
      let count = 0;
      for (const set of handlers.values()) {
        count += set.size;
      }
      return count;
    },
  };
}

function limitsPayload(robotId: number, minDeg: number, maxDeg: number): unknown {
  return {
    robotId,
    joints: [
      { index: 0, minDeg, maxDeg, ratedTorqueNm: 12.5 },
      { index: 1, minDeg: -99.98, maxDeg: 130 },
    ],
  };
}

describe('readScenarioId（scenario.loaded.scenarioId）', () => {
  it('接受非空字符串，拒绝空串 / 非字符串 / 非对象', () => {
    expect(readScenarioId({ scenarioId: 'Welding', robotId: 1 })).toBe('Welding');
    expect(readScenarioId({ scenarioId: '', robotId: 1 })).toBeNull();
    expect(readScenarioId({ scenarioId: 7, robotId: 1 })).toBeNull();
    expect(readScenarioId(null)).toBeNull();
    expect(readScenarioId([])).toBeNull();
  });
});

describe('createSessionContext（scenario.loaded / robot.limits → 工况上下文与限位）', () => {
  it('合法 scenario.loaded 写入 store.scenario 并清空旧限位；换机型后旧限位表按 robotId 丢弃', () => {
    const store = createSessionStore();
    const limits = createJointLimitsHolder();
    const facts = createFakeFacts();
    const warn = vi.fn();
    const context = createSessionContext({ session: facts.session, store, limits, warn });

    // 基线建立前先收到的限位表：先应用（引擎可能在 scenario.loaded 之前补发）
    facts.emit('robot.limits', limitsPayload(1, -180, 180));
    expect(limits.jointMinDeg?.[0]).toBe(-180);
    expect(limits.torqueNm?.[0]).toBe(12.5);

    // 新工况 / 新机型：上下文更新，旧表立刻清空
    facts.emit('scenario.loaded', { scenarioId: 'Welding', robotId: 2 });
    expect(context.activeRobotId).toBe(2);
    expect(store.get().scenario).toEqual({ scenarioId: 'Welding', robotId: 2 });
    expect(limits.jointMinDeg).toBeUndefined();
    expect(limits.jointMaxDeg).toBeUndefined();
    expect(limits.torqueNm).toBeUndefined();

    // 旧机型（robotId=1）的迟到表被丢弃，不写回
    facts.emit('robot.limits', limitsPayload(1, -10, 10));
    expect(warn).toHaveBeenCalledTimes(1);
    expect(warn.mock.calls[0]?.[0]).toContain('robotId=1');
    expect(limits.jointMinDeg).toBeUndefined();

    // 新机型的表生效
    facts.emit('robot.limits', limitsPayload(2, -90, 90));
    expect(limits.jointMinDeg?.[0]).toBe(-90);
    expect(limits.jointMaxDeg?.[0]).toBe(90);
    context.dispose();
  });

  it('新引擎启动时序 robot.limits → scenario.loaded → robot.limits：最终限位为新表', () => {
    const store = createSessionStore();
    const limits = createJointLimitsHolder();
    const facts = createFakeFacts();
    const context = createSessionContext({ session: facts.session, store, limits, warn: () => {} });

    // 阶段 R：SimulationGateway.PublishBootReady 先发 robot.limits（同一帧内）
    facts.emit('robot.limits', limitsPayload(1, -100, 100));
    expect(limits.jointMinDeg?.[0]).toBe(-100);

    // 随后 PublishScenarioLoaded：更新上下文并清表……
    facts.emit('scenario.loaded', { scenarioId: 'PickAndPlace', robotId: 1 });
    expect(store.get().scenario).toEqual({ scenarioId: 'PickAndPlace', robotId: 1 });
    expect(limits.jointMinDeg).toBeUndefined();

    // ……再补发 robot.limits，表恢复
    facts.emit('robot.limits', limitsPayload(1, -180, 180));
    expect(limits.jointMinDeg?.[0]).toBe(-180);
    expect(limits.jointMaxDeg?.[0]).toBe(180);
    expect(limits.torqueNm?.[1]).toBeUndefined();
    context.dispose();
  });

  it('非法 scenario.loaded（robotId 非整数）既不更新基线也不清表', () => {
    const store = createSessionStore();
    const limits = createJointLimitsHolder();
    const facts = createFakeFacts();
    const context = createSessionContext({ session: facts.session, store, limits, warn: () => {} });

    facts.emit('robot.limits', limitsPayload(1, -180, 180));
    expect(limits.jointMinDeg?.[0]).toBe(-180);

    facts.emit('scenario.loaded', { scenarioId: 'Welding', robotId: '1' });
    facts.emit('scenario.loaded', { scenarioId: 'Welding' });
    expect(context.activeRobotId).toBeNull();
    expect(store.get().scenario).toEqual({ scenarioId: null, robotId: null });
    expect(limits.jointMinDeg?.[0]).toBe(-180);

    // 基线仍为 null：限位表按「收到即应用」处理（不被误丢弃）
    facts.emit('robot.limits', limitsPayload(9, -45, 45));
    expect(limits.jointMinDeg?.[0]).toBe(-45);
    context.dispose();
  });

  it('非法 robot.limits 载荷被丢弃且不影响既有表', () => {
    const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
    const store = createSessionStore();
    const limits = createJointLimitsHolder();
    const facts = createFakeFacts();
    const context = createSessionContext({ session: facts.session, store, limits, warn: () => {} });

    facts.emit('robot.limits', limitsPayload(1, -180, 180));
    facts.emit('robot.limits', null);
    facts.emit('robot.limits', { robotId: '1', joints: [] });
    facts.emit('robot.limits', { robotId: 1, joints: 'oops' });
    expect(limits.jointMinDeg?.[0]).toBe(-180);
    expect(warnSpy).toHaveBeenCalled();
    context.dispose();
  });

  it('dispose 释放全部订阅，之后事实不再生效', () => {
    const store = createSessionStore();
    const limits = createJointLimitsHolder();
    const facts = createFakeFacts();
    const context = createSessionContext({ session: facts.session, store, limits, warn: () => {} });
    expect(facts.handlerCount()).toBe(2);

    context.dispose();
    context.dispose();
    expect(facts.handlerCount()).toBe(0);

    facts.emit('scenario.loaded', { scenarioId: 'Welding', robotId: 2 });
    facts.emit('robot.limits', limitsPayload(2, -90, 90));
    expect(store.get().scenario).toEqual({ scenarioId: null, robotId: null });
    expect(limits.jointMinDeg).toBeUndefined();
  });
});
