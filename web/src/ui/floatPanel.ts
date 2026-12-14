/**
 * 玻璃浮层（M10 §11 / mockup v2 两态契约）。
 *
 * - 展开 alpha 0.32、blur 18、saturate 140%，过渡 280 ms（令牌 --dur-float）
 * - 收起缩为胶囊，**DOM 不重建**（只切 class），保证三维画布不被重排
 * - 状态点 / 徽章 / 标题都是文本替换，不重建节点
 */
import { h } from './dom';

/** 浮层状态点语义。 */
export type FloatTone = 'ok' | 'warn' | 'error' | 'info' | 'brand' | 'fatal' | 'offline';

/** 浮层定位修饰符。 */
export type FloatPosition =
  | 'top'
  | 'tl'
  | 'tr'
  | 'tr2'
  | 'bottom'
  | 'drawer'
  | 'wide'
  | 'standalone';

/** 浮层选项。 */
export interface FloatPanelOptions {
  readonly title: string;
  readonly position: FloatPosition;
  readonly badge?: string;
  readonly tone?: FloatTone;
  readonly collapsed?: boolean;
  /** 是否创建页脚容器（键盘提示 / 停更标记等）。 */
  readonly footer?: boolean;
  /** 折叠状态变更回调（用于通知绘制层尺寸变化）。 */
  readonly onToggle?: (collapsed: boolean) => void;
}

/** 浮层句柄。 */
export interface FloatPanelHandle {
  readonly el: HTMLElement;
  readonly body: HTMLElement;
  readonly foot: HTMLElement;
  readonly collapsed: boolean;
  setTitle(title: string): void;
  setBadge(badge: string): void;
  setStatus(tone: FloatTone): void;
  setCollapsed(collapsed: boolean): void;
  /** 未就绪 / 断桥时整面板置灰（保留最后快照，只改视觉）。 */
  setGreyed(greyed: boolean): void;
}

/**
 * 创建浮层骨架。
 *
 * @param options 选项
 * @returns 句柄
 */
export function createFloatPanel(options: FloatPanelOptions): FloatPanelHandle {
  const dot = h('i', { class: `status-dot status-dot--${options.tone ?? 'ok'}` });
  const title = h('span', { class: 'float__title', text: options.title });
  const badge = h('span', { class: 'float__badge', text: options.badge ?? '' });
  const toggle = h('button', {
    class: 'float__toggle',
    attrs: {
      type: 'button',
      'aria-label': '收起或展开浮层',
      'aria-expanded': options.collapsed === true ? 'false' : 'true',
    },
  });

  const head = h('div', { class: 'float__hd' }, [title, badge, dot, toggle]);
  const body = h('div', { class: 'float__bd' });
  const foot = h('div', { class: 'float__ft' });
  if (options.footer !== true) foot.hidden = true;

  const classes = ['float', `float--${options.position}`, options.collapsed === true ? 'is-collapsed' : 'is-expanded'];
  const el = h('section', { class: classes.join(' ') }, [head, body, foot]);

  toggle.addEventListener('click', () => {
    const collapsed = !el.classList.contains('is-collapsed');
    el.classList.toggle('is-collapsed', collapsed);
    el.classList.toggle('is-expanded', !collapsed);
    toggle.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
    toggle.setAttribute('aria-label', collapsed ? '展开浮层' : '收起浮层');
    options.onToggle?.(collapsed);
  });

  return {
    el,
    body,
    foot,
    get collapsed(): boolean {
      return el.classList.contains('is-collapsed');
    },
    setTitle(next: string): void {
      title.textContent = next;
    },
    setBadge(next: string): void {
      badge.textContent = next;
    },
    setStatus(tone: FloatTone): void {
      dot.className = `status-dot status-dot--${tone}`;
    },
    setCollapsed(collapsed: boolean): void {
      el.classList.toggle('is-collapsed', collapsed);
      el.classList.toggle('is-expanded', !collapsed);
      toggle.setAttribute('aria-expanded', collapsed ? 'false' : 'true');
      toggle.setAttribute('aria-label', collapsed ? '展开浮层' : '收起浮层');
      options.onToggle?.(collapsed);
    },
    setGreyed(greyed: boolean): void {
      el.classList.toggle('is-greyed', greyed);
    },
  };
}
