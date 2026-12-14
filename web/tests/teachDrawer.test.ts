/**
 * 示教抽屉「点位编辑 / 程序单步」测试（M10 §7，issue #76 Web 侧）。
 *
 * 视图本身要建 DOM（`tests/vitest.config.ts` 是 node 环境，未引入 jsdom），
 * 故这里测抽屉用的纯逻辑：
 * 1. `waypoint.*` / `program.step` 的载荷形状（M11 §3）；
 * 2. **禁乐观更新**——`command.result.ok === false` 时列表原样返回（引用不变）。
 */
import { describe, expect, it } from 'vitest';

import {
  PROGRAM_STEP_COMMAND,
  applyWaypointEdit,
  applyWaypointEditOnResult,
  toWaypointCommand,
  type WaypointEdit,
} from '../src/views/teachDrawer';
import type { WaypointItemLike } from '../src/ui/types';

/** 三点位样本（顺序即 P01..P03）。 */
const ITEMS: readonly WaypointItemLike[] = [
  { id: 1, name: 'P01', jointsDeg: [0, 0, 0, 0, 0, 0] },
  { id: 2, name: 'P02', jointsDeg: [10, 0, 0, 0, 0, 0] },
  { id: 3, name: 'P03', jointsDeg: [20, 0, 0, 0, 0, 0] },
];

/** 取 id 在列表中的位置（-1 表示不存在）。 */
function indexOfId(items: readonly WaypointItemLike[], id: number): number {
  return items.findIndex((item) => item.id === id);
}

describe('点位编辑载荷（M11 §3）', () => {
  it('waypoint.rename：{id, name}', () => {
    const edit: WaypointEdit = { kind: 'rename', id: 2, name: '抓取位' };

    expect(toWaypointCommand(edit)).toEqual({
      type: 'waypoint.rename',
      payload: { id: 2, name: '抓取位' },
    });
  });

  it('waypoint.delete：{id}', () => {
    expect(toWaypointCommand({ kind: 'delete', id: 3 })).toEqual({
      type: 'waypoint.delete',
      payload: { id: 3 },
    });
  });

  it('waypoint.move：{id, toIndex}', () => {
    expect(toWaypointCommand({ kind: 'move', id: 1, toIndex: 2 })).toEqual({
      type: 'waypoint.move',
      payload: { id: 1, toIndex: 2 },
    });
  });

  it('program.step：payload 必填但为空对象（区别于 sim.step{count}）', () => {
    expect(PROGRAM_STEP_COMMAND.type).toBe('program.step');
    expect(PROGRAM_STEP_COMMAND.payload).toEqual({});
  });
});

describe('点位编辑应用（不可变）', () => {
  it('rename 只改目标 id 的名字，其余字段与顺序不变', () => {
    const next = applyWaypointEdit(ITEMS, { kind: 'rename', id: 2, name: '抓取位' });

    expect(next.map((item) => item.name)).toEqual(['P01', '抓取位', 'P03']);
    expect(next[1]?.jointsDeg).toEqual([10, 0, 0, 0, 0, 0]);
    // 原数组不被修改
    expect(ITEMS[1]?.name).toBe('P02');
  });

  it('delete 只移除目标 id', () => {
    const next = applyWaypointEdit(ITEMS, { kind: 'delete', id: 2 });

    expect(next.map((item) => item.id)).toEqual([1, 3]);
    expect(ITEMS).toHaveLength(3);
  });

  it('delete 未命中 id 时返回原数组', () => {
    const next = applyWaypointEdit(ITEMS, { kind: 'delete', id: 99 });

    expect(next).toBe(ITEMS);
  });

  it('move 把点位搬到 toIndex', () => {
    const up = applyWaypointEdit(ITEMS, { kind: 'move', id: 3, toIndex: 0 });
    const down = applyWaypointEdit(ITEMS, { kind: 'move', id: 1, toIndex: 2 });

    expect(up.map((item) => item.id)).toEqual([3, 1, 2]);
    expect(down.map((item) => item.id)).toEqual([2, 3, 1]);
    expect(indexOfId(ITEMS, 1)).toBe(0);
  });

  it('move 的 toIndex 夹在 [0, length-1]', () => {
    expect(
      applyWaypointEdit(ITEMS, { kind: 'move', id: 1, toIndex: 99 }).map((item) => item.id),
    ).toEqual([2, 3, 1]);
    expect(
      applyWaypointEdit(ITEMS, { kind: 'move', id: 3, toIndex: -5 }).map((item) => item.id),
    ).toEqual([3, 1, 2]);
  });

  it('move 未命中 id 或位置未变时返回原数组', () => {
    expect(applyWaypointEdit(ITEMS, { kind: 'move', id: 99, toIndex: 0 })).toBe(ITEMS);
    expect(applyWaypointEdit(ITEMS, { kind: 'move', id: 2, toIndex: 1 })).toBe(ITEMS);
  });
});

describe('回执门控（禁乐观更新）', () => {
  it('ok=false 时列表原样返回（引用不变，顺序与名字都不改）', () => {
    const edits: readonly WaypointEdit[] = [
      { kind: 'rename', id: 1, name: '不该生效' },
      { kind: 'delete', id: 1 },
      { kind: 'move', id: 1, toIndex: 2 },
    ];

    for (const edit of edits) {
      const next = applyWaypointEditOnResult(false, ITEMS, edit);
      expect(next).toBe(ITEMS);
      expect(next.map((item) => item.name)).toEqual(['P01', 'P02', 'P03']);
    }
  });

  it('ok=true 时才应用编辑', () => {
    const rename: WaypointEdit = { kind: 'rename', id: 1, name: 'Home' };

    expect(applyWaypointEditOnResult(true, ITEMS, rename)).toEqual(
      applyWaypointEdit(ITEMS, rename),
    );
    expect(applyWaypointEditOnResult(true, ITEMS, rename)[0]?.name).toBe('Home');
  });
});
