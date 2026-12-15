/**
 * 应用装配（M10 §2 `src/main.ts ← app/`）。
 *
 * 只做三件事：
 * 1. 建立 DOM 外壳：三维舞台 `<canvas>` + 浮层根（业务面板全部在 Web，AR-15）；
 * 2. 创建唯一 `SessionStore` 与 `UnitySession`，把状态扇出到视图（单一数据流）；
 * 3. 接 WebGL 加载器的进度 / fatal / 失焦自动暂停，并做统一收尾（`dispose`）。
 *
 * 视图一律从 `views/index.ts` 汇出取用，不直接 import 具体实现文件。
 */
import type { FloatPosition } from '../ui/floatPanel';
import { createFloatPanel } from '../ui/floatPanel';
import { h } from '../ui/dom';
import type { WaypointItemLike } from '../ui/types';
import { createSessionStore } from '../stores/state';
import type { SessionState } from '../stores/state';
import { createUnitySession } from '../unity/session';
import { installBridgeHost } from '../unity/pageHost';
import { createUnityLoader } from '../unity/loader';
import { TELEMETRY_EXPORT_COLUMNS, TELEMETRY_EXPORT_FORMAT, COMMAND_TIMEOUT_MS } from '../config/app';
import { createTelemetryExporter } from './telemetryExport';
import { bindCameraControls, createCameraSync, createOrbitCamera } from './camera';
import { bindPicking } from './picking';
import {
  applyRobotLimits,
  clearJointLimits,
  createJointLimitsHolder,
  readRobotLimits,
  readScenarioRobotId,
} from './robotLimits';
import {
  DEFAULT_JOINT_REFRESH_HZ,
  DEFAULT_POSE_REFRESH_HZ,
  CHART_MAX_DRAW_HZ,
  createAlertsView,
  createBootScreen,
  createControlBar,
  createJointTable,
  createScenarioView,
  createTeachDrawer,
  createTelemetryChart,
  createTcpPose,
} from '../views/index';

/** 应用句柄。 */
export interface AppHandle {
  /** 释放视图、桥会话与引擎实例。 */
  dispose(): void;
}

/* ---------------------------------------------------------------------------
 * 1. 载荷读取（只做结构校验，非法即忽略，不抛）
 * ------------------------------------------------------------------------- */

/**
 * 读取 `waypoint.list` 的 `items`。
 *
 * @param payload 载荷
 * @returns 合法点位数组或 null
 */
function readWaypointItems(payload: unknown): readonly WaypointItemLike[] | null {
  if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
    return null;
  }
  const items = (payload as Record<string, unknown>)['items'];
  if (!Array.isArray(items)) {
    return null;
  }
  const out: WaypointItemLike[] = [];
  for (const item of items) {
    if (typeof item !== 'object' || item === null || Array.isArray(item)) {
      continue;
    }
    const record = item as Record<string, unknown>;
    const id = record['id'];
    const name = record['name'];
    const jointsDeg = record['jointsDeg'];
    if (typeof id !== 'number' || typeof name !== 'string' || !Array.isArray(jointsDeg)) {
      continue;
    }
    const joints: number[] = [];
    for (const value of jointsDeg) {
      if (typeof value !== 'number' || !Number.isFinite(value)) {
        joints.length = 0;
        break;
      }
      joints.push(value);
    }
    if (joints.length === 0) {
      continue;
    }
    out.push({ id, name, jointsDeg: joints });
  }
  return out;
}

/**
 * 把视图根节点套进玻璃浮层（视图只产内容，定位由外壳负责）。
 *
 * @param position 浮层定位修饰符
 * @param title 浮层标题
 * @param content 视图根节点
 * @returns 浮层元素
 */
function wrapInPanel(position: FloatPosition, title: string, content: HTMLElement): HTMLElement {
  const panel = createFloatPanel({ title, position, badge: 'web', tone: 'brand' });
  panel.body.appendChild(content);
  return panel.el;
}

/* ---------------------------------------------------------------------------
 * 2. 装配
 * ------------------------------------------------------------------------- */

/**
 * 装配整个页面。
 *
 * @param root `#app` 根节点
 * @returns 应用句柄
 */
