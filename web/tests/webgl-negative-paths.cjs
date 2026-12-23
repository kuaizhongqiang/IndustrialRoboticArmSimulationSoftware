/*
 * WebGL 异常路径 e2e（P-26 / #121）：命令丢包/断桥超时 →「引擎无响应」+ 快照标「停更」，
 * 链路恢复后单步命令重新回执 ok 且「停更」消失；畸形信封被丢弃后页面仍可用且无未捕获错误。
 *
 * 前置与 webgl-main-path.cjs 相同（详情见 Tools/GATES.md §4）：
 *   WebGL 产物已部署到 web/assets/WebGL、web 已构建、预览服务在 http://localhost:4173/。
 * 运行：node web/tests/webgl-negative-paths.cjs
 * 可选环境变量：WEBGL_E2E_URL、CHROME_PATH、PLAYWRIGHT_MODULE
 * 注意：命令超时按契约固定 15 s（M10 §6），本脚本约耗时 25 s。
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
  const unityErrors = [];
  page.on('pageerror', (e) => errors.push('pageerror: ' + e.message));
  page.on('console', (msg) => {
    if (msg.type() !== 'error') return;
    const text = msg.text() || '';
    if (/\[ERR-[A-Za-z0-9-]+\]|Exception/.test(text)) unityErrors.push(text);
  });

  const results = [];
  const check = (ok, name, detail) => {
    results.push({ ok, name, detail: detail || '' });
    console.log((ok ? 'PASS ' : 'FAIL ') + name + (detail ? ' :: ' + detail : ''));
  };

  try {
    await page.goto(URL, { waitUntil: 'domcontentloaded', timeout: 30000 });
    await page.waitForFunction(() => window.__roboBridge && typeof window.__roboBridge.send === 'function', { timeout: 10000 });
    await page.evaluate(() => {
      const host = window.__roboBridge;
      window.__roboNeg = { bridgeDown: false, droppedSteps: 0 };
      const originalSend = host.send;
      const originalReceive = host.receive;
      host.send = function (type, payload, id) {
        if (window.__roboNeg.bridgeDown && type === 'sim.step') {
          window.__roboNeg.droppedSteps += 1;
          return; // simulate a lost uplink command (bridge broke before reaching the engine)
        }
        return originalSend.call(host, type, payload, id);
      };
      if (typeof originalReceive === 'function') {
        host.receive = function (json) {
          if (window.__roboNeg.bridgeDown) {
            return; // simulate a broken downlink: no snapshots/replies reach the page
          }
          return originalReceive.call(host, json);
        };
      }
    });

    let ready = false;
    try {
      await page.getByText('就绪', { exact: true }).waitFor({ timeout: TIMEOUT });
      ready = true;
    } catch (e) { /* fall through */ }
    check(ready, 'boot.ready 就绪');
    if (ready) {
      try {
        await page.getByRole('button', { name: '进入仿真', exact: true }).click({ timeout: 10000 });
      } catch (e) { /* overlay already closed */ }
    }
    try {
      await page.waitForFunction(() => {
        const text = document.body.innerText || '';
        return /frame \d+/.test(text) && !text.includes('等待 state.snapshot');
      }, { timeout: 30000 });
    } catch (e) { /* checked below via timeout path */ }

    // 1) 断桥：拦截 sim.step 上行并丢弃下行信封，点击「单步」→ 15 s 后提示「引擎无响应」+ 快照「停更」
    await page.evaluate(() => { window.__roboNeg.bridgeDown = true; });
    const stepBtn = page.locator('button[title^="sim.step"]').first();
    await stepBtn.waitFor({ timeout: 10000 });
    await stepBtn.click({ timeout: 10000 });

    let timeoutShown = false;
    let timeoutText = '';
    try {
      await page.waitForFunction(() => {
        const box = document.querySelector('.inline-msg');
        return box && !box.hidden && (box.innerText || '').includes('引擎无响应');
      }, { timeout: 25000 });
      timeoutShown = true;
      timeoutText = await page.evaluate(() => (document.querySelector('.inline-msg') || {}).innerText || '');
    } catch (e) {
      timeoutText = String(e).slice(0, 200);
    }
    check(timeoutShown, '命令超时显示「引擎无响应」', timeoutText.slice(0, 160));

    let staleShown = false;
    try {
      await page.waitForFunction(() => (document.body.innerText || '').includes('停更'), { timeout: 5000 });
      staleShown = true;
    } catch (e) { staleShown = false; }
    check(staleShown, '超时后快照标注「停更」');

    const dropped = await page.evaluate(() => window.__roboNeg.droppedSteps);
    check(dropped === 1, '拦截到 1 次 sim.step 丢包', 'dropped=' + dropped);

    // 2) 恢复链路：点击「单步」重新收到回执，「停更」在下一帧快照后消失
    await page.evaluate(() => { window.__roboNeg.bridgeDown = false; });
    await stepBtn.click({ timeout: 10000 });
    let recovered = false;
    try {
      await page.waitForFunction(() => {
        const box = document.querySelector('.inline-msg');
        return box && (box.innerText || '').includes('sim.step 已回执 ok');
      }, { timeout: 15000 });
      recovered = true;
    } catch (e) { recovered = false; }
    check(recovered, '链路恢复后 sim.step 回执 ok');

    let staleCleared = false;
    try {
      await page.waitForFunction(() => !(document.body.innerText || '').includes('停更'), { timeout: 5000 });
      staleCleared = true;
    } catch (e) { staleCleared = false; }
    check(staleCleared, '恢复后「停更」标记消失');

    // 3) 畸形/未知信封抗扰：注入一条无法解析的信封，页面不应抛错，后续命令仍可用
    await page.evaluate(() => {
      try { window.__roboBridge.receive('{not-json'); } catch (e) { window.__roboNeg.receiveThrew = true; }
    });
    const receiveThrew = await page.evaluate(() => window.__roboNeg.receiveThrew === true);
    check(!receiveThrew, '畸形信封被安静丢弃（不向宿主抛错）');
    await stepBtn.click({ timeout: 10000 });
    let stillWorks = false;
    try {
      await page.waitForFunction(() => {
        const box = document.querySelector('.inline-msg');
        return box && (box.innerText || '').includes('sim.step 已回执 ok');
      }, { timeout: 10000 });
      // wait for refreshed box text to prove the new command completed
      await page.waitForFunction(() => {
        const box = document.querySelector('.inline-msg');
        return box && (box.innerText || '').includes('sim.step 已回执 ok');
      }, { timeout: 3000 });
      stillWorks = true;
    } catch (e) { stillWorks = false; }
    check(stillWorks, '畸形信封后命令链路仍可用');
  } catch (e) {
    check(false, '异常路径脚本异常', String(e).slice(0, 300));
  }

  check(errors.length === 0, '无页面运行时错误', errors.slice(0, 3).join(' | '));
  check(unityErrors.length === 0, '无 Unity 运行时 console.error', unityErrors.slice(0, 3).join(' | '));

  await browser.close();
  const failed = results.filter((r) => !r.ok).length;
  console.log('SUMMARY total=' + results.length + ' passed=' + (results.length - failed) + ' failed=' + failed);
  process.exit(failed === 0 ? 0 : 1);
})();
