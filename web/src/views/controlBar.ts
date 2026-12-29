/**
 * 仿真控制栏（M10 §6）。
 *
 * 纪律（逐条落地）：
 * 1. 一切命令走 `session.sendCommand(type, payload, timeoutMs)`，id 由 session 生成；
 * 2. **禁止乐观更新**：点击后按钮只进入 busy，状态切换发生在 `command.result.ok` 之后；
 *    失败则回滚并显示稳定错误码 `code`；
 * 3. 15 s 超时提示「引擎无响应」，并展示桥统计便于定位；
 * 4. 未就绪（`status !== 'ready'`）全部禁用，而不是「点了没反应」；
 * 5. 时间倍率 1×/2×/4×/8× 走 `sim.timeScale` 命令（等 `command.result`）；「实际倍率 / 子步 / 丢帧」只读快照。
 */
import { createFloatPanel, type FloatPanelHandle } from '../ui/floatPanel';
import { createButton, type ButtonHandle } from '../ui/button';
import { openConfirm } from '../ui/modal';
import { h, isEditableTarget, setText } from '../ui/dom';
import { PLACEHOLDER, formatElapsedSeconds, formatInteger, formatSimTime } from '../ui/format';
import {
  TIME_SCALE_OPTIONS,
  formatTimeScale,
  timeScaleButtonStates,
  timeScaleReadout,
} from './simRate';
import {
  EMPTY_BRIDGE,
  type BridgeStatsLike,
  type CommandSender,
  type PanelState,
} from '../ui/types';

/** 命令超时（ms）：M10 §6 固定 15 s。 */
export const COMMAND_TIMEOUT_MS = 15000;

/** 控制栏支持的命令。 */
export type SimCommand = 'sim.resume' | 'sim.pause' | 'sim.step' | 'sim.reset' | 'sim.timeScale';

/** 导出 CSV 参数（`telemetry.export` payload）。 */
export interface ExportOptions {
  readonly columns: readonly string[];
  /** 导出格式，契约示例为 `csv`。 */
  readonly format: string;
}

/** 导出回执（数据本体走独立的 `telemetry.data` 分块事实，不在回执里）。 */
export interface ExportResult {
  readonly ok: boolean;
  readonly code: string;
  readonly message: string;
  readonly timedOut: boolean;
}

/** 选项。 */
export interface ControlBarOptions {
  readonly session: CommandSender;
  readonly timeoutMs?: number;
  /** 每个命令的最终回执（成功或失败）回调，便于应用层统一提示。 */
  readonly onResult?: (command: SimCommand, result: ControlResult) => void;
  /** 是否自动绑定 Space / → / R 快捷键（默认 true）。 */
  readonly shortcuts?: boolean;
  /**
   * 提供后渲染「导出 CSV」按钮：`telemetry.export` 现在同样等 `command.result`
   * （M11 §3 统一回执），数据本体由应用层订阅 `telemetry.data` 分块后落盘。
   * 不提供则**不渲染按钮**（避免点下去没有下载能力）。
   */
  readonly export?: ExportOptions;
  readonly onExport?: (result: ExportResult) => void;
}

/** 控制结果（统一错误形态，不抛异常到界面）。 */
export interface ControlResult {
  readonly command: SimCommand;
  readonly ok: boolean;
  readonly code: string;
  readonly message: string;
  /** 是否超时（引擎无响应）。 */
  readonly timedOut: boolean;
}

/** 视图句柄。 */
export interface ControlBarView {
  readonly el: HTMLElement;
  readonly busy: boolean;
  setState(state: PanelState): void;
  /** 走二次确认的复位（供 R 键与其它面板复用）。 */
  requestReset(): Promise<boolean>;
  destroy(): void;
}

/** 超时哨兵（不依赖 session 实现是否 reject）。 */
class TimeoutError extends Error {
  constructor(readonly ms: number) {
    super(`命令超时（${formatElapsedSeconds(ms)}）`);
    this.name = 'TimeoutError';
  }
}

/**
 * 创建控制栏面板。
 *
 * @param options 选项
 * @returns 视图句柄
 */
