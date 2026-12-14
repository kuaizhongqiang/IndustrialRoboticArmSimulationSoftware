/**
 * 二次确认模态（M10 §6：复位需二次确认；M10 §11：锁输入、一屏一个、Esc 出口）。
 *
 * 只提供 Promise 语义，不持有业务规则：调用方 `await` 布尔结果后再发命令。
 */
import { h } from './dom';
import { createButton } from './button';

/** 确认框选项。 */
export interface ConfirmOptions {
  readonly title: string;
  readonly message: string;
  readonly confirmLabel?: string;
  readonly cancelLabel?: string;
  /** 危险操作（确认按钮用 danger 样式）。 */
  readonly danger?: boolean;
  /** 挂载点，默认 `document.body`。 */
  readonly parent?: HTMLElement;
  /** 命令行提示（等宽小字），如 `sim.reset`。 */
  readonly hint?: string;
}

/**
 * 打开阻塞式确认框。
 *
 * @param options 选项
 * @returns `true` = 确认，`false` = 取消 / Esc / 点遮罩
 */
export function openConfirm(options: ConfirmOptions): Promise<boolean> {
  return new Promise<boolean>((resolve) => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    let settled = false;

    const finish = (value: boolean): void => {
      if (settled) return;
      settled = true;
      document.removeEventListener('keydown', onKeyDown, true);
      backdrop.remove();
      if (previous !== null && previous.isConnected) previous.focus();
      resolve(value);
    };

    const onKeyDown = (ev: KeyboardEvent): void => {
      if (ev.key !== 'Escape') return;
      ev.preventDefault();
      ev.stopPropagation();
      finish(false);
    };

    const confirmBtn = createButton({
      label: options.confirmLabel ?? '确认',
      variant: options.danger === true ? 'danger' : 'primary',
      size: 'sm',
      onClick: () => finish(true),
    });
    const cancelBtn = createButton({
      label: options.cancelLabel ?? '取消 (Esc)',
      variant: 'plain',
      size: 'sm',
      onClick: () => finish(false),
    });

    const dialog = h(
      'div',
      {
        class: 'modal__dialog',
        attrs: { role: 'dialog', 'aria-modal': 'true', 'aria-label': options.title },
      },
      [
        h('div', { class: 'modal__head' }, [
          h('span', { text: options.title }),
          h('span', { class: 'badge badge--warn', text: '阻塞式' }),
        ]),
        h('div', { class: 'modal__body' }, [
          h('p', { text: options.message }),
          options.hint === undefined
            ? null
            : h('p', { class: 'u-muted' }, [h('span', { class: 'num', text: options.hint })]),
          h('p', { class: 'u-muted', text: '锁输入 · 一屏一个 · Esc 出口' }),
        ]),
        h('div', { class: 'modal__foot' }, [cancelBtn.el, confirmBtn.el]),
      ],
    );

    const backdrop = h(
      'div',
      {
        class: 'modal__backdrop',
        on: {
          pointerdown: (ev) => {
            if (ev.target === backdrop) finish(false);
          },
        },
      },
      [dialog],
    );

    document.addEventListener('keydown', onKeyDown, true);
    (options.parent ?? document.body).appendChild(backdrop);
    confirmBtn.el.focus();
  });
}
