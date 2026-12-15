/**
 * 视图层汇出（B3：数据面板 / 控制栏 / 示教抽屉 / 启动三态）。
 *
 * 应用层（`app/`，web-core）只从这里装配，不直接 import 具体实现文件，
 * 以便后续按 M10 §3 调整布局时改动集中在一处。
 */
export { createJointTable, DEFAULT_JOINT_REFRESH_HZ } from './jointTable';
export type { JointTableOptions, JointTableView, JointLimits } from './jointTable';

export { createTcpPose, tcpNameOf, DEFAULT_POSE_REFRESH_HZ } from './tcpPose';
export type { TcpPoseOptions, TcpPoseView } from './tcpPose';

export { createTelemetryChart, CHART_WINDOW_SEC, CHART_MAX_DRAW_HZ } from './telemetryChart';
export type { TelemetryChartOptions, TelemetryChartView } from './telemetryChart';

export { createControlBar, COMMAND_TIMEOUT_MS } from './controlBar';
export type {
  ControlBarOptions,
  ControlBarView,
  ControlResult,
  SimCommand,
  ExportOptions,
  ExportResult,
} from './controlBar';

export {
  createTeachDrawer,
  SPEED_TIERS,
  DEFAULT_SPEED_TIER,
  JOG_TIMEOUT_MS,
  TEACH_SHORTCUT_HINT,
} from './teachDrawer';
export type {
  TeachDrawerOptions,
  TeachDrawerView,
  JogFrame,
  ProgramState,
} from './teachDrawer';

export { createBootScreen } from './bootScreen';
export type { BootScreenOptions, BootScreenView, BootScreenInput, FatalDetail } from './bootScreen';

/* B4（web-alerts）视图：样式由 src/styles/components.css 提供，统一从本 barrel 装配 */
export {
  createAlertsView,
  ALERTS_FLOAT_POSITION,
  ALERTS_ROOT_CLASS,
  DEDUPE_WINDOW_MS,
  MAX_ALERTS,
  INFO_TTL_MS,
  FOCUS_TIMEOUT_MS,
  classifySeverity,
  dedupeAlerts,
} from './alerts';
export type {
  AlertsView,
  AlertsViewOptions,
  AlertsBridge,
  AlertEntry,
  AlertSeverity,
  FocusState,
} from './alerts';

export {
  createScenarioView,
  SCENARIOS,
  SCENARIOS_FLOAT_POSITION,
  SCENARIOS_ROOT_CLASS,
  SCENARIO_LOAD_TIMEOUT_MS,
  initialScenarioBoard,
  canLoadScenario,
  clearScenarioLoaded,
} from './scenarios';
export type {
  ScenarioView,
  ScenarioViewOptions,
  ScenarioBridge,
  ScenarioDefinition,
  ScenarioId,
  ScenarioBoard,
  ScenarioPhase,
} from './scenarios';
