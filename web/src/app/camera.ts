/**
 * 轨道相机（M10 §4）：视角是「看的人」的意图，属表现层状态，由前端计算后
 * 经 `camera.set {yaw,pitch,distance,target}` 下发给引擎（阶段 R / W5 起由
 * `GlobalCameraMgr` 映射到 Cinemachine `orbit` 虚拟相机，是真实位置控制而非 no-op）。
 *
 * 约定与引擎 `Assets/Scripts/App/Camera/OrbitCameraModel.cs` 对齐（W9 锁定，改动需两端同批）：
 * - 页面内部：yawDeg / pitchDeg 单位 deg，distanceM / targetM 单位 m，Z-up 右手系；
 * - 下发：yaw/pitch 转 rad，distance/target 保持 m（AR-11）；
 * - `pitch` 是俯角，负值表示相机位于目标上方；`yaw = 0` 时相机在目标 +X 侧；
 * - 限位（表现层常量）：|pitch| ≤ 89°、distance ∈ [0.2, 10] m；引擎侧同样夹值校验。
 *
 * 职责拆分（便于纯逻辑测试）：
 * - `createOrbitCamera`：纯状态与运算（yaw/pitch/distance/target + 限位）；
 * - `createCameraSync`：合并下发（M11 §2 ≥50 ms 合并 + 同值去重 + 单飞；
 *   相机是**命令**，在途时不叠加第二条，回执后再补最新值）；
 * - `bindCameraControls`：把滚轮/拖拽/中键/空格+左键绑到画布（唯一碰 DOM 的部分）。
 *
 * 单位（AGENTS.md AR-11）：页面内部用 deg / m 便于交互；**下发时角度转 rad**，
 * 距离与 target 用 m。转换只发生在 `toWirePayload` 一处。
 */
import { CAMERA_DEFAULT, CAMERA_LIMITS, EXPECTATION_MERGE_MS } from '../config/app';

/** 轨道相机状态（页面内部口径：角度 deg、长度 m，Z-up）。 */
export interface OrbitCameraState {
  readonly yawDeg: number;
  readonly pitchDeg: number;
  readonly distanceM: number;
  readonly targetM: readonly [number, number, number];
}

/** `camera.set` 载荷（AR-11：角度 rad、长度 m）。 */
export interface CameraWirePayload {
  readonly yaw: number;
  readonly pitch: number;
  readonly distance: number;
  readonly target: readonly [number, number, number];
}

/** 轨道相机句柄。 */
export interface OrbitCamera {
  /** 当前状态快照（不可变）。 */
  get(): OrbitCameraState;
  /** 旋转：dx/dy 为角度增量（deg）。 */
  orbit(deltaXDeg: number, deltaYDeg: number): OrbitCameraState;
  /** 缩放：factor < 1 拉近。 */
  zoom(factor: number): OrbitCameraState;
  /** 平移注视点：dx/dy 为米。 */
  pan(deltaXM: number, deltaYM: number): OrbitCameraState;
  /** 复位到默认视角。 */
  reset(): OrbitCameraState;
}

const DEG_TO_RAD = Math.PI / 180;

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

/** yaw 规范化到 (-180, 180]。 */
function normalizeYaw(deg: number): number {
  const wrapped = ((deg + 180) % 360 + 360) % 360 - 180;
  return wrapped === -180 ? 180 : wrapped;
}

function defaultState(): OrbitCameraState {
  return {
    yawDeg: CAMERA_DEFAULT.yawDeg,
    pitchDeg: CAMERA_DEFAULT.pitchDeg,
    distanceM: CAMERA_DEFAULT.distanceM,
    targetM: [CAMERA_DEFAULT.targetM[0], CAMERA_DEFAULT.targetM[1], CAMERA_DEFAULT.targetM[2]],
  };
}

