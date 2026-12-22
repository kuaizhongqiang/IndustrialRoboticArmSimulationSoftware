# 阶段门禁清单（阶段 R / W10 固化）

本文是阶段 R 的**可重复门禁清单**：每阶段验收按同一顺序执行并记录「命令 / 退出码 / 测试摘要 / 未验证项」。
`Tools/verify-gates.mjs` 是宿主侧门禁的一键脚本；Unity 侧（EditMode / PlayMode）与真实浏览器 e2e 需要编辑器与浏览器环境，按下列步骤单独执行。

> 规则真源仍是根目录 [AGENTS.md](../AGENTS.md)（§5、§7）；本文只写「怎么做」，不复述规则。

## 1. 一键宿主门禁

```powershell
node Tools/verify-gates.mjs
# 可选：--skip-cli / --skip-addressables / --skip-web / --skip-tools
```

| gate | 命令 | 通过标准 |
| --- | --- | --- |
| `contract` | `node Tools/verify-contract.mjs` | `[OK] contract: 36 messages verified`，exit 0 |
| `links` | `node Tools/check-links.mjs` | `broken=0`，exit 0 |
| `tools:test` | `node Tools/test-compare-csv.mjs` | 全部检查通过（一致通过、越界失败、结构/标识列校验），exit 0 |
| `web:typecheck` | `cd web && npm run typecheck` | exit 0 |
| `web:test` | `cd web && npm test` | 全部 test files / tests passed，0 failed |
| `web:build` | `cd web && npm run build` | exit 0，产出 `web/dist/`（不入库） |
| `addressables` | `node Tools/verify-addressables-build.mjs` | 每个根（`BuildTools/WebGL`、存在时的 `web/assets/WebGL`）：roots/bundles 经 HTTP 可达且 SHA-256 匹配，exit 0 |
| `cli:build` | `dotnet build cli --nologo -v minimal` | 0 error，exit 0 |
| `cli:doctor` | `dotnet run --project cli --no-build -- doctor` | exit 0 |

脚本按顺序执行，遇首个失败即停并输出 `PASS/FAIL <gate> exit=<code>` 汇总；`--skip-*` 用于定位。它**不**运行 Unity 测试，也不声称覆盖它们。

## 2. Unity 侧门禁（Tuanjie 1.10.4）

前置：只开一个 Tuanjie 编辑器实例；改动脚本后先刷新并读控制台错误摘要（0 error）。

```text
# 在编辑器 Test Runner（或 MCP：run_tests → get_test_job）执行
EditMode 全量：mode=EditMode
PlayMode 全量：mode=PlayMode
```

通过标准：`failed = 0`；EditMode 中显式 `[Explicit]` 的 2 个既有探针保持 skipped（`AcceptanceProbeTests.Probe_PrintPhysicsAndPerformanceMetrics`、`ManipulabilityCalibrationTests.Calibrate_RealModels`），**不得**为变绿改断言。

阶段 R 验收记录（数字见 §5 最新记录）：
- EditMode：W10 新增 `Assets/Tests/EditMode/Refactor/Phase3ServicesTests.cs`（GlobalSceneMgr 校验失败码/持久保护/不置忙 + AppState 失败终态）。
- PlayMode：W10 新增 `Assets/Tests/PlayMode/Phase3LifecycleTests.cs`（销毁无泄漏 + 二次启动仍单实例 + 管理器真实初始化顺序；GlobalSceneMgr 运行时失败码）。
- 既有：`Assets/Tests/PlayMode/BootstrapLifecycleTests.cs`（0_Setup→1_MainContent→卸载 0_Setup；失败路径；持久场景保护）、`Phase2RuntimeTests.cs`（相机/orbit/camera.set/工况切换/桥协程刷出）、`Assets/Tests/EditMode/Refactor/Phase2DataAssetsTests.cs`（GlobalDataMgr / GlobalAssetsMgr）、`Phase2ArchitectureTests.cs`（orbit 纯模型、桥调度、结构断言）。

## 3. Addressables / WebGL 构建校验

```text
# 编辑器菜单（或 MCP execute_code → RoboSim.EditorTools.RoboSimWebGLBuilder.BuildAll()）
RoboSim/Build/Build Addressables Content
RoboSim/Build/Build WebGL Player
# 也可在编辑器关闭后：node Tools/build-webgl.mjs [--editor <Tuanjie.exe>]
node Tools/verify-addressables-build.mjs
```

