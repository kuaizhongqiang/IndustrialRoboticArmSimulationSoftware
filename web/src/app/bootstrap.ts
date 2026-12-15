/**
 * 应用装配根（M10 §2 `src/main.ts ← app/`；阶段 R / W9 按新边界梳理）。
 *
 * 只做装配与扇出：
 * 1. 建立 DOM 外壳（`app/stage.ts`：三维舞台 canvas + 浮层根，业务面板全部在 Web，AR-15）；
 * 2. 创建唯一 `SessionStore` 与 `UnitySession`，把状态扇出到视图（单一数据流）；
 * 3. 经 `app/engineBoot.ts` 接 WebGL 加载器的进度 / 启动链 / fatal / 失焦自动暂停；
 * 4. 经 `app/sessionContext.ts` 把引擎事实（`scenario.loaded` / `robot.limits`）收敛为
 *    「工况上下文 → 关节限位」的唯一应用规则；相机经 `app/camera.ts` 下发轨道意图；
 * 5. 统一收尾（`dispose`）。
 *
 * 阶段 R 之后的引擎外壳是 `0_Setup → 1_MainContent` + `GlobalXxxMgr`；页面不依赖旧
 * `SimulationBootstrap` 的推送时序：`boot.ready` 是唯一就绪判据（此前可能先收到引擎
 * 事实，也可能先收到实例创建回调），`scenario.loaded` 是工况生效的唯一判据，
 * `robot.limits` 以 `scenario.loaded.robotId` 判新旧。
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
import { createJointLimitsHolder } from './robotLimits';
import { createSessionContext } from './sessionContext';
import { createEngineBoot, startEngineBoot } from './engineBoot';
import { createStage } from './stage';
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
  const stage = createStage();
  const { canvas, overlay } = stage;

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
      stage.setHudFrame(`${definition.displayName}${robotId === null ? '' : ` · ${robotId}`}`);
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

  root.replaceChildren(stage.el, boot.el);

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
    const timeText = snapshot === undefined ? 't = —' : `t = ${snapshot.simTime.toFixed(3)} s`;
    const parts: string[] = snapshot === undefined
      ? ['frame —']
      : [`frame ${snapshot.frameIndex}`, snapshot.phase];
    if (state.stale) {
      parts.push('停更');
    }
    stage.setHud(timeText, parts.join(' · '));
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

  /* ---------- 2.4a 引擎上下文：scenario.loaded / robot.limits → 工况 + 机型限位 ---------- */
  // 顺序无关：`robot.limits` 先到（启动链 boot.ready 后立即补发）先在基线建立前应用，
  // `scenario.loaded` 到达后清表并由引擎补发的新表重填；换机型时旧表按 robotId 丢弃。
  const sessionContext = createSessionContext({ session, store, limits: liveLimits });
  cleanups.push(sessionContext.dispose);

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

  /* ---------- 2.5 引擎加载与启动链（失败走 fatal，不留加载遮罩） ---------- */
  // 状态映射：loading（产物进度）→ booting（实例已创建，0_Setup/AA/初始工况运行中）
  // → ready（唯一判据 boot.ready，由 UnitySession 收到事实后置位）。
  const engineBoot = createEngineBoot({
    store,
    onInstance: (instance) => {
      // 桥宿主拿到 SendMessage 目标
      session.attachInstance(instance);
    },
    onAutoPause: () => {
      // 失焦 / 标签页隐藏：自动暂停，避免后台大量补帧（M10 §4）
      void session.sendCommand('sim.pause', {}).catch(() => {
        // 未就绪或已断开：静默（不允许因暂停失败打断主循环）
      });
    },
  });
  const loader = createUnityLoader({
    canvas,
    ...engineBoot,
  });

  // M10 §10：进入加载态（idle → loading）；ready 只认 boot.ready。
  startEngineBoot(store);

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
