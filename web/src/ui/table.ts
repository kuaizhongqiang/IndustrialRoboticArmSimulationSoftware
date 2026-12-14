/**
 * 无状态表格（M10 §5 关节表）。
 *
 * 行节点一次性建好，刷新时只改文本 / 类名，**不重建 DOM**，避免 10 Hz 下
 * 的重复分配与焦点丢失。
 */
import { append, clear, h } from './dom';

/** 单元格内容：文本或现成节点（如限位进度条）。 */
export interface Cell {
  readonly text?: string;
  readonly node?: Node;
  readonly className?: string;
  readonly title?: string;
}

/** 表格句柄。 */
export interface TableHandle {
  readonly el: HTMLTableElement;
  readonly body: HTMLTableSectionElement;
  readonly rowCount: number;
  /** 覆盖一行的单元格与行类名（行类名走 `is-*` 状态修饰）。 */
  setRow(index: number, cells: readonly Cell[], rowClassName?: string): void;
  /** 设置行数（不足补行，多余移除）。 */
  setRowCount(count: number): void;
}

/**
 * 创建表格（表头 + 固定列数的空行）。
 *
 * @param headers 表头文本（首列左对齐，其余右对齐，见 components.css）
 * @param rowCount 初始行数
 * @param className 附加类名（如 `joint-table`）
 * @returns 句柄
 */
export function createTable(
  headers: readonly string[],
  rowCount: number,
  className?: string,
): TableHandle {
  const columnCount = Math.max(1, headers.length);
  const thead = h('thead', {}, [
    h('tr', {}, headers.map((label) => h('th', { text: label, attrs: { scope: 'col' } }))),
  ]);
  const body = h('tbody');
  const el = h('table', { class: className === undefined ? 'table' : `table ${className}` }, [
    thead,
    body,
  ]);

  const rows: HTMLTableRowElement[] = [];
  const cellsByRow: HTMLTableCellElement[][] = [];

  const appendRow = (): void => {
    const cells: HTMLTableCellElement[] = [];
    const tr = h('tr');
    for (let i = 0; i < columnCount; i += 1) {
      const td = h('td');
      cells.push(td);
      tr.appendChild(td);
    }
    rows.push(tr);
    cellsByRow.push(cells);
    body.appendChild(tr);
  };

  const setRowCount = (count: number): void => {
    const target = Math.max(0, Math.trunc(count));
    while (rows.length < target) appendRow();
    while (rows.length > target) {
      const tr = rows.pop();
      cellsByRow.pop();
      if (tr !== undefined) tr.remove();
    }
  };

  setRowCount(rowCount);

  return {
    el,
    body,
    get rowCount(): number {
      return rows.length;
    },
    setRowCount,
    setRow(index: number, cells: readonly Cell[], rowClassName = ''): void {
      const tds = cellsByRow[index];
      const tr = rows[index];
      if (tds === undefined || tr === undefined) return;
      tr.className = rowClassName;
      for (let i = 0; i < tds.length; i += 1) {
        const td = tds[i];
        const cell = cells[i];
        if (td === undefined) continue;
        clear(td);
        td.className = cell?.className ?? '';
        if (cell?.title !== undefined) td.title = cell.title;
        else td.removeAttribute('title');
        if (cell === undefined) continue;
        if (cell.node !== undefined) td.appendChild(cell.node);
        else if (cell.text !== undefined) append(td, [cell.text]);
      }
    },
  };
}