/** 创建轨道相机。 */
export function createOrbitCamera(initial: Partial<OrbitCameraState> = {}): OrbitCamera {
  let state: OrbitCameraState = { ...defaultState(), ...initial };

  const setTarget = (targetM: readonly [number, number, number]): OrbitCameraState => {
    state = { ...state, targetM: [targetM[0], targetM[1], targetM[2]] };
    return state;
  };

  return {
    get: () => state,

    orbit(deltaXDeg, deltaYDeg) {
      state = {
        ...state,
        yawDeg: normalizeYaw(state.yawDeg + deltaXDeg),
        pitchDeg: clamp(
          state.pitchDeg + deltaYDeg,
          -CAMERA_LIMITS.maxPitchDeg,
          CAMERA_LIMITS.maxPitchDeg,
        ),
      };
      return state;
    },

    zoom(factor) {
      state = {
        ...state,
        distanceM: clamp(state.distanceM * factor, CAMERA_LIMITS.minDistanceM, CAMERA_LIMITS.maxDistanceM),
      };
      return state;
    },

    pan(deltaXM, deltaYM) {
      return setTarget([state.targetM[0] + deltaXM, state.targetM[1] + deltaYM, state.targetM[2]]);
    },

    reset() {
      state = defaultState();
      return state;
    },
  };
}

/** 页面状态 → 下发载荷（角度 deg → rad）。 */
export function toWirePayload(state: OrbitCameraState): CameraWirePayload {
  return {
    yaw: state.yawDeg * DEG_TO_RAD,
    pitch: state.pitchDeg * DEG_TO_RAD,
    distance: state.distanceM,
    target: [state.targetM[0], state.targetM[1], state.targetM[2]],
  };
}

/** 合并下发选项。 */
export interface CameraSyncOptions {
  /** 实际发送（通常是 `session.sendCommand('camera.set', payload)`）。 */
  readonly send: (payload: CameraWirePayload) => Promise<{ ok: boolean }>;
  /** 是否允许发送（未就绪时丢弃，避免握手前堆积命令，M11 §5）。 */
  readonly canSend?: () => boolean;
  /** 合并窗口，默认 50 ms（M11 §2）。 */
  readonly throttleMs?: number;
}

/** 合并下发句柄。 */
export interface CameraSync {
  /** 请求把当前视角下发；窗口内多次请求合并为一次，只发最新值。 */
  request(state: OrbitCameraState): void;
  /** 等待在途请求收尾（测试与 dispose 用）。 */
  flush(): Promise<void>;
  /** 释放计时器与待发值。 */
  dispose(): void;
}

/** 创建合并下发器。 */
export function createCameraSync(options: CameraSyncOptions): CameraSync {
  const throttleMs = options.throttleMs ?? EXPECTATION_MERGE_MS;
  let pending: CameraWirePayload | null = null;
  let pendingKey = '';
  let lastSentKey = '';
  let inFlight = false;
  let timer: number | null = null;
  let current: Promise<void> | null = null;
  let disposed = false;

  const keyOf = (payload: CameraWirePayload): string => JSON.stringify(payload);

  const pump = async (): Promise<void> => {
    if (disposed || pending === null) {
      return;
    }
    const payload = pending;
    pending = null;
    pendingKey = '';
    const key = keyOf(payload);
    inFlight = true;
    let accepted = false;
    try {
      const result = await options.send(payload);
      accepted = result.ok === true;
    } catch {
      // 相机属表现层：发送失败不打断主循环，也不弹错（下次交互会再发）
    } finally {
      // 引擎显式拒绝（如 ERR-R5-002：轨道机位暂不可用）或发送失败时**不**记为已下发，
      // 否则同一视角在下次交互/重连时会被同值去重永久挡住。
      if (accepted) {
        lastSentKey = key;
      } else if (lastSentKey === key) {
        lastSentKey = '';
      }
      inFlight = false;
      if (!disposed && pending !== null) {
        schedule();
      }
    }
  };

  const schedule = (): void => {
    if (disposed || timer !== null || inFlight) {
      return;
    }
    timer = globalThis.setTimeout(() => {
      timer = null;
      current = pump().finally(() => {
        current = null;
      });
    }, throttleMs);
  };

  return {
    request(state): void {
      if (disposed) {
        return;
      }
      if (options.canSend !== undefined && !options.canSend()) {
        return;
      }
      const payload = toWirePayload(state);
      const key = keyOf(payload);
      if (key === lastSentKey || key === pendingKey) {
        return;
      }
      pending = payload;
      pendingKey = key;
      schedule();
    },

    async flush(): Promise<void> {
      const active = current;
      if (active !== null) {
        await active;
      }
    },

    dispose(): void {
      disposed = true;
      if (timer !== null) {
        globalThis.clearTimeout(timer);
        timer = null;
      }
      pending = null;
      pendingKey = '';
    },
  };
}

