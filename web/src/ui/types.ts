/**
 * 视图层对外的最小结构化类型（M10 §2 / §12）。
 *
 * 只描述「视图需要的字段」，不 import `stores/state.ts`，以免视图与状态实现互相
 * 绑死；`stores/state.ts` 的 `SessionState` / `StateSnapshot` 只要字段形状一致即可
 * 直接传入（TypeScript 结构化类型）。字段命名与 `contracts/bridge.json` 的
 * `state.snapshot` payload 完全一致：jointsDeg / velocities / torques / tcp /
 * bridge。
 */

/**
 * 视图状态（M10 §10 + 阶段 R：idle → loading（产物）→ booting（引擎启动链）→ ready / fatal；
 * 其余为降级分支展示态）。业务视图只关心是否 `ready`，booting 与 loading 同样禁用命令。
 */
export type ViewStatus = 'idle' | 'loading' | 'booting' | 'ready' | 'fatal';

/** 面板附加呈现态：断桥、滞回、降级、只读（不改变命令能力，只改视觉与文案）。 */
export type PanelTone = 'normal' | 'offline' | 'stale' | 'degraded' | 'locked';

/** 末端位姿快照（`TcpSnapshot`）。 */
export interface TcpSnapshotLike {
  readonly xMm: number;
  readonly yMm: number;
  readonly zMm: number;
  readonly rxDeg: number;
  readonly ryDeg: number;
  readonly rzDeg: number;
  readonly toolName: string;
}

/** 机器人快照（`RobotSnapshot`）。数组长度应为 6（J1–J6）。 */
export interface RobotSnapshotLike {
  readonly robotId: number;
  readonly jointsDeg: readonly number[];
  readonly velocities: readonly number[];
  readonly torques: readonly number[];
  readonly tcp: TcpSnapshotLike;
}

/** 桥统计（`BridgeStats`）：sent / dropped / malformed / unknown / unattached。 */
export interface BridgeStatsLike {
  readonly sent: number;
  readonly dropped: number;
  readonly malformed: number;
  readonly unknown: number;
  readonly unattached: number;
}

/** 引擎状态快照（`state.snapshot` payload）。 */
export interface StateSnapshotLike {
  readonly phase: string;
  readonly frameIndex: number;
  readonly simTime: number;
  readonly paused: boolean;
  readonly timeScale: number;
  readonly lastSubSteps: number;
  readonly droppedFrames: number;
  readonly robot: RobotSnapshotLike;
  readonly bridge: BridgeStatsLike;
}

/** 命令回执（`command.result` payload）。 */
export interface CommandResultLike {
  readonly id: string;
  readonly ok: boolean;
  readonly code: string;
  readonly message: string;
}

/**
 * 命令通道（`UnitySession.sendCommand` 的最小结构）。
 * 与 M10 §12 一致：`payload` 必填（无参命令传 `{}`），`timeoutMs` 可省（默认 15 s）。
 */
export interface CommandSender {
  sendCommand(type: string, payload: unknown, timeoutMs?: number): Promise<CommandResultLike>;
}

/** 视图唯一数据入口：由应用层（`app/`）在 store 订阅回调里批量下发。 */
export interface PanelState {
  readonly status: ViewStatus;
  /** 引擎上报的最新快照；未收到前为 undefined（禁止用 0 冒充）。 */
  readonly snapshot?: StateSnapshotLike;
  readonly bridge: BridgeStatsLike;
  readonly paused: boolean;
}

/** 点位（`waypoint.list` payload 的 items 元素）。 */
export interface WaypointItemLike {
  readonly id: number;
  readonly name: string;
  readonly jointsDeg: readonly number[];
}

/** 空桥统计常量，避免各视图各自构造。 */
export const EMPTY_BRIDGE: BridgeStatsLike = {
  sent: 0,
  dropped: 0,
  malformed: 0,
  unknown: 0,
  unattached: 0,
};

/** 关节数量：单臂 6 轴（AGENTS.md AR-11 J1–J6）。 */
export const JOINT_COUNT = 6;
