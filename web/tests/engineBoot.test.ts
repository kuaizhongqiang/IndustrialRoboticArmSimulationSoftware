import { describe, expect, it, vi } from 'vitest';
import { createSessionStore } from '../src/stores/state';
import { createEngineBoot, startEngineBoot } from '../src/app/engineBoot';
import type { UnityInstanceLike } from '../src/unity/loader';

function fakeInstance(): UnityInstanceLike {
  return { SendMessage() {} };
}

describe('engineBoot（WebGL 产物 → 0_Setup 启动链 → boot.ready 的状态映射）', () => {
  it('startEngineBoot 进入 loading 并清进度与超时标记', () => {
    const store = createSessionStore();
    store.set({ progress: 0.7, loadingTimedOut: true, status: 'fatal' });

    startEngineBoot(store);

    const state = store.get();
    expect(state.status).toBe('loading');
    expect(state.progress).toBe(0);
    expect(state.loadingTimedOut).toBe(false);
  });

  it('产物进度夹在 0..1；实例创建后进入 booting（不是 ready）；booting 期间进度不再回退', () => {
    const store = createSessionStore();
    const onInstance = vi.fn();
    const boot = createEngineBoot({ store, onInstance });
    startEngineBoot(store);

    boot.onProgress(0.4);
    expect(store.get().progress).toBe(0.4);
    boot.onProgress(3);
    expect(store.get().progress).toBe(1);
    boot.onProgress(-1);
    expect(store.get().progress).toBe(0);

    const instance = fakeInstance();
    boot.onProgress(0.6);
    boot.onInstanceCreated(instance);

    expect(onInstance).toHaveBeenCalledTimes(1);
    expect(onInstance).toHaveBeenCalledWith(instance);
    expect(store.get().status).toBe('booting');
    expect(store.get().progress).toBe(1);

    // 启动链运行中，迟到的下载进度不再把状态拉回或改小进度
    boot.onProgress(0.2);
    expect(store.get().progress).toBe(1);
    expect(store.get().status).toBe('booting');
  });

  it('boot.ready 先于实例回调到达时（事实经 jslib 先行）不得回退为 booting', () => {
    const store = createSessionStore();
    const onInstance = vi.fn();
    const boot = createEngineBoot({ store, onInstance });
    startEngineBoot(store);

    // 引擎启动链完成，UnitySession 收到 boot.ready 后置 ready
    store.set({ status: 'ready', progress: 1 });
    boot.onInstanceCreated(fakeInstance());

    expect(onInstance).toHaveBeenCalledTimes(1);
    expect(store.get().status).toBe('ready');
    expect(store.get().progress).toBe(1);

    boot.onProgress(0);
    expect(store.get().progress).toBe(1);
  });

  it('超时只置 loadingTimedOut；fatal 写 status/link/fatal', () => {
    const store = createSessionStore();
    const boot = createEngineBoot({ store, onInstance: () => {} });
    startEngineBoot(store);

    boot.onTimeout();
    expect(store.get().loadingTimedOut).toBe(true);
    expect(store.get().status).toBe('loading');

    boot.onFatal({ code: 'build_missing', title: '构建产物未发布', bullets: ['404'] });
    expect(store.get().status).toBe('fatal');
    expect(store.get().link).toBe('lost');
    expect(store.get().fatal?.title).toBe('构建产物未发布');
  });

  it('onAutoPause 透传失焦/隐藏原因给装配根', () => {
    const store = createSessionStore();
    const onAutoPause = vi.fn();
    const boot = createEngineBoot({ store, onInstance: () => {}, onAutoPause });

    boot.onAutoPause('hidden');
    boot.onAutoPause('blur');

    expect(onAutoPause.mock.calls).toEqual([['hidden'], ['blur']]);
  });
});
