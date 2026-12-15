import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { CAMERA_DEFAULT, EXPECTATION_MERGE_MS } from '../src/config/app';
import {
  createCameraSync,
  createOrbitCamera,
  toWirePayload,
  type CameraWirePayload,
  type OrbitCameraState,
} from '../src/app/camera';

describe('轨道相机状态（M10 §4）', () => {
  it('默认视角来自 config', () => {
    const camera = createOrbitCamera();
    const state = camera.get();

    expect(state.yawDeg).toBe(CAMERA_DEFAULT.yawDeg);
    expect(state.pitchDeg).toBe(CAMERA_DEFAULT.pitchDeg);
    expect(state.distanceM).toBe(CAMERA_DEFAULT.distanceM);
    expect(state.targetM).toEqual([...CAMERA_DEFAULT.targetM]);
  });

  it('orbit 累加 yaw，pitch 夹在 ±89° 防翻转', () => {
    const camera = createOrbitCamera({ yawDeg: 0, pitchDeg: 0 });

    camera.orbit(10, 200);
    expect(camera.get().yawDeg).toBe(10);
    expect(camera.get().pitchDeg).toBe(89);

    camera.orbit(0, -400);
    expect(camera.get().pitchDeg).toBe(-89);
  });

  it('yaw 规范化到 (-180, 180]', () => {
    const camera = createOrbitCamera({ yawDeg: 170 });

    camera.orbit(30, 0);
    expect(camera.get().yawDeg).toBe(-160);

    // -160 - 350 = -510 → 归一化 -150
    camera.orbit(-350, 0);
    expect(camera.get().yawDeg).toBe(-150);
  });

  it('zoom 乘性缩放并夹在配置范围内', () => {
    const camera = createOrbitCamera();

    camera.zoom(0.5);
    expect(camera.get().distanceM).toBeCloseTo(CAMERA_DEFAULT.distanceM * 0.5, 6);

    camera.zoom(1000);
    expect(camera.get().distanceM).toBe(10);

    camera.zoom(0.0001);
    expect(camera.get().distanceM).toBe(0.2);
  });

  it('pan 平移 target', () => {
    const camera = createOrbitCamera({ targetM: [0, 0, 0] });

    camera.pan(0.1, -0.2);

    expect(camera.get().targetM).toEqual([0.1, -0.2, 0]);
  });

  it('reset 回到默认视角', () => {
    const camera = createOrbitCamera();

    camera.orbit(60, 30);
    camera.zoom(0.3);
    camera.pan(1, 1);
    camera.reset();

    expect(camera.get()).toEqual({
      yawDeg: CAMERA_DEFAULT.yawDeg,
      pitchDeg: CAMERA_DEFAULT.pitchDeg,
      distanceM: CAMERA_DEFAULT.distanceM,
      targetM: [...CAMERA_DEFAULT.targetM],
    });
  });
});

describe('camera.set 下发（AR-11 单位：角度 rad、长度 m）', () => {
  it('wire payload 角度转弧度、距离与 target 用米', () => {
    const state: OrbitCameraState = { yawDeg: 45, pitchDeg: -90, distanceM: 2.5, targetM: [0, 0, 0.8] };
    const payload = toWirePayload(state);

    expect(payload.yaw).toBeCloseTo(Math.PI / 4, 9);
    expect(payload.pitch).toBeCloseTo(-Math.PI / 2, 9);
    expect(payload.distance).toBe(2.5);
    expect(payload.target).toEqual([0, 0, 0.8]);
  });

  it('默认视角的 wire payload 与引擎 OrbitCameraModel.Default / GlobalCameraMgr 约定一致（W9）', () => {
    const payload = toWirePayload(createOrbitCamera().get());

    // 引擎 OrbitCameraModel.Default：yaw = 45°、pitch = -20°（俯角，负值=相机在目标上方）、
    // distance = 2.5 m、target = (0, 0, 0.8)
    expect(Object.keys(payload).sort()).toEqual(['distance', 'pitch', 'target', 'yaw']);
    expect(payload.yaw).toBeCloseTo((45 * Math.PI) / 180, 12);
    expect(payload.pitch).toBeCloseTo((-20 * Math.PI) / 180, 12);
    expect(payload.distance).toBe(2.5);
    expect(payload.target).toEqual([0, 0, 0.8]);
  });
});

describe('相机下发合并（M11 §2：≥50 ms 合并 + 同值去重）', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  function harness(canSend: () => boolean = () => true) {
    const sent: CameraWirePayload[] = [];
    let inFlight: { resolve: (value: { ok: boolean }) => void } | null = null;
    const sync = createCameraSync({
      canSend,
      send: (payload) =>
        new Promise<{ ok: boolean }>((resolve) => {
          sent.push(payload);
          inFlight = { resolve };
        }),
    });
    return {
      sync,
      sent,
      resolveInFlight(ok = true) {
        inFlight?.resolve({ ok });
        inFlight = null;
      },
    };
  }

  it('窗口内多次请求只发一次，且发最新值', async () => {
    const camera = createOrbitCamera({ yawDeg: 0 });
    const { sync, sent } = harness();

    sync.request(camera.get());
    camera.orbit(10, 0);
    sync.request(camera.get());
    camera.orbit(10, 0);
    sync.request(camera.get());

    expect(sent).toHaveLength(0);

    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);

    expect(sent).toHaveLength(1);
    expect(sent[0]?.yaw).toBeCloseTo((20 * Math.PI) / 180, 9);
  });

  it('同值重复请求不发送', () => {
    const camera = createOrbitCamera();
    const { sync, sent } = harness();

    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);
    const once = sent.length;

    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);

    expect(sent).toHaveLength(once);
  });

  it('命令在途时不并发，回执后补发最新一次', async () => {
    const camera = createOrbitCamera({ yawDeg: 0 });
    const { sync, sent, resolveInFlight } = harness();

    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);
    expect(sent).toHaveLength(1);

    camera.orbit(30, 0);
    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);
    expect(sent).toHaveLength(1);

    resolveInFlight();
    await sync.flush();
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);

    expect(sent).toHaveLength(2);
    expect(sent[1]?.yaw).toBeCloseTo((30 * Math.PI) / 180, 9);
  });

  it('引擎未就绪时不发（禁用期丢期望值）', () => {
    const camera = createOrbitCamera();
    let ready = false;
    const { sync, sent } = harness(() => ready);

    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);
    expect(sent).toHaveLength(0);

    ready = true;
    camera.orbit(5, 0);
    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);
    expect(sent).toHaveLength(1);
  });

  it('dispose 后不再发送', () => {
    const camera = createOrbitCamera();
    const { sync, sent } = harness();

    sync.request(camera.get());
    sync.dispose();
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);

    expect(sent).toHaveLength(0);
  });

  it('引擎回执 ok=false（如 ERR-R5-002）不记为已下发：同一视角可再次请求重发', async () => {
    const camera = createOrbitCamera();
    const { sync, sent, resolveInFlight } = harness();

    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);
    expect(sent).toHaveLength(1);

    resolveInFlight(false);
    await sync.flush();

    // 同值再次请求：若失败被误记为已发送，这里会被同值去重挡住
    sync.request(camera.get());
    vi.advanceTimersByTime(EXPECTATION_MERGE_MS);

    expect(sent).toHaveLength(2);
    expect(sent[1]).toEqual(sent[0]);
  });
});
