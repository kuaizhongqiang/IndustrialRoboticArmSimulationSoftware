/**
 * 引擎启动流程适配（阶段 R / W9）：把 WebGL 加载器的三个回调映射到页面启动状态机。
 *
 * 阶段 R 之后引擎入口是 `0_Setup` 场景上的 `Setup` + `Manager` 外壳：`createUnityInstance`
 * 返回只代表引擎实例/运行时已创建，随后还要跑启动链（Addressables 初始化与资产装载、
 * StreamingAssets 配置异步读取、初始工况加载），全部完成后才发 `boot.ready`。
 * 因此页面状态为 `idle → loading（产物下载）→ booting（引擎启动链）→ ready`，
 * **就绪唯一判据仍是 `boot.ready`**；`booting` 只用于让遮罩如实反映当前阶段。
 *
 * 本模块只做状态映射，不碰 DOM、不调用加载器；由装配根把返回的回调交给 `createUnityLoader`。
 */
import type { AutoPauseReason, UnityInstanceLike } from '../unity/loader';
import type { FatalState, SessionStore } from '../stores/state';

/** `createEngineBoot` 依赖。 */
export interface EngineBootOptions {
  readonly store: SessionStore;
  /** 引擎实例创建后回传（由装配根接到 `session.attachInstance`）。 */
  readonly onInstance: (instance: UnityInstanceLike) => void;
  /** 页面隐藏/失焦（由装配根下发 `sim.pause`）。 */
  readonly onAutoPause?: (reason: AutoPauseReason) => void;
}

/**
 * 交给 `createUnityLoader` 的回调集合（与 `UnityLoaderOptions` 同形，结构兼容）。
 * 单独抽出以便在纯 node 环境测试启动状态迁移。
 */
export interface EngineBootSink {
  onProgress(progress: number): void;
  onInstanceCreated(instance: UnityInstanceLike): void;
  onTimeout(): void;
  onFatal(fatal: FatalState): void;
  onAutoPause(reason: AutoPauseReason): void;
}

/**
 * 进入加载态（`idle → loading`）：清进度、清超时标记；`ready` 只由 `boot.ready` 置位。
 *
 * @param store 状态源
 */
export function startEngineBoot(store: SessionStore): void {
  store.set({ status: 'loading', progress: 0, loadingTimedOut: false });
}

/**
 * 创建启动回调映射。
 *
 * @param options 依赖
 * @returns 加载器回调
 */
export function createEngineBoot(options: EngineBootOptions): EngineBootSink {
  const { store } = options;

  return {
    onProgress(progress: number): void {
      const status = store.get().status;
      // 只有仍处于加载态才更新进度：不得把 booting / ready / fatal 拉回 loading
      if (status !== 'loading' && status !== 'idle') {
        return;
      }
      store.set({ progress: Math.min(1, Math.max(0, progress)) });
    },

    onInstanceCreated(instance: UnityInstanceLike): void {
      // 先回传实例（桥宿主拿到 SendMessage 目标）；就绪仍只认 boot.ready。
      options.onInstance(instance);
      const status = store.get().status;
      if (status === 'loading' || status === 'idle') {
        // 引擎可能已在 createUnityInstance 返回前就发出 boot.ready（事实经 jslib 先行到达）：
        // 此时状态已是 ready，不得回退为 booting。
        store.set({ status: 'booting', progress: 1 });
      }
    },

    onTimeout(): void {
      store.set({ loadingTimedOut: true });
    },

    onFatal(fatal: FatalState): void {
      store.set({ status: 'fatal', fatal, link: 'lost' });
    },

    onAutoPause(reason: AutoPauseReason): void {
      options.onAutoPause?.(reason);
    },
  };
}
