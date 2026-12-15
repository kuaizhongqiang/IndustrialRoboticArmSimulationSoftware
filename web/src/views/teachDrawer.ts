/**
 * 示教抽屉（M10 §7）。
 *
 * 安全项（不是体验项）：点动是唯一「持续命令」，松开必须可靠停。
 * 这里做**三重兜底**：`pointerup` + `pointercancel` + `blur`（外加
 * `visibilitychange` 隐藏、键盘 keyup、15 s 无回执看门狗），任一路径都会
 * 发出 `jog.stop`；即使 `jog.start` 尚未回执，也照样发 stop（引擎侧应幂等）。
 *
 * 其余：速度档 1/10/50/100%（切换即生效，切换时先停再按新档重发）、
 * 点位列表（记录 / 重命名 / 删除 / 上移下移）、程序回放 / 暂停 / 停止 / 单步。
 *
 * 点位编辑一律走桥（M11 §3）：`waypoint.rename` / `waypoint.delete` /
 * `waypoint.move`，程序单步走 `program.step`（指令级单步，区别于 `sim.step`
 * 的仿真步）。**禁乐观更新**：等 `command.result{ok:true}` 才改本地列表，
 * 失败保留原状并展示 `code`；权威列表仍以 `waypoint.list` 事实为准
 * （`app/bootstrap.ts` 订阅后调用 `setWaypoints`）。纯函数（载荷与列表变换）
 * 单独导出，便于在 node 环境测试（不触碰 DOM）。
 */
import { createFloatPanel, type FloatPanelHandle } from '../ui/floatPanel';
import { createButton, createSegmented, type ButtonHandle, type SegmentedHandle } from '../ui/button';
import { h, setText } from '../ui/dom';
import { formatElapsedSeconds, formatNumber } from '../ui/format';
import {
  EMPTY_BRIDGE,
  JOINT_COUNT,
  type CommandResultLike,
  type CommandSender,
  type PanelState,
  type WaypointItemLike,
} from '../ui/types';

/** 点动 / 命令超时（ms）。 */
export const JOG_TIMEOUT_MS = 15000;
/** 速度档（% → jog.start.speedScale）。 */
export const SPEED_TIERS = [1, 10, 50, 100] as const;
/** 默认速度档（%）。 */
export const DEFAULT_SPEED_TIER = 50;

/** 点位编辑操作（M10 §7 / M11 §3 的 `waypoint.*`）。 */
export type WaypointEdit =
  | { readonly kind: 'rename'; readonly id: number; readonly name: string }
  | { readonly kind: 'delete'; readonly id: number }
  | { readonly kind: 'move'; readonly id: number; readonly toIndex: number };

/** 一条待发命令（`type` + `payload`；payload 必填，M11 §2）。 */
export interface BridgeCommand {
  readonly type: string;
  readonly payload: Readonly<Record<string, unknown>>;
}

/**
 * 点位编辑 → 命令（载荷形状在此唯一收敛，避免各处手拼字段）。
 *
 * @param edit 编辑操作
 * @returns 命令类型与载荷
 */
export function toWaypointCommand(edit: WaypointEdit): BridgeCommand {
  if (edit.kind === 'rename') {
    return { type: 'waypoint.rename', payload: { id: edit.id, name: edit.name } };
  }
  if (edit.kind === 'delete') {
    return { type: 'waypoint.delete', payload: { id: edit.id } };
  }
  return { type: 'waypoint.move', payload: { id: edit.id, toIndex: edit.toIndex } };
}

/** 程序单步（指令级，M11 §3）：无参数但 payload 必填。 */
export const PROGRAM_STEP_COMMAND: BridgeCommand = { type: 'program.step', payload: {} };

/** 索引夹在 `[0, length-1]`（空列表返回 0）。 */
function clampIndex(index: number, length: number): number {
  if (length <= 0) {
    return 0;
  }
  return Math.min(length - 1, Math.max(0, index));
}

