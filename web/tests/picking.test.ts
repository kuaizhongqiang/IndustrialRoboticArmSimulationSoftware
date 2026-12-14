/**
 * 画布拾取测试（M10 §4，issue #86 Web 侧）。
 *
 * 只测纯逻辑：NDC 换算 + 点击/拖拽判定 + 就绪门控 + `interact.picked` 归一化。
 * `tests/vitest.config.ts` 的 environment 是 node，故画布用最小伪对象
 * （`getBoundingClientRect` + 事件登记），不引入 jsdom。
 */
import { describe, expect, it, vi } from 'vitest';

import { COMMAND_TIMEOUT_MS, PICK_DRAG_THRESHOLD_PX } from '../src/config/app';
import { bindPicking, readPickedObjectId, toNdc, type PickSession } from '../src/app/picking';

/** 画布矩形（故意带偏移，验证用的是 rect 而不是 window）。 */
const RECT = { left: 100, top: 50, width: 800, height: 600 } as const;

interface FakeCanvas {
  readonly el: HTMLCanvasElement;
  fire(type: string, event: Record<string, unknown>): void;
  listenerCount(): number;
}

/** 最小画布替身：只提供拾取用到的方法。 */
function createCanvas(
  rect: { left: number; top: number; width: number; height: number } = RECT,
): FakeCanvas {
  const listeners = new Map<string, Set<(event: PointerEvent) => void>>();
  const canvas = {
    getBoundingClientRect: () => rect,
    addEventListener(type: string, handler: (event: PointerEvent) => void): void {
      const set = listeners.get(type) ?? new Set<(event: PointerEvent) => void>();
      set.add(handler);
      listeners.set(type, set);
    },
    removeEventListener(type: string, handler: (event: PointerEvent) => void): void {
      listeners.get(type)?.delete(handler);
    },
  };
  return {
    el: canvas as unknown as HTMLCanvasElement,
    fire(type, event) {
      for (const handler of [...(listeners.get(type) ?? [])]) {
        handler(event as unknown as PointerEvent);
      }
    },
    listenerCount() {
      let total = 0;
      for (const set of listeners.values()) {
        total += set.size;
      }
      return total;
    },
  };
}

interface FakeSession {
  readonly session: PickSession;
  readonly sendCommand: ReturnType<typeof vi.fn>;
  emit(type: string, payload: unknown): void;
  setReady(ready: boolean): void;
}

/** 最小会话替身：`ready` 可控，`on` 记录 handler 以便注入事实消息。 */
function createSession(ready = true): FakeSession {
  const handlers = new Map<string, (payload: unknown) => void>();
  let isReady = ready;
  const sendCommand = vi.fn(
    async (_type: string, _payload: unknown, _timeoutMs?: number) => ({
      id: 'cmd:1',
      ok: true,
      code: '',
      message: '',
    }),
  );
  const session: PickSession = {
    get ready() {
      return isReady;
    },
    sendCommand,
    on(type, handler) {
      handlers.set(type, handler);
      return () => {
        handlers.delete(type);
      };
    },
  };
  return {
    session,
    sendCommand,
    emit(type, payload) {
      handlers.get(type)?.(payload);
    },
    setReady(next) {
      isReady = next;
    },
  };
}

/** 装配一套拾取句柄并记录回调。 */
function harness(ready = true) {
  const canvas = createCanvas();
  const fake = createSession(ready);
  const picked: (string | null)[] = [];
  const errors: string[] = [];
  const handle = bindPicking({
    canvas: canvas.el,
    session: fake.session,
    onPicked: (objectId) => picked.push(objectId),
    onError: (code) => errors.push(code),
  });
  return {
    canvas,
    handle,
    picked,
    errors,
    sendCommand: fake.sendCommand,
    emit: fake.emit,
    setReady: fake.setReady,
    /** 一次完整左键点击（按下与松开同点）。 */
    click(x: number, y: number): void {
      canvas.fire('pointerdown', { button: 0, pointerId: 1, clientX: x, clientY: y });
      canvas.fire('pointerup', { button: 0, pointerId: 1, clientX: x, clientY: y });
    },
  };
}

describe('NDC 换算（M10 §4）', () => {
  it('用画布 rect（含偏移）换算，左右与上下边界到 ±1', () => {
    expect(toNdc(RECT.left, RECT.top, RECT)).toEqual({ xNdc: -1, yNdc: 1 });
    expect(toNdc(RECT.left + RECT.width, RECT.top + RECT.height, RECT)).toEqual({
      xNdc: 1,
      yNdc: -1,
    });
  });

  it('Y 轴翻转：画布上半部为正、下半部为负', () => {
    const upper = toNdc(300, 200, RECT);
    const lower = toNdc(300, 500, RECT);

    expect(upper?.yNdc).toBeCloseTo(0.5, 12);
    expect(lower?.yNdc).toBeCloseTo(-0.5, 12);
    // x 只用 rect 的比例：若误用 window.innerWidth/Height，此处不会得到 -0.5
    expect(upper?.xNdc).toBeCloseTo(-0.5, 12);
    expect(lower?.xNdc).toBeCloseTo(-0.5, 12);
  });

  it('矩形无尺寸或坐标非有限时不产生坐标', () => {
    expect(toNdc(10, 10, { left: 0, top: 0, width: 0, height: 600 })).toBeNull();
    expect(toNdc(10, 10, { left: 0, top: 0, width: 800, height: 0 })).toBeNull();
    expect(toNdc(Number.NaN, 10, RECT)).toBeNull();
  });
});

