/**
 * 按钮与分段开关（无状态控件）。
 *
 * 命令按钮遵守 M10 §6：**禁止乐观更新** —— 点击后只进入 `busy`（禁用 + 转圈），
 * 真正的状态切换由调用方在收到 `command.result.ok` 后调用 `setActive`。
 */
import { h } from './dom';

/** 按钮外观。 */
export type ButtonVariant = 'plain' | 'primary' | 'ghost' | 'danger' | 'active';

/** 按钮尺寸。 */
export type ButtonSize = 'xs' | 'sm' | 'md';

/** 按钮选项。 */
export interface ButtonOptions {
  readonly label: string;
  readonly variant?: ButtonVariant;
  readonly size?: ButtonSize;
  readonly title?: string;
  readonly ariaLabel?: string;
  readonly disabled?: boolean;
  readonly onClick?: (ev: MouseEvent) => void;
  /** 按住类交互（点动）需要 pointerdown/up 自行绑定，这里只保留 onClick。 */
}

/** 按钮句柄。 */
export interface ButtonHandle {
  readonly el: HTMLButtonElement;
  readonly label: string;
  setLabel(label: string): void;
  setDisabled(disabled: boolean): void;
  setBusy(busy: boolean): void;
  setActive(active: boolean): void;
  setTitle(title: string): void;
  readonly disabled: boolean;
  readonly busy: boolean;
}

const SIZE_CLASS: Readonly<Record<ButtonSize, string>> = {
  xs: 'btn--xs',
  sm: '',
  md: 'btn--md',
};

const VARIANT_CLASS: Readonly<Record<ButtonVariant, string>> = {
  plain: '',
  primary: 'btn--primary',
  ghost: 'btn--ghost',
  danger: 'btn--danger',
  active: 'btn--active',
};

/**
 * 创建按钮。
 *
 * @param options 选项
 * @returns 句柄
 */
export function createButton(options: ButtonOptions): ButtonHandle {
  let busy = false;
  let manualDisabled = options.disabled ?? false;

  const classes = ['btn'];
  const sizeClass = SIZE_CLASS[options.size ?? 'sm'];
  if (sizeClass !== '') classes.push(sizeClass);
  const variantClass = VARIANT_CLASS[options.variant ?? 'plain'];
  if (variantClass !== '') classes.push(variantClass);

  const el = h('button', {
    class: classes.join(' '),
    attrs: { type: 'button' },
    text: options.label,
  });
  if (options.title !== undefined) el.title = options.title;
  if (options.ariaLabel !== undefined) el.setAttribute('aria-label', options.ariaLabel);
  if (manualDisabled) el.disabled = true;

  if (options.onClick !== undefined) {
    el.addEventListener('click', (ev) => {
      if (el.disabled) return;
      options.onClick?.(ev);
    });
  }

  const syncDisabled = (): void => {
    el.disabled = manualDisabled || busy;
    el.setAttribute('aria-busy', busy ? 'true' : 'false');
  };

  return {
    el,
    get label(): string {
      return el.textContent ?? '';
    },
    get disabled(): boolean {
      return el.disabled;
    },
    get busy(): boolean {
      return busy;
    },
    setLabel(label: string): void {
      el.textContent = label;
    },
    setDisabled(disabled: boolean): void {
      manualDisabled = disabled;
      syncDisabled();
    },
    setBusy(next: boolean): void {
      busy = next;
      el.classList.toggle('is-busy', busy);
      syncDisabled();
    },
    setActive(next: boolean): void {
      el.classList.toggle('btn--active', next);
    },
    setTitle(title: string): void {
      el.title = title;
    },
  };
}

/** 分段开关项。 */
export interface SegmentedItem<T extends string | number> {
  readonly value: T;
  readonly label: string;
  readonly title?: string;
}

/** 分段开关选项。 */
export interface SegmentedOptions<T extends string | number> {
  readonly items: readonly SegmentedItem<T>[];
  readonly value: T;
  readonly ariaLabel?: string;
  /** 选中回调（不含禁用态判断，禁用时不会触发）。 */
  readonly onChange?: (value: T) => void;
}

/** 分段开关句柄。 */
export interface SegmentedHandle<T extends string | number> {
  readonly el: HTMLElement;
  get value(): T;
  setValue(value: T): void;
  setDisabled(disabled: boolean): void;
  readonly disabled: boolean;
}

/**
 * 创建分段开关（速度档、关节/笛卡儿切换）。
 *
 * @param options 选项
 * @returns 句柄
 */
export function createSegmented<T extends string | number>(
  options: SegmentedOptions<T>,
): SegmentedHandle<T> {
  let value = options.value;
  let disabled = false;
  const buttons: { item: SegmentedItem<T>; el: HTMLButtonElement }[] = [];

  const el = h('div', {
    class: 'speed-tiers',
    role: 'group',
  });
  if (options.ariaLabel !== undefined) el.setAttribute('aria-label', options.ariaLabel);

  const sync = (): void => {
    for (const entry of buttons) {
      entry.el.classList.toggle('btn--active', entry.item.value === value);
      entry.el.setAttribute('aria-pressed', entry.item.value === value ? 'true' : 'false');
      entry.el.disabled = disabled;
    }
  };

  for (const item of options.items) {
    const btn = h('button', {
      class: 'btn btn--xs',
      attrs: { type: 'button' },
      text: item.label,
    });
    if (item.title !== undefined) btn.title = item.title;
    btn.addEventListener('click', () => {
      if (disabled || item.value === value) return;
      value = item.value;
      sync();
      options.onChange?.(value);
    });
    buttons.push({ item, el: btn });
    el.appendChild(btn);
  }
  sync();

  return {
    el,
    get value(): T {
      return value;
    },
    get disabled(): boolean {
      return disabled;
    },
    setValue(next: T): void {
      value = next;
      sync();
    },
    setDisabled(next: boolean): void {
      disabled = next;
      sync();
    },
  };
}
