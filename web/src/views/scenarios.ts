/**
 * 工况入口视图（M10 §8「工况入口」，issue #33）。
 *
 * 流程（M10 §8 / M11 §3）：
 * 点击卡片 → `scenario.load {scenarioId}`（带 id）→ 回执统一 `command.result {id, ok, code, message}`；
 * 工况真正生效以**独立事实** `scenario.loaded {scenarioId, robotId}` 为准
 * → 页面切换底栏工况名并复位数据面板。加载中按钮内联进度、**禁止重复点击**（全局互斥）。
 *
 * 工况清单与 `Assets/Scenarios/<id>/scenario.json` 对齐（M07 §2、AR-10：机型与节拍来自配置，
 * 前端只做展示镜像；`web/tests/scenarios.test.ts` 有一致性守卫，配置改动会让测试失败）。
 *
 * 边界（AGENTS.md AR-15）：本文件只做 Web 侧表现，不向引擎写入任何文案。
 *
 * @module views/scenarios
 */

import type { CommandSender } from '../ui/types';

/* ---------------------------------------------------------------------------
 * 1. 常量
 * ------------------------------------------------------------------------- */

/** 工况载入超时（M10 §6：命令 15 s 超时）。 */
export const SCENARIO_LOAD_TIMEOUT_MS = 15000;

/** 载入中耗时刷新的节拍（仅影响文案，不影响协议）。 */
export const SCENARIO_TICK_MS = 250;

/**
 * 外壳挂载本视图时使用的浮层定位修饰符。
 * 居中浮层 + 下方留空给三维画面（mockup `?shot=scenario`，1920×1080 基线）。
 */
export const SCENARIOS_FLOAT_POSITION = 'float--wide' as const;

/** 视图根节点 class（样式由 `web/src/styles/components.css` 提供）。 */
export const SCENARIOS_ROOT_CLASS = 'scenario-entry' as const;

/* ---------------------------------------------------------------------------
 * 2. 工况目录（与 Assets/Scenarios/{id}/scenario.json 对齐）
 * ------------------------------------------------------------------------- */

/** 合法工况 id，与 `Assets/Scenarios/<id>/scenario.json` 的 `scenario_id` 一致。 */
export type ScenarioId = 'PickAndPlace' | 'Welding' | 'Palletizing';

/** 工况展示元数据（只读镜像，真源为 scenario.json）。 */
export interface ScenarioDefinition {
  readonly scenarioId: ScenarioId;
  readonly displayName: string;
  readonly summary: string;
  /** `recommended_model` 字段值，仅用于展示。 */
  readonly robotId: string;
  /** `target_cycle_time_s` 字段值，仅用于展示。 */
  readonly targetCycleTimeSec: number;
}

/** 工况目录（顺序即卡片顺序：搬运 / 焊接 / 码垛）。 */
export const SCENARIOS: readonly ScenarioDefinition[] = [
  {
    scenarioId: 'PickAndPlace',
    displayName: '搬运 Pick & Place',
    summary: 'IRB 1200 从台面 A 抓取 2 kg 工件，转移到台面 B 放置。',
    robotId: 'ABB_IRB1200_5_09',
    targetCycleTimeSec: 6,
  },
  {
    scenarioId: 'Welding',
    displayName: '焊接 Welding',
    summary: 'IRB 1200 沿直线 + 圆弧 + 直线焊道作业，焊枪与板面保持固定工作角。',
    robotId: 'ABB_IRB1200_5_09',
    targetCycleTimeSec: 4,
  },
  {
    scenarioId: 'Palletizing',
    displayName: '码垛 Palletizing',
    summary: 'IRB 2600 将 27 个 10 kg 纸箱按蛇形顺序码放到 3 层托盘。',
    robotId: 'ABB_IRB2600_12_165',
    targetCycleTimeSec: 5,
  },
];

const SCENARIO_IDS: readonly ScenarioId[] = SCENARIOS.map((item) => item.scenarioId);

/**
 * 判定任意字符串是否为合法工况 id（窄化守卫）。
 *
 * @param value 待判定值
 */
export function isScenarioId(value: unknown): value is ScenarioId {
  return typeof value === 'string' && (SCENARIO_IDS as readonly string[]).includes(value);
}

/**
 * 按 id 查找工况定义。
 *
 * @param value 原始 id（来自回调或载荷，可能是任意字符串）
 * @returns 工况定义，未知 id 返回 `null`
 */