describe('点击拾取（interact.pick）', () => {
  it('左键点击发 interact.pick，载荷为 NDC + button 0，超时 15 s', () => {
    const h = harness();

    h.click(300, 200);

    expect(h.sendCommand).toHaveBeenCalledTimes(1);
    expect(h.sendCommand).toHaveBeenCalledWith(
      'interact.pick',
      { xNdc: -0.5, yNdc: 0.5, button: 0 },
      COMMAND_TIMEOUT_MS,
    );
  });

  it('位移超过阈值视为拖拽（交给轨道相机），不发命令', () => {
    const h = harness();

    h.canvas.fire('pointerdown', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerup', {
      button: 0,
      pointerId: 1,
      clientX: 500 + PICK_DRAG_THRESHOLD_PX + 1,
      clientY: 300,
    });

    expect(h.sendCommand).not.toHaveBeenCalled();
  });

  it('位移恰好等于阈值仍算点击（阈值是上界，不是禁用线）', () => {
    const h = harness();

    h.canvas.fire('pointerdown', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerup', {
      button: 0,
      pointerId: 1,
      clientX: 500 + PICK_DRAG_THRESHOLD_PX,
      clientY: 300,
    });

    expect(h.sendCommand).toHaveBeenCalledTimes(1);
  });

  it('未就绪不发（避免握手前堆积，M11 §5）', () => {
    const h = harness(false);

    h.click(500, 300);
    expect(h.sendCommand).not.toHaveBeenCalled();

    h.setReady(true);
    h.click(500, 300);
    expect(h.sendCommand).toHaveBeenCalledTimes(1);
  });

  it('非左键不发（中键平移、右键菜单不触发拾取）', () => {
    const h = harness();

    h.canvas.fire('pointerdown', { button: 1, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerup', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerdown', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerup', { button: 2, pointerId: 1, clientX: 500, clientY: 300 });

    expect(h.sendCommand).not.toHaveBeenCalled();
  });

  it('缺少按下配对或指针 id 不一致不发', () => {
    const h = harness();

    h.canvas.fire('pointerup', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerdown', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerup', { button: 0, pointerId: 2, clientX: 500, clientY: 300 });

    expect(h.sendCommand).not.toHaveBeenCalled();
  });

  it('pointercancel 后松手不算点击', () => {
    const h = harness();

    h.canvas.fire('pointerdown', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointercancel', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });
    h.canvas.fire('pointerup', { button: 0, pointerId: 1, clientX: 500, clientY: 300 });

    expect(h.sendCommand).not.toHaveBeenCalled();
  });

  it('命令回执 ok=false 时上报 code（未命中是 interact.picked 的 null，不走这里）', async () => {
    const h = harness();
    h.sendCommand.mockResolvedValueOnce({
      id: 'cmd:1',
      ok: false,
      code: 'engine.no_target',
      message: '射线未命中',
    });

    h.click(300, 200);
    await Promise.resolve();
    await Promise.resolve();

    expect(h.errors).toEqual(['engine.no_target']);
  });
});

describe('interact.picked（事实消息）', () => {
  it('objectId 为空（null / 缺省 / 空串）回调收到 null，不抛', () => {
    const h = harness();

    expect(() => {
      h.emit('interact.picked', { objectId: null, xNdc: 0, yNdc: 0 });
      h.emit('interact.picked', { xNdc: 0, yNdc: 0 });
      h.emit('interact.picked', { objectId: '', xNdc: 0, yNdc: 0 });
      h.emit('interact.picked', null);
    }).not.toThrow();

    expect(h.picked).toEqual([null, null, null, null]);
  });

  it('命中时回调原始 objectId', () => {
    const h = harness();

    h.emit('interact.picked', { objectId: 'link_3', xNdc: 0.1, yNdc: -0.2 });

    expect(h.picked).toEqual(['link_3']);
  });

  it('readPickedObjectId 对非对象载荷返回 null', () => {
    expect(readPickedObjectId({ objectId: 'irb1200/link_2' })).toBe('irb1200/link_2');
    expect(readPickedObjectId({ objectId: null })).toBeNull();
    expect(readPickedObjectId({ objectId: 42 })).toBeNull();
    expect(readPickedObjectId('interact.picked')).toBeNull();
    expect(readPickedObjectId([])).toBeNull();
  });
});

describe('释放（dispose）', () => {
  it('解绑全部事件与订阅：不再发命令、不再回调', () => {
    const h = harness();
    expect(h.canvas.listenerCount()).toBe(3);

    h.handle.dispose();

    expect(h.canvas.listenerCount()).toBe(0);
    h.click(500, 300);
    h.emit('interact.picked', { objectId: 'link_1', xNdc: 0, yNdc: 0 });
    expect(h.sendCommand).not.toHaveBeenCalled();
    expect(h.picked).toEqual([]);
  });

  it('重复 dispose 幂等', () => {
    const h = harness();

    h.handle.dispose();
    expect(() => h.handle.dispose()).not.toThrow();
  });
});
