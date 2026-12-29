import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { COMMAND_TIMEOUT_MS } from '../src/config/app';
import { createSessionStore, type SessionStore } from '../src/stores/state';
import { createUnitySession, type BridgeHost, type UnitySession, type UnitySessionOptions } from '../src/unity/session';

interface SentMessage {
  type: string;
  payload: unknown;
  id?: string;
}

interface FakeHost {
  host: BridgeHost;
  sent: SentMessage[];
  emit(envelope: unknown): void;
}

/** 假宿主：记录页面下发的消息，并按 type 把信封回灌给已注册的处理器。 */
function createFakeHost(): FakeHost {
  const sent: SentMessage[] = [];
  const handlers = new Map<string, Set<(envelope: unknown) => void>>();

  const host: BridgeHost = {
    send(type, payload, id) {
      const message: SentMessage = { type, payload };
      if (id !== undefined) {
        message.id = id;
      }
      sent.push(message);
    },
    on(type, handler) {
      const set = handlers.get(type) ?? new Set<(envelope: unknown) => void>();
      handlers.set(type, set);
      set.add(handler);
      return () => {
        set.delete(handler);
      };
    },
  };

  return {
    host,
    sent,
    emit(envelope) {
      const type = (envelope as { type?: unknown } | null)?.type;
      const firstHandler = (): ((envelope: unknown) => void) | undefined => {
        const set = [...handlers.values()][0];
        return set === undefined ? undefined : [...set][0];
      };
      if (typeof type !== 'string') {
        // 真实桥只有一个入口 OnBridgeMessage，畸形消息只到达一次；
        // 这里模拟：任取一个已注册处理器分发一次即可（等价于唯一入口）。
        firstHandler()?.(envelope);
        return;
      }
      const set = handlers.get(type);
      if (set === undefined) {
        // 未知 type 同样会经唯一入口到达接收方，由其计入 unknown（M11 §5）。
        firstHandler()?.(envelope);
        return;
      }
      for (const handler of set) {
        handler(envelope);
      }
    },
  };
}

function envelope(type: string, payload: unknown, id?: string): unknown {
  return id === undefined ? { v: 1, type, payload } : { v: 1, type, payload, id };
}

function snapshotPayload(
  paused = false,
  timeScale = 1,
  lastSubSteps = 4,
  droppedFrames = 0,
): unknown {
  return {
    phase: 'running',
    frameIndex: 42,
    simTime: 0.175,
    paused,
    timeScale,
    lastSubSteps,
    droppedFrames,
    robot: {
      robotId: 1,
      jointsDeg: [0, 0, 0, 0, 0, 0],
      velocities: [0, 0, 0, 0, 0, 0],
      torques: [0, 0, 0, 0, 0, 0],
      tcp: { xMm: 500, yMm: 0, zMm: 800, rxDeg: 180, ryDeg: 0, rzDeg: 0, toolName: 'T1' },
    },
    bridge: { sent: 3, dropped: 0, malformed: 0, unknown: 0, unattached: 0 },
  };
}

interface SessionFixture {
  store: SessionStore;
  session: UnitySession;
  sent: SentMessage[];
  emit(envelope: unknown): void;
}

function createFixture(overrides: Partial<UnitySessionOptions> = {}): SessionFixture {
  const store = createSessionStore();
  const fake = createFakeHost();
  const session = createUnitySession({ store, host: fake.host, clientId: 'c1', ...overrides });
  return { store, session, sent: fake.sent, emit: fake.emit };
}