/** 把 id 对应点位移动到 toIndex（不可变；未命中 id 或位置未变时返回原数组）。 */
function moveWaypoint(
  items: readonly WaypointItemLike[],
  id: number,
  toIndex: number,
): readonly WaypointItemLike[] {
  const from = items.findIndex((item) => item.id === id);
  if (from < 0) {
    return items;
  }
  const to = clampIndex(toIndex, items.length);
  if (to === from) {
    return items;
  }
  const next = items.slice();
  const moved = next.splice(from, 1)[0];
  if (moved === undefined) {
    return items;
  }
  next.splice(to, 0, moved);
  return next;
}

/**
 * 应用一次点位编辑（纯函数；未命中 id 时返回原数组）。
 *
 * @param items 当前点位列表
 * @param edit 编辑操作
 * @returns 新列表或原列表
 */
export function applyWaypointEdit(
  items: readonly WaypointItemLike[],
  edit: WaypointEdit,
): readonly WaypointItemLike[] {
  if (edit.kind === 'rename') {
    return items.map((item) => (item.id === edit.id ? { ...item, name: edit.name } : item));
  }
  if (edit.kind === 'delete') {
    const next = items.filter((item) => item.id !== edit.id);
    return next.length === items.length ? items : next;
  }
  return moveWaypoint(items, edit.id, edit.toIndex);
}

/**
 * 按命令回执决定是否更新列表（**禁乐观更新**：`ok !== true` 时原样返回）。
 *
 * @param ok `command.result.ok`
 * @param items 当前点位列表
 * @param edit 编辑操作
 * @returns 新列表或原列表
 */
export function applyWaypointEditOnResult(
  ok: boolean,
  items: readonly WaypointItemLike[],
  edit: WaypointEdit,
): readonly WaypointItemLike[] {
  return ok ? applyWaypointEdit(items, edit) : items;
}

/** 点动坐标系。 */
export type JogFrame = 'joint' | 'cartesian';

/** 程序回放状态（由回执推导，引擎暂无 program.state 消息）。 */
export type ProgramState = 'idle' | 'playing' | 'paused';

/** 点动请求。 */
interface JogRequest {
  readonly frame: JogFrame;
  readonly axis: number;
  readonly direction: 1 | -1;
}

/** 选项。 */
export interface TeachDrawerOptions {
  readonly session: CommandSender;
  readonly timeoutMs?: number;
  /** 点位列表本地变更（重命名 / 删除 / 排序只能前端持久化）。 */
  readonly onWaypointsChange?: (items: readonly WaypointItemLike[]) => void;
  readonly onResult?: (command: string, result: CommandResultLike | undefined) => void;
}

/** 视图句柄。 */
export interface TeachDrawerView {
  readonly el: HTMLElement;
  readonly jogging: boolean;
  setState(state: PanelState): void;
  setWaypoints(items: readonly WaypointItemLike[]): void;
  setProgramState(state: ProgramState): void;
  /** 立即停点动（外部需要强制安全时调用，如页面卸载 / fatal）。 */
  stopJog(reason?: string): void;
  destroy(): void;
}

const AXIS_LABELS: Readonly<Record<JogFrame, readonly string[]>> = {
  joint: ['J1', 'J2', 'J3', 'J4', 'J5', 'J6'],
  cartesian: ['X', 'Y', 'Z', 'RX', 'RY', 'RZ'],
};

/**
 * 创建示教抽屉。
 *
 * @param options 选项
 * @returns 视图句柄
 */
