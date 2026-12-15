/**
 * 工况入口状态机测试（M10 §8，issue #33）。
 *
 * 覆盖：目录与 `Assets/Scenarios/{id}/scenario.json` 的一致性守卫、载入状态机
 * （loading → loaded / error）、载入中禁止重复点击的互斥、`scenario.loaded` 载荷解析。
 */

import { describe, expect, it } from 'vitest';

import {
  SCENARIOS,
  applyScenarioLoaded,
  beginScenarioLoad,
  canLoadScenario,
  clearScenarioLoaded,
  completeScenarioLoad,
  failScenarioLoad,
  findScenario,
  initialScenarioBoard,
  isScenarioId,
  readLoadedRobotId,
  readLoadedScenarioId,
  readRawScenarioId,
  scenarioElapsedMs,
  type ScenarioBoard,
  type ScenarioId,
} from '../src/views/scenarios';

describe('工况目录', () => {
  it('三张卡片顺序为 搬运 / 焊接 / 码垛', () => {
    expect(SCENARIOS.map((item) => item.scenarioId)).toEqual(['PickAndPlace', 'Welding', 'Palletizing']);
    expect(SCENARIOS.map((item) => item.displayName)).toEqual([
      '搬运 Pick & Place',
      '焊接 Welding',
      '码垛 Palletizing',
    ]);
  });

  it('机型与节拍与 Assets/Scenarios/{id}/scenario.json 一致（手工同步守卫）', () => {
    // 真源为 scenario.json（AR-10：机型参数与节拍来自配置）。
    // 契约：前端只做展示镜像；若配置改值，本用例会失败，据此同步目录。
    const expected: Readonly<Record<ScenarioId, { robotId: string; cycle: number }>> = {
      PickAndPlace: { robotId: 'ABB_IRB1200_5_09', cycle: 6 },
      Welding: { robotId: 'ABB_IRB1200_5_09', cycle: 4 },
      Palletizing: { robotId: 'ABB_IRB2600_12_165', cycle: 5 },
    };
    for (const definition of SCENARIOS) {
      const target = expected[definition.scenarioId];
      expect(definition.robotId).toBe(target.robotId);
      expect(definition.targetCycleTimeSec).toBe(target.cycle);
      expect(definition.summary.length).toBeGreaterThan(0);
    }
  });

  it('isScenarioId 只认三个合法 id', () => {
    expect(isScenarioId('PickAndPlace')).toBe(true);
    expect(isScenarioId('Welding')).toBe(true);
    expect(isScenarioId('Palletizing')).toBe(true);
    expect(isScenarioId('pickandplace')).toBe(false);
    expect(isScenarioId('Unknown')).toBe(false);
    expect(isScenarioId(undefined)).toBe(false);
    expect(isScenarioId(3)).toBe(false);
  });

  it('findScenario 对未知 id 返回 null', () => {
    expect(findScenario('Welding')?.displayName).toBe('焊接 Welding');
    expect(findScenario('Nope')).toBeNull();
    expect(findScenario(null)).toBeNull();
  });
});