describe('UnitySession 命令与回执', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('boot.ready 之前命令被拒绝并计入 dropped（M11 §5）', async () => {
    const { store, session } = createFixture();
    await session.start();

    await expect(session.sendCommand('sim.pause', {})).rejects.toMatchObject({ code: 'bridge_not_ready' });
    expect(store.get().bridge.dropped).toBe(1);
  });

  it('boot.ready 后就绪并请求快照；sim.timeScale 是带 id 的命令并等 command.result', async () => {
    const { store, session, sent, emit } = createFixture();
    await session.start();

    emit(envelope('boot.ready', {}));

    const state = store.get();
    expect(state.status).toBe('ready');
    expect(state.link).toBe('ready');
    expect(state.progress).toBe(1);
    expect(sent[0]?.type).toBe('state.query');

    const pending = session.sendCommand('sim.timeScale', { scale: 2 });
    const message = sent.find((item) => item.type === 'sim.timeScale');
    expect(message?.payload).toEqual({ scale: 2 });
    expect(message?.id).toBe('c1:1');

    emit(
      envelope('command.result', {
        id: 'c1:1',
        ok: true,
        code: '',
        message: '',
      }),
    );
    await expect(pending).resolves.toMatchObject({ id: 'c1:1', ok: true });
  });

  it('引擎实例已创建但启动链未完成（booting）时仍不就绪、命令被拒绝；boot.ready 后才就绪', async () => {
    const { store, session, emit } = createFixture();
    await session.start();

    // 阶段 R：createUnityInstance 返回后页面处于 booting（0_Setup 启动链 / AA / 初始工况）
    store.set({ status: 'booting', progress: 1 });
    expect(session.ready).toBe(false);
    await expect(session.sendCommand('sim.pause', {})).rejects.toMatchObject({ code: 'bridge_not_ready' });

    emit(envelope('boot.ready', {}));

    expect(store.get().status).toBe('ready');
    expect(session.ready).toBe(true);
  });

  it('sendCommand 生成 <clientId>:<seq> 且序号递增唯一', async () => {
    const { session, sent, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    void session.sendCommand('sim.step', { count: 1 });
    void session.sendCommand('sim.step', { count: 1 });

    const ids = sent
      .filter((message) => message.type === 'sim.step')
      .map((message) => message.id);
    expect(ids).toEqual(['c1:1', 'c1:2']);
  });

  it('command.result 按 id 匹配 resolve，回执字段原样返回', async () => {
    const { session, sent, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    const pending = session.sendCommand('sim.step', { count: 1 });
    const id = sent.at(-1)?.id;
    expect(id).toBeDefined();

    emit(envelope('command.result', { id, ok: false, code: 'ERR-M8-001', message: '关节超限' }));

    await expect(pending).resolves.toEqual({ id, ok: false, code: 'ERR-M8-001', message: '关节超限' });
  });

  it('resultType 声明为事实的命令（scenario.load）仍按 command.result 回执（M11 §3）', async () => {
    const { session, sent, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    const pending = session.sendCommand('scenario.load', { scenarioId: 'PickAndPlace' });
    const id = sent.at(-1)?.id;
    expect(id).toBe('c1:1');

    emit(envelope('command.result', { id, ok: true, code: '', message: '' }));
    await expect(pending).resolves.toMatchObject({ id, ok: true });

    // 生效仍以独立事实 scenario.loaded 为准（视图层用 on() 等待）
    const loaded: unknown[] = [];
    session.on('scenario.loaded', (payload) => {
      loaded.push(payload);
    });
    emit(envelope('scenario.loaded', { scenarioId: 'PickAndPlace', robotId: 1 }));
    expect(loaded).toEqual([{ scenarioId: 'PickAndPlace', robotId: 1 }]);
  });

  it('command.result 的 id 不匹配时不 resolve 其他命令', async () => {
    const { session, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    const pending = session.sendCommand('sim.step', { count: 1 });
    emit(envelope('command.result', { id: 'c1:999', ok: true, code: '', message: '' }));
    vi.advanceTimersByTime(COMMAND_TIMEOUT_MS);

    await expect(pending).rejects.toMatchObject({ code: 'engine_unresponsive' });
  });

  it(`超时 ${COMMAND_TIMEOUT_MS} ms 后 reject 并置"引擎无响应"`, async () => {
    const { store, session, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    const pending = session.sendCommand('sim.pause', {});
    vi.advanceTimersByTime(COMMAND_TIMEOUT_MS - 1);
    expect(store.get().link).toBe('ready');

    vi.advanceTimersByTime(1);

    await expect(pending).rejects.toMatchObject({ code: 'engine_unresponsive' });
    expect(store.get().link).toBe('lost');
  });

  it('超时后保留最后快照并标记停更；收到新快照后恢复 ready', async () => {
    const { store, session, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));
    emit(envelope('state.snapshot', snapshotPayload()));

    const pending = session.sendCommand('sim.pause', {});
    vi.advanceTimersByTime(COMMAND_TIMEOUT_MS);
    await expect(pending).rejects.toMatchObject({ code: 'engine_unresponsive' });

    expect(store.get().snapshot).toBeDefined();
    expect(store.get().stale).toBe(true);

    emit(envelope('state.snapshot', snapshotPayload(true)));

    expect(store.get().link).toBe('ready');
    expect(store.get().stale).toBe(false);
    expect(store.get().paused).toBe(true);
  });

  it('事实类消息不能当命令发送，交由视图层用 on() 等待', async () => {
    const { session, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    // 契约已统一：所有命令回执均为 command.result；事实类（alert.raise / focus.done /
    // scenario.loaded / telemetry.data）不是命令，不能走 sendCommand。
    await expect(
      session.sendCommand('alert.raise', { code: 'x', severity: 'info', message: 'm' }),
    ).rejects.toMatchObject({ code: 'invalid_command' });
  });

  it('state.snapshot 同步 snapshot / paused / timeScale / lastSubSteps / droppedFrames / bridge 到 store', async () => {
    const { store, session, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    emit(envelope('state.snapshot', snapshotPayload(true, 4, 16, 2)));

    const state = store.get();
    expect(state.paused).toBe(true);
    expect(state.timeScale).toBe(4);
    expect(state.snapshot?.lastSubSteps).toBe(16);
    expect(state.snapshot?.droppedFrames).toBe(2);
    expect(state.snapshot?.frameIndex).toBe(42);
    expect(state.snapshot?.robot.tcp.xMm).toBe(500);
    expect(state.bridge.sent).toBe(3);
  });

  it('on() 收到事实类消息的 payload', async () => {
    const { session, emit } = createFixture();
    await session.start();

    const received: unknown[] = [];
    session.on('alert.raise', (payload) => {
      received.push(payload);
    });

    emit(envelope('alert.raise', { code: 'near_singularity', severity: 'warning', message: '接近奇异' }));

    expect(received).toEqual([{ code: 'near_singularity', severity: 'warning', message: '接近奇异' }]);
  });

  it('畸形信封与未知 type 分别计数且不抛', async () => {
    const { store, session, emit } = createFixture();
    await session.start();

    for (const raw of [
      null,
      { v: 2, type: 'boot.ready', payload: {} },
      { v: 1, payload: {} },
      { v: 1, type: 'sim.step' },
      { v: 1, type: 'sim.step', payload: null },
      { v: 1, type: 'sim.step', payload: [] },
    ]) {
      emit(raw);
    }
    emit(envelope('not.a.type', {}));

    const stats = store.get().bridge;
    expect(stats.malformed).toBe(6);
    expect(stats.unknown).toBe(1);
  });

  it('dispose 后未完成命令 reject', async () => {
    const { session, emit } = createFixture();
    await session.start();
    emit(envelope('boot.ready', {}));

    const pending = session.sendCommand('sim.pause', {});
    session.dispose();

    await expect(pending).rejects.toMatchObject({ code: 'session_disposed' });
  });
});

describe('UnitySession 降级', () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('页面宿主缺失时只 warn 一次、丢弃不抛（M11 §5 pageHostMissing）', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    const store = createSessionStore();
    const session = createUnitySession({ store, host: null });

    await expect(session.start()).resolves.toBeUndefined();
    expect(store.get().link).toBe('unattached');

    session.send('sim.pause', {});
    session.send('sim.pause', {});

    expect(warn).toHaveBeenCalledTimes(1);
    expect(store.get().bridge.unattached).toBe(2);
  });
});
