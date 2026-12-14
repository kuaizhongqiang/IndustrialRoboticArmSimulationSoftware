/**
 * 无框架 DOM 构件辅助（零运行时依赖，M10 §2）。
 *
 * 只做 `createElement` / 属性设置 / 文本写入，不使用 `innerHTML`
 * 拼接动态数据，避免注入与 XSS 面。
 */

/** 允许的子节点输入。 */
export type Child = Node | string | number | null | undefined | false;

/** 元素选项。 */
export interface ElementOptions {
  readonly class?: string;
  readonly id?: string;
  readonly title?: string;
  readonly role?: string;
  /** 直接文本（与 children 互斥，优先使用 text）。 */
  readonly text?: string;
  readonly attrs?: Readonly<Record<string, string | number | boolean>>;
  readonly dataset?: Readonly<Record<string, string>>;
  readonly style?: Readonly<Record<string, string>>;
  readonly on?: Readonly<Record<string, (ev: Event) => void>>;
}

/**
 * 创建元素。
 *
 * @param tag 标签名
 * @param opts 选项
 * @param children 子节点
 * @returns 元素
 */
export function h<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  opts: ElementOptions = {},
  children: readonly Child[] = [],
): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (opts.class !== undefined) node.className = opts.class;
  if (opts.id !== undefined) node.id = opts.id;
  if (opts.title !== undefined) node.title = opts.title;
  if (opts.role !== undefined) node.setAttribute('role', opts.role);
  if (opts.attrs !== undefined) {
    for (const [key, value] of Object.entries(opts.attrs)) {
      node.setAttribute(key, typeof value === 'boolean' ? String(value) : String(value));
    }
  }
  if (opts.dataset !== undefined) {
    for (const [key, value] of Object.entries(opts.dataset)) node.dataset[key] = value;
  }
  if (opts.style !== undefined) {
    for (const [key, value] of Object.entries(opts.style)) node.style.setProperty(key, value);
  }
  if (opts.on !== undefined) {
    for (const [type, handler] of Object.entries(opts.on)) node.addEventListener(type, handler);
  }
  if (opts.text !== undefined) node.textContent = opts.text;
  append(node, children);
  return node;
}

/**
 * 追加子节点（忽略 null / undefined / false）。
 *
 * @param parent 父节点
 * @param children 子节点
 * @returns 父节点
 */
export function append(parent: Node, children: readonly Child[]): Node {
  for (const child of children) {
    if (child === null || child === undefined || child === false) continue;
    parent.appendChild(typeof child === 'string' || typeof child === 'number'
      ? document.createTextNode(String(child))
      : child);
  }
  return parent;
}

/**
 * 清空子节点。
 *
 * @param node 目标节点
 */
export function clear(node: Element): void {
  while (node.firstChild !== null) node.removeChild(node.firstChild);
}

/**
 * 安全写文本（`null` 时忽略）。
 *
 * @param node 目标节点
 * @param value 文本
 */
export function setText(node: Element | null, value: string): void {
  if (node !== null) node.textContent = value;
}

/**
 * 切换类名。
 *
 * @param node 目标节点
 * @param name 类名
 * @param on 是否添加
 */
export function toggleClass(node: Element, name: string, on: boolean): void {
  node.classList.toggle(name, on);
}

/**
 * 从当前元素向上查找最近的匹配祖先。
 *
 * @param node 起点
 * @param selector 选择器
 * @returns 祖先元素或 null
 */
export function closest(node: EventTarget | null, selector: string): Element | null {
  if (node === null || !(node instanceof Element)) return null;
  return node.closest(selector);
}

/**
 * 判断键盘事件是否来自可编辑控件（快捷键需让位给输入框）。
 *
 * @param target 事件目标
 * @returns 是否应忽略全局快捷键
 */
export function isEditableTarget(target: EventTarget | null): boolean {
  if (target === null || !(target instanceof HTMLElement)) return false;
  const tag = target.tagName;
  if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return true;
  return target.isContentEditable;
}
