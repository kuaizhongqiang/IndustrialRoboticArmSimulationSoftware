/**
 * WebGL 产物加载（M10 §4 / §10）。
 *
 * 职责边界：
 * - 只负责「把 `<canvas>` 交给 `createUnityInstance`」与尺寸/像素比/失焦处理，
 *   **不做**仿真计算、不写业务文案；
 * - 阶段 R 起 `createUnityInstance` 返回只表示引擎实例已创建（`onInstanceCreated`），
 *   之后 `0_Setup` 启动链（Addressables / StreamingAssets / 初始工况）仍在运行，
 *   页面就绪唯一判据仍是桥事实 `boot.ready`（由 `UnitySession` 消费）；
 * - 失败一律走 fatal 回调（WebGL 2.0 缺失 / 产物 404 / 加载超时），
 *   不允许失败后停留在加载遮罩（M10 §10「禁止」条款）；
 * - 尺寸变化用 `ResizeObserver` 防抖 100 ms，像素比 `min(dpr, 2)`。
 */
import {
  FATAL_CODES,
  LOAD_TIMEOUT_MS,
  MAX_PIXEL_RATIO,
  RESIZE_DEBOUNCE_MS,
  UNITY_BUILD_PATHS,
} from '../config/app';
import type { UnityBuildPaths } from '../config/app';
import type { FatalState } from '../stores/state';

/** `createUnityInstance` 返回的实例（只声明页面用到的成员）。 */
export interface UnityInstanceLike {
  /** 引擎侧画布尺寸同步（像素）。 */
  SetCanvasSize?(width: number, height: number): void;
  /** 向引擎侧对象发消息（页面 → 引擎的控制通道之一）。 */
  SendMessage(objectName: string, methodName: string, value?: string | number): void;
  /** 销毁实例。 */
  Quit?(): Promise<void>;
}

/** 引擎构建配置（Unity WebGL 模板约定字段）。 */
export interface UnityInstanceConfig {
  readonly dataUrl: string;
  readonly frameworkUrl: string;
  readonly codeUrl: string;
  readonly streamingAssetsUrl: string;
  readonly companyName: string;
  readonly productName: string;
  readonly productVersion: string;
}

/** `createUnityInstance` 工厂（由 `.loader.js` 注入到 `window`）。 */
export type UnityInstanceFactory = (
  canvas: HTMLCanvasElement,
  config: UnityInstanceConfig,
  onProgress?: (progress: number) => void,
) => Promise<UnityInstanceLike>;

/** 自动暂停原因（M10 §4：失焦/页面隐藏时自动暂停，避免后台补帧）。 */
export type AutoPauseReason = 'hidden' | 'blur';

/** 加载器选项。 */
export interface UnityLoaderOptions {
  readonly canvas: HTMLCanvasElement;
  /** 覆盖默认产物路径（部署到子目录时由应用层注入）。 */
  readonly build?: Partial<UnityBuildPaths>;
  readonly loadTimeoutMs?: number;
  readonly resizeDebounceMs?: number;
  /** 产物下载进度 0–1（写入 SessionStore.progress）。 */
  readonly onProgress?: (progress: number) => void;
  /**
   * 引擎实例已创建并接管画布（不等于就绪：此后引擎仍在跑 0_Setup 启动链，等 `boot.ready`）。
   * 回传实例供桥宿主取得 `SendMessage` 目标。
   */
  readonly onInstanceCreated?: (instance: UnityInstanceLike) => void;
  /** 致命失败（页面显示 fatal 页，不白屏）。 */
  readonly onFatal?: (fatal: FatalState) => void;
  /** 加载超时：提示可继续等待或重试，**不禁用画布**。 */
  readonly onTimeout?: () => void;
  /** 页面隐藏 / 失焦：由应用层下发 `sim.pause`。 */
  readonly onAutoPause?: (reason: AutoPauseReason) => void;
}

/** 加载器句柄。 */
export interface UnityLoader {
  readonly instance: UnityInstanceLike | null;
  /** 拉取并实例化；失败时 resolve null（原因已经 `onFatal` / `onTimeout` 上报）。 */
  load(): Promise<UnityInstanceLike | null>;
  /** 退订事件、销毁实例。 */
  dispose(): void;
}

/**
 * 检测 WebGL 2.0 可用性。
 *
 * @returns 是否可用
 */
function detectWebGl2(): boolean {
  try {
    const probe = document.createElement('canvas');
    return probe.getContext('webgl2') !== null;
  } catch {
    return false;
  }
}

/**
 * 动态注入 `.loader.js`（产物缺失时触发 error 而不是静默等待）。
 *
 * @param url 脚本地址
 * @returns 加载完成即 resolve；失败 reject 具体路径
 */
function injectLoaderScript(url: string): Promise<void> {
  return new Promise<void>((resolve, reject) => {
    const script = document.createElement('script');
    script.src = url;
    script.async = true;
    script.addEventListener('load', () => {
      resolve();
    });
    script.addEventListener('error', () => {
      reject(new Error(`构建产物缺失：${url}（404）`));
    });
    document.head.appendChild(script);
  });
}

/**
 * 读取注入的工厂函数。
 *
 * @returns 工厂或 null
 */
function readFactory(): UnityInstanceFactory | null {
  if (typeof window === 'undefined') {
    return null;
  }
  return window.createUnityInstance ?? null;
}

/**
 * 创建 WebGL 加载器。
 *
 * @param options 选项
 * @returns 加载器句柄
 */
