/**
 * 前端常量真源：刷新率 / 画质档位 / 相机默认 / WebGL 构建入口 / 稳定错误码。
 *
 * 依据：M10 §4（画布、相机、像素比）、§5（刷新率）、§6（命令超时）、§10（加载与降级）。
 * 禁止在其它文件里重复写这些字面量。
 */

/** 引擎上行合并后的最大频率（M10 §5：≥50 ms 合并，上限 20 Hz）。 */
export const SNAPSHOT_MAX_HZ = 20;

/** 关节表 / 末端位姿面板刷新率（M10 §5，上限 30 Hz）。 */
export const PANEL_REFRESH_HZ = 10;

/** 时序图绘制上限（M10 §5）。 */
export const TELEMETRY_DRAW_HZ = 30;

/** 状态条刷新率（M10 §5）。 */
export const STATUS_BAR_HZ = 2;

/** 命令回执等待上限：超时提示「引擎无响应」（M10 §6）。 */
export const COMMAND_TIMEOUT_MS = 15_000;

/** WebGL 加载超时：提示可继续等待或重试，不禁用画布（M10 §10）。 */
export const LOAD_TIMEOUT_MS = 60_000;

/** 容器尺寸变化防抖（M10 §4）。 */
export const RESIZE_DEBOUNCE_MS = 100;

/** 幂等期望值合并窗口（M11 §2：≥50 ms 合并 + 同值去重）。 */
export const EXPECTATION_MERGE_MS = 50;

/**
 * 画布拾取的点击 / 拖拽判定阈值（px，M10 §4）。
 * 位移小于该值才算点击；超过视为轨道相机拖拽，不发 `interact.pick`。
 */
export const PICK_DRAG_THRESHOLD_PX = 4;

/** 告警列表上界（M10 §2：最多 200 条）。 */
export const ALERT_BUFFER_MAX = 200;

/** 像素比上限：超过 2 无收益且显著增加填充率（M10 §4）。 */
export const MAX_PIXEL_RATIO = 2;

/**
 * 相机默认视角（M10 §4：yaw/pitch/distance/target 由前端计算）。
 * 角度用 deg、长度用 m —— 与 AR-11「引擎内部 rad/m，导出边界转 deg/mm」一致。
 *
 * 与引擎 `Assets/Scripts/App/Camera/OrbitCameraModel.Default` 逐字段一致（W5/W9 约定）：
 * `pitchDeg` 为俯角，负值表示相机位于目标上方；`yawDeg = 0` 时相机在目标 +X 侧。
 */
export const CAMERA_DEFAULT = {
  yawDeg: 45,
  pitchDeg: -20,
  distanceM: 2.5,
  targetM: [0, 0, 0.8],
} as const;

/**
 * 轨道相机限位（M10 §4：镜头不做翻转、不过度拉近/拉远）。
 * 与引擎 `OrbitCameraLimits`（±89°、0.2–10 m）一致；两端都夹值，页面先夹避免下发抖动。
 */
export const CAMERA_LIMITS = {
  /** 俯仰上限：±89°，避免万向锁与画面翻转。 */
  maxPitchDeg: 89,
  minDistanceM: 0.2,
  maxDistanceM: 10,
} as const;

/** 画质档位：像素比与阴影开关，供设置面板与 loader 取用。 */
export const QUALITY_TIERS = {
  low: { pixelRatioMax: 1, shadows: false },
  medium: { pixelRatioMax: 1.5, shadows: true },
  high: { pixelRatioMax: 2, shadows: true },
} as const;

/** 画质档位名。 */
export type QualityTier = keyof typeof QUALITY_TIERS;

/**
 * WebGL 构建入口（BuildTools/WebGL 产物，不入库）。
 * 路径集中于此处：构建命名一改，只改这里。
 */
export const UNITY_BUILD = {
  loaderUrl: 'assets/WebGL/Build.loader.js',
  config: {
    dataUrl: 'assets/WebGL/Build.data',
    frameworkUrl: 'assets/WebGL/Build.framework.js',
    codeUrl: 'assets/WebGL/Build.wasm',
    // 构建产物把 StreamingAssets 放在 assets/WebGL/StreamingAssets（与 loader 同目录）。
    streamingAssetsUrl: 'assets/WebGL/StreamingAssets',
  },
} as const;

/** 页面侧 buildId，随 `bridge.hello` 上报（M11 §3）。 */
export const WEB_BUILD_ID = 'web@0.1.0';