describe('载入状态机', () => {
  it('初始三张卡片均未载入', () => {
    const board = initialScenarioBoard();
    expect(board.activeId).toBeNull();
    expect(board.inFlightId).toBeNull();
    expect(board.slots.PickAndPlace.phase).toBe('idle');
    expect(board.slots.Welding.phase).toBe('idle');
    expect(board.slots.Palletizing.phase).toBe('idle');
  });

  it('beginScenarioLoad 置 loading 并记录开始时间', () => {
    const board = beginScenarioLoad(initialScenarioBoard(), 'Welding', 1000);
    expect(board.inFlightId).toBe('Welding');
    expect(board.slots.Welding.phase).toBe('loading');
    expect(board.slots.Welding.startedAtMs).toBe(1000);
    expect(board.activeId).toBeNull();
  });

  it('载入中禁止重复点击：再点同一工况不改变面板', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 1000);
    expect(beginScenarioLoad(loading, 'Welding', 1100)).toBe(loading);
  });

  it('载入中锁定其它卡片（全局互斥）', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 1000);
    expect(canLoadScenario(loading, 'PickAndPlace')).toBe(false);
    expect(beginScenarioLoad(loading, 'PickAndPlace', 1100)).toBe(loading);
  });

  it('已在生效的工况不可再点（卡片显示已载入）', () => {
    const loaded = completeScenarioLoad(beginScenarioLoad(initialScenarioBoard(), 'Welding', 0), 'Welding');
    expect(canLoadScenario(loaded, 'Welding')).toBe(false);
    expect(canLoadScenario(loaded, 'Palletizing')).toBe(true);
  });

  it('completeScenarioLoad 置 loaded 并成为生效工况', () => {
    const loaded = completeScenarioLoad(beginScenarioLoad(initialScenarioBoard(), 'Welding', 0), 'Welding');
    expect(loaded.activeId).toBe('Welding');
    expect(loaded.inFlightId).toBeNull();
    expect(loaded.slots.Welding.phase).toBe('loaded');
    expect(loaded.slots.Welding.startedAtMs).toBeNull();
  });

  it('迟到或串号的 scenario.loaded 被忽略', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 0);
    expect(completeScenarioLoad(loading, 'Palletizing')).toBe(loading);
    const idle = initialScenarioBoard();
    expect(completeScenarioLoad(idle, 'Welding')).toBe(idle);
    const loaded = completeScenarioLoad(loading, 'Welding');
    expect(completeScenarioLoad(loaded, 'Welding')).toBe(loaded);
  });

  it('切换工况：旧工况退回 idle，同时只有一个生效工况', () => {
    const first = completeScenarioLoad(beginScenarioLoad(initialScenarioBoard(), 'PickAndPlace', 0), 'PickAndPlace');
    const second = completeScenarioLoad(beginScenarioLoad(first, 'Palletizing', 5000), 'Palletizing');

    expect(second.activeId).toBe('Palletizing');
    expect(second.slots.Palletizing.phase).toBe('loaded');
    expect(second.slots.PickAndPlace.phase).toBe('idle');
    expect(second.slots.PickAndPlace.startedAtMs).toBeNull();
  });

  it('切换过程中旧工况的已载入标记在载入开始时不丢失，成功后清除', () => {
    const first = completeScenarioLoad(beginScenarioLoad(initialScenarioBoard(), 'PickAndPlace', 0), 'PickAndPlace');
    const loading = beginScenarioLoad(first, 'Welding', 100);
    expect(loading.slots.PickAndPlace.phase).toBe('loaded');
    expect(loading.activeId).toBe('PickAndPlace');
    const done = completeScenarioLoad(loading, 'Welding');
    expect(done.slots.PickAndPlace.phase).toBe('idle');
  });

  it('failScenarioLoad 记录 code 与文案，并解除互斥（可重试）', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Palletizing', 0);
    const failed = failScenarioLoad(loading, 'Palletizing', 'ERR_SCENARIO_LOAD', '工况配置缺失');

    expect(failed.inFlightId).toBeNull();
    expect(failed.slots.Palletizing.phase).toBe('error');
    expect(failed.slots.Palletizing.errorCode).toBe('ERR_SCENARIO_LOAD');
    expect(failed.slots.Palletizing.errorMessage).toBe('工况配置缺失');
    expect(canLoadScenario(failed, 'Palletizing')).toBe(true);
  });

  it('failScenarioLoad 只对在飞工况生效', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Palletizing', 0);
    expect(failScenarioLoad(loading, 'Welding', 'ERR_X', 'y')).toBe(loading);
  });

  it('状态迁移不修改入参（不可变）', () => {
    const board: ScenarioBoard = initialScenarioBoard();
    const loading = beginScenarioLoad(board, 'Welding', 0);
    expect(board.inFlightId).toBeNull();
    expect(board.slots.Welding.phase).toBe('idle');
    expect(loading).not.toBe(board);
  });
});

