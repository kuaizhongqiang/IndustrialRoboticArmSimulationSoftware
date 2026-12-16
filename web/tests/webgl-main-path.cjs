/*
 * WebGL 主路径 e2e：加载 → 就绪 → 快照 → 相机 → 单步 → 导出
 * （阶段 A 退出标准 issue #94 K-04；阶段 R / W9 增补相机 camera.set 与启动链一致性检查）。
 *
 * 前置：
 *   1. 引擎侧已完成 WebGL 构建并部署：BuildTools/WebGL → web/assets/WebGL（改名 Build.*）
 *   2. web 已构建且带 WebGL 产物：cd web && npm run build 后把 assets/WebGL 复制进 dist/assets/
 *   3. 静态预览服务运行在 http://localhost:4173/
 *
 * 运行：node web/tests/webgl-main-path.cjs
 * 可选环境变量：WEBGL_E2E_URL、CHROME_PATH、PLAYWRIGHT_MODULE
 */
const fs = require('fs');
const path = require('path');
const { chromium } = loadPlaywright();

function loadPlaywright() {
  const candidates = [
    process.env.PLAYWRIGHT_MODULE,
    'playwright',
    path.join(process.env.APPDATA || '', 'npm', 'node_modules', 'playwright'),
  ].filter(Boolean);
  for (const candidate of candidates) {
    try {
      return require(candidate);
    } catch (e) { /* try next */ }
  }
  throw new Error('无法加载 playwright（可用 PLAYWRIGHT_MODULE 指定模块路径）');
}

const URL = process.env.WEBGL_E2E_URL || 'http://localhost:4173/';
const TIMEOUT = 180000;
const CHROME_PATH = process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe';

