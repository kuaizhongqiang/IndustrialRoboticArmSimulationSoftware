/**
 * 画布拾取（M10 §4）：点击 → `interact.pick`（归一化设备坐标）→ 引擎射线 →
 * `interact.picked` 回报 `objectId`。
 *
 * 本模块只做两件事，交互语义留给应用层（`bootstrap.ts`）：
 * 1. 把指针位置换算成 NDC 并发出命令（未就绪不发，避免握手前堆积，M11 §5）；
 * 2. 把 `interact.picked` 归一化为 `string | null` 交给 `onPicked`。
 *    `objectId` 为空**表示未命中，不是错误**（M11 §3）。
 *
 * 与轨道相机的冲突处理：相机用「按下 → 移动」驱动旋转 / 平移，所以这里只在
 * 同一指针的 `pointerdown → pointerup` 位移小于 `PICK_DRAG_THRESHOLD_PX` 时
 * 才发拾取（拖拽、非左键、多指、缺少按下配对一律不发）。
 *
 * 命令回执统一 `command.result`；`interact.picked` 是事实，走 `on()`。
 */
import { COMMAND_TIMEOUT_MS, PICK_DRAG_THRESHOLD_PX, WEB_CODES } from '../config/app';
import type { CommandResultLike } from '../ui/types';

/** 拾取所需的会话最小接口（`UnitySession` 结构化满足，便于纯测试）。 */
export interface PickSession {
  /** 引擎是否就绪（唯一判据 `boot.ready`，M10 §10）。 */
  readonly ready: boolean;
  /** 发命令并等 `command.result`。 */
  sendCommand(type: string, payload: unknown, timeoutMs?: number): Promise<CommandResultLike>;
  /** 订阅引擎下发的事实消息；返回取消订阅函数。 */
  on(type: string, handler: (payload: unknown) => void): () => void;
}

/** 归一化设备坐标（`-1..1`，Y 轴向上）。 */
export interface NdcPoint {
  readonly xNdc: number;
  readonly yNdc: number;
}

/** 画布矩形（`DOMRect` 的最小结构，便于脱离 DOM 测试）。 */
export interface PickRect {
  readonly left: number;
  readonly top: number;
  readonly width: number;
  readonly height: number;
}

/** 拾取选项。 */
export interface PickingOptions {
  /** 三维舞台画布（仅在其上按下并松开才算点击）。 */
  readonly canvas: HTMLCanvasElement;
  readonly session: PickSession;
  /** 是否允许发送，默认 `() => session.ready`。 */
  readonly canSend?: () => boolean;
  /** 拾取结果：`objectId` 为 null 表示未命中（清空选择，由应用层决定展示）。 */
  readonly onPicked: (objectId: string | null) => void;
  /** 命令失败 / 无回执（未命中不走这里）。 */
  readonly onError?: (code: string, message: string) => void;
  /** 点击 / 拖拽判定阈值（px），默认 `PICK_DRAG_THRESHOLD_PX`。 */
  readonly dragThresholdPx?: number;
}

/** 拾取句柄。 */
export interface PickingHandle {
  /** 解绑事件并取消订阅。 */
  dispose(): void;
}

/**
 * 客户端坐标 → 归一化设备坐标。
 *
 * 用画布 `getBoundingClientRect()` 而非 `window.innerWidth/Height`：画布在页面里
 * 有偏移（顶栏 / 浮层）时，只有 rect 才能得到正确比例。Y 轴需翻转（NDC 向上为正）。
 *
 * @param clientX 指针 clientX（px）
 * @param clientY 指针 clientY（px）
 * @param rect 画布矩形
 * @returns NDC 或 null（矩形无尺寸 / 坐标非有限值时不产生坐标）
 */
export function toNdc(clientX: number, clientY: number, rect: PickRect): NdcPoint | null {
  if (!(rect.width > 0) || !(rect.height > 0)) {
    return null;
  }
  if (!Number.isFinite(clientX) || !Number.isFinite(clientY)) {
    return null;
  }
  const xRatio = (clientX - rect.left) / rect.width;
  const yRatio = (clientY - rect.top) / rect.height;
  return { xNdc: xRatio * 2 - 1, yNdc: -(yRatio * 2 - 1) };
}

/**
 * 读取 `interact.picked` 的 `objectId`（空 / 缺省 / null → null，表示未命中）。
 *
 * @param payload 事实载荷
 * @returns 对象 id 或 null
 */
export function readPickedObjectId(payload: unknown): string | null {
  if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
    return null;
  }
  const raw = (payload as Record<string, unknown>)['objectId'];
  return typeof raw === 'string' && raw !== '' ? raw : null;
}

/** 取异常上的稳定错误码（`SessionError.code`），缺失时退回通用降级码。 */
function codeOf(error: unknown): string {
  if (typeof error === 'object' && error !== null) {
    const code = (error as { code?: unknown }).code;
    if (typeof code === 'string' && code !== '') {
      return code;
    }
  }
  return WEB_CODES.engineUnresponsive;
}

/**
 * 绑定画布拾取。
 *
 * @param options 选项
 * @returns 句柄（`dispose()` 解绑）
 */
export function bindPicking(options: PickingOptions): PickingHandle {
  const { canvas, session } = options;
  const threshold = options.dragThresholdPx ?? PICK_DRAG_THRESHOLD_PX;
  const canSend = options.canSend ?? ((): boolean => session.ready);

  let press: { pointerId: number; x: number; y: number } | null = null;
  let disposed = false;

  const onPointerDown = (event: PointerEvent): void => {
    // 只认左键；其他键（中键平移、右键菜单）不参与拾取
    press =
      event.button === 0
        ? { pointerId: event.pointerId, x: event.clientX, y: event.clientY }
        : null;
  };

  const onPointerUp = (event: PointerEvent): void => {
    const armed = press;
    press = null;
    if (disposed || armed === null) {
      return;
    }
    if (armed.pointerId !== event.pointerId || event.button !== 0) {
      return;
    }
    const dx = event.clientX - armed.x;
    const dy = event.clientY - armed.y;
    // 位移超过阈值视为拖拽（交给轨道相机），不发拾取
    if (Math.hypot(dx, dy) > threshold) {
      return;
    }
    pick(event.clientX, event.clientY);
  };

  const onPointerCancel = (): void => {
    press = null;
  };

  const pick = (clientX: number, clientY: number): void => {
    if (disposed || !canSend()) {
      return;
    }
    const ndc = toNdc(clientX, clientY, canvas.getBoundingClientRect());
    if (ndc === null) {
      return;
    }
    void session
      .sendCommand('interact.pick', { xNdc: ndc.xNdc, yNdc: ndc.yNdc, button: 0 }, COMMAND_TIMEOUT_MS)
      .then((result) => {
        if (!result.ok) {
          options.onError?.(result.code, result.message);
        }
      })
      .catch((error: unknown) => {
        options.onError?.(codeOf(error), error instanceof Error ? error.message : String(error));
      });
  };

  const unsubscribe = session.on('interact.picked', (payload) => {
    if (disposed) {
      return;
    }
    options.onPicked(readPickedObjectId(payload));
  });

  canvas.addEventListener('pointerdown', onPointerDown);
  canvas.addEventListener('pointerup', onPointerUp);
  canvas.addEventListener('pointercancel', onPointerCancel);

  return {
    dispose(): void {
      if (disposed) {
        return;
      }
      disposed = true;
      press = null;
      canvas.removeEventListener('pointerdown', onPointerDown);
      canvas.removeEventListener('pointerup', onPointerUp);
      canvas.removeEventListener('pointercancel', onPointerCancel);
      unsubscribe();
    },
  };
}
