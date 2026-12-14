/**
 * 告警中心视图（M10 §9「告警与状态同步」，issue #33）。
 *
 * 分级与呈现（M10 §9）：
 * - `info`    底栏文字，3 s 自动消失（不占右侧列表）；
 * - `warning` 右侧列表，黄色，可点击定位；
 * - `error`   右侧列表，红色，需手动关闭；
 * - `fatal`   全屏遮罩 + 重新加载按钮。
 *
 * 去重（M10 §9）：同一 `code + objectId` 在 2 s 窗口内只保留一条，命中时 `count++`；
 * 列表上限 200 条，超出丢弃最旧。分级与去重全部是**纯函数**，可脱离 DOM 单测。
 *
 * 定位（M11 §3）：点击条目 → `focus.object {objectId}`（带 id，回执统一 `command.result`）；
 * `focus.done {objectId, ok}` 是**独立事实**，另行订阅，以事实为准修正定位结果。
 *
 * 边界（AGENTS.md AR-15）：本视图只做 Web 侧表现；不向引擎回传任何业务文案，
 * 只通过会话端口收发协议消息，端口结构兼容 M10 §12 的 `UnitySession`。
 *
 * @module views/alerts
 */

import type { CommandSender } from '../ui/types';

/* ---------------------------------------------------------------------------
 * 1. 常量（禁止魔法数字，AGENTS.md §6.5）
 * ------------------------------------------------------------------------- */

/** 去重窗口：同一 `code + objectId` 在该窗口内只保留一条（M10 §9）。含端点。 */
export const DEDUPE_WINDOW_MS = 2000;

/** 列表条目上限，超出丢弃最旧（M10 §9 有界列表）。 */
export const MAX_ALERTS = 200;

/** `info` 级告警在底栏的存活时间（M10 §9「3 s 自动消失」）。 */
export const INFO_TTL_MS = 3000;

/** 定位命令缺省超时，对齐 M10 §6「命令 15 s 超时」。 */
export const FOCUS_TIMEOUT_MS = 15000;

/**
 * 外壳挂载本视图时使用的浮层定位修饰符。
 * 右上浮层不压画布中心（1920×1080 基线，mockup `?shot=alert`）。
 */
export const ALERTS_FLOAT_POSITION = 'float--tr2' as const;

/** 视图根节点 class（样式由 `web/src/styles/components.css` 提供）。 */
export const ALERTS_ROOT_CLASS = 'alerts-panel' as const;

/* ---------------------------------------------------------------------------
 * 2. 类型
 * ------------------------------------------------------------------------- */

/** 告警级别（M10 §9 四级，顺序即严重度升序）。 */
export type AlertSeverity = 'info' | 'warning' | 'error' | 'fatal';

/** `alert.raise` 载荷（M11 §3）：`{code, severity, objectId?, message}`。 */
export interface AlertRaisePayload {
  readonly code: string;
  readonly severity: string;
  readonly objectId?: string | null;
  readonly message?: string | null;
}

/** 归一化后的入站告警（尚未进入列表，无时间戳与计数）。 */
export interface NormalizedAlert {
  /** 去重键 `${code}|${objectId ?? ''}`。 */
  readonly key: string;
  readonly code: string;
  readonly severity: AlertSeverity;
  readonly objectId: string | null;
  readonly message: string;
}

/** 列表条目：不可变快照，`count` 累积、`lastAtMs` 记录最后一次命中时间。 */
export interface AlertEntry {
  readonly key: string;
  readonly code: string;
  readonly severity: AlertSeverity;
  readonly objectId: string | null;
  readonly message: string;
  /** 2 s 窗口内累计出现次数，首条为 1。 */
  readonly count: number;
  /** 首次出现时间（毫秒，来自注入时钟）。 */
  readonly firstAtMs: number;
  /** 最后一次出现时间（毫秒，来自注入时钟）。 */
  readonly lastAtMs: number;
}