/** 页面声明支持的通道能力，随 `bridge.hello` 上报。 */
export const WEB_CAPABILITIES = [
  'sim.pause',
  'sim.resume',
  'sim.step',
  'sim.reset',
  'sim.timeScale',
  'camera.set',
  'focus.object',
  'jog.start',
  'jog.stop',
  'program.play',
  'program.pause',
  'program.stop',
  'scenario.load',
  'telemetry.export',
  'waypoint.record',
  'waypoint.rename',
  'waypoint.delete',
  'waypoint.move',
  'program.step',
  'interact.pick',
] as const;

/**
 * 页面侧稳定错误码（`CommandResult.code` 与 fatal 原因共用）。
 * 形如 `ERR-M11-00x` 的码由引擎/契约登记；这里是 Web 本地产生的降级原因。
 */
export const WEB_CODES = {
  webglUnavailable: 'webgl_unavailable',
  buildMissing: 'build_missing',
  unityInitFailed: 'unity_init_failed',
  loadTimeout: 'load_timeout',
  engineUnresponsive: 'engine_unresponsive',
  bridgeNotReady: 'bridge_not_ready',
  invalidCommand: 'invalid_command',
  unsupportedResultType: 'unsupported_result_type',
  sessionDisposed: 'session_disposed',
  invalidEnvelope: 'invalid_envelope',
  unknownType: 'unknown_type',
} as const;

/** 页面侧错误码取值。 */
export type WebCode = (typeof WEB_CODES)[keyof typeof WEB_CODES];

/**
 * 遥测导出请求列（M08 §5.3 表头，共 30 列，顺序固定）。
 * 引擎负责序列化与格式化；页面只声明要哪些列，并把分块拼成 Blob 下载。
 */
export const TELEMETRY_EXPORT_COLUMNS = [
  'time_s',
  'frame_index',
  'robot_id',
  'joint_1_deg',
  'joint_2_deg',
  'joint_3_deg',
  'joint_4_deg',
  'joint_5_deg',
  'joint_6_deg',
  'joint_vel_1_deg_s',
  'joint_vel_2_deg_s',
  'joint_vel_3_deg_s',
  'joint_vel_4_deg_s',
  'joint_vel_5_deg_s',
  'joint_vel_6_deg_s',
  'joint_torque_1_nm',
  'joint_torque_2_nm',
  'joint_torque_3_nm',
  'joint_torque_4_nm',
  'joint_torque_5_nm',
  'joint_torque_6_nm',
  'tcp_x_mm',
  'tcp_y_mm',
  'tcp_z_mm',
  'tcp_rx_deg',
  'tcp_ry_deg',
  'tcp_rz_deg',
  'cycle_time_s',
  'cycle_id',
  'flags',
] as const;

/** 遥测导出格式（M08 §5.1 / M11 §3）。 */
export const TELEMETRY_EXPORT_FORMAT = 'csv';

/** 分块装配上限：超过即判失败，避免半截文件落盘。 */
export const TELEMETRY_EXPORT_TIMEOUT_MS = 60_000;

/**
 * fatal 原因码别名（向后兼容 `unity/loader.ts` 的引用）。
 * 与 `WEB_CODES` 同源，避免同一语义出现两套字面量。
 */
export const FATAL_CODES = {
  webglUnavailable: WEB_CODES.webglUnavailable,
  buildMissing: WEB_CODES.buildMissing,
  unityInitFailed: WEB_CODES.unityInitFailed,
  loadTimeout: WEB_CODES.loadTimeout,
} as const;

/**
 * WebGL 产物路径（扁平结构，`unity/loader.ts` 直接取 dataUrl/frameworkUrl/codeUrl）。
 * 从 `UNITY_BUILD` 派生，保持单一字面量真源。
 */
export interface UnityBuildPaths {
  readonly loaderUrl: string;
  readonly dataUrl: string;
  readonly frameworkUrl: string;
  readonly codeUrl: string;
  readonly streamingAssetsUrl?: string;
}

/** WebGL 产物路径别名（扁平化，供 loader 直接解构）。 */
export const UNITY_BUILD_PATHS: UnityBuildPaths = {
  loaderUrl: UNITY_BUILD.loaderUrl,
  dataUrl: UNITY_BUILD.config.dataUrl,
  frameworkUrl: UNITY_BUILD.config.frameworkUrl,
  codeUrl: UNITY_BUILD.config.codeUrl,
  streamingAssetsUrl: UNITY_BUILD.config.streamingAssetsUrl,
};