/** 交互参数（M10 §4）。 */
export interface CameraControlsOptions {
  readonly canvas: HTMLCanvasElement;
  readonly camera: OrbitCamera;
  readonly sync: CameraSync;
  /** 每像素旋转角度（deg）。 */
  readonly rotateDegPerPx?: number;
}

/**
 * 绑定画布交互：滚轮缩放（画布内 preventDefault）、左键旋转、
 * 中键或空格+左键平移、拖出画布仍保持捕获直到 pointerup。
 *
 * @param options 选项
 * @returns 解绑函数
 */
export function bindCameraControls(options: CameraControlsOptions): () => void {
  const { canvas, camera, sync } = options;
  const rotateDegPerPx = options.rotateDegPerPx ?? 0.3;
  let mode: 'orbit' | 'pan' | null = null;
  let spaceDown = false;
  let lastX = 0;
  let lastY = 0;
  let pointerId: number | null = null;

  const emit = (): void => {
    sync.request(camera.get());
  };

  const onWheel = (event: WheelEvent): void => {
    // 指针在画布内才拦页面滚动（M10 §4）
    event.preventDefault();
    camera.zoom(Math.exp(event.deltaY * 0.001));
    emit();
  };

  const onPointerDown = (event: PointerEvent): void => {
    const panRequested = event.button === 1 || (event.button === 0 && spaceDown);
    if (event.button !== 0 && event.button !== 1) {
      return;
    }
    mode = panRequested ? 'pan' : 'orbit';
    pointerId = event.pointerId;
    lastX = event.clientX;
    lastY = event.clientY;
    canvas.setPointerCapture(event.pointerId);
    event.preventDefault();
  };

  const onPointerMove = (event: PointerEvent): void => {
    if (mode === null || pointerId !== event.pointerId) {
      return;
    }
    const dx = event.clientX - lastX;
    const dy = event.clientY - lastY;
    lastX = event.clientX;
    lastY = event.clientY;
    if (mode === 'orbit') {
      camera.orbit(-dx * rotateDegPerPx, dy * rotateDegPerPx);
    } else {
      const scale = camera.get().distanceM * 0.001;
      camera.pan(-dx * scale, dy * scale);
    }
    emit();
  };

  const endDrag = (event: PointerEvent): void => {
    if (pointerId === event.pointerId) {
      mode = null;
      pointerId = null;
      if (canvas.hasPointerCapture(event.pointerId)) {
        canvas.releasePointerCapture(event.pointerId);
      }
    }
  };

  const onKeyDown = (event: KeyboardEvent): void => {
    if (event.code === 'Space') {
      spaceDown = true;
    }
  };

  const onKeyUp = (event: KeyboardEvent): void => {
    if (event.code === 'Space') {
      spaceDown = false;
    }
  };

  const onBlur = (): void => {
    spaceDown = false;
    mode = null;
  };

  canvas.addEventListener('wheel', onWheel, { passive: false });
  canvas.addEventListener('pointerdown', onPointerDown);
  canvas.addEventListener('pointermove', onPointerMove);
  canvas.addEventListener('pointerup', endDrag);
  canvas.addEventListener('pointercancel', endDrag);
  canvas.addEventListener('lostpointercapture', endDrag);
  window.addEventListener('keydown', onKeyDown);
  window.addEventListener('keyup', onKeyUp);
  window.addEventListener('blur', onBlur);

  return () => {
    canvas.removeEventListener('wheel', onWheel);
    canvas.removeEventListener('pointerdown', onPointerDown);
    canvas.removeEventListener('pointermove', onPointerMove);
    canvas.removeEventListener('pointerup', endDrag);
    canvas.removeEventListener('pointercancel', endDrag);
    canvas.removeEventListener('lostpointercapture', endDrag);
    window.removeEventListener('keydown', onKeyDown);
    window.removeEventListener('keyup', onKeyUp);
    window.removeEventListener('blur', onBlur);
  };
}
