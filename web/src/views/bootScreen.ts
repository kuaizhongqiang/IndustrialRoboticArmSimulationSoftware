/**
 * 启动视图（M10 §10：`idle → loading(产物进度) → booting（引擎启动链）→ ready`，失败走 fatal）。
 *
 * 三条纪律：
 * 1. 就绪唯一判据是 `boot.ready`（FR-M10-09），Web 不自行推断；阶段 R 起引擎实例创建
 *    （`createUnityInstance` 返回）只进入 `booting`，仍要等 `0_Setup` 启动链完成后的 `boot.ready`；
 * 2. 失败路径**不得停留在加载遮罩**：fatal 一定给出原因清单与重试入口；
 * 3. fatal 文案要能定位（WebGL 2.0 缺失 / 构建产物 404 / 桥缺失），不白屏。
 */
import { createButton } from '../ui/button';
import { h, setText } from '../ui/dom';
import { formatPercent } from '../ui/format';
import type { ViewStatus } from '../ui/types';

/** fatal 原因清单。 */
export interface FatalDetail {
  readonly title: string;
  readonly bullets: readonly string[];
}

/** 选项。 */
export interface BootScreenOptions {
  /** fatal 重试（重新检测 WebGL / 重新拉构建产物）。 */
  readonly onRetry?: () => void;
  /** ready 后进入仿真（隐藏遮罩）。 */
  readonly onEnter?: () => void;
}

/** 输入。 */
export interface BootScreenInput {
  readonly status: ViewStatus;
  /** 0–1 加载进度（loading 用）。 */
  readonly progress?: number;
  readonly fatal?: FatalDetail;
}

/** 视图句柄。 */
export interface BootScreenView {
  readonly el: HTMLElement;
  readonly visible: boolean;
  setState(input: BootScreenInput): void;
  show(): void;
  hide(): void;
}

/**
 * 创建启动三态视图。
 *
 * @param options 选项
 * @returns 视图句柄
 */
export function createBootScreen(options: BootScreenOptions = {}): BootScreenView {
  const dot = h('i', { class: 'status-dot status-dot--brand' });
  const title = h('span', { class: 'float__title', text: '加载中' });
  const badge = h('span', { class: 'float__badge', text: 'boot — loading' });

  const progressFill = h('i', { style: { width: '0%' } });
  const progressBar = h('div', { class: 'progress' }, [progressFill]);
  const loadingText = h('p', { class: 'boot-msg', text: '正在加载 WebGL 引擎与构建产物…' });
  const loadingHint = h('p', {
    class: 'u-muted',
    text: 'idle → loading（产物进度）→ booting（引擎启动链）→ ready；失败不留停在遮罩',
  });
  const skeleton = h('div', { class: 'u-stack' }, [
    h('div', { class: 'skeleton', style: { width: '80%' } }),
    h('div', { class: 'skeleton', style: { width: '60%' } }),
  ]);
  const loadingSection = h('div', { class: 'u-stack' }, [
    loadingText,
    progressBar,
    skeleton,
    loadingHint,
  ]);

  const readyHint = h('p', { class: 'boot-msg' }, [
    h('i', { class: 'status-dot status-dot--ok' }),
    h('span', { text: ' boot.ready 已收到（就绪唯一判据）' }),
  ]);
  const protocolValue = h('span', { class: 'kv__v num', text: 'v1' });
  const buildValue = h('span', { class: 'kv__v num', text: '—' });
  const enterBtn = createButton({
    label: '进入仿真',
    variant: 'primary',
    size: 'sm',
    onClick: () => options.onEnter?.(),
  });
  const readySection = h('div', { class: 'u-stack' }, [
    readyHint,
    enterBtn.el,
    h('div', { class: 'kv' }, [h('span', { class: 'kv__k', text: 'protocol' }), protocolValue]),
    h('div', { class: 'kv' }, [h('span', { class: 'kv__k', text: 'buildId' }), buildValue]),
    h('p', { class: 'u-muted', text: '以 state.snapshot 为准' }),
  ]);
  readySection.hidden = true;

  const fatalBadge = h('span', { class: 'badge badge--fatal', text: 'FATAL' });
  const fatalTitle = h('p', { class: 'boot-msg', text: 'WebGL 2.0 不可用' });
  const fatalList = h('ul', { class: 'boot-view__list' });
  const retryBtn = createButton({
    label: '重新检测',
    variant: 'danger',
    size: 'sm',
    onClick: () => options.onRetry?.(),
  });
  const fatalSection = h('div', { class: 'u-stack' }, [
    fatalBadge,
    fatalTitle,
    fatalList,
    retryBtn.el,
    h('p', { class: 'u-muted', text: '列出浏览器要求与 404 具体路径，不白屏' }),
  ]);
  fatalSection.hidden = true;

  const card = h('section', { class: 'boot-card', attrs: { role: 'status' } }, [
    h('div', { class: 'float__hd' }, [title, badge, dot]),
    h('div', { class: 'float__bd' }, [loadingSection, readySection, fatalSection]),
  ]);

  const el = h('div', { class: 'boot-view' }, [card]);
  el.hidden = true;

  let lastStatus: ViewStatus = 'idle';
  let dismissed = false;

  const paint = (input: BootScreenInput): void => {
    lastStatus = input.status;
    const isFatal = input.status === 'fatal';
    const isReady = input.status === 'ready';
    const isLoading = !isFatal && !isReady;

    loadingSection.hidden = !isLoading;
    readySection.hidden = !isReady;
    fatalSection.hidden = !isFatal;

    // 进入仿真后遮罩保持隐藏：后续 state.snapshot 触发的重绘不得把遮罩再盖回按钮上。
    // fatal 出现时重新显示，保证失败路径不停留在遮罩之外。
    if (!isReady) {
      dismissed = false;
    }
    el.hidden = dismissed;

    if (isReady) {
      title.textContent = '就绪';
      badge.textContent = 'boot — ready';
      dot.className = 'status-dot status-dot--ok';
      return;
    }
    if (isFatal) {
      const detail = input.fatal ?? {
        title: '启动失败（原因未上报）',
        bullets: ['检查浏览器是否启用 WebGL 2.0', '检查构建产物是否已发布', '检查桥脚本是否加载'],
      };
      title.textContent = '致命错误';
      badge.textContent = 'boot — fatal';
      dot.className = 'status-dot status-dot--fatal';
      setText(fatalTitle, detail.title);
      fatalList.textContent = '';
      for (const bullet of detail.bullets) {
        fatalList.appendChild(h('li', { text: bullet }));
      }
      return;
    }

    const progress = Math.min(1, Math.max(0, input.progress ?? 0));
    const isBooting = input.status === 'booting';
    title.textContent = input.status === 'idle' ? '准备加载' : isBooting ? '引擎启动中' : '加载中';
    badge.textContent = `boot — ${input.status}`;
    dot.className = 'status-dot status-dot--brand';
    progressFill.style.width = `${Math.round((isBooting ? 1 : progress) * 100)}%`;
    setText(
      loadingText,
      isBooting
        ? '引擎实例已创建，正在装载 Addressables 资产与初始工况…（等待 boot.ready）'
        : `正在加载 WebGL 引擎与构建产物… ${formatPercent(progress, 0)}`,
    );
  };

  return {
    el,
    get visible(): boolean {
      return !el.hidden;
    },
    setState(input: BootScreenInput): void {
      paint(input);
    },
    show(): void {
      paint({ status: lastStatus });
    },
    hide(): void {
      dismissed = true;
      el.hidden = true;
    },
  };
}