/** 定位请求的生命周期状态。 */
export type FocusState = 'idle' | 'pending' | 'done' | 'failed';

/** 定位状态迁移事件。 */
export type FocusEvent = 'request' | 'confirmed' | 'failed' | 'reset';

/**
 * 会话端口：结构兼容 M10 §12 `UnitySession`。
 *
 * 命令通道复用 `ui/types.ts` 的 `CommandSender`（与其它视图同一口径），
 * 只额外要求事实订阅 `on`。
 */
export interface AlertsBridge extends CommandSender {
  on(type: string, handler: (payload: unknown) => void): () => void;
}

/** 视图依赖（全部可注入，便于测试与降级）。 */
export interface AlertsViewOptions {
  readonly bridge: AlertsBridge;
  /** 文档对象，缺省取全局 `document`；Node 环境测试不调用视图即可。 */
  readonly doc?: Document;
  /** 时钟，缺省 `Date.now`；测试注入虚拟时钟。 */
  readonly now?: () => number;
  /** 底栏 info 文字宿主；由外壳传入底栏状态区，视图只写文本。 */
  readonly infoTarget?: HTMLElement | null;
  /**
   * 底栏 info 变化回调（无 `infoTarget` 时的替代通道）：外壳自行渲染底栏文字。
   * 仅在显示的 info 条目或其计数变化时触发。
   */
  readonly onInfo?: (entry: AlertEntry | null) => void;
  readonly focusTimeoutMs?: number;
  /** fatal 时的整页重载动作，缺省 `location.reload()`。 */
  readonly reload?: () => void;
  /** fatal 通知外壳（可同时挂全局横幅）。 */
  readonly onFatal?: (entry: AlertEntry) => void;
}

/** 对外暴露的告警视图句柄。 */
export interface AlertsView {
  readonly root: HTMLElement;
  readonly entries: readonly AlertEntry[];
  /** 摄入一条 `alert.raise` / `error.report` 载荷，返回该次命中的条目。 */
  push(raw: unknown): AlertEntry | null;
  /** 手动关闭（error 级必须显式关闭）。 */
  dismiss(key: string): void;
  clear(): void;
  /** 外部时钟推进后重绘（info 过期清理）。 */
  update(): void;
  focusStateOf(key: string): FocusState;
  /** 订阅 `alert.raise` / `error.report` / `focus.done`，返回退订函数。 */
  attach(): () => void;
  dispose(): void;
}

/* ---------------------------------------------------------------------------
 * 3. 纯函数：分级 / 归一化
 * ------------------------------------------------------------------------- */

const SEVERITY_ALIASES: Readonly<Record<string, AlertSeverity>> = {
  info: 'info',
  notice: 'info',
  debug: 'info',
  warning: 'warning',
  warn: 'warning',
  error: 'error',
  err: 'error',
  fatal: 'fatal',
  critical: 'fatal',
  crash: 'fatal',
};

/**
 * 把引擎上报的级别字符串映射为四级告警级别。
 *
 * 别名（`warn`/`err`/`critical`…）一并接受；无法识别时按 `error` 处理：
 * 既不会静默丢弃，也不会误触发全屏 `fatal` 遮罩。
 *
 * @param value 原始级别值（可能是任意 JSON 值）
 * @returns 四级之一，永不抛错
 */
export function classifySeverity(value: unknown): AlertSeverity {
  if (typeof value === 'string') {
    const hit = SEVERITY_ALIASES[value.trim().toLowerCase()];
    if (hit !== undefined) {
      return hit;
    }
  }
  return 'error';
}

/**
 * 计算去重键。
 *
 * @param code 稳定错误码（M11 `ERR-*` / `WARN-*`）
 * @param objectId 关联对象 id，无关联时为 `null`
 */
export function alertKey(code: string, objectId: string | null): string {
  return `${code}|${objectId ?? ''}`;
}

function asRecord(value: unknown): Record<string, unknown> | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return null;
  }
  return value as Record<string, unknown>;
}