export function findScenario(value: unknown): ScenarioDefinition | null {
  if (!isScenarioId(value)) {
    return null;
  }
  return SCENARIOS.find((item) => item.scenarioId === value) ?? null;
}

/* ---------------------------------------------------------------------------
 * 3. 纯函数：载入状态机
 * ------------------------------------------------------------------------- */

/** 单张卡片状态。 */
export type ScenarioPhase = 'idle' | 'loading' | 'loaded' | 'error';

/** 单张卡片快照。 */
export interface ScenarioSlot {
  readonly phase: ScenarioPhase;
  /** 开始载入时间（毫秒），非 loading 时为 `null`。 */
  readonly startedAtMs: number | null;
  readonly errorCode: string | null;
  readonly errorMessage: string | null;
}

/** 整个工况面板快照（不可变）。 */
export interface ScenarioBoard {
  readonly slots: Readonly<Record<ScenarioId, ScenarioSlot>>;
  /** 当前生效的工况（底栏工况名的来源）。 */
  readonly activeId: ScenarioId | null;
  /** 正在载入的工况；非 `null` 时全部卡片禁点（M10 §8 禁止重复点击）。 */
  readonly inFlightId: ScenarioId | null;
}

const IDLE_SLOT: ScenarioSlot = {
  phase: 'idle',
  startedAtMs: null,
  errorCode: null,
  errorMessage: null,
};

/** 初始面板：三张卡片均未载入。 */
export function initialScenarioBoard(): ScenarioBoard {
  return {
    slots: { PickAndPlace: IDLE_SLOT, Welding: IDLE_SLOT, Palletizing: IDLE_SLOT },
    activeId: null,
    inFlightId: null,
  };
}

/**
 * 是否允许发起该工况的载入。
 *
 * 三条互斥：已有载入在飞 → 否（禁止重复点击）；已是当前生效工况 → 否（卡片显示「已载入」）。
 *
 * @param board 当前面板
 * @param id 目标工况
 */
export function canLoadScenario(board: ScenarioBoard, id: ScenarioId): boolean {
  return board.inFlightId === null && board.activeId !== id;
}

/**
 * 开始载入：置 `loading` 并锁住其它卡片。已在载入或已是生效工况时原样返回。
 *
 * @param board 当前面板
 * @param id 目标工况
 * @param nowMs 当前时间（毫秒）
 */
export function beginScenarioLoad(board: ScenarioBoard, id: ScenarioId, nowMs: number): ScenarioBoard {
  if (!canLoadScenario(board, id)) {
    return board;
  }
  return {
    ...board,
    inFlightId: id,
    slots: {
      ...board.slots,
      [id]: { phase: 'loading', startedAtMs: nowMs, errorCode: null, errorMessage: null },
    },
  };
}

/**
 * 载入成功（由 `scenario.loaded` 事实驱动）：该卡片置 `loaded` 并成为生效工况，
 * 原生效工况的卡片退回 `idle`（同一时刻只允许一个工况生效）。
 *
 * 若 `id` 不是当前在飞的工况（迟到/串号的旧事实），原样返回。
 *
 * @param board 当前面板
 * @param id 已载入的工况
 */
export function completeScenarioLoad(board: ScenarioBoard, id: ScenarioId): ScenarioBoard {
  if (board.inFlightId !== id) {
    return board;
  }
  const slots: Record<ScenarioId, ScenarioSlot> = { ...board.slots };
  for (const key of SCENARIO_IDS) {
    if (key !== id && slots[key].phase === 'loaded') {
      slots[key] = IDLE_SLOT;
    }
  }
  slots[id] = { phase: 'loaded', startedAtMs: null, errorCode: null, errorMessage: null };
  return { slots, activeId: id, inFlightId: null };
}

/**
 * 应用 `scenario.loaded` 事实（唯一成功入口）。
 *
 * 三种来源：
 * 1. 与在飞工况匹配 → 走 {@link completeScenarioLoad}（载入成功）；
 * 2. 另有工况在飞（串号/迟到事实）→ 忽略；
 * 3. 无任何载入在飞（启动或重连后引擎主动上报当前工况）→ 采纳为生效工况，
 *    否则底栏会一直停在「未载入工况」而与引擎不一致。
 *
 * @param board 当前面板
 * @param id 引擎上报的工况
 */