export function bootstrapApp(root: HTMLElement): AppHandle {
  const cleanups: (() => void)[] = [];
  const store = createSessionStore();
  const session = createUnitySession({ store });
  // M11 §1/§5：页面宿主必须在引擎场景 Start 之前存在（WebGL 侧 BridgeBehaviour 会自检
  // RoboBridgeHasHost），故在 loader.load() 前安装并绑定 receive；实例由 attachInstance 回传。
  installBridgeHost();
  void session.start();

  /* ---------- 2.1 舞台与浮层根 ---------- */
  const canvas = h('canvas', {
    class: 'stage__canvas',
    // Unity WebGL loader requires the canvas to carry a CSS id ("Module[\"canvas\"] must
    // have a CSS ID associated with it!"); without it the runtime never reaches boot.ready.
    attrs: { id: 'unity-canvas', 'aria-label': '三维仿真画布（引擎渲染）' },
  });
  const hudTime = h('span', { text: 't = 0.000 s' });
  const hudFrame = h('span', { text: 'frame 0' });
  const hud = h('div', { class: 'stage-hud' }, [hudTime, h('span', { text: '·' }), hudFrame]);
  const overlay = h('div', { class: 'overlay-root' });
  const stage = h('div', { class: 'stage' }, [
    h('div', { class: 'stage__backdrop' }),
    canvas,
    hud,
    overlay,
  ]);

  /* ---------- 2.2 视图 ---------- */
  const telemetryChart = createTelemetryChart({ drawHz: CHART_MAX_DRAW_HZ });
  // 限位来自 `robot.limits` 事实（#87），而 `JointTableOptions.limits` 是只读初值：
  // `paint()` 只读 `options.limits`（创建时的对象引用），所以必须**原地改写该对象的字段**；
  // 不能把「外层 ref 的 limits 属性」指向新对象——那样 paint 永远读初始 `undefined`，
  // UI 恒为 `—` 且无任何报错（会被误判成「引擎还没推」）。
  const liveLimits = createJointLimitsHolder();
  const jointTable = createJointTable({
    limits: liveLimits,
    refreshHz: DEFAULT_JOINT_REFRESH_HZ,
    onActiveJoint: (index) => {
      telemetryChart.setActiveJoint(index);
    },
  });
  const tcpPose = createTcpPose({ refreshHz: DEFAULT_POSE_REFRESH_HZ });
  // 导出：按钮只等 telemetry.export 的 command.result；数据本体由 telemetry.data
  // 分块事实流到应用层，累积齐后拼 Blob 下载（M11 §3 / AR-13）。
  const telemetryExporter = createTelemetryExporter({
    session,
    onError: (error) => {
      console.warn(`[M10] 遥测导出失败：code=${error.code} · ${error.message}`);
    },
    onDownload: (fileName, byteLength) => {
      console.info(`[M10] 遥测已下载：${fileName}（${byteLength} 字节）`);
    },
  });
  const controlBar = createControlBar({
    session,
    export: { columns: TELEMETRY_EXPORT_COLUMNS, format: TELEMETRY_EXPORT_FORMAT },
    onExport: (result) => {
      if (!result.ok) {
        console.warn(`[M10] telemetry.export 未受理：code=${result.code} · ${result.message}`);
      }
    },
  });
  const teachDrawer = createTeachDrawer({ session });
  const alerts = createAlertsView({
    bridge: session,
    onFatal: (entry) => {
      store.set({
        status: 'fatal',
        fatal: {
          code: entry.code,
          title: entry.message,
          bullets: ['引擎上报 fatal 级告警', `code=${entry.code}`, '按提示处理后重新加载页面'],
        },
      });
    },
  });
  const scenarios = createScenarioView({
    bridge: session,
    isBlocked: () => !session.ready,
    onLoaded: (definition, robotId) => {
      // 切换工况后旧遥测不再属于该工况：清空最后快照，等引擎重新上报
      store.set({ snapshot: undefined });
      hudFrame.textContent = `${definition.displayName}${robotId === null ? '' : ` · ${robotId}`}`;
    },
  });
  const boot = createBootScreen({
    onRetry: () => {
      window.location.reload();
    },
    onEnter: () => {
      boot.hide();
    },
  });

  overlay.appendChild(jointTable.el);
  overlay.appendChild(tcpPose.el);
  overlay.appendChild(telemetryChart.el);
  // 告警浮层叠在时序图（float--tr2）下方，避免两者完全重合
  const alertsPanel = wrapInPanel('tr2', '告警中心', alerts.root);
  alertsPanel.style.setProperty(
    'top',
    'calc(var(--topbar-h) + var(--sp-4) + var(--float-h-md) + var(--sp-4) + var(--float-h-sm) + var(--sp-4))',
  );
  overlay.appendChild(alertsPanel);
  overlay.appendChild(controlBar.el);
  overlay.appendChild(teachDrawer.el);
  overlay.appendChild(wrapInPanel('wide', '工况入口', scenarios.root));
  overlay.appendChild(
    h('div', { class: 'viewport-hint' }, [
      h('span', { text: '建议 ≥1280×720 使用（功能仍可用）' }),
    ]),
  );

  root.replaceChildren(stage, boot.el);

  /* ---------- 2.3 单一数据流：状态 → 全部面板 ---------- */
  const paint = (state: SessionState): void => {
    jointTable.setState(state);
    tcpPose.setState(state);
    telemetryChart.setState(state);
    controlBar.setState(state);
    teachDrawer.setState(state);
    boot.setState({
      status: state.status,
      progress: state.progress,
      fatal:
        state.fatal === null
          ? undefined
          : {
              title: state.fatal.title ?? state.fatal.code,
              bullets: state.fatal.bullets ?? (state.fatal.message ? [state.fatal.message] : []),
            },
    });

    const snapshot = state.snapshot;
    hudTime.textContent = snapshot === undefined ? 't = —' : `t = ${snapshot.simTime.toFixed(3)} s`;
    const parts: string[] = snapshot === undefined
      ? ['frame —']
      : [`frame ${snapshot.frameIndex}`, snapshot.phase];
    if (state.stale) {
      parts.push('停更');
    }
    hudFrame.textContent = parts.join(' · ');
  };

  cleanups.push(store.subscribe(paint));

  /* ---------- 2.4 事实消息 → 视图 ---------- */
  // 先挂视图自身的摄入（attach），再挂状态镜像：保证镜像读到的是已合并的列表
  cleanups.push(alerts.attach());
  cleanups.push(
    session.on('alert.raise', () => {
      // 告警条目由视图自身 attach() 摄入；这里只镜像契约字段进状态源（有界缓冲）
      store.set({
        alerts: alerts.entries.map((entry) => ({
          code: entry.code,
          severity: entry.severity,
          objectId: entry.objectId ?? undefined,
          message: entry.message,
          count: entry.count,
        })),
      });
    }),
  );
  cleanups.push(
    session.on('waypoint.list', (payload) => {
      const items = readWaypointItems(payload);
      if (items !== null) {
        teachDrawer.setWaypoints(items);
      }
    }),
  );
  cleanups.push(scenarios.attach());
  cleanups.push(jointTable.bindShortcuts());
  // telemetry.data 分块 → 装配 → Blob 下载（controlBar 只负责发 telemetry.export）
  cleanups.push(telemetryExporter.attach());

  /* ---------- 2.4a 机型限位（`robot.limits`，#87 / Q-25） ---------- */
  // 换机型：先记目标机型 id 并清空旧表（切换期间宁可全 `—`，不显示上一台限位），
  // 等新表到达；`robotId` 不匹配的迟到表直接丢弃（比显示错机型安全）。
  let activeRobotId: number | null = null;
  cleanups.push(
    session.on('scenario.loaded', (payload) => {
      const nextRobotId = readScenarioRobotId(payload);
      if (nextRobotId === null) {
        // 载荷不合法：既不更新判定基线，也不清表（否则可能与「引擎不重推」叠加成永久空白）
        return;
      }
      activeRobotId = nextRobotId;
      clearJointLimits(liveLimits);
    }),
  );
  cleanups.push(
    session.on('robot.limits', (payload) => {
      const limits = readRobotLimits(payload);
      if (limits === null) {
        return;
      }
      if (activeRobotId !== null && limits.robotId !== activeRobotId) {
        console.warn(
          `[robot.limits] 丢弃迟到旧表：payload.robotId=${limits.robotId} · 当前=${activeRobotId}`,
        );
        return;
      }
      applyRobotLimits(liveLimits, limits);
    }),
  );

  /* ---------- 2.4b 轨道相机（M10 §4：视角在前端计算，经 camera.set 下发） ---------- */
  const camera = createOrbitCamera();
  const cameraSync = createCameraSync({
    canSend: () => session.ready,
    send: async (payload) => {
      try {
        const result = await session.sendCommand('camera.set', payload);
        return { ok: result.ok };
      } catch {
        return { ok: false };
      }
    },
  });
  cleanups.push(bindCameraControls({ canvas, camera, sync: cameraSync }));
  // 引擎就绪后先同步一次默认视角，避免首次交互前画面与前端状态不一致
  cleanups.push(
    session.on('boot.ready', () => {
      cameraSync.request(camera.get());
    }),
  );

  /* ---------- 2.4c 画布拾取（M10 §4：点击 → interact.pick → interact.picked） ---------- */
  // 选中态来源唯一：引擎回报的 `interact.picked`；未命中（objectId 为空）即清空。
  let pickedObjectId: string | null = null;
  const picking = bindPicking({
    canvas,
    session,
    canSend: () => session.ready,
    onPicked: (objectId) => {
      if (objectId === null) {
        if (pickedObjectId !== null) {
          console.info(`[M10] 拾取未命中：清空选择 ${pickedObjectId}`);
        }
        pickedObjectId = null;
        return;
      }
      pickedObjectId = objectId;
      // 命中 → 复用已有 focus 链路让相机/高亮定位（事实回报走 focus.done）
      void session
        .sendCommand('focus.object', { objectId }, COMMAND_TIMEOUT_MS)
        .then((result) => {
          if (!result.ok) {
            console.warn(`[M10] focus.object 未受理：code=${result.code} · ${result.message}`);
          }
        })
        .catch((error: unknown) => {
          console.warn('[M10] focus.object 无回执（拾取高亮可能未生效）', error);
        });
    },
    onError: (code, message) => {
      console.warn(`[M10] interact.pick 失败：code=${code} · ${message}`);
    },
  });
  cleanups.push(picking.dispose);

  /* ---------- 2.5 引擎加载（失败走 fatal，不留加载遮罩） ---------- */
  const loader = createUnityLoader({
    canvas,
    onProgress: (progress) => {
      store.set({ progress });
    },
    onReady: (instance) => {
      // 桥宿主拿到 SendMessage 目标；就绪仍只认 boot.ready（M11 §3）
      session.attachInstance(instance);
    },
    onTimeout: () => {
      store.set({ loadingTimedOut: true });
    },
    onFatal: (fatal) => {
      store.set({ status: 'fatal', fatal, link: 'lost' });
    },
    onAutoPause: () => {
      // 失焦 / 标签页隐藏：自动暂停，避免后台大量补帧（M10 §4）
      void session.sendCommand('sim.pause', {}).catch(() => {
        // 未就绪或已断开：静默（不允许因暂停失败打断主循环）
      });
    },
  });

  // M10 §10：进入加载态（idle → loading → ready）；ready 只认 boot.ready。
  store.set({ status: 'loading', progress: 0, loadingTimedOut: false });

  // 宿主已在加载前安装并绑定（见上），引擎实例创建后仅回传 SendMessage 目标并握手。
  void loader.load();

  paint(store.get());

  /* ---------- 2.6 收尾 ---------- */
  return {
    dispose(): void {
      for (const cleanup of cleanups.splice(0).reverse()) {
        cleanup();
      }
      loader.dispose();
      telemetryExporter.dispose();
      cameraSync.dispose();
      session.dispose();
      scenarios.dispose();
      alerts.dispose();
      teachDrawer.destroy();
      controlBar.destroy();
      telemetryChart.destroy();
      tcpPose.destroy();
      jointTable.destroy();
      stage.remove();
      boot.el.remove();
    },
  };
}
