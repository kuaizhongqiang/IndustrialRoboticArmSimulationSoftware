/**
 * 三维舞台 DOM 外壳（M10 §2 / §4，AR-15：业务 UI 全在 Web，引擎只交 canvas）。
 *
 * 只负责创建结构：舞台 `<div>`、引擎宿主 `<canvas id="unity-canvas">`、HUD 与浮层根。
 * 不含状态与事件；由 `app/bootstrap.ts` 的装配根持有，避免装配根里再堆 DOM 细节。
 */

/** 舞台句柄（由装配根持有；`remove()` 用于整页收尾）。 */
export interface StageHandle {
  /** 舞台根节点（含背景、画布、HUD、浮层根）。 */
  readonly el: HTMLElement;
  /** 交给 `createUnityInstance` 的宿主画布（必须带 CSS id，见 `id` 注释）。 */
  readonly canvas: HTMLCanvasElement;
  /** 浮层根：全部业务面板挂在这里。 */
  readonly overlay: HTMLElement;
  /** 写入 HUD：两行文本分别对应仿真时间与帧号/相位。 */
  setHud(timeText: string, frameText: string): void;
  /** 只改写 HUD 第二行（工况切换时的临时提示；下一次快照重绘会覆盖）。 */
  setHudFrame(text: string): void;
  /** 从文档移除舞台。 */
  remove(): void;
}

/**
 * 创建舞台外壳（不触碰 store / session）。
 *
 * @returns 舞台句柄
 */
export function createStage(): StageHandle {
  const canvas = document.createElement('canvas');
  canvas.className = 'stage__canvas';
  // Unity WebGL loader requires the canvas to carry a CSS id ("Module["canvas"] must
  // have a CSS ID associated with it!"); without it the runtime never reaches boot.ready.
  canvas.id = 'unity-canvas';
  canvas.setAttribute('aria-label', '三维仿真画布（引擎渲染）');

  const hudTime = document.createElement('span');
  hudTime.textContent = 't = —';
  const hudFrame = document.createElement('span');
  hudFrame.textContent = 'frame —';
  const hud = document.createElement('div');
  hud.className = 'stage-hud';
  const hudDot = document.createElement('span');
  hudDot.textContent = '·';
  hud.append(hudTime, hudDot, hudFrame);

  const overlay = document.createElement('div');
  overlay.className = 'overlay-root';

  const backdrop = document.createElement('div');
  backdrop.className = 'stage__backdrop';

  const stage = document.createElement('div');
  stage.className = 'stage';
  stage.append(backdrop, canvas, hud, overlay);

  return {
    el: stage,
    canvas,
    overlay,
    setHud(timeText: string, frameText: string): void {
      hudTime.textContent = timeText;
      hudFrame.textContent = frameText;
    },
    setHudFrame(text: string): void {
      hudFrame.textContent = text;
    },
    remove(): void {
      stage.remove();
    },
  };
}