(async () => {
  const launchOptions = {
    headless: true,
    args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'],
  };
  if (fs.existsSync(CHROME_PATH)) {
    launchOptions.executablePath = CHROME_PATH;
  }
  const browser = await chromium.launch(launchOptions);
  const page = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  const errors = [];
  page.on('pageerror', e => errors.push('pageerror: ' + e.message));
  // Unity WebGL writes Debug.LogError to the browser console, not to pageerror; capture it so
  // runtime faults such as ERR-M9-003 cannot pass as a false green (issue #165).
  const unityErrors = [];
  page.on('console', msg => {
    if (msg.type() !== 'error') return;
    const text = msg.text() || '';
    if (/\[ERR-[A-Za-z0-9-]+\]|Exception/.test(text)) {
      unityErrors.push(text);
    }
  });

  const results = [];
  const check = (ok, name, detail) => {
    results.push({ ok, name, detail: detail || '' });
    console.log((ok ? 'PASS ' : 'FAIL ') + name + (detail ? ' :: ' + detail : ''));
  };

  try {
    await page.goto(URL, { waitUntil: 'domcontentloaded', timeout: 30000 });
    check(true, '页面加载');

    // 记录桥收发（页面宿主 window.__roboBridge 的 send/receive 动态调用，包一层不影响行为）
    // 并采样启动遮罩文本，用于核对 loading → booting（0_Setup 启动链）→ ready 的阶段迁移。
    await page.waitForFunction(() => window.__roboBridge && typeof window.__roboBridge.send === 'function', { timeout: 10000 });
    await page.evaluate(() => {
      const host = window.__roboBridge;
      window.__roboE2e = { sent: [], results: [], bootStates: [] };
      const originalSend = host.send;
      host.send = function (type, payload, id) {
        window.__roboE2e.sent.push({ type, id: id || null, payload });
        return originalSend(type, payload, id);
      };
      const originalReceive = host.receive;
      if (typeof originalReceive === 'function') {
        host.receive = function (json) {
          try {
            const envelope = JSON.parse(json);
            if (envelope && envelope.type === 'command.result') {
              window.__roboE2e.results.push({ id: envelope.payload && envelope.payload.id, ok: envelope.payload && envelope.payload.ok, code: envelope.payload && envelope.payload.code });
            }
          } catch (e) { /* ignore */ }
          return originalReceive(json);
        };
      }
      window.__roboE2eTimer = setInterval(() => {
        const title = document.querySelector('.boot-card .float__title');
        const badge = document.querySelector('.boot-card .float__badge');
        if (title && badge) {
          const state = badge.textContent || '';
          const seen = window.__roboE2e.bootStates;
          if (state && seen[seen.length - 1] !== state) seen.push(state);
        }
      }, 30);
    });

    // 1) 就绪：boot.ready 唯一判据（bootScreen 显示「就绪」）
    let ready = false;
    try {
      await page.getByText('就绪', { exact: true }).waitFor({ timeout: TIMEOUT });
      ready = true;
    } catch (e) { /* fall through */ }
    check(ready, 'boot.ready 就绪', ready ? '' : '未在超时内出现「就绪」');
    const bootStates = await page.evaluate(() => { clearInterval(window.__roboE2eTimer); return window.__roboE2e.bootStates; });
    console.log('INFO boot stages :: ' + JSON.stringify(bootStates));

    // 1b) 就绪态是模态卡片：点击「进入仿真」关闭遮罩
    let entered = false;
    if (ready) {
      try {
        await page.getByRole('button', { name: '进入仿真', exact: true }).click({ timeout: 10000 });
        entered = true;
      } catch (e) { entered = false; }
    }
    check(entered, '进入仿真（关闭启动遮罩）');

    // 1c) state.snapshot 到达：HUD 显示仿真时间与帧号，不再「等待 state.snapshot」
    let snapshotOk = false;
    try {
      await page.waitForFunction(() => {
        const text = document.body.innerText || '';
        return /t = \d+\.\d+ s/.test(text) && /frame \d+/.test(text) && !text.includes('等待 state.snapshot');
      }, { timeout: 30000 });
      snapshotOk = true;
    } catch (e) { snapshotOk = false; }
    check(snapshotOk, 'state.snapshot 到达并渲染');

    // 1d) 阶段 R 启动链一致性：默认 BootConfig 无初始工况（scenarioId=""），页面应为「未载入工况」
    const scenarioState = await page.evaluate(() => {
      const active = document.querySelector('.scenario-entry__active');
      return {
        active: active ? active.textContent : null,
        loadedCards: document.querySelectorAll('.scenario-card[data-phase="loaded"]').length,
      };
    });
    check(scenarioState.active === '未载入工况' && scenarioState.loadedCards === 0,
      '初始工况状态与引擎 scenario.loaded(scenarioId="") 一致',
      JSON.stringify(scenarioState));

    // 2) 相机：画布上滚轮缩放 → 浏览器经 camera.set 下发 → 引擎（GlobalCameraMgr）回执 ok
    let cameraOk = false;
    let cameraDetail = '';
    if (ready) {
      try {
        const point = await page.evaluate(() => {
          const canvas = document.getElementById('unity-canvas');
          if (!canvas) return null;
          const rect = canvas.getBoundingClientRect();
          for (const [fx, fy] of [[0.5, 0.5], [0.42, 0.5], [0.5, 0.35], [0.35, 0.62], [0.6, 0.62], [0.5, 0.7]]) {
            const x = rect.left + rect.width * fx;
            const y = rect.top + rect.height * fy;
            if (document.elementFromPoint(x, y) === canvas) return { x, y };
          }
          return null;
        });
        if (point === null) {
          cameraDetail = '画布被浮层完全遮挡，找不到可交互点';
        } else {
          const before = await page.evaluate(() => window.__roboE2e.sent.filter((m) => m.type === 'camera.set').length);
          await page.mouse.move(point.x, point.y);
          await page.mouse.wheel(0, -300);
          let entry = null;
          const deadline = Date.now() + 10000;
          while (Date.now() < deadline && entry === null) {
            entry = await page.evaluate((countBefore) => {
              const list = window.__roboE2e.sent.filter((m) => m.type === 'camera.set');
              return list.length > countBefore ? list[list.length - 1] : null;
            }, before);
            if (entry === null) await new Promise((resolve) => setTimeout(resolve, 100));
          }
          if (entry === null) {
            cameraDetail = '滚轮后 10 s 内页面未下发 camera.set';
          } else {
            const p = entry.payload || {};
            const fieldsOk = typeof p.yaw === 'number' && typeof p.pitch === 'number' && typeof p.distance === 'number'
              && Array.isArray(p.target) && p.target.length === 3 && p.target.every((v) => typeof v === 'number');
            const limitsOk = typeof p.distance === 'number' && p.distance >= 0.2 && p.distance <= 10
              && typeof p.pitch === 'number' && Math.abs(p.pitch) <= (89 * Math.PI) / 180 + 1e-9;
            let ack = null;
            const ackDeadline = Date.now() + 10000;
            while (Date.now() < ackDeadline && ack === null) {
              ack = await page.evaluate((id) => window.__roboE2e.results.find((r) => r.id === id) || null, entry.id);
              if (ack === null) await new Promise((resolve) => setTimeout(resolve, 100));
            }
            cameraOk = fieldsOk && limitsOk && ack !== null && ack.ok === true;
            cameraDetail = `payload=${JSON.stringify(entry.payload)} ack=${JSON.stringify(ack)}`;
          }
        }
      } catch (e) {
        cameraDetail = String(e).slice(0, 300);
      }
    }
    check(cameraOk, '相机轨道交互下发 camera.set 并获引擎回执 ok', cameraDetail);

    // 3) 单步：点击控制栏「单步」（title 以 sim.step 开头，避免与示教抽屉的程序单步混淆）
    let stepped = false;
    if (ready) {
      const stepBtn = page.locator('button[title^="sim.step"]').first();
      try {
        await stepBtn.waitFor({ timeout: 10000 });
        await stepBtn.click({ timeout: 10000 });
        await page.locator('.inline-msg', { hasText: 'sim.step 已回执 ok' }).waitFor({ timeout: 10000 });
        stepped = true;
      } catch (e) { stepped = false; }
    }
    check(stepped, '单步命令回执 ok');

    // 4) 导出：点击「导出 CSV」，验证收到遥测分块并触发下载（暂停态命令也必须出队执行）
    let exported = false;
    let fileName = '';
    if (ready) {
      const exportBtn = page.locator('button[title^="telemetry.export"]').first();
      try {
        await exportBtn.waitFor({ timeout: 10000 });
        await exportBtn.click({ timeout: 10000 });
        const download = await page.waitForEvent('download', { timeout: 30000 }).catch(() => null);
        if (download) {
          exported = true;
          fileName = download.suggestedFilename();
        }
      } catch (e) {
        exported = false;
        console.log('export error :: ' + String(e).slice(0, 300));
      }
    }
    check(exported, 'CSV 导出触发下载', fileName);
  } catch (e) {
    check(false, '主路径异常', String(e).slice(0, 200));
  }

  check(errors.length === 0, '无页面运行时错误', errors.slice(0, 3).join(' | '));
  check(unityErrors.length === 0, '无 Unity 运行时 console.error', unityErrors.slice(0, 3).join(' | '));

  await browser.close();
  const failed = results.filter(r => !r.ok).length;
  console.log('SUMMARY total=' + results.length + ' passed=' + (results.length - failed) + ' failed=' + failed);
  process.exit(failed === 0 ? 0 : 1);
})();