function readNonEmptyString(value: unknown): string | null {
  if (typeof value !== 'string') {
    return null;
  }
  const trimmed = value.trim();
  return trimmed === '' ? null : trimmed;
}

/**
 * 把任意入站载荷归一化为告警草稿；缺 `code` 的载荷视为非法并返回 `null`。
 *
 * 同时兼容 `alert.raise {code, severity, objectId?, message}` 与
 * `error.report {code, message, severity}`（M11 §3 两者字段同构）。
 *
 * @param raw 入站载荷
 * @returns 归一化结果，或 `null`（非法载荷）
 */
export function normalizeAlert(raw: unknown): NormalizedAlert | null {
  const record = asRecord(raw);
  if (record === null) {
    return null;
  }
  const code = readNonEmptyString(record['code']);
  if (code === null) {
    return null;
  }
  const severity = classifySeverity(record['severity']);
  const objectId = readNonEmptyString(record['objectId']);
  const message = readNonEmptyString(record['message']) ?? code;
  return { key: alertKey(code, objectId), code, severity, objectId, message };
}

/* ---------------------------------------------------------------------------
 * 4. 纯函数：去重与选择器
 * ------------------------------------------------------------------------- */

/**
 * 合并一条入站告警，返回**新列表**（不改动入参）。
 *
 * 规则（M10 §9）：
 * 1. 自新到旧查找同 `code + objectId` 的条目；
 * 2. 距其 `lastAtMs` 不超过 {@link DEDUPE_WINDOW_MS} 时原地累加 `count++` 并刷新
 *    `lastAtMs` / `message`（**保持原位置**，避免列表在点击前跳动）；
 * 3. 超出窗口或不存在同键条目时，作为新条目插入队首；
 * 4. 结果长度以 {@link MAX_ALERTS} 为界，超出截断最旧。
 *
 * 非法载荷（缺 `code`）原样返回入参引用，调用方可据此跳过重绘。
 *
 * @param list 现有条目（新→旧）
 * @param incoming `alert.raise` / `error.report` 载荷
 * @param nowMs 当前时间（毫秒）
 * @returns 新列表（或非法载荷时原列表）
 */
export function dedupeAlerts(
  list: readonly AlertEntry[],
  incoming: unknown,
  nowMs: number,
): readonly AlertEntry[] {
  const draft = normalizeAlert(incoming);
  if (draft === null) {
    return list;
  }

  let hitIndex = -1;
  for (let i = 0; i < list.length; i += 1) {
    const candidate = list[i];
    if (candidate !== undefined && candidate.key === draft.key) {
      hitIndex = i;
      break;
    }
  }

  if (hitIndex >= 0) {
    const hit = list[hitIndex];
    if (hit !== undefined && nowMs - hit.lastAtMs <= DEDUPE_WINDOW_MS) {
      const next = list.slice();
      next[hitIndex] = {
        ...hit,
        severity: draft.severity,
        objectId: draft.objectId,
        message: draft.message,
        count: hit.count + 1,
        lastAtMs: Math.max(hit.lastAtMs, nowMs),
      };
      return next;
    }
  }

  const entry: AlertEntry = {
    key: draft.key,
    code: draft.code,
    severity: draft.severity,
    objectId: draft.objectId,
    message: draft.message,
    count: 1,
    firstAtMs: nowMs,
    lastAtMs: nowMs,
  };
  const next: AlertEntry[] = [entry, ...list];
  return next.length > MAX_ALERTS ? next.slice(0, MAX_ALERTS) : next;
}

/**
 * 右侧列表可见条目：`warning` / `error` / `fatal`，按新→旧。
 * `info` 只走底栏，不进列表（M10 §9）。
 */
export function selectPanelAlerts(list: readonly AlertEntry[]): readonly AlertEntry[] {
  return list.filter((entry) => entry.severity !== 'info');
}

