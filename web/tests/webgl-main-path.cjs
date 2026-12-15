/*
 * WebGL 主路径 e2e：加载 → 就绪 → 单步 → 导出（阶段 A 退出标准，issue #94 K-04）。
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

  const results = [];
  const check = (ok, name, detail) => {
    results.push({ ok, name, detail: detail || '' });
    console.log((ok ? 'PASS ' : 'FAIL ') + name + (detail ? ' :: ' + detail : ''));
  };

  try {
    await page.goto(URL, { waitUntil: 'domcontentloaded', timeout: 30000 });
    check(true, '页面加载');

    // 1) 就绪：boot.ready 唯一判据（bootScreen 显示「就绪」）
    let ready = false;
    try {
      await page.getByText('就绪', { exact: true }).waitFor({ timeout: TIMEOUT });
      ready = true;
    } catch (e) { /* fall through */ }
    check(ready, 'boot.ready 就绪', ready ? '' : '未在超时内出现「就绪」');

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

    // 2) 单步：点击控制栏「单步」（title 以 sim.step 开头，避免与示教抽屉的程序单步混淆）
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

    // 3) 导出：点击「导出 CSV」，验证收到遥测分块并触发下载（暂停态命令也必须出队执行）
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

  await browser.close();
  const failed = results.filter(r => !r.ok).length;
  console.log('SUMMARY total=' + results.length + ' passed=' + (results.length - failed) + ' failed=' + failed);
  process.exit(failed === 0 ? 0 : 1);
})();
