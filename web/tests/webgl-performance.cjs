/*
 * WebGL（IL2CPP/WASM）性能采样脚本（#119 / P-24，K-01 的构建态证据）。
 *
 * 采样内容：
 *   - 引擎 state.snapshot.perf（FrameProfiler：step/frame 的 mean/P95/P99/max 与样本数）；
 *   - 浏览器 requestAnimationFrame 帧间隔（mean/P95/P99/max → 渲染 FPS）；
 *   - 仿真推进倍率（窗口内 frameIndex/simTime 增量 ÷ 墙钟时间）。
 *
 * 前置与 webgl-main-path.cjs 相同（详情见 Tools/GATES.md §4）：
 *   WebGL 产物已部署到 web/assets/WebGL、web 已构建、预览服务在 http://localhost:4173/。
 *
 * 运行：node web/tests/webgl-performance.cjs [--out <result.json>]
 * 可选环境变量：WEBGL_E2E_URL、CHROME_PATH、PLAYWRIGHT_MODULE、
 *   WEBGL_PERF_WINDOW_MS（默认 5000）、WEBGL_PERF_HEADED（=1 使用本机 GPU 的可见窗口，
 *   用于参考硬件 K-02 帧率验收）、WEBGL_PERF_ASSERT_FPS（=1 时严格断言 rAF 平均 FPS ≥ 60
 *   且 P95 帧间隔 ≤ 16.7 ms；默认只记录，因为 headless/CI 多用 SwiftShader 软件渲染，不代表
 *   参考硬件帧率）、WEBGL_PERF_STABILITY_MINUTES（>0 时按 30 s 间隔持续采点，用于 K-03 长跑，
 *   如 120 表示 2 小时）。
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
const WINDOW_MS = Number(process.env.WEBGL_PERF_WINDOW_MS || 5000);
const HEADED = process.env.WEBGL_PERF_HEADED === '1';
const ASSERT_FPS = process.env.WEBGL_PERF_ASSERT_FPS === '1';
const STABILITY_MINUTES = Number(process.env.WEBGL_PERF_STABILITY_MINUTES || 0);
const OUT_ARG = process.argv.indexOf('--out');
const OUT_PATH = OUT_ARG >= 0 ? process.argv[OUT_ARG + 1] : null;

function stats(values) {
  if (values.length === 0) return { count: 0, mean: 0, p95: 0, p99: 0, max: 0 };
  const sorted = [...values].sort((a, b) => a - b);
  const pick = (p) => sorted[Math.min(sorted.length - 1, Math.max(0, Math.ceil(sorted.length * p) - 1))];
  const mean = values.reduce((sum, value) => sum + value, 0) / values.length;
  return { count: values.length, mean, p95: pick(0.95), p99: pick(0.99), max: sorted[sorted.length - 1] };
}

(async () => {
  const launchOptions = HEADED
    ? { headless: false, args: ['--use-gl=angle'] }
    : {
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

  const checks = [];
  const check = (ok, name, detail) => {
    checks.push({ ok, name, detail: detail || '' });
    console.log((ok ? 'PASS ' : 'FAIL ') + name + (detail ? ' :: ' + detail : ''));
  };

  let result = null;
  try {
    await page.goto(URL, { waitUntil: 'domcontentloaded', timeout: 30000 });
    await page.waitForFunction(() => window.__roboBridge && typeof window.__roboBridge.send === 'function', { timeout: 10000 });

    await page.evaluate(() => {
      const host = window.__roboBridge;
      window.__roboPerf = { snapshots: [], results: [], nextId: 1 };
      const originalReceive = host.receive;
      if (typeof originalReceive === 'function') {
        host.receive = function (json) {
          try {
            const envelope = JSON.parse(json);
            if (envelope && envelope.type === 'state.snapshot' && envelope.payload) {
              const p = envelope.payload;
              window.__roboPerf.snapshots.push({
                at: performance.now(),
                frameIndex: p.frameIndex,
                simTime: p.simTime,
                paused: p.paused,
                phase: p.phase,
                perf: p.perf || null,
              });
              if (window.__roboPerf.snapshots.length > 4000) window.__roboPerf.snapshots.shift();
            } else if (envelope && envelope.type === 'command.result' && envelope.payload) {
              window.__roboPerf.results.push({
                id: envelope.payload.id,
                ok: envelope.payload.ok,
                code: envelope.payload.code,
              });
            }
          } catch (e) { /* ignore malformed */ }
          return originalReceive(json);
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

    // 等待带 perf 的 state.snapshot（引擎 IL2CPP/WASM 运行时的真实采样）。
    let perfReady = false;
    try {
      await page.waitForFunction(() => {
        const list = window.__roboPerf && window.__roboPerf.snapshots;
        return list && list.length > 0 && list[list.length - 1].perf !== null
          && list[list.length - 1].perf.stepSamples > 0;
      }, { timeout: 30000 });
      perfReady = true;
    } catch (e) { perfReady = false; }
    check(perfReady, 'state.snapshot.perf 到达（FrameProfiler 采样）');

    // 通过桥命令让关节动起来，使运动/碰撞/动力学路径参与采样。
    const jogId = 'perf-jog-' + Date.now();
    await page.evaluate(({ id }) => {
      window.__roboBridge.send('jog.start', { frame: 'joint', axis: 2, direction: 1, speedScale: 0.5 }, id);
    }, { id: jogId });
    let jogAck = null;
    const jogDeadline = Date.now() + 10000;
    while (Date.now() < jogDeadline && jogAck === null) {
      jogAck = await page.evaluate((id) => window.__roboPerf.results.find((r) => r.id === id) || null, jogId);
      if (jogAck === null) await new Promise((resolve) => setTimeout(resolve, 100));
    }
    check(jogAck !== null && jogAck.ok === true, 'jog.start 回执 ok', JSON.stringify(jogAck));

    const windowStart = await page.evaluate(() => {
      const list = window.__roboPerf.snapshots;
      return { index: list.length, at: performance.now(), frameIndex: list.length ? list[list.length - 1].frameIndex : 0 };
    });

    // 浏览器 rAF 帧间隔采样（页面内计时，避免 RTT 噪声）。
    const rafDeltas = await page.evaluate((durationMs) => new Promise((resolve) => {
      const deltas = [];
      let last = performance.now();
      const start = last;
      function step(now) {
        deltas.push(now - last);
        last = now;
        if (now - start < durationMs) requestAnimationFrame(step);
        else resolve(deltas);
      }
      requestAnimationFrame(step);
    }), WINDOW_MS);

    await page.evaluate((id) => {
      window.__roboBridge.send('jog.stop', {}, id);
    }, 'perf-stop-' + Date.now());

    const collected = await page.evaluate(({ fromIndex }) => {
      const list = window.__roboPerf.snapshots.slice(fromIndex);
      return {
        now: performance.now(),
        snapshots: list,
      };
    }, { fromIndex: windowStart.index });

    const engineSnapshots = collected.snapshots.filter((s) => s.perf && s.perf.stepSamples > 0);
    const lastPerf = engineSnapshots.length ? engineSnapshots[engineSnapshots.length - 1].perf : null;
    const raf = stats(rafDeltas);

    let simAdvance = 0;
    let simSpeed = 0;
    if (engineSnapshots.length >= 2) {
      const first = engineSnapshots[0];
      const last = engineSnapshots[engineSnapshots.length - 1];
      simAdvance = Math.max(0, last.frameIndex - first.frameIndex);
      const wallSeconds = Math.max(1e-6, (last.at - first.at) / 1000);
      simSpeed = simAdvance / wallSeconds; // fixed steps per wall second (240 = real time)
    }

    result = {
      measuredAt: new Date().toISOString(),
      environment: {
        userAgent: await page.evaluate(() => navigator.userAgent),
        hardwareConcurrency: await page.evaluate(() => navigator.hardwareConcurrency),
        headless: !HEADED,
        note: HEADED
          ? 'Visible Chromium window (GPU); use WEBGL_PERF_ASSERT_FPS=1 for reference-hardware K-02 acceptance.'
          : 'Chromium headless + SwiftShader (software WebGL); rAF FPS is not reference-hardware evidence.',
      },
      windowMs: WINDOW_MS,
      browser: { rafMs: raf, fpsMean: raf.mean > 0 ? 1000 / raf.mean : 0 },
      engine: {
        snapshotCount: engineSnapshots.length,
        perf: lastPerf,
        simStepsAdvanced: simAdvance,
        simStepsPerWallSecond: simSpeed,
        simSpeedRatio: simSpeed / 240,
      },
      errors,
      unityErrors,
    };

    if (lastPerf) {
      check(lastPerf.stepP95Ms <= 1.1, '引擎 step P95 ≤ 1.1 ms（设计预算）', lastPerf.stepP95Ms.toFixed(4) + ' ms');
      check(lastPerf.frameP95Ms <= 4.3, '引擎 frame P95 ≤ 4.3 ms（设计预算）', lastPerf.frameP95Ms.toFixed(4) + ' ms');
      check(lastPerf.stepMaxMs <= 4.0, '引擎 step max ≤ 4 ms（AR 硬上限）', lastPerf.stepMaxMs.toFixed(4) + ' ms');
      check(lastPerf.frameMaxMs <= 8.0, '引擎 frame max ≤ 8 ms（AR 硬上限）', lastPerf.frameMaxMs.toFixed(4) + ' ms');
    } else {
      check(false, '引擎 perf 样本存在');
    }
    check(simAdvance > 0, '窗口内仿真持续推进 frameIndex', 'advanced=' + simAdvance + ' steps, ratio=' + simSpeed / 240);
    if (ASSERT_FPS) {
      check(result.browser.fpsMean >= 60, '浏览器 rAF 平均 FPS ≥ 60（参考硬件）', result.browser.fpsMean.toFixed(1));
      check(raf.p95 <= 16.7, '浏览器 rAF P95 帧间隔 ≤ 16.7 ms（≥60 FPS）', raf.p95.toFixed(2) + ' ms');
    }

    if (STABILITY_MINUTES > 0) {
      const intervalMs = 30000;
      const checkpoints = [];
      const readCheckpoint = () => page.evaluate(() => {
        const list = window.__roboPerf.snapshots;
        return {
          frameIndex: list.length ? list[list.length - 1].frameIndex : 0,
          snapshotCount: list.length,
          heapBytes: typeof performance !== 'undefined' && performance.memory
            ? performance.memory.usedJSHeapSize
            : null,
        };
      });
      let previous = await readCheckpoint();
      const deadline = Date.now() + STABILITY_MINUTES * 60000;
      while (Date.now() < deadline && errors.length === 0 && unityErrors.length === 0) {
        await page.waitForTimeout(intervalMs);
        const current = await readCheckpoint();
        checkpoints.push({
          at: new Date().toISOString(),
          frameIndex: current.frameIndex,
          advanced: current.frameIndex - previous.frameIndex,
          snapshotCount: current.snapshotCount,
          heapBytes: current.heapBytes,
        });
        previous = current;
      }
      result.stability = { minutes: STABILITY_MINUTES, intervalMs, checkpoints };
      check(checkpoints.length > 0, '稳定性采样至少产生一个检查点', 'checkpoints=' + checkpoints.length);
      check(errors.length === 0 && unityErrors.length === 0, '稳定性采样期间无运行时错误');
      check(checkpoints.every((c) => c.advanced > 0), '稳定性采样期间仿真持续推进');
    }
  } catch (e) {
    check(false, '性能采样异常', String(e).slice(0, 300));
  }

  check(errors.length === 0, '无页面运行时错误', errors.slice(0, 3).join(' | '));
  check(unityErrors.length === 0, '无 Unity 运行时 console.error', unityErrors.slice(0, 3).join(' | '));

  await browser.close();

  const failed = checks.filter((c) => !c.ok).length;
  if (result) {
    console.log('PERF ' + JSON.stringify(result));
    if (OUT_PATH) {
      fs.writeFileSync(OUT_PATH, JSON.stringify(result, null, 2), 'utf8');
      console.log('RESULT_FILE ' + OUT_PATH);
    }
  }
  console.log('SUMMARY total=' + checks.length + ' passed=' + (checks.length - failed) + ' failed=' + failed);
  process.exit(failed === 0 ? 0 : 1);
})();