/**
 * 底栏应显示的 `info` 文本；超出 {@link INFO_TTL_MS} 或没有 info 时返回 `null`。
 *
 * @param list 条目（新→旧）
 * @param nowMs 当前时间（毫秒）
 */
export function selectInfoAlert(list: readonly AlertEntry[], nowMs: number): AlertEntry | null {
  for (const entry of list) {
    if (entry.severity !== 'info') {
      continue;
    }
    if (nowMs - entry.lastAtMs < INFO_TTL_MS) {
      return entry;
    }
  }
  return null;
}

/** 最新一条 `fatal` 条目（决定是否显示全屏遮罩）；没有则 `null`。 */
export function selectFatalAlert(list: readonly AlertEntry[]): AlertEntry | null {
  for (const entry of list) {
    if (entry.severity === 'fatal') {
      return entry;
    }
  }
  return null;
}

/** 是否处于 fatal 态（M10 §9 全屏遮罩）。 */
export function hasFatalAlert(list: readonly AlertEntry[]): boolean {
  return selectFatalAlert(list) !== null;
}

/**
 * 距离下一条 `info` 过期还需多久（毫秒），用于安排定时重绘。
 *
 * @returns 0 表示已有过期条目待清理；`null` 表示无需定时器。
 */
export function nextExpiryDelayMs(list: readonly AlertEntry[], nowMs: number): number | null {
  let best: number | null = null;
  for (const entry of list) {
    if (entry.severity !== 'info') {
      continue;
    }
    const remain = entry.lastAtMs + INFO_TTL_MS - nowMs;
    if (remain <= 0) {
      return 0;
    }
    if (best === null || remain < best) {
      best = remain;
    }
  }
  return best;
}

/** 移除指定条目（`error` 级必须显式关闭）。返回新列表。 */
export function dismissAlert(list: readonly AlertEntry[], key: string): readonly AlertEntry[] {
  const next = list.filter((entry) => entry.key !== key);
  return next.length === list.length ? list : next;
}

/**
 * 定位状态机（纯函数）。
 *
 * 迁移规则（M11 §3：命令回执统一 `command.result`，`focus.done` 是**独立事实**）：
 * - `request`（点了条目）→ `pending`；
 * - `confirmed`（回执 `ok=true`）只在 pending 时收敛为 `done`；未发起请求的迟到回执被忽略；
 * - `failed` 可把 pending **或已 done** 的条目翻成 `failed` —— 事实 `focus.done{ok:false}`
 *   在回执之后到达时以事实为准（引擎定位实际失败）；
 * - `reset` 回到 idle；其余非法迁移保持原状态。
 *
 * @param previous 当前状态
 * @param event 迁移事件
 */
export function nextFocusState(previous: FocusState, event: FocusEvent): FocusState {
  switch (event) {
    case 'request':
      return 'pending';
    case 'confirmed':
      return previous === 'pending' ? 'done' : previous;
    case 'failed':
      return previous === 'pending' || previous === 'done' ? 'failed' : previous;
    case 'reset':
      return 'idle';
    default:
      return previous;
  }
}

/* ---------------------------------------------------------------------------
 * 5. 视图实现
 * ------------------------------------------------------------------------- */

const SEVERITY_LABEL: Readonly<Record<AlertSeverity, string>> = {
  info: 'info',
  warning: 'warning',
  error: 'error',
  fatal: 'fatal',
};

const SEVERITY_BADGE: Readonly<Record<AlertSeverity, string>> = {
  info: 'badge badge--info',
  warning: 'badge badge--warn',
  error: 'badge badge--error',
  fatal: 'badge badge--fatal',
};

const FOCUS_HINT: Readonly<Record<FocusState, string>> = {
  idle: '',
  pending: '定位中…',
  done: '已定位',
  failed: '定位失败',
};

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

/**
 * 创建告警中心视图（右侧浮层内容 + fatal 全屏遮罩）。
 *
 * 外壳职责：把 `root` 套进 `.float.<ALERTS_FLOAT_POSITION>`；把 `options.infoTarget`
 * 指向底栏状态区，即可获得「info 3 s 自动消失」。
 *
 * @param options 依赖（会话端口、时钟、文档、底栏宿主）
 * @returns 视图句柄
 */
