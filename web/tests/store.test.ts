import { describe, expect, it } from 'vitest';
import { ALERT_BUFFER_MAX } from '../src/config/app';
import { createInitialState, createSessionStore } from '../src/stores/state';

describe('SessionStore 状态迁移', () => {
  it('初始状态：idle、进度 0、无快照、暂停为 false', () => {
    const initial = createInitialState();

    expect(initial.status).toBe('idle');
    expect(initial.progress).toBe(0);
    expect(initial.snapshot).toBeUndefined();
    expect(initial.alerts).toEqual([]);
    expect(initial.paused).toBe(false);
    expect(initial.timeScale).toBe(1);
    expect(initial.link).toBe('unattached');
    expect(initial.stale).toBe(false);
    expect(initial.fatal).toBeNull();
    expect(initial.loadingTimedOut).toBe(false);
    expect(initial.bridge).toEqual({ sent: 0, dropped: 0, malformed: 0, unknown: 0, unattached: 0 });
    expect(initial.scenario).toEqual({ scenarioId: null, robotId: null });
  });

  it('set 浅合并补丁，未提及字段保持不变', () => {
    const store = createSessionStore();

    store.set({ status: 'loading', progress: 0.4 });
    store.set({ paused: true });

    const state = store.get();
    expect(state.status).toBe('loading');
    expect(state.progress).toBe(0.4);
    expect(state.paused).toBe(true);
    expect(state.alerts).toEqual([]);
  });

  it('set 通知订阅者一次，且同值补丁不再通知', () => {
    const store = createSessionStore();
    let calls = 0;
    store.subscribe(() => {
      calls += 1;
    });

    store.set({ status: 'loading' });
    expect(calls).toBe(1);

    store.set({ status: 'loading' });
    expect(calls).toBe(1);

    store.set({ status: 'fatal' });
    expect(calls).toBe(2);
  });

  it('取消订阅后不再收到通知', () => {
    const store = createSessionStore();
    let calls = 0;
    const unsubscribe = store.subscribe(() => {
      calls += 1;
    });

    store.set({ progress: 0.1 });
    unsubscribe();
    store.set({ progress: 0.2 });

    expect(calls).toBe(1);
  });

  it(`pushAlert 超过 ${ALERT_BUFFER_MAX} 条时丢弃最旧条目`, () => {
    const store = createSessionStore();

    for (let index = 0; index < ALERT_BUFFER_MAX + 5; index += 1) {
      store.pushAlert({ code: `code-${index}`, severity: 'warning', message: `m-${index}`, count: 1 });
    }

    const alerts = store.get().alerts;
    expect(alerts).toHaveLength(ALERT_BUFFER_MAX);
    expect(alerts[0]?.code).toBe(`code-5`);
    expect(alerts[alerts.length - 1]?.code).toBe(`code-${ALERT_BUFFER_MAX + 4}`);
  });

  it('pushAlert 以新数组替换，不修改既有快照', () => {
    const store = createSessionStore();
    const before = store.get().alerts;

    store.pushAlert({ code: 'a', severity: 'info', message: 'm', count: 1 });

    expect(store.get().alerts).not.toBe(before);
    expect(before).toHaveLength(0);
  });
});