export function createControlBar(options: ControlBarOptions): ControlBarView {
  const timeoutMs = options.timeoutMs ?? COMMAND_TIMEOUT_MS;
  const panel: FloatPanelHandle = createFloatPanel({
    title: '仿真控制',
    position: 'bottom',
    badge: 'sim.*',
    tone: 'ok',
    footer: true,
  });

  let state: PanelState = {
    status: 'idle',
    bridge: EMPTY_BRIDGE,
    paused: true,
  };
  let pending: SimCommand | null = null;
  /** `command.result.ok` 后的本地期望，下一次快照对齐后清空。 */
  let overridePaused: boolean | null = null;
  /** 正在等待回执的目标倍率（仅用于按钮 busy/禁用，不改实际倍率）。 */
  let pendingScale: number | null = null;

  const clock = h('span', { class: 'readout readout--sm num', text: `帧 ${PLACEHOLDER}` });
  const clockTime = h('span', { class: 'num u-muted', text: `t ${PLACEHOLDER} s` });
  const phase = h('span', { class: 'u-truncate', text: '工况：—' });
  const scaleReadout = h('span', { class: 'num', text: '实际 — · 子步 — · 丢帧 —' });
  const bridgeText = h('span', { class: 'num', text: '桥 sent 0 · drop 0 · mal 0 · unk 0' });
  const cmdHint = h('span', { class: 'control-bar__cmd-hint' });
  const message = h('span', { class: 'u-grow' });
  const messageBox = h('div', { class: 'inline-msg', attrs: { role: 'status', 'aria-live': 'polite' } }, [
    message,
  ]);
  messageBox.hidden = true;

  const effectivePaused = (): boolean => overridePaused ?? state.paused;
  const ready = (): boolean => state.status === 'ready';

  /**
   * 统一命令调用：一律等 `command.result`（M11 §3），自带 15 s 兜底超时，
   * 不把异常抛给界面。
   */
  const callCommand = async (
    type: string,
    payload: unknown,
  ): Promise<{ ok: boolean; code: string; message: string; timedOut: boolean }> => {
    let timer: ReturnType<typeof setTimeout> | undefined;
    try {
      const timeout = new Promise<never>((_, reject) => {
        timer = setTimeout(() => reject(new TimeoutError(timeoutMs)), timeoutMs);
      });
      const receipt = await Promise.race([
        options.session.sendCommand(type, payload, timeoutMs),
        timeout,
      ]);
      return { ok: receipt.ok, code: receipt.code, message: receipt.message, timedOut: false };
    } catch (error) {
      if (error instanceof TimeoutError) {
        return {
          ok: false,
          code: 'timeout',
          message: `${formatElapsedSeconds(error.ms)} 无回执：引擎无响应`,
          timedOut: true,
        };
      }
      return {
        ok: false,
        code: 'send_failed',
        message: error instanceof Error ? error.message : String(error),
        timedOut: false,
      };
    } finally {
      if (timer !== undefined) clearTimeout(timer);
    }
  };

  const send = async (command: SimCommand, payload: unknown, expectedPaused?: boolean): Promise<void> => {
    if (pending !== null || pendingScale !== null) return;
    pending = command;
    messageBox.hidden = true;
    syncButtons();
    const label = command.replace('sim.', '');

    const raw = await callCommand(command, payload);
    const result: ControlResult = { command, ...raw };
    pending = null;

    if (result.ok && expectedPaused !== undefined) overridePaused = expectedPaused;
    if (!result.ok) overridePaused = null;
    showResult(result, label);
    syncButtons();
    options.onResult?.(command, result);
  };

  /** 时间倍率：等 `command.result`；按钮 active 仍只由快照 timeScale 决定（禁止乐观更新）。 */
  const sendTimeScale = async (scale: number): Promise<void> => {
    if (pending !== null || pendingScale !== null) return;
    pendingScale = scale;
    messageBox.hidden = true;
    syncButtons();
    const raw = await callCommand('sim.timeScale', { scale });
    const result: ControlResult = { command: 'sim.timeScale', ...raw };
    pendingScale = null;
    showResult(result, `timeScale ${formatTimeScale(scale)}`);
    syncButtons();
    options.onResult?.(result.command, result);
  };

  /** 导出 CSV：回执只代表「已受理」，数据由 `telemetry.data` 分块另行推送。 */
  let exportPending = false;
  const runExport = async (): Promise<void> => {
    const config = options.export;
    if (config === undefined || exportPending) return;
    if (!ready()) {
      notify('未就绪 · 导出未发送', 'warn');
      return;
    }
    exportPending = true;
    messageBox.hidden = true;
    syncButtons();
    const raw = await callCommand('telemetry.export', {
      columns: [...config.columns],
      format: config.format,
    });
    exportPending = false;
    messageBox.hidden = false;
    messageBox.className = `inline-msg ${raw.ok ? 'inline-msg--info' : 'inline-msg--error'}`;
    if (raw.ok) {
      setText(message, 'telemetry.export 已回执 ok · 数据分块 telemetry.data 随后推送（下载由应用层完成）');
    } else if (raw.timedOut) {
      setText(message, `引擎无响应 · ${raw.message} · ${bridgeSummary(state.bridge)}`);
    } else {
      setText(message, `telemetry.export 失败 · code=${raw.code} · ${raw.message}`);
    }
    syncButtons();
    options.onExport?.(raw);
  };

  /** 非 sim.* 命令的内联提示（与 showResult 同形，但不改按钮激活态）。 */
  const notify = (text: string, tone: 'info' | 'warn' | 'error'): void => {
    messageBox.hidden = false;
    messageBox.className = `inline-msg inline-msg--${tone}`;
    setText(message, text);
  };

  const showResult = (result: ControlResult, label: string): void => {
    messageBox.hidden = false;
    messageBox.className = `inline-msg ${result.ok ? 'inline-msg--info' : 'inline-msg--error'}`;
    if (result.ok) {
      setText(message, `sim.${label} 已回执 ok（id 由 session 生成）`);
    } else if (result.timedOut) {
      setText(
        message,
        `引擎无响应 · ${result.message} · ${bridgeSummary(state.bridge)}`,
      );
    } else {
      setText(message, `sim.${label} 失败 · code=${result.code} · ${result.message}`);
    }
  };

  const resumeBtn: ButtonHandle = createButton({
    label: '继续',
    variant: 'primary',
    title: 'sim.resume（Space）',
    onClick: () => {
      void send('sim.resume', {}, false);
    },
  });
  const pauseBtn: ButtonHandle = createButton({
    label: '暂停',
    variant: 'active',
    title: 'sim.pause（Space）',
    onClick: () => {
      void send('sim.pause', {}, true);
    },
  });
  const stepBtn: ButtonHandle = createButton({
    label: '单步',
    variant: 'plain',
    title: 'sim.step（→）',
    onClick: () => {
      void send('sim.step', { count: 1 }, true);
    },
  });
  const resetBtn: ButtonHandle = createButton({
    label: '复位',
    variant: 'danger',
    title: 'sim.reset（R，需二次确认）',
    onClick: () => {
      void requestReset();
    },
  });
  const scaleButtons = TIME_SCALE_OPTIONS.map((scale) => ({
    scale,
    handle: createButton({
      label: formatTimeScale(scale),
      size: 'xs',
      variant: 'plain',
      title: `sim.timeScale scale=${scale}（实际倍率以快照为准）`,
      ariaLabel: `时间倍率 ${formatTimeScale(scale)}`,
      onClick: () => {
        void sendTimeScale(scale);
      },
    }),
  }));

  const exportBtn: ButtonHandle | undefined =
    options.export === undefined
      ? undefined
      : createButton({
          label: '导出 CSV',
          variant: 'ghost',
          size: 'xs',
          title: 'telemetry.export（等 command.result；数据分块 telemetry.data 另行推送）',
          onClick: () => {
            void runExport();
          },
        });

  panel.body.appendChild(
    h('div', { class: 'u-stack' }, [
      h('div', { class: 'control-bar__group' }, [
        resumeBtn.el,
        pauseBtn.el,
        stepBtn.el,
        resetBtn.el,
        h('span', { class: 'control-bar__sep' }),
        h(
          'span',
          { class: 'control-bar__rate', attrs: { role: 'group', 'aria-label': '时间倍率' } },
          scaleButtons.map((entry) => entry.handle.el),
        ),
        h('span', { class: 'control-bar__sep' }),
        h('span', { class: 'control-bar__clock' }, [clock, clockTime]),
        h('span', { class: 'control-bar__sep' }),
        cmdHint,
      ]),
      h('div', { class: 'control-bar__strip' }, [
        phase,
        scaleReadout,
        bridgeText,
        exportBtn === undefined ? null : exportBtn.el,
      ]),
      messageBox,
    ]),
  );

  panel.foot.appendChild(
    h('div', { class: 'u-row' }, [
      h('span', { class: 'kbd', text: 'Space' }),
      h('span', { class: 'u-muted', text: '暂停/继续' }),
      h('span', { class: 'kbd', text: '→' }),
      h('span', { class: 'u-muted', text: '单步' }),
      h('span', { class: 'kbd', text: 'R' }),
      h('span', { class: 'u-muted', text: '复位（二次确认）' }),
      h('span', { class: 'u-grow' }),
      h('span', { class: 'u-muted', text: '命令必等 command.result 回执，无乐观更新' }),
    ]),
  );

  const syncButtons = (): void => {
    const canControl = ready() && pending === null && pendingScale === null;
    const paused = effectivePaused();

    resumeBtn.setDisabled(!canControl || !paused);
    pauseBtn.setDisabled(!canControl || paused);
    stepBtn.setDisabled(!canControl);
    resetBtn.setDisabled(!canControl);

    resumeBtn.setBusy(pending === 'sim.resume');
    pauseBtn.setBusy(pending === 'sim.pause');
    stepBtn.setBusy(pending === 'sim.step');
    resetBtn.setBusy(pending === 'sim.reset');

    const scaleStates = timeScaleButtonStates(
      state.snapshot?.timeScale,
      pendingScale,
      ready() && pending === null && pendingScale === null,
    );
    for (let index = 0; index < scaleButtons.length; index++) {
      const entry = scaleButtons[index];
      const buttonState = scaleStates[index];
      if (entry === undefined || buttonState === undefined) continue;
      entry.handle.setDisabled(buttonState.disabled);
      entry.handle.setBusy(buttonState.busy);
      entry.handle.setActive(buttonState.active);
    }

    // 导出不占用 sim 命令槽位，避免导出失败把仿真控制一起锁住
    exportBtn?.setBusy(exportPending);
    exportBtn?.setDisabled(!ready() || exportPending);

    if (pending !== null) {
      cmdHint.textContent = `等待 ${pending} 回执（≤${formatElapsedSeconds(timeoutMs)}）`;
    } else if (pendingScale !== null) {
      cmdHint.textContent = `等待 sim.timeScale ${formatTimeScale(pendingScale)} 回执（≤${formatElapsedSeconds(timeoutMs)}）`;
    } else if (!ready()) {
      cmdHint.textContent = `等待就绪（${state.status}）· 命令已禁用`;
    } else {
      cmdHint.textContent = paused ? '已暂停 · 可继续或单步' : '运行中 · 可暂停';
    }

    const anyPending = pending !== null || pendingScale !== null;
    panel.setStatus(anyPending ? 'warn' : ready() ? (paused ? 'ok' : 'brand') : 'offline');
    panel.setBadge(anyPending ? 'pending' : 'sim.*');
    panel.setGreyed(!ready());
  };

  const requestReset = async (): Promise<boolean> => {
    if (!ready() || pending !== null) return false;
    const confirmed = await openConfirm({
      title: '确认复位仿真？',
      message: '复位将丢弃当前示教程序进度与点位状态，此操作不可撤销。',
      hint: 'sim.reset',
      confirmLabel: '确认复位',
      danger: true,
    });
    if (!confirmed) return false;
    await send('sim.reset', {}, false);
    return true;
  };

  const bridgeSummary = (bridge: BridgeStatsLike): string =>
    `桥 sent ${bridge.sent} · drop ${bridge.dropped} · mal ${bridge.malformed} · unk ${bridge.unknown}`;

  syncButtons();

  const unbind = (): void => {
    document.removeEventListener('keydown', onKeyDown);
  };

  function onKeyDown(ev: KeyboardEvent): void {
    if (ev.defaultPrevented || ev.ctrlKey || ev.metaKey || ev.altKey) return;
    if (isEditableTarget(ev.target)) return;
    // 模态打开时让位于模态（Esc / Enter 归模态）
    if (document.querySelector('.modal__backdrop') !== null) return;
    // 聚焦在按钮上时，Space/Enter 交给按钮自身
    if (ev.target instanceof HTMLElement && ev.target.closest('button') !== null) {
      if (ev.key === ' ' || ev.key === 'Enter') return;
    }
    if (ev.key === ' ') {
      if (!ready() || pending !== null) return;
      ev.preventDefault();
      if (effectivePaused()) void send('sim.resume', {}, false);
      else void send('sim.pause', {}, true);
      return;
    }
    if (ev.key === 'ArrowRight') {
      if (!ready() || pending !== null) return;
      ev.preventDefault();
      void send('sim.step', { count: 1 }, true);
      return;
    }
    if (ev.key === 'r' || ev.key === 'R') {
      if (!ready() || pending !== null) return;
      ev.preventDefault();
      void requestReset();
    }
  }

  if (options.shortcuts !== false) document.addEventListener('keydown', onKeyDown);

  return {
    el: panel.el,
    get busy(): boolean {
      return pending !== null;
    },
    setState(next: PanelState): void {
      // 快照到达后，本地期望与实际一致则清掉期望，回到「以引擎为准」
      if (next.snapshot !== undefined && overridePaused !== null && next.snapshot.paused === overridePaused) {
        overridePaused = null;
      }
      state = next;
      const snapshot = next.snapshot;
      clock.textContent = `帧 ${formatInteger(snapshot?.frameIndex)}`;
      clockTime.textContent = `t ${formatSimTime(snapshot?.simTime)} s`;
      phase.textContent = `工况：${snapshot?.phase ?? '—'}`;
      scaleReadout.textContent = timeScaleReadout(snapshot);
      bridgeText.textContent = bridgeSummary(next.bridge);
      syncButtons();
    },
    requestReset,
    destroy(): void {
      unbind();
    },
  };
}
