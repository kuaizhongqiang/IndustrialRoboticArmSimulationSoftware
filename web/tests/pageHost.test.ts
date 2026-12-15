import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { installBridgeHost } from '../src/unity/pageHost';

interface FakeWindow {
  __roboBridge?: ReturnType<typeof installBridgeHost>;
}

function fakeInstance() {
  const calls: { objectName: string; methodName: string; value?: string | number }[] = [];
  return {
    calls,
    instance: {
      SendMessage(objectName: string, methodName: string, value?: string | number): void {
        calls.push({ objectName, methodName, value });
      },
    },
  };
}

describe('installBridgeHost（M11 §1 页面宿主）', () => {
  let fakeWindow: FakeWindow;

  beforeEach(() => {
    fakeWindow = {};
    (globalThis as unknown as { window?: FakeWindow }).window = fakeWindow;
  });

  afterEach(() => {
    delete (globalThis as unknown as { window?: FakeWindow }).window;
  });

  it('安装到 window.__roboBridge 且重复调用复用同一宿主', () => {
    const first = installBridgeHost();
    expect(fakeWindow.__roboBridge).toBe(first);
    expect(installBridgeHost()).toBe(first);
  });

  it('attach 前 send 抛错（会话层计入 dropped）', () => {
    const host = installBridgeHost();
    expect(() => host.send('state.query', {})).toThrow();
  });

  it('attach 后 send 经 SendMessage 送入唯一入口并封信封', () => {
    const host = installBridgeHost();
    const { calls, instance } = fakeInstance();
    host.attach?.(instance);

    host.send('sim.step', { count: 1 }, 'c1:7');
    expect(calls).toHaveLength(1);
    expect(calls[0]?.objectName).toBe('Bridge');
    expect(calls[0]?.methodName).toBe('OnBridgeMessage');
    expect(JSON.parse(String(calls[0]?.value))).toEqual({
      v: 1,
      type: 'sim.step',
      id: 'c1:7',
      payload: { count: 1 },
    });

    host.send('bridge.hello', { protocol: 'robo-bridge' });
    expect(JSON.parse(String(calls[1]?.value))).toEqual({
      v: 1,
      type: 'bridge.hello',
      payload: { protocol: 'robo-bridge' },
    });
  });

  it('attach 非法实例后 send 抛错', () => {
    const host = installBridgeHost();
    host.attach?.({});
    expect(() => host.send('state.query', {})).toThrow();
  });
});