export function createUnityLoader(options: UnityLoaderOptions): UnityLoader {
  const { canvas } = options;
  const build: UnityBuildPaths = { ...UNITY_BUILD_PATHS, ...options.build };
  const loadTimeoutMs = options.loadTimeoutMs ?? LOAD_TIMEOUT_MS;
  const resizeDebounceMs = options.resizeDebounceMs ?? RESIZE_DEBOUNCE_MS;

  let instance: UnityInstanceLike | null = null;
  let disposed = false;
  let fatalRaised = false;
  let resizeTimer: ReturnType<typeof setTimeout> | null = null;
  let loadTimer: ReturnType<typeof setTimeout> | null = null;
  let observer: ResizeObserver | null = null;

  const raiseFatal = (fatal: FatalState): void => {
    if (fatalRaised) {
      return;
    }
    fatalRaised = true;
    options.onFatal?.(fatal);
  };

  const onVisibilityChange = (): void => {
    if (document.hidden) {
      options.onAutoPause?.('hidden');
    }
  };

  const onWindowBlur = (): void => {
    options.onAutoPause?.('blur');
  };

  const applyCanvasSize = (): void => {
    if (disposed) {
      return;
    }
    const rect = canvas.getBoundingClientRect();
    const ratio = Math.min(window.devicePixelRatio > 0 ? window.devicePixelRatio : 1, MAX_PIXEL_RATIO);
    const width = Math.max(1, Math.round(rect.width * ratio));
    const height = Math.max(1, Math.round(rect.height * ratio));
    if (canvas.width !== width) {
      canvas.width = width;
    }
    if (canvas.height !== height) {
      canvas.height = height;
    }
    instance?.SetCanvasSize?.(width, height);
  };

  const scheduleResize = (): void => {
    if (resizeTimer !== null) {
      clearTimeout(resizeTimer);
    }
    resizeTimer = setTimeout(() => {
      resizeTimer = null;
      applyCanvasSize();
    }, resizeDebounceMs);
  };

  const bindViewport = (): void => {
    if (typeof ResizeObserver !== 'undefined') {
      observer = new ResizeObserver(() => {
        scheduleResize();
      });
      observer.observe(canvas);
    }
    document.addEventListener('visibilitychange', onVisibilityChange);
    window.addEventListener('blur', onWindowBlur);
  };

  const clearLoadTimer = (): void => {
    if (loadTimer !== null) {
      clearTimeout(loadTimer);
      loadTimer = null;
    }
  };

  return {
    get instance(): UnityInstanceLike | null {
      return instance;
    },

    async load(): Promise<UnityInstanceLike | null> {
      if (disposed) {
        return null;
      }
      if (!detectWebGl2()) {
        raiseFatal({
          code: FATAL_CODES.webglUnavailable,
          title: 'WebGL 2.0 不可用',
          bullets: [
            '需要支持 WebGL 2.0 的浏览器（Chrome / Edge 90+、Firefox 88+）',
            '确认浏览器设置中已启用硬件加速',
            '显卡驱动过旧或处于远程桌面环境时，WebGL 可能被禁用',
          ],
        });
        return null;
      }

      loadTimer = setTimeout(() => {
        loadTimer = null;
        options.onTimeout?.();
      }, loadTimeoutMs);

      try {
        await injectLoaderScript(build.loaderUrl).catch((error: unknown) => {
          raiseFatal({
            code: FATAL_CODES.buildMissing,
            title: '构建产物未发布',
            bullets: [
              `加载失败：${build.loaderUrl}`,
              `请确认 ${build.dataUrl} / ${build.frameworkUrl} / ${build.codeUrl} 同目录可用`,
              'WebGL 构建产物不纳入版本库，需由引擎侧构建后发布',
            ],
          });
          throw error;
        });

        const factory = readFactory();
        if (factory === null) {
          raiseFatal({
            code: FATAL_CODES.buildMissing,
            title: '构建产物未注入 createUnityInstance',
            bullets: [
              `${build.loaderUrl} 已加载但未导出 createUnityInstance`,
              '检查构建模板是否被替换，或产物版本与页面不匹配',
            ],
          });
          return null;
        }

        instance = await factory(
          canvas,
          {
            dataUrl: build.dataUrl,
            frameworkUrl: build.frameworkUrl,
            codeUrl: build.codeUrl,
            streamingAssetsUrl: build.streamingAssetsUrl ?? 'StreamingAssets',
            companyName: 'IndustrialRoboticArm',
            productName: '工业机械臂仿真',
            productVersion: '0.1.0',
          },
          (progress: number) => {
            options.onProgress?.(Math.min(1, Math.max(0, progress)));
          },
        );

        clearLoadTimer();
        applyCanvasSize();
        bindViewport();
        options.onInstanceCreated?.(instance);
        return instance;
      } catch (error) {
        clearLoadTimer();
        if (!fatalRaised) {
          raiseFatal({
            code: FATAL_CODES.buildMissing,
            title: '引擎实例化失败',
            bullets: [
              `createUnityInstance 抛错：${error instanceof Error ? error.message : String(error)}`,
              `产物路径：${build.loaderUrl}`,
              '检查浏览器控制台 Network 面板是否有 404 / 跨域拒绝',
            ],
          });
        }
        return null;
      }
    },

    dispose(): void {
      if (disposed) {
        return;
      }
      disposed = true;
      clearLoadTimer();
      if (resizeTimer !== null) {
        clearTimeout(resizeTimer);
        resizeTimer = null;
      }
      observer?.disconnect();
      observer = null;
      document.removeEventListener('visibilitychange', onVisibilityChange);
      window.removeEventListener('blur', onWindowBlur);
      const current = instance;
      instance = null;
      void current?.Quit?.().catch(() => {
        // 卸载失败不阻断页面收尾
      });
    },
  };
}