export function createTeachDrawer(options: TeachDrawerOptions): TeachDrawerView {
  const timeoutMs = options.timeoutMs ?? JOG_TIMEOUT_MS;

  const panel: FloatPanelHandle = createFloatPanel({
    title: '示教 / 点动',
    position: 'drawer',
    badge: '抽屉',
    tone: 'warn',
    footer: true,
    // M10 §3：抽屉是「按需展开」而不是常驻；默认收起，避免展开态覆盖底栏右侧的导出等按钮。
    collapsed: true,
  });

  let state: PanelState = { status: 'idle', bridge: EMPTY_BRIDGE, paused: true };
  let frame: JogFrame = 'joint';
  let speedTier = DEFAULT_SPEED_TIER;
  let activeJog: JogRequest | null = null;
  let activeButton: HTMLButtonElement | null = null;
  let activeCell: HTMLElement | null = null;
  let watchdog: ReturnType<typeof setTimeout> | undefined;
  let programState: ProgramState = 'idle';
  let waypoints: WaypointItemLike[] = [];

  const ready = (): boolean => state.status === 'ready';
  const editable = (): boolean => ready() && programState !== 'playing' && activeJog === null;

  /* ---------------- 提示条 ---------------- */
  const messageBox = h('div', {
    class: 'inline-msg',
    attrs: { role: 'status', 'aria-live': 'polite' },
  });
  const message = h('span', { text: '' });
  messageBox.appendChild(message);
  messageBox.hidden = true;

  const notify = (text: string, tone: 'info' | 'warn' | 'error'): void => {
    messageBox.hidden = false;
    messageBox.className = `inline-msg inline-msg--${tone}`;
    setText(message, text);
  };

  /* ---------------- 点动区 ---------------- */
  const frameSeg: SegmentedHandle<JogFrame> = createSegmented<JogFrame>({
    items: [
      { value: 'joint', label: '关节', title: '关节点动 jog.start frame=joint' },
      { value: 'cartesian', label: '笛卡儿', title: '笛卡儿点动 jog.start frame=cartesian' },
    ],
    value: frame,
    ariaLabel: '点动坐标系',
    onChange: (value) => {
      if (activeJog !== null) stopJog('切换坐标系');
      frame = value;
      renderJogGrid();
    },
  });

  const jogGrid = h('div', { class: 'jog-grid' });
  const jogCells: HTMLElement[] = [];

  const renderJogGrid = (): void => {
    jogGrid.textContent = '';
    jogCells.length = 0;
    const labels = AXIS_LABELS[frame];
    for (let i = 0; i < JOINT_COUNT; i += 1) {
      const axis = i + 1;
      const label = labels[i] ?? `A${axis}`;
      const minus = h('button', {
        class: 'btn btn--xs',
        attrs: { type: 'button', 'aria-label': `${label} 负向点动` },
        text: '−',
      });
      const plus = h('button', {
        class: 'btn btn--xs',
        attrs: { type: 'button', 'aria-label': `${label} 正向点动` },
        text: '+',
      });
      const cell = h('div', { class: 'jog-axis' }, [
        minus,
        h('b', { class: 'jog__label', text: label }),
        plus,
      ]);
      bindJogButton(minus, axis, -1, cell);
      bindJogButton(plus, axis, 1, cell);
      jogCells.push(cell);
      jogGrid.appendChild(cell);
    }
    syncDisabled();
  };

  const speedSeg: SegmentedHandle<number> = createSegmented<number>({
    items: SPEED_TIERS.map((tier) => ({
      value: tier,
      label: `${tier}%`,
      title: `jog.start.speedScale=${(tier / 100).toFixed(2)}`,
    })),
    value: speedTier,
    ariaLabel: '点动速度档',
    onChange: (value) => {
      const wasJogging = activeJog !== null;
      if (wasJogging) stopJog('切换速度档');
      speedTier = value;
      notify(
        `速度档 ${value}%（speedScale ${(value / 100).toFixed(2)}）${wasJogging ? ' · 已先停再按新档' : ''}`,
        'info',
      );
    },
  });

  const holdNote = h('div', {
    class: 'hold-note',
    text: '松开即停：pointerup + pointercancel + blur 三重兜底（安全项）；切换档位/坐标系/程序回放会强制 jog.stop',
  });

  /* ---------------- 点位列表 ---------------- */
  const waypointList = h('div', { class: 'u-stack' });
  const waypointEmpty = h('div', { class: 'empty-state' }, [
    h('span', { text: '暂无点位' }),
    h('span', { class: 'u-muted', text: '点动仍可用；记录后等待 waypoint.list 回填' }),
  ]);

  const recordBtn: ButtonHandle = createButton({
    label: '记录当前位形',
    variant: 'primary',
    size: 'sm',
    title: 'waypoint.record',
    onClick: () => {
      if (!ready() || programState === 'playing') return;
      void runCommand('waypoint.record', { name: nextWaypointName() }, '记录点位');
    },
  });

  const nextWaypointName = (): string => {
    const index = waypoints.length + 1;
    return `P${index < 10 ? `0${index}` : String(index)}`;
  };

  const commitWaypoints = (next: WaypointItemLike[]): void => {
    waypoints = next;
    renderWaypoints();
    options.onWaypointsChange?.(waypoints);
  };

  /**
   * 点位编辑：发命令 → 等回执 → 只在 `ok` 时改本地列表（禁乐观更新，M11 §2）。
   *
   * @param edit 编辑操作
   * @param label 提示文案
   * @returns 回执成功与否
   */
  const runWaypointEdit = (edit: WaypointEdit, label: string): Promise<boolean> => {
    if (!editable()) {
      return Promise.resolve(false);
    }
    const command = toWaypointCommand(edit);
    return runCommand(command.type, command.payload, label, () => {
      commitWaypoints(applyWaypointEditOnResult(true, waypoints, edit).slice());
    });
  };

  const renderWaypoints = (): void => {
    waypointList.textContent = '';
    waypointEmpty.hidden = waypoints.length > 0;
    if (waypoints.length === 0) {
      waypointList.appendChild(waypointEmpty);
      return;
    }
    waypoints.forEach((item, index) => {
      const name = h('span', { class: 'waypoint__name', text: item.name });
      const actions = h('div', { class: 'waypoint__actions' });
      const nameCell = h('span', { class: 'u-grow u-row' }, [name]);

      const beginRename = (): void => {
        if (!editable()) return;
        const input = h('input', {
          class: 'waypoint__rename',
          attrs: { type: 'text', value: item.name, 'aria-label': `重命名 ${item.name}` },
        });
        nameCell.textContent = '';
        nameCell.appendChild(input);
        input.focus();
        input.select();
        let settled = false;
        const commit = (): void => {
          if (settled) return;
          settled = true;
          const value = input.value.trim();
          if (value === '' || value === item.name) {
            renderWaypoints();
            return;
          }
          // 输入框保留到回执：ok 时列表换新名，失败/超时回滚为原名（禁乐观更新）
          void runWaypointEdit(
            { kind: 'rename', id: item.id, name: value },
            `重命名 ${item.name} → ${value}`,
          ).then(() => renderWaypoints());
        };
        input.addEventListener('blur', commit);
        input.addEventListener('keydown', (ev) => {
          if (ev.key === 'Enter') {
            ev.preventDefault();
            commit();
          } else if (ev.key === 'Escape') {
            ev.preventDefault();
            settled = true;
            renderWaypoints();
          }
        });
      };
      nameCell.addEventListener('dblclick', beginRename);

      const renameBtn = createButton({
        label: '改名',
        size: 'xs',
        variant: 'ghost',
        title: 'waypoint.rename',
        onClick: beginRename,
      });
      const upBtn = createButton({
        label: '↑',
        size: 'xs',
        variant: 'ghost',
        title: '上移 waypoint.move（toIndex=index-1）',
        onClick: () => {
          if (!editable() || index === 0) return;
          void runWaypointEdit({ kind: 'move', id: item.id, toIndex: index - 1 }, `上移 ${item.name}`);
        },
      });
      const downBtn = createButton({
        label: '↓',
        size: 'xs',
        variant: 'ghost',
        title: '下移 waypoint.move（toIndex=index+1）',
        onClick: () => {
          if (!editable() || index >= waypoints.length - 1) return;
          void runWaypointEdit({ kind: 'move', id: item.id, toIndex: index + 1 }, `下移 ${item.name}`);
        },
      });
      const deleteBtn = createButton({
        label: '删除',
        size: 'xs',
        variant: 'danger',
        title: 'waypoint.delete',
        onClick: () => {
          if (!editable()) return;
          void runWaypointEdit({ kind: 'delete', id: item.id }, `删除 ${item.name}`);
        },
      });

      actions.appendChild(renameBtn.el);
      actions.appendChild(upBtn.el);
      actions.appendChild(downBtn.el);
      actions.appendChild(deleteBtn.el);

      waypointList.appendChild(
        h('div', { class: 'waypoint' }, [
          h('b', { class: 'num', text: `P${index < 9 ? `0${index + 1}` : index + 1}` }),
          nameCell,
          actions,
        ]),
      );
    });
  };

  /* ---------------- 程序回放 ---------------- */
  const playBtn: ButtonHandle = createButton({
    label: '回放',
    variant: 'primary',
    size: 'sm',
    title: 'program.play',
    onClick: () => {
      void runCommand('program.play', {}, '回放', () => {
        programState = 'playing';
      });
    },
  });
  const programPauseBtn: ButtonHandle = createButton({
    label: '暂停',
    variant: 'ghost',
    size: 'sm',
    title: 'program.pause',
    onClick: () => {
      void runCommand('program.pause', {}, '暂停回放', () => {
        programState = 'paused';
      });
    },
  });
  const programStopBtn: ButtonHandle = createButton({
    label: '停止',
    variant: 'danger',
    size: 'sm',
    title: 'program.stop',
    onClick: () => {
      void runCommand('program.stop', {}, '停止回放', () => {
        programState = 'idle';
      });
    },
  });
  const programStepBtn: ButtonHandle = createButton({
    label: '单步',
    variant: 'plain',
    size: 'sm',
    title: '指令级单步 program.step（区别于 sim.step 的仿真步）',
    onClick: () => {
      void runCommand(PROGRAM_STEP_COMMAND.type, PROGRAM_STEP_COMMAND.payload, '程序单步');
    },
  });

  /* ---------------- 命令执行 ---------------- */
  const runCommand = async (
    type: string,
    payload: unknown,
    label: string,
    onOk?: () => void,
  ): Promise<boolean> => {
    if (!ready()) {
      notify(`未就绪（${state.status}）· ${type} 未发送`, 'warn');
      return false;
    }
    try {
      const result = await options.session.sendCommand(type, payload, timeoutMs);
      if (result.ok) {
        // 先落本地状态再提示：`ok` 是唯一更新依据（禁乐观更新，M11 §3）
        onOk?.();
        notify(`${label}：${type} 已回执 ok`, 'info');
      } else {
        notify(`${label}：${type} 失败 · code=${result.code} · ${result.message}`, 'error');
      }
      options.onResult?.(type, result);
      syncDisabled();
      return result.ok;
    } catch (error) {
      const detail = error instanceof Error ? error.message : String(error);
      notify(`${label}：${type} 无回执（${formatElapsedSeconds(timeoutMs)} 超时）· ${detail}`, 'error');
      options.onResult?.(type, undefined);
      syncDisabled();
      return false;
    }
  };

  /* ---------------- 点动（安全项） ---------------- */
  const bindJogButton = (
    button: HTMLButtonElement,
    axis: number,
    direction: 1 | -1,
    cell: HTMLElement,
  ): void => {
    button.addEventListener('pointerdown', (ev) => {
      if (ev.button !== 0) return;
      ev.preventDefault();
      startJog(button, cell, axis, direction);
    });
    // 键盘可达：按住 Space / Enter 即动，松开即停（与 pointer 路径共用 stop）
    button.addEventListener('keydown', (ev) => {
      if (ev.key !== ' ' && ev.key !== 'Enter') return;
      if (ev.repeat) {
        ev.preventDefault();
        return;
      }
      ev.preventDefault();
      startJog(button, cell, axis, direction);
    });
    button.addEventListener('keyup', (ev) => {
      if (ev.key !== ' ' && ev.key !== 'Enter') return;
      ev.preventDefault();
      stopJog('键盘松开');
    });
    button.addEventListener('blur', () => {
      if (activeButton === button) stopJog('点动按钮失焦');
    });
  };

  const startJog = (
    button: HTMLButtonElement,
    cell: HTMLElement,
    axis: number,
    direction: 1 | -1,
  ): void => {
    if (!editable()) {
      if (!ready()) notify('未就绪 · 点动禁用（不会「点了没反应」）', 'warn');
      else if (programState === 'playing') notify('回放中锁定点动 · 停止回放可编辑', 'warn');
      return;
    }
    if (activeJog !== null) stopJog('切换点动轴');
    activeJog = { frame, axis, direction };
    activeButton = button;
    activeCell = cell;
    cell.classList.add('is-held');
    const payload = {
      frame,
      axis,
      direction,
      speedScale: speedTier / 100,
    };
    notify(
      `${frame === 'joint' ? '关节' : '笛卡儿'} ${AXIS_LABELS[frame][axis - 1] ?? axis} ${direction > 0 ? '+' : '−'} · jog.start（speedScale ${payload.speedScale.toFixed(2)}）`,
      'info',
    );

    if (watchdog !== undefined) clearTimeout(watchdog);
    watchdog = setTimeout(() => {
      if (activeJog === null) return;
      notify('jog.start 无回执（15 s）· 已自动 jog.stop', 'error');
      stopJog('看门狗超时');
    }, timeoutMs);

    void options.session
      .sendCommand('jog.start', payload, timeoutMs)
      .then((result) => {
        options.onResult?.('jog.start', result);
        if (!result.ok) {
          notify(`jog.start 失败 · code=${result.code} · 已强制 jog.stop`, 'error');
          stopJog('jog.start 失败');
        }
      })
      .catch((error: unknown) => {
        const detail = error instanceof Error ? error.message : String(error);
        notify(`jog.start 无回执 · ${detail} · 已强制 jog.stop`, 'error');
        stopJog('jog.start 异常');
      });
  };

  const stopJog = (reason = '释放'): void => {
    const jog = activeJog;
    if (jog === null) return;
    activeJog = null;
    if (watchdog !== undefined) {
      clearTimeout(watchdog);
      watchdog = undefined;
    }
    if (activeCell !== null) activeCell.classList.remove('is-held');
    activeCell = null;
    activeButton = null;
    notify(`jog.stop（${reason}）`, 'info');
    // 无论 start 是否已回执，都必须发 stop（安全项，引擎侧应幂等）
    void options.session
      .sendCommand('jog.stop', { frame: jog.frame, axis: jog.axis }, timeoutMs)
      .then((result) => {
        options.onResult?.('jog.stop', result);
        if (!result.ok) notify(`jog.stop 回执失败 · code=${result.code} · 请立即停止回放`, 'error');
      })
      .catch((error: unknown) => {
        const detail = error instanceof Error ? error.message : String(error);
        notify(`jog.stop 无回执 · ${detail} · 引擎可能仍在运动，请断开急停`, 'error');
      });
  };

  // 三重兜底 + 页面隐藏：全部落在 window/document 上，脱离按钮也能触发
  const onPointerUp = (): void => stopJog('pointerup');
  const onPointerCancel = (): void => stopJog('pointercancel');
  const onWindowBlur = (): void => stopJog('window blur');
  const onVisibility = (): void => {
    if (document.visibilityState === 'hidden') stopJog('页面隐藏');
  };
  window.addEventListener('pointerup', onPointerUp);
  window.addEventListener('pointercancel', onPointerCancel);
  window.addEventListener('blur', onWindowBlur);
  document.addEventListener('visibilitychange', onVisibility);

  /* ---------------- 组装 ---------------- */
  panel.body.appendChild(
    h('div', { class: 'u-stack' }, [
      frameSeg.el,
      h('p', { class: 'u-muted', text: '点动（按住即动，松开即停）' }),
      jogGrid,
      h('p', { class: 'u-muted', text: '速度档（切换即生效）' }),
      speedSeg.el,
      holdNote,
      h('hr', { class: 'u-hr' }),
      h('p', { class: 'u-muted', text: '点位列表' }),
      waypointList,
      recordBtn.el,
      h('hr', { class: 'u-hr' }),
      h('p', { class: 'u-muted', text: '程序' }),
      h('div', { class: 'u-row' }, [playBtn.el, programPauseBtn.el, programStopBtn.el, programStepBtn.el]),
      messageBox,
    ]),
  );

  const footerHint = h('span', { class: 'control-bar__cmd-hint', text: '等待 state.snapshot' });
  panel.foot.appendChild(h('div', { class: 'u-row' }, [footerHint]));

  function syncDisabled(): void {
    const canJog = editable();
    for (const cell of jogCells) {
      const buttons = cell.querySelectorAll('button');
      buttons.forEach((btn) => {
        btn.disabled = !canJog;
      });
    }
    speedSeg.setDisabled(!ready());
    frameSeg.setDisabled(!ready() || programState === 'playing');
    recordBtn.setDisabled(!canJog);
    playBtn.setDisabled(!ready() || programState === 'playing' || activeJog !== null);
    programPauseBtn.setDisabled(!ready() || programState !== 'playing');
    programStopBtn.setDisabled(!ready() || programState === 'idle');
    programStepBtn.setDisabled(!ready() || programState === 'playing');
    panel.setGreyed(!ready());
    panel.setStatus(
      activeJog !== null ? 'warn' : ready() ? (programState === 'playing' ? 'brand' : 'ok') : 'offline',
    );
    panel.setBadge(
      activeJog !== null
        ? 'jogging'
        : programState === 'idle'
          ? '抽屉'
          : `程序 · ${programState}`,
    );
    footerHint.textContent =
      state.snapshot === undefined
        ? '等待 state.snapshot'
        : `t ${formatNumber(state.snapshot.simTime, 3)} s · 点位 ${waypoints.length} · 速度 ${speedTier}%`;
  }

  renderJogGrid();
  renderWaypoints();
  syncDisabled();

  return {
    el: panel.el,
    get jogging(): boolean {
      return activeJog !== null;
    },
    setState(next: PanelState): void {
      const previous = state.status;
      state = next;
      if (previous !== 'ready' && next.status === 'ready') {
        notify('就绪：点动与程序控制已解锁', 'info');
      }
      if (next.status !== 'ready' && activeJog !== null) stopJog('引擎未就绪 / 断桥');
      syncDisabled();
    },
    setWaypoints(items: readonly WaypointItemLike[]): void {
      waypoints = items.slice();
      renderWaypoints();
      syncDisabled();
    },
    setProgramState(next: ProgramState): void {
      programState = next;
      if (next === 'playing' && activeJog !== null) stopJog('进入回放');
      syncDisabled();
    },
    stopJog,
    destroy(): void {
      stopJog('视图销毁');
      window.removeEventListener('pointerup', onPointerUp);
      window.removeEventListener('pointercancel', onPointerCancel);
      window.removeEventListener('blur', onWindowBlur);
      document.removeEventListener('visibilitychange', onVisibility);
      if (watchdog !== undefined) clearTimeout(watchdog);
    },
  };
}

/** 快捷键提示（Esc 关闭抽屉由应用层 shell 处理）。 */
export const TEACH_SHORTCUT_HINT = 'Esc 关闭抽屉';
