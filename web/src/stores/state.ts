/**
 * SessionStore：单一可变状态 + 订阅（M10 §2）。禁止双向绑定库。
 *
 * 纪律：
 * - `set` 只做**浅合并**，返回的 state 是新对象；订阅者在 `set` 之后同步收到一次通知。
 * - 同值补丁不通知（避免视图无意义重绘）。
 * - 这里只放**状态**，不放渲染与业务规则；乐观更新由视图层禁止，回执以引擎为准。
 */
import { ALERT_BUFFER_MAX } from '../config/app';

/**
 * 页面阶段（M10 §10 + 阶段 R 引擎外壳）：
 * `idle → loading（WebGL 产物下载）→ booting（引擎实例已创建，0_Setup 启动链运行中：
 * Addressables 资产 / StreamingAssets 配置 / 初始工况）→ ready（唯一判据 boot.ready）/ fatal`。
 */
export type SessionStatus = 'idle' | 'loading' | 'booting' | 'ready' | 'fatal';

/**
 * 引擎侧当前生效的工况上下文（来自 `scenario.loaded` 事实）。
 * `robotId` 是引擎机器人实例 id（契约 int），限位表的新旧判定以它为准。
 */
export interface ScenarioContext {
  readonly scenarioId: string | null;
  readonly robotId: number | null;
}

/** 初始工况上下文：尚未收到合法 `scenario.loaded`。 */
export const EMPTY_SCENARIO_CONTEXT: ScenarioContext = {
  scenarioId: null,
  robotId: null,
};

/**
 * 桥链路状态（M10 §10 降级分支的**状态位**，渲染由视图层负责）：
 * - `unattached`：页面宿主 `window.__roboBridge` 缺失（M11 §5 pageHostMissing）
 * - `waiting`：宿主已就绪，等 `boot.ready`
 * - `ready`：引擎已就绪
 * - `lost`：命令超时或断链，提示"引擎无响应"，保留最后快照并标"停更"
 */
export type LinkStatus = 'unattached' | 'waiting' | 'ready' | 'lost';

/** 桥统计（`state.snapshot.bridge`，M11 §5 BridgeStats）。 */
export interface BridgeStats {
  readonly sent: number;
  readonly dropped: number;
  readonly malformed: number;
  readonly unknown: number;
  readonly unattached: number;
}

/** 末端位姿（`TcpSnapshot`）：位置 mm、角度 deg、TCP 名。 */
export interface TcpSnapshot {
  readonly xMm: number;
  readonly yMm: number;
  readonly zMm: number;
  readonly rxDeg: number;
  readonly ryDeg: number;
  readonly rzDeg: number;
  readonly toolName: string;
}

/** 机器人快照（`RobotSnapshot`）：关节顺序 J1–J6。 */
export interface RobotSnapshot {
  readonly robotId: number;
  readonly jointsDeg: readonly number[];
  readonly velocities: readonly number[];
  readonly torques: readonly number[];
  readonly tcp: TcpSnapshot;
}

/** 引擎状态快照（`state.snapshot` payload，M11 §3）。 */
export interface StateSnapshot {
  readonly phase: string;
  readonly frameIndex: number;
  readonly simTime: number;
  readonly paused: boolean;
  readonly timeScale: number;
  readonly lastSubSteps: number;
  readonly droppedFrames: number;
  readonly robot: RobotSnapshot;
  readonly bridge: BridgeStats;
}

/**
 * 告警条目（契约 `types.AlertEntry`）：去重与 2 s 计数由告警视图（B4）负责，
 * 本层只保证列表有界（M10 §2）。
 */
export interface AlertEntry {
  readonly code: string;
  readonly severity: string;
  readonly objectId?: string;
  readonly message: string;
  readonly count: number;
}

/** fatal 原因（M10 §10：原因 + 重试）。 */
export interface FatalState {
  readonly code: string;
  /** 技术细节（可省；`title` + `bullets` 面向用户，M10 §10）。 */
  readonly message?: string;
  readonly detail?: string;
  /** 面向用户的简短标题（fatal 遮罩主标题，M10 §10）。 */
  readonly title?: string;
  /** 逐条排查项（WebGL 要求、缺失产物路径等，M10 §10 不白屏）。 */
  readonly bullets?: readonly string[];
}