describe('applyScenarioLoaded 引擎事实', () => {
  it('载入在飞且匹配 → 成功', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 0);
    const applied = applyScenarioLoaded(loading, 'Welding');
    expect(applied.activeId).toBe('Welding');
    expect(applied.inFlightId).toBeNull();
    expect(applied.slots.Welding.phase).toBe('loaded');
  });

  it('另有工况在飞时忽略串号事实', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 0);
    expect(applyScenarioLoaded(loading, 'Palletizing')).toBe(loading);
  });

  it('启动/重连后引擎主动上报当前工况时采纳（否则底栏停在未载入）', () => {
    const applied = applyScenarioLoaded(initialScenarioBoard(), 'PickAndPlace');
    expect(applied.activeId).toBe('PickAndPlace');
    expect(applied.slots.PickAndPlace.phase).toBe('loaded');
  });

  it('同一工况重复上报为幂等', () => {
    const first = applyScenarioLoaded(initialScenarioBoard(), 'PickAndPlace');
    expect(applyScenarioLoaded(first, 'PickAndPlace')).toBe(first);
  });
});

describe('scenarioElapsedMs 耗时', () => {
  it('非载入态返回 null', () => {
    expect(scenarioElapsedMs(initialScenarioBoard(), 'Welding', 1000)).toBeNull();
    const loaded = completeScenarioLoad(beginScenarioLoad(initialScenarioBoard(), 'Welding', 0), 'Welding');
    expect(scenarioElapsedMs(loaded, 'Welding', 1000)).toBeNull();
  });

  it('载入态返回真实耗时且不回退为负数', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 1000);
    expect(scenarioElapsedMs(loading, 'Welding', 2500)).toBe(1500);
    expect(scenarioElapsedMs(loading, 'Welding', 500)).toBe(0);
  });
});

describe('引擎「当前无生效工况」事实（scenarioId 为空串）', () => {
  it('readRawScenarioId 读原始字符串：空串合法，非字符串/缺字段为 null', () => {
    expect(readRawScenarioId({ scenarioId: '', robotId: 1 })).toBe('');
    expect(readRawScenarioId({ scenarioId: 'Welding', robotId: 1 })).toBe('Welding');
    expect(readRawScenarioId({ scenarioId: 5, robotId: 1 })).toBeNull();
    expect(readRawScenarioId({ robotId: 1 })).toBeNull();
    expect(readRawScenarioId(null)).toBeNull();
  });

  it('clearScenarioLoaded 把已载入工况退回未载入，初始面板原样返回（幂等）', () => {
    const initial = initialScenarioBoard();
    expect(clearScenarioLoaded(initial)).toBe(initial);

    const loaded = applyScenarioLoaded(initial, 'PickAndPlace');
    const cleared = clearScenarioLoaded(loaded);
    expect(cleared.activeId).toBeNull();
    expect(cleared.inFlightId).toBeNull();
    expect(cleared.slots.PickAndPlace.phase).toBe('idle');
    expect(clearScenarioLoaded(cleared)).toBe(cleared);
  });

  it('有载入在飞时，空的 scenario.loaded 视为迟到不打断在飞载入', () => {
    const loading = beginScenarioLoad(initialScenarioBoard(), 'Welding', 0);
    expect(clearScenarioLoaded(loading)).toBe(loading);
  });
});

describe('scenario.loaded 载荷解析', () => {
  it('读出合法 scenarioId 与 robotId', () => {
    expect(readLoadedScenarioId({ scenarioId: 'Welding', robotId: 'abb-1' })).toBe('Welding');
    expect(readLoadedRobotId({ scenarioId: 'Welding', robotId: 'abb-1' })).toBe('abb-1');
  });

  it('畸形载荷一律返回 null', () => {
    expect(readLoadedScenarioId(null)).toBeNull();
    expect(readLoadedScenarioId('Welding')).toBeNull();
    expect(readLoadedScenarioId([{ scenarioId: 'Welding' }])).toBeNull();
    expect(readLoadedScenarioId({ scenarioId: 'Nope' })).toBeNull();
    expect(readLoadedScenarioId({})).toBeNull();
    // 契约 `scenario.loaded.robotId` 是 int：数字必须被正确读出（曾因按 string 判断而恒为 null）
    expect(readLoadedRobotId({ robotId: 7 })).toBe(7);
    expect(readLoadedRobotId({ robotId: Number.NaN })).toBeNull();
    expect(readLoadedRobotId({})).toBeNull();
  });
});