export function applyScenarioLoaded(board: ScenarioBoard, id: ScenarioId): ScenarioBoard {
  if (board.inFlightId !== null) {
    return board.inFlightId === id ? completeScenarioLoad(board, id) : board;
  }
  if (board.activeId === id) {
    return board;
  }
  const slots: Record<ScenarioId, ScenarioSlot> = { ...board.slots };
  for (const key of SCENARIO_IDS) {
    if (key !== id && slots[key].phase !== 'error') {
      slots[key] = IDLE_SLOT;
    }
  }
  slots[id] = { phase: 'loaded', startedAtMs: null, errorCode: null, errorMessage: null };
  return { slots, activeId: id, inFlightId: null };
}

/**
 * 应用「引擎当前无生效工况」事实（`scenario.loaded {scenarioId: "", robotId}`）。
 *
 * 阶段 R 起 `BootConfig.initialScenarioId` 为空时引擎只跑时钟不发工况；引擎仍会广播
 * 空 id 的 `scenario.loaded`。这时面板应回到「未载入工况」，而不是保留上一工况的
 * 已载入标记。有载入在飞时该空事实视为迟到（以在飞的完成/失败为准），原样返回。
 *
 * @param board 当前面板
 */
export function clearScenarioLoaded(board: ScenarioBoard): ScenarioBoard {
  if (board.inFlightId !== null) {
    return board;
  }
  if (board.activeId === null && SCENARIO_IDS.every((key) => board.slots[key].phase !== 'loaded')) {
    return board;
  }
  const slots: Record<ScenarioId, ScenarioSlot> = { ...board.slots };
  for (const key of SCENARIO_IDS) {
    if (slots[key].phase === 'loaded') {
      slots[key] = IDLE_SLOT;
    }
  }
  return { slots, activeId: null, inFlightId: null };
}

/**
 * 载入失败（回执 `ok=false`、超时或桥断开）：卡片置 `error` 并保留 code 以便重试。
 * 只对当前在飞工况生效。
 *
 * @param board 当前面板
 * @param id 目标工况
 * @param code 稳定错误码（M11 `ERR-*`）
 * @param message 面向用户的说明
 */
export function failScenarioLoad(
  board: ScenarioBoard,
  id: ScenarioId,
  code: string,
  message: string,
): ScenarioBoard {
  if (board.inFlightId !== id) {
    return board;
  }
  return {
    ...board,
    inFlightId: null,
    slots: {
      ...board.slots,
      [id]: { phase: 'error', startedAtMs: null, errorCode: code, errorMessage: message },
    },
  };
}

/**
 * 计算某卡片已载入耗时（毫秒），非 `loading` 时返回 `null`。
 *
 * @param board 当前面板
 * @param id 目标工况
 * @param nowMs 当前时间（毫秒）
 */
export function scenarioElapsedMs(
  board: ScenarioBoard,
  id: ScenarioId,
  nowMs: number,
): number | null {
  const slot = board.slots[id];
  if (slot.phase !== 'loading' || slot.startedAtMs === null) {
    return null;
  }
  return Math.max(0, nowMs - slot.startedAtMs);
}

/**
 * 从 `scenario.loaded` 载荷中取出工况 id（M11 §3：`{scenarioId, robotId}`）。
 *
 * @param payload 入站载荷
 * @returns 合法工况 id 或 `null`
 */
export function readLoadedScenarioId(payload: unknown): ScenarioId | null {
  const value = readRawScenarioId(payload);
  return isScenarioId(value) ? value : null;
}

/**
 * 读取 `scenario.loaded` 的原始 `scenarioId` 字符串（不限定为前端已知工况目录）。
 * 空字符串表示引擎当前没有生效工况（`BootConfig.initialScenarioId` 为空）。
 *
 * @param payload 入站载荷
 * @returns 字符串或 `null`（载荷不是对象或缺字段/类型错）
 */
export function readRawScenarioId(payload: unknown): string | null {
  if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
    return null;
  }
  const value = (payload as Record<string, unknown>)['scenarioId'];
  return typeof value === 'string' ? value : null;
}

/**
 * 从 `scenario.loaded` 载荷中取出 `robotId`（仅用于日志与回调，不参与状态）。
 *
 * @param payload 入站载荷
 */