/** 全局会话状态（M10 §2，含降级分支所需的状态位）。 */
export interface SessionState {
  /** 页面阶段。 */
  readonly status: SessionStatus;
  /** WebGL 加载进度 0..1。 */
  readonly progress: number;
  /** 引擎最新快照；未收到前为 undefined（禁止用 0 冒充）。 */
  readonly snapshot?: StateSnapshot;
  /** 告警列表，有界（最多 200 条）。 */
  readonly alerts: readonly AlertEntry[];
  /** 桥统计。 */
  readonly bridge: BridgeStats;
  /** 引擎是否暂停（来自快照，禁止本地乐观更新）。 */
  readonly paused: boolean;
  /** 时间缩放（来自快照；交互快进 0.25–8×，实际倍率以快照为准）。 */
  readonly timeScale: number;
  /** 桥链路状态。 */
  readonly link: LinkStatus;
  /** 快照是否停更（桥断开后保留最后快照并标注）。 */
  readonly stale: boolean;
  /** fatal 原因；非 fatal 为 null。 */
  readonly fatal: FatalState | null;
  /** 加载超时（>60 s）：允许继续等待或重试，不禁用画布（M10 §10）。 */
  readonly loadingTimedOut: boolean;
  /** 当前生效的工况上下文（`scenario.loaded` 事实，供限位判定与后续视图使用）。 */
  readonly scenario: ScenarioContext;
}

/** 单一状态源（M10 §2）。 */
export interface SessionStore {
  /** 读取当前状态（同一引用直到下一次 `set`）。 */
  readonly get: () => SessionState;
  /** 浅合并补丁；有值变化才通知订阅者。 */
  set(patch: Partial<SessionState>): void;
  /** 订阅状态变化，返回取消订阅函数；不立即回调。 */
  subscribe(fn: (state: SessionState) => void): () => void;
  /** 追加一条告警，超过上界丢弃最旧条目。 */
  pushAlert(entry: AlertEntry): void;
}

/** 空桥统计。 */
export const EMPTY_BRIDGE_STATS: BridgeStats = {
  sent: 0,
  dropped: 0,
  malformed: 0,
  unknown: 0,
  unattached: 0,
};

/** 初始状态（M10 §10 起点：idle）。 */
export function createInitialState(): SessionState {
  return {
    status: 'idle',
    progress: 0,
    alerts: [],
    bridge: EMPTY_BRIDGE_STATS,
    paused: false,
    timeScale: 1,
    link: 'unattached',
    stale: false,
    fatal: null,
    loadingTimedOut: false,
    scenario: EMPTY_SCENARIO_CONTEXT,
  };
}

/** 创建状态源；`initial` 仅供测试注入起点。 */
export function createSessionStore(initial: Partial<SessionState> = {}): SessionStore {
  let state: SessionState = { ...createInitialState(), ...initial };
  const listeners = new Set<(state: SessionState) => void>();

  return {
    get: () => state,

    set(patch: Partial<SessionState>): void {
      let changed = false;
      for (const key of Object.keys(patch) as (keyof SessionState)[]) {
        const nextValue = patch[key];
        if (nextValue === undefined) {
          continue;
        }
        if (!Object.is(state[key], nextValue)) {
          changed = true;
          break;
        }
      }
      if (!changed) {
        return;
      }
      state = { ...state, ...patch };
      for (const listener of [...listeners]) {
        listener(state);
      }
    },

    subscribe(fn: (state: SessionState) => void): () => void {
      listeners.add(fn);
      return () => {
        listeners.delete(fn);
      };
    },

    pushAlert(entry: AlertEntry): void {
      const next = [...state.alerts, entry];
      if (next.length > ALERT_BUFFER_MAX) {
        next.splice(0, next.length - ALERT_BUFFER_MAX);
      }
      state = { ...state, alerts: next };
      for (const listener of [...listeners]) {
        listener(state);
      }
    },
  };
}