export function createAlertsView(options: AlertsViewOptions): AlertsView {
  const doc = options.doc ?? document;
  const now = options.now ?? (() => Date.now());
  const focusTimeoutMs = options.focusTimeoutMs ?? FOCUS_TIMEOUT_MS;
  const reload =
    options.reload ??
    (() => {
      if (typeof location !== 'undefined') {
        location.reload();
      }
    });

  let entries: readonly AlertEntry[] = [];
  const focusStates = new Map<string, FocusState>();
  let expiryTimer: ReturnType<typeof setTimeout> | null = null;
  let fatalOverlay: HTMLElement | null = null;
  let fatalKey: string | null = null;
  let lastInfoSignature = '';
  const detachers: Array<() => void> = [];

  const root = createElement(doc, 'section', ALERTS_ROOT_CLASS);
  root.setAttribute('role', 'region');
  root.setAttribute('aria-label', '告警中心');

  const header = createElement(doc, 'div', 'alerts-panel__hd u-row');
  header.appendChild(createElement(doc, 'span', 'u-grow', '告警'));
  const counter = createElement(doc, 'span', 'float__badge num', '0');
  header.appendChild(counter);
  const clearButton = createElement(doc, 'button', 'btn btn--xs', '清空');
  clearButton.type = 'button';
  header.appendChild(clearButton);
  root.appendChild(header);

  const listHost = createElement(doc, 'div', 'alert-list');
  listHost.setAttribute('role', 'list');
  root.appendChild(listHost);

  const emptyHint = createElement(doc, 'p', 'u-muted alerts-panel__empty', '一切正常，暂无告警');
  root.appendChild(emptyHint);

  function focusStateOf(key: string): FocusState {
    return focusStates.get(key) ?? 'idle';
  }

  function setFocusState(key: string, event: FocusEvent): void {
    const next = nextFocusState(focusStateOf(key), event);
    if (next === 'idle') {
      focusStates.delete(key);
    } else {
      focusStates.set(key, next);
    }
    renderList();
  }

  function scheduleExpiry(): void {
    if (expiryTimer !== null) {
      clearTimeout(expiryTimer);
      expiryTimer = null;
    }
    const delay = nextExpiryDelayMs(entries, now());
    if (delay === null) {
      return;
    }
    expiryTimer = setTimeout(() => {
      expiryTimer = null;
      const at = now();
      const kept = entries.filter(
        (entry) => entry.severity !== 'info' || at - entry.lastAtMs < INFO_TTL_MS,
      );
      if (kept.length !== entries.length) {
        entries = kept;
      }
      render();
      scheduleExpiry();
    }, Math.max(delay, 0));
  }

  function renderInfoTarget(): void {
    const info = selectInfoAlert(entries, now());
    const text = info === null ? '' : info.count > 1 ? `${info.message}（×${String(info.count)}）` : info.message;
    const signature = info === null ? '' : `${info.key}#${String(info.count)}`;

    if (signature !== lastInfoSignature) {
      lastInfoSignature = signature;
      if (options.onInfo !== undefined) {
        options.onInfo(info);
      }
    }

    const target = options.infoTarget;
    if (target === undefined || target === null) {
      return;
    }
    target.textContent = text;
    target.setAttribute('data-severity', info === null ? '' : info.severity);
  }

  function renderList(): void {
    const panelEntries = selectPanelAlerts(entries);
    listHost.replaceChildren();
    counter.textContent = String(panelEntries.length);
    emptyHint.hidden = panelEntries.length > 0;

    for (const entry of panelEntries) {
      const item = createElement(doc, 'div', 'alert-item');
      item.setAttribute('role', 'listitem');
      item.setAttribute('data-alert-key', entry.key);
      item.setAttribute('data-severity', entry.severity);
      item.setAttribute('data-focus', focusStateOf(entry.key));
      if (entry.objectId !== null) {
        item.setAttribute('data-object-id', entry.objectId);
        item.setAttribute('tabindex', '0');
        item.setAttribute('role', 'button');
        item.setAttribute('aria-label', `定位告警对象 ${entry.objectId}`);
        item.classList.add('alert-item--clickable');
      }

      item.appendChild(createElement(doc, 'span', SEVERITY_BADGE[entry.severity], SEVERITY_LABEL[entry.severity]));

      const body = createElement(doc, 'div', 'alert__body u-grow');
      body.appendChild(createElement(doc, 'div', 'alert__msg', entry.message));

      const metaParts = [`code=${entry.code}`];
      if (entry.objectId !== null) {
        metaParts.push(`objectId=${entry.objectId}`);
      }
      const focusHint = FOCUS_HINT[focusStateOf(entry.key)];
      if (focusHint !== '') {
        metaParts.push(focusHint);
      }
      body.appendChild(createElement(doc, 'div', 'alert-item__meta num', metaParts.join(' · ')));
      item.appendChild(body);

      if (entry.count > 1) {
        item.appendChild(createElement(doc, 'span', 'alert-item__count num', `×${String(entry.count)}`));
      }

      const dismissButton = createElement(doc, 'button', 'btn btn--xs btn--icon', '×');
      dismissButton.type = 'button';
      dismissButton.setAttribute('aria-label', `关闭告警 ${entry.code}`);
      dismissButton.setAttribute('data-alert-dismiss', entry.key);
      item.appendChild(dismissButton);

      listHost.appendChild(item);
    }
  }

  function renderFatal(): void {
    const fatal = selectFatalAlert(entries);
    if (fatal === null) {
      if (fatalOverlay !== null) {
        fatalOverlay.remove();
        fatalOverlay = null;
      }
      fatalKey = null;
      return;
    }
    if (fatalOverlay !== null && fatalKey === fatal.key) {
      return;
    }
    if (fatalOverlay !== null) {
      fatalOverlay.remove();
    }
    fatalKey = fatal.key;

    const backdrop = createElement(doc, 'div', 'modal__backdrop alert-fatal');
    backdrop.setAttribute('role', 'alertdialog');
    backdrop.setAttribute('aria-modal', 'true');
    backdrop.setAttribute('aria-label', '引擎致命错误');

    const dialog = createElement(doc, 'div', 'modal__dialog');
    dialog.appendChild(createElement(doc, 'div', 'modal__head', '引擎致命错误'));

    const body = createElement(doc, 'div', 'modal__body u-stack');
    body.appendChild(createElement(doc, 'div', 'alert__code num', `code=${fatal.code}`));
    body.appendChild(createElement(doc, 'p', 'alert__msg', fatal.message));
    body.appendChild(
      createElement(
        doc,
        'p',
        'u-muted',
        '页面已停止接收仿真数据。重新加载后可继续操作；若反复出现请附带 code 反馈。',
      ),
    );
    dialog.appendChild(body);

    const foot = createElement(doc, 'div', 'modal__foot');
    const reloadButton = createElement(doc, 'button', 'btn btn--danger', '重新加载');
    reloadButton.type = 'button';
    reloadButton.addEventListener('click', () => {
      reload();
    });
    foot.appendChild(reloadButton);
    dialog.appendChild(foot);

    backdrop.appendChild(dialog);
    doc.body.appendChild(backdrop);
    fatalOverlay = backdrop;
    if (options.onFatal !== undefined) {
      options.onFatal(fatal);
    }
  }

  function render(): void {
    renderList();
    renderFatal();
    renderInfoTarget();
  }

  function applyIncoming(raw: unknown): AlertEntry | null {
    const draft = normalizeAlert(raw);
    if (draft === null) {
      return null;
    }
    const next = dedupeAlerts(entries, raw, now());
    if (next === entries) {
      return null;
    }
    entries = next;
    render();
    scheduleExpiry();
    return next.find((entry) => entry.key === draft.key) ?? null;
  }

  async function requestFocus(entry: AlertEntry): Promise<void> {
    if (entry.objectId === null) {
      return;
    }
    if (focusStateOf(entry.key) === 'pending') {
      return;
    }
    setFocusState(entry.key, 'request');
    try {
      const result = await options.bridge.sendCommand(
        'focus.object',
        { objectId: entry.objectId },
        focusTimeoutMs,
      );
      setFocusState(entry.key, result.ok ? 'confirmed' : 'failed');
    } catch {
      setFocusState(entry.key, 'failed');
    }
  }

  function handleActivate(target: Element | null): void {
    if (target === null) {
      return;
    }
    const dismissEl = target.closest('[data-alert-dismiss]');
    if (dismissEl !== null) {
      const key = dismissEl.getAttribute('data-alert-dismiss');
      if (key !== null) {
        view.dismiss(key);
      }
      return;
    }
    const item = target.closest('[data-alert-key]');
    if (item === null) {
      return;
    }
    const key = item.getAttribute('data-alert-key');
    if (key === null) {
      return;
    }
    const entry = entries.find((candidate) => candidate.key === key);
    if (entry === undefined) {
      return;
    }
    void requestFocus(entry);
  }

  listHost.addEventListener('click', (event) => {
    handleActivate(event.target instanceof Element ? event.target : null);
  });
  listHost.addEventListener('keydown', (event) => {
    if (event.key !== 'Enter' && event.key !== ' ') {
      return;
    }
    const target = event.target instanceof Element ? event.target : null;
    if (target === null || target.closest('[data-alert-dismiss]') !== null) {
      return;
    }
    event.preventDefault();
    handleActivate(target);
  });
  clearButton.addEventListener('click', () => {
    view.clear();
  });

  const view: AlertsView = {
    root,
    get entries() {
      return entries;
    },
    push(raw: unknown): AlertEntry | null {
      return applyIncoming(raw);
    },
    dismiss(key: string): void {
      const next = dismissAlert(entries, key);
      if (next === entries) {
        return;
      }
      entries = next;
      focusStates.delete(key);
      render();
      scheduleExpiry();
    },
    clear(): void {
      entries = [];
      focusStates.clear();
      render();
      scheduleExpiry();
    },
    update(): void {
      render();
      scheduleExpiry();
    },
    focusStateOf,
    attach(): () => void {
      const offRaise = options.bridge.on('alert.raise', (payload) => {
        applyIncoming(payload);
      });
      const offError = options.bridge.on('error.report', (payload) => {
        applyIncoming(payload);
      });
      const offFocus = options.bridge.on('focus.done', (payload) => {
        const record = asRecord(payload);
        if (record === null) {
          return;
        }
        const objectId = readNonEmptyString(record['objectId']);
        if (objectId === null) {
          return;
        }
        const ok = record['ok'] !== false;
        for (const entry of entries) {
          // 事实可能晚于 command.result 到达（M11 §3）：pending / done 都允许被事实修正。
          const state = focusStateOf(entry.key);
          if (entry.objectId === objectId && (state === 'pending' || state === 'done')) {
            setFocusState(entry.key, ok ? 'confirmed' : 'failed');
          }
        }
      });
      let detached = false;
      const detach = (): void => {
        if (detached) {
          return;
        }
        detached = true;
        offRaise();
        offError();
        offFocus();
      };
      detachers.push(detach);
      return detach;
    },
    dispose(): void {
      if (expiryTimer !== null) {
        clearTimeout(expiryTimer);
        expiryTimer = null;
      }
      for (const detach of detachers.splice(0, detachers.length)) {
        detach();
      }
      if (fatalOverlay !== null) {
        fatalOverlay.remove();
        fatalOverlay = null;
      }
      root.remove();
    },
  };

  render();
  return view;
}