通过标准：Addressables content（local，WebGL）+ player 构建成功且 scenes = `0_Setup`、`1_MainContent`；`BuildTools/WebGL` 与 Stage 后的 `web/assets/WebGL` 上 `verify-addressables-build.mjs` 全部通过（roots/bundles HTTP + SHA-256）。

## 4. 真实浏览器 WebGL 主路径 e2e（需要 Playwright + Chromium/Edge）

```powershell
cd web
npm run build
# WebGL 构建产物不参与 Vite 构建：把 Stage 目录复制进 dist 便于本地预览
Copy-Item -Recurse -Force assets/WebGL dist/assets/WebGL
npx vite preview --port 4173 --strictPort     # 另开终端/后台任务
$env:WEBGL_E2E_URL = 'http://localhost:4173/'
$env:CHROME_PATH = 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'   # 或有 Playwright Chromium 时不设
node tests/webgl-main-path.cjs
```

通过标准：`SUMMARY ... failed=0`，exit 0。当前检查项：页面加载、`boot — loading → boot — booting → boot — ready`、进入仿真、`state.snapshot` 渲染、初始空工况与 `scenario.loaded(scenarioId="")` 一致、画布滚轮触发 `camera.set` 且引擎回执 `ok=true`、`sim.step` 回执 ok、`telemetry.export` 触发 CSV 下载、无页面运行时错误、无 Unity 运行时 console.error。
说明：WebGL 端到端**切换工况**受既有缺口 #142 限制，不在主路径断言内。

### 4.1 WebGL 构建态性能采样（P-24/#119，K-01/K-02/K-03）

```powershell
# 与 §4 相同的前置（webgl-main-path 的部署与预览服务）
node web/tests/webgl-performance.cjs --out Temp/webgl-perf.json    # 默认 headless + SwiftShader，5 s 窗口
# 参考硬件帧率验收（K-02）：本机 GPU 可见窗口，断言 rAF 平均 FPS ≥ 60 且 P95 帧间隔 ≤ 16.7 ms
$env:WEBGL_PERF_HEADED = '1'; $env:WEBGL_PERF_ASSERT_FPS = '1'
node web/tests/webgl-performance.cjs --out Temp/webgl-perf-k02.json
# 2 小时稳定性长跑（K-03）：30 s 间隔采点（frameIndex 持续推进、无运行时错误、可选 JS heap）
$env:WEBGL_PERF_STABILITY_MINUTES = '120'
node web/tests/webgl-performance.cjs --out Temp/webgl-stability.json
```

通过标准：脚本 `SUMMARY ... failed=0`，exit 0；输出 `PERF {json}` 含引擎 `state.snapshot.perf`（step/frame 的 mean/P95/P99/max 与样本数）、浏览器 rAF 统计与仿真推进倍率。WebGL 不提供 `GC.GetAllocatedBytesForCurrentThread`，GC.Alloc 记 N/A，以 `PerformanceRegressionTests` 的编辑器 Mono 0.00 bytes/step 作为回归证据。headless SwiftShader 下的 rAF FPS 不作为 NFR-PERF-01 证据。

## 5. 阶段验收记录

| 阶段 | EditMode | PlayMode | Web | 契约 / 链接 | AA 构建校验 | 浏览器 e2e | 记录处 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Phase 1（W1–W4） | 见 PR #158 | 见 PR #158 | 见 PR #158 | 通过 | 通过 | 未运行 | PR #158 / issue #143–#146 |
| Phase 2（W5–W8） | 281 total / 279 passed / 0 failed / 2 skipped | 7/7 passed | 209 passed | 通过 | 7 bundles OK | 未运行 | PR #159 / issue #147–#150 |
| Phase 3（W9–W12） | 286 total / 284 passed / 0 failed / 2 skipped（既有 Explicit 探针） | 9/9 passed | typecheck exit 0；Vitest 226 passed；build exit 0 | contract 36 messages OK；links broken=0 | 2 roots / 7 bundles HTTP + SHA-256 OK（2026-12-15 重建 WebGL 后复跑） | 9/9 passed（loading→booting→ready、camera.set ok、sim.step ok、CSV 导出；2026-12-15 重建 WebGL 后复跑） | PR #160/#161/#162 + W12 PR；issue #151–#154 |

## 6. 不得做

- 不得修改既有断言来「变绿」；未运行过的命令不得声称通过。
- 不得把 `BuildTools/WebGL`、`web/dist`、`cli/bin` 等生成目录提交到任一端。
- 不得用 `verify-gates.mjs` 的通过代替 Unity EditMode / PlayMode 全量结果。
- 新增/修改契约必须先改 `contracts/bridge.json` 再生成（`node Tools/generate-contract.mjs`），不手改生成物。
