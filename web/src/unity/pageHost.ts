/**
 * 页面侧桥宿主（M11 §1「页面宿主名」= `window.__roboBridge`）。
 *
 * 职责边界：
 * - 在引擎加载前安装到 `window.__roboBridge`，让 WebGL 构建的
 *   `RoboBridgeHasHost` 自检通过；
 * - `send(type, payload, id?)` 把消息封成 JSON 信封后经
 *   `SendMessage('Bridge', 'OnBridgeMessage', json)` 送入引擎；
 * - `attach(instance)` 由 `UnitySession.attachInstance` 回传实例；
 * - `receive(json)` 由会话层在 `session.start()` 时安装（宿主不自带），
 *   引擎经 jslib 回调该函数时再交给会话层做严格校验与计数。
 */
import { PROTOCOL_VERSION } from '../../contracts/index';
import type { BridgeHost } from './session';
import type { UnityInstanceLike } from './loader';

/** 桥对象名与入口方法名（M11 §1 锁定的契约值）。 */
const BRIDGE_OBJECT_NAME = 'Bridge';
const BRIDGE_ENTRY_METHOD = 'OnBridgeMessage';

/** 引擎侧 `SendMessage` 目标的最小形状。 */
interface SendMessageTarget {
  SendMessage(objectName: string, methodName: string, value?: string | number): void;
}

/**
 * 安装页面桥宿主（已存在则直接复用）。
 *
 * @returns 已安装的 `window.__roboBridge` 宿主
 */
export function installBridgeHost(): BridgeHost {
  const existing = typeof window === 'undefined' ? undefined : window.__roboBridge;
  if (existing !== undefined) {
    return existing;
  }

  let target: SendMessageTarget | null = null;

  const host: BridgeHost = {
    send(type: string, payload: unknown, id?: string): void {
      if (target === null) {
        throw new Error('Unity 实例尚未挂接：无法 SendMessage 到引擎');
      }
      const envelope =
        id === undefined
          ? { v: PROTOCOL_VERSION, type, payload }
          : { v: PROTOCOL_VERSION, type, id, payload };
      target.SendMessage(BRIDGE_OBJECT_NAME, BRIDGE_ENTRY_METHOD, JSON.stringify(envelope));
    },
    attach(instance: unknown): void {
      const candidate = instance as Partial<UnityInstanceLike> | null | undefined;
      target =
        candidate !== null &&
        candidate !== undefined &&
        typeof candidate.SendMessage === 'function'
          ? (candidate as SendMessageTarget)
          : null;
    },
  };

  if (typeof window !== 'undefined') {
    window.__roboBridge = host;
  }
  return host;
}