export function readLoadedRobotId(payload: unknown): string | number | null {
  if (typeof payload !== 'object' || payload === null || Array.isArray(payload)) {
    return null;
  }
  const value = (payload as Record<string, unknown>)['robotId'];
  // 契约 `scenario.loaded.robotId` 是 int（引擎实例 id）；此处同时接受字符串以兼容
  // 早期按机型 id 传入的实现，避免把数字误判为 null 导致底栏机型 id 恒空。
  if (typeof value === 'number' && Number.isFinite(value)) {
    return value;
  }
  return typeof value === 'string' && value.trim() !== '' ? value.trim() : null;
}

/* ---------------------------------------------------------------------------
 * 4. 视图
 * ------------------------------------------------------------------------- */

/**
 * 会话端口：结构兼容 M10 §12 `UnitySession`；测试注入假实现。
 *
 * 命令通道复用 `ui/types.ts` 的 `CommandSender`（与其它视图同一口径），
 * 只额外要求事实订阅 `on`。
 */
export interface ScenarioBridge extends CommandSender {
  on(type: string, handler: (payload: unknown) => void): () => void;
}

/** 视图依赖。 */
export interface ScenarioViewOptions {
  readonly bridge: ScenarioBridge;
  /** 文档对象，缺省取全局 `document`。 */
  readonly doc?: Document;
  /** 时钟，缺省 `Date.now`。 */
  readonly now?: () => number;
  readonly loadTimeoutMs?: number;
  /**
   * 载入成功回调：外壳据此切换底栏工况名并复位数据面板（M10 §8）。
   */
  readonly onLoaded?: (definition: ScenarioDefinition, robotId: string | number | null) => void;
  /** 载入失败回调（UI 已在卡片上展示 code）。 */
  readonly onFailed?: (definition: ScenarioDefinition, code: string, message: string) => void;
  /** 引擎未就绪时全部按钮禁用（M10 §6「未就绪全禁用」）。 */
  readonly isBlocked?: () => boolean;
}

/** 对外暴露的工况视图句柄。 */
export interface ScenarioView {
  readonly root: HTMLElement;
  readonly board: ScenarioBoard;
  /** 发起载入；正在载入或已生效时为空操作。 */
  load(id: ScenarioId): Promise<void>;
  /** 订阅 `scenario.loaded`，返回退订函数。 */
  attach(): () => void;
  /** 外部状态变化（就绪/断桥）后重绘。 */
  refresh(): void;
  dispose(): void;
}

function createElement<K extends keyof HTMLElementTagNameMap>(
  doc: Document,
  tag: K,
  className?: string,
  text?: string,
): HTMLElementTagNameMap[K] {
  const element = doc.createElement(tag);
  if (className !== undefined) {
    element.className = className;
  }
  if (text !== undefined) {
    element.textContent = text;
  }
  return element;
}

const PHASE_HINT: Readonly<Record<ScenarioPhase, string>> = {
  idle: '',
  loading: '载入中',
  loaded: '已载入',
  error: '载入失败',
};

/**
 * 创建工况入口视图。
 *
 * 外壳职责：把 `root` 套进 `.float.<SCENARIOS_FLOAT_POSITION>`，并在 `onLoaded` 里
 * 更新底栏工况名、清空数据面板（切换工况后旧遥测不再属于该工况）。
 *
 * @param options 依赖（会话端口、时钟、回调）
 * @returns 视图句柄
 */
