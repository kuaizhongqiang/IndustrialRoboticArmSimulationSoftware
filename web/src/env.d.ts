/**
 * 全局注入声明（引擎侧脚本注入，页面只读）。
 *
 * - `window.__roboBridge`：引擎注入的页面侧桥宿主（M11 §5：缺失时降级，不抛）；
 * - `window.createUnityInstance`：Unity `.loader.js` 注入的工厂（M10 §4）。
 */
import type { UnityInstanceFactory } from './unity/loader';
import type { BridgeHost } from './unity/session';

declare global {
  interface Window {
    readonly __roboBridge?: BridgeHost;
    readonly createUnityInstance?: UnityInstanceFactory;
  }
}

export {};