export function createScenarioView(options: ScenarioViewOptions): ScenarioView {
  const doc = options.doc ?? document;
  const now = options.now ?? (() => Date.now());
  const loadTimeoutMs = options.loadTimeoutMs ?? SCENARIO_LOAD_TIMEOUT_MS;

  let board: ScenarioBoard = initialScenarioBoard();
  let tickTimer: ReturnType<typeof setInterval> | null = null;
  let timeoutTimer: ReturnType<typeof setTimeout> | null = null;
  /** 回执 `command.result` 是否已返回 `ok=true`（用于区分「无回执」与「有回执无事实」）。 */
  let loadAccepted = false;
  const detachers: Array<() => void> = [];

  const root = createElement(doc, 'section', SCENARIOS_ROOT_CLASS);
  root.setAttribute('role', 'region');
  root.setAttribute('aria-label', '工况入口');

  const header = createElement(doc, 'div', 'scenario-entry__hd');
  header.appendChild(createElement(doc, 'h3', 'scenario-entry__title', '工况入口'));
  const activeLabel = createElement(doc, 'span', 'scenario-entry__active num', '未载入工况');
  header.appendChild(activeLabel);
  root.appendChild(header);

  const grid = createElement(doc, 'div', 'scenario-grid');
  root.appendChild(grid);

  const liveRegion = createElement(doc, 'p', 'u-muted scenario-entry__status');
  liveRegion.setAttribute('aria-live', 'polite');
  root.appendChild(liveRegion);

  function stopTimers(): void {
    if (tickTimer !== null) {
      clearInterval(tickTimer);
      tickTimer = null;
    }
    if (timeoutTimer !== null) {
      clearTimeout(timeoutTimer);
      timeoutTimer = null;
    }
  }

  function failLoad(id: ScenarioId, code: string, message: string): void {
    const failed = failScenarioLoad(board, id, code, message);
    if (failed === board) {
      return;
    }
    board = failed;
    loadAccepted = false;
    stopTimers();
    render();
    const definition = findScenario(id);
    if (definition !== null && options.onFailed !== undefined) {
      options.onFailed(definition, code, message);
    }
  }

  function startTimers(id: ScenarioId): void {
    stopTimers();
    tickTimer = setInterval(() => {
      renderCardStatus();
    }, SCENARIO_TICK_MS);
    timeoutTimer = setTimeout(() => {
      if (loadAccepted) {
        // 回执已 ok：工况大概率已生效，但缺少 scenario.loaded 事实（M11 §3 事实丢失）。
        failLoad(
          id,
          'ERR_SCENARIO_LOAD_NO_FACT',
          '命令已受理，但未收到 scenario.loaded 事实（引擎可能未推送）',
        );
        return;
      }
      failLoad(id, 'ERR_SCENARIO_LOAD_TIMEOUT', '工况载入超时（引擎无响应）');
    }, loadTimeoutMs);
  }

  function renderCardStatus(): void {
    const inFlight = board.inFlightId;
    if (inFlight === null) {
      return;
    }
    const card = grid.querySelector<HTMLElement>(`[data-scenario-id="${inFlight}"]`);
    const status = card?.querySelector<HTMLElement>('[data-slot-status]');
    if (status === null || status === undefined) {
      return;
    }
    const elapsed = scenarioElapsedMs(board, inFlight, now());
    status.textContent =
      elapsed === null
        ? PHASE_HINT.loading
        : `${PHASE_HINT.loading} ${(elapsed / 1000).toFixed(1)} s`;
  }

  function buildCard(definition: ScenarioDefinition): HTMLElement {
    const slot = board.slots[definition.scenarioId];
    const isActive = board.activeId === definition.scenarioId;
    const card = createElement(doc, 'article', isActive ? 'scenario-card scenario-card--active' : 'scenario-card');
    card.setAttribute('data-scenario-id', definition.scenarioId);
    card.setAttribute('data-phase', slot.phase);

    card.appendChild(createElement(doc, 'div', 'scenario-card__thumb', '场景缩略图占位'));
    card.appendChild(createElement(doc, 'h4', undefined, definition.displayName));
    card.appendChild(
      createElement(
        doc,
        'p',
        undefined,
        `机型 ${definition.robotId} · 预计节拍 ${definition.targetCycleTimeSec.toFixed(1)} s`,
      ),
    );
    card.appendChild(createElement(doc, 'p', 'u-muted', definition.summary));

    if (slot.phase === 'loading') {
      // 契约无进度字段（M11 §3）：用不定式进度条 + 真实耗时，避免编造百分比。
      const progress = createElement(doc, 'div', 'progress');
      progress.setAttribute('data-indeterminate', 'true');
      progress.setAttribute('role', 'progressbar');
      progress.setAttribute('aria-valuetext', '载入中');
      progress.appendChild(createElement(doc, 'i', undefined, ''));
      card.appendChild(progress);
      const elapsed = scenarioElapsedMs(board, definition.scenarioId, now());
      const status = createElement(
        doc,
        'p',
        'scenario-card__status num',
        `${PHASE_HINT.loading} ${((elapsed ?? 0) / 1000).toFixed(1)} s`,
      );
      status.setAttribute('data-slot-status', '');
      card.appendChild(status);
      return card;
    }

    if (slot.phase === 'loaded') {
      card.appendChild(createElement(doc, 'span', 'badge badge--info', PHASE_HINT.loaded));
      return card;
    }

    if (slot.phase === 'error') {
      card.appendChild(
        createElement(doc, 'p', 'alert__code num', `code=${slot.errorCode ?? 'ERR_UNKNOWN'}`),
      );
      if (slot.errorMessage !== null) {
        card.appendChild(createElement(doc, 'p', 'u-muted', slot.errorMessage));
      }
    }

    const blocked = options.isBlocked?.() ?? false;
    const disabled = blocked || !canLoadScenario(board, definition.scenarioId);
    const button = createElement(
      doc,
      'button',
      slot.phase === 'error' ? 'btn btn--xs btn--danger' : 'btn btn--xs',
      slot.phase === 'error' ? '重试' : '载入',
    );
    button.type = 'button';
    button.disabled = disabled;
    button.setAttribute('data-action', 'load');
    button.setAttribute('data-scenario-id', definition.scenarioId);
    if (blocked) {
      button.title = '引擎未就绪';
    }
    card.appendChild(button);
    return card;
  }

  function render(): void {
    grid.replaceChildren();
    for (const definition of SCENARIOS) {
      grid.appendChild(buildCard(definition));
    }
    const active = board.activeId === null ? null : findScenario(board.activeId);
    activeLabel.textContent = active === null ? '未载入工况' : active.displayName;
    if (board.inFlightId !== null) {
      const inFlight = findScenario(board.inFlightId);
      liveRegion.textContent =
        inFlight === null ? '工况载入中…' : `正在载入「${inFlight.displayName}」…`;
    } else if (active !== null) {
      liveRegion.textContent = `当前工况：${active.displayName}`;
    } else {
      liveRegion.textContent = '';
    }
  }

  grid.addEventListener('click', (event) => {
    const target = event.target instanceof Element ? event.target : null;
    const button = target?.closest('[data-action="load"]');
    if (button === null || button === undefined) {
      return;
    }
    const id = button.getAttribute('data-scenario-id');
    if (!isScenarioId(id)) {
      return;
    }
    void view.load(id);
  });

  const view: ScenarioView = {
    root,
    get board() {
      return board;
    },
    async load(id: ScenarioId): Promise<void> {
      const started = beginScenarioLoad(board, id, now());
      if (started === board) {
        return;
      }
      board = started;
      loadAccepted = false;
      render();
      startTimers(id);

      try {
        // 回执统一走 command.result（M11 §3）；工况生效仍以事实 scenario.loaded 为准，
        // 因为只有事实带 robotId 且代表「引擎侧已切换」。
        const result = await options.bridge.sendCommand(
          'scenario.load',
          { scenarioId: id },
          loadTimeoutMs,
        );
        if (!result.ok) {
          failLoad(id, result.code, result.message);
          return;
        }
        loadAccepted = true;
      } catch {
        failLoad(id, 'ERR_COMMAND_TIMEOUT', '引擎无响应：工况载入未收到回执');
      }
    },
    attach(): () => void {
      const off = options.bridge.on('scenario.loaded', (payload) => {
        const rawId = readRawScenarioId(payload);
        if (rawId === null) {
          return;
        }
        if (rawId.length === 0) {
          // 引擎明确报告「当前无生效工况」（初始空工况 / 卸载）：清掉上一工况的已载入状态
          const cleared = clearScenarioLoaded(board);
          if (cleared === board) {
            return;
          }
          board = cleared;
          loadAccepted = false;
          stopTimers();
          render();
          return;
        }
        const id = readLoadedScenarioId(payload);
        if (id === null) {
          return;
        }
        const definition = findScenario(id);
        const completed = applyScenarioLoaded(board, id);
        if (completed === board) {
          return;
        }
        board = completed;
        loadAccepted = false;
        stopTimers();
        render();
        if (definition !== null && options.onLoaded !== undefined) {
          options.onLoaded(definition, readLoadedRobotId(payload));
        }
      });
      let detached = false;
      const detach = (): void => {
        if (detached) {
          return;
        }
        detached = true;
        off();
      };
      detachers.push(detach);
      return detach;
    },
    refresh(): void {
      render();
    },
    dispose(): void {
      stopTimers();
      for (const detach of detachers.splice(0, detachers.length)) {
        detach();
      }
      root.remove();
    },
  };

  render();
  return view;
}
