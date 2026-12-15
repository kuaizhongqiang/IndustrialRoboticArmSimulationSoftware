# 阶段 A + 阶段 B 执行与交付记录（2026-12-15）

> 文档编号：DOC-PLAN-2026-12-15-PHASEAB（只增不改，不是规则载体）
> 对应 GitHub Milestone：阶段 A 集成闭环（#14）、阶段 B 正确性与数据可信（#15）
> 上游来源：`docs/08-评审/工业机械臂仿真软件 · 现有问题清单.md`、`优化方向方案.md`，issues #96–#124 / #135 / #134

## 1. 范围与结论

阶段 A（4 项）与阶段 B（11 项）的全部 issue 已按评审要求落地。核心思路遵循《优化方向方案》：
先补集成接线，再修致命逻辑缺陷，最后让数据说真话。未新增机型物理参数（AR-10），
未引入运行时依赖，未改动桥契约消息集（仍为 36 条，生成物未手改）。

## 2. 逐项落地

| Issue | 问题 | 改动位置 | 结果 |
| --- | --- | --- | --- |
| #96 P-01 | 桥接与仿真核心未接线 | 新增 `Assets/Scripts/App/SimulationBridgeAdapter.cs`；`SimulationScheduler`/`SimulationHost`/`SimulationBootstrap` | 全部 20 条命令登记并入步边界队列执行；state.snapshot/boot.ready/scenario.loaded 有真实发布点；安全/程序事件转 alert.raise；side 注册桥对象自动接线 |
| #97 P-02 | 可视机器人无姿态同步/插值 | 新增 `Assets/Scripts/App/RobotView.cs`、`JointVector.Lerp` | LateUpdate 按 RenderAlpha 关节空间插值后单次 FK 写 Transform；非 Running 取当前位姿；仅边界转 float |
| #98 P-03 | WebGL 资源加载路径不成立 | 新增 `Assets/Scripts/Unity/AsyncTextLoader.cs`；`RobotInstanceFactory.CreateFromJson`；`SimulationBootstrap` 协程加载；`ProgramSerializer.Save` 加 WebGL 保护 | 配置经 StreamingAssets/UnityWebRequest 异步读取后喂给现有 LoadFromJson；WebGL 下不直写文件，导出走 WriteJson+Blob |
| #112 P-17 | 遥测预分配约 48 MB | `TelemetryBuffer.cs` | 改为按需分块：仅首块立即分配，其余在跨块时分配；稳态写路径无分配；溢出停止告警语义不变 |
| #101 P-06 | 场景非 Running 不推进机器人 | `SimulationScheduler.cs`、`ScenarioBase.cs`、`SimulationBootstrap.cs` | 所有实例每步统一推进运动；场景只做监督；LoadScenario 后调用 Start |
| #102 P-07 | 订阅泄漏 / 事件总线重入 | `ScenarioContracts.cs`、`ScenarioBase.cs`、`ISimulationEventBus.cs`、`SimulationBootstrap.cs` | IScenario 增加 Dispose；场景保存并释放订阅；发布用快照迭代并隔离异常；重载先释放旧场景 |
| #103 P-08 | 暂停/故障速度残留 | `ProgramPlayer.cs` | Pause/Fault/Stop(keepPose) 通过 StopMotionInPlace 清零速度加速度，力矩不再取残留值 |
| #104 P-09 | 遥测字段残缺/采样率双源 | `InstanceContracts.cs`、`RobotInstance.cs`、`TelemetryStepSink.cs`、`ITelemetryRecorder.cs`、`TelemetryRecorder.cs`、`SimulationHost.cs`、`SimulationBootstrap.cs` | 碰撞/自碰撞/奇异/超载/中止 5 类标志位取自真实状态；周期计时来自场景 metrics；采样率单一真源（Recorder.SampleEveryNSteps） |
| #105 P-10 | simulation.json 从未生效 | `RobotInstanceFactory.cs` | 从模型同目录 simulation.json 读取 enabled/friction_enabled/gravity/overload_tolerance/overload_blocking/preserve_last_valid_on_error；缺失时回退默认，不编造摩擦系数 |
| #106 P-11 | 自碰撞无调用点 | `RobotInstance.cs`、`InstanceContracts.cs` | DetectCollision 调用 QuerySelfCollision 并合并到状态，单独暴露 IsSelfColliding |
| #107 P-12 | 点动无看门狗 | `TeachingContracts.TeachingOptions`、`JogController.cs` | 新增固定步租约（240 步=1 s，安全策略默认非机型参数）；超时自动 End 并告警，防止 jog.stop 丢失后撞限位 |
| #114 P-19 | 时钟/事件总线异常安全 | `SimulationClock.cs`、`SimulationBootstrap.cs` | 监听器异常隔离且记录；SetStepCallback 不再清空 AddStepListener；Update 用 Time.unscaledDeltaTime |
| #116 P-21 | 桥合并吞事件 | `BridgeEmitter.cs` | 仅 state.snapshot/telemetry.data/log.entries 走 50 ms 合并；alert/fact/result 立即发送 |
| #117 P-22 | 碰撞阈值低于 float 精度 | `Tolerances.cs` | CollisionPenetration 由 1e-6 提升至 1e-4 m，附来源说明；AR-04(double 几何) 与 AR-05(Unity 查询) 的协调写入 §5 |
| #122 P-27 | 动力学保真局限 | `web/src/views/telemetryChart.ts` | 遥测面板标注“L1 刚体估算：相对变化可信，绝对值仅供参考”；额定力矩未配置按 undefined 处理（既有逻辑） |

## 3. 验证证据

- `dotnet build IndustrialRoboticArmSimulationSoftware.sln`：0 错误（App / Bridge / Robot / World / Telemetry / Core / Tests 全程序集）。
- `node Tools/verify-contract.mjs`：36 条消息一致，契约门禁通过。
- `dotnet run --project cli -- model validate <IRB1200>`：合法 6 关节/7 连杆，0 告警。
- `dotnet run --project cli -- doctor`：环境可用。
- `cd web && npm run typecheck`：TypeScript 无错误。
- `dotnet build RoboSim.Unity.csproj / RoboSim.Robot.csproj -p:DefineConstants=UNITY_WEBGL`：WebGL 条件编译分支 0 错误。
- 新增回归用例 `Assets/Tests/EditMode/PhaseAB/PhaseABRegressionTests.cs`：覆盖事件总线异常隔离/快照、时钟监听器隔离、SetStepCallback 不清监听器、告警事实不合并、快照流仍合并、碰撞阈值量级；编译通过，待编辑器内 PlayMode/EditMode 运行。

## 4. 实机验证移交（不改变功能完成状态）

- **#97 P-02**：`RobotView` 组件已实现并编译通过；需在含可视连杆的场景对象上挂载并设置 `SetLinks()` 完成后期装配。
- **#98 P-03**：加载代码路径已实现并通过 WebGL 条件编译验证；需在 CI/本机产出 WebGL 构建，把 `Assets/{Robots,Scenarios,Config}` 的 JSON 镜像到 `StreamingAssets` 后，用 Playwright 跑“加载 → 就绪 → 单步 → 导出”主路径。
- 上述为构建与场景装配层面的验证动作，功能实现与编译门禁已完成。

## 5. 规则协调记录（AR-04 / AR-05）

AR-04 要求碰撞几何计算一律 double，AR-05 允许 Unity Physics 做无状态查询（float）。
两者并不真正冲突：核心几何与判定阈值以 double 维护（`Tolerances`、`Double3`），
Unity 侧仅执行 Overlap/ComputePenetration 查询并把结果转换回 double。
P-22 的阈值 1e-4 m 是 double 阈值，但必须大于 float 在 1 m 附近的 ULP（约 1.2e-7 m），
否则“阈值”在查询精度内不可复现。此口径为过渡期解释，规则正文以 AGENTS.md 为准；
如需正式修订 AR-04/AR-05，按 AGENTS §1.3 提交人工确认，不在本记录内改规则。

## 6. 收尾补记：实机链路修复与验证（2026-12-15 下午）

### 6.1 本轮补齐的运行时缺口

| 类别 | 文件 | 改动 |
| --- | --- | --- |
| WebGL 页面宿主 | `web/src/unity/pageHost.ts`（新增）、`web/src/app/bootstrap.ts`、`web/src/env.d.ts` | 加载前安装 `window.__roboBridge`（`send` 封 `{v,type,payload,id?}` 经 `SendMessage('Bridge','OnBridgeMessage')`；`attach` 接收 Unity 实例）并调用 `session.start()`；覆盖 `ERR-M11-002` |
| WebGL 静态资源路径 | `web/src/config/app.ts` | `UNITY_BUILD` / `UNITY_BUILD_PATHS` 补 `streamingAssetsUrl: 'assets/WebGL/StreamingAssets'`，配置 JSON 不再回退下载到 index.html（原 `ERR-M1-001`） |
| 页面遮罩/抽屉 | `web/src/views/bootScreen.ts`、`web/src/views/teachDrawer.ts`、`web/src/styles/layout.css` | “进入仿真”后遮罩保持隐藏（此前每次快照重绘把遮罩盖回）；示教抽屉按 M10 §3 默认收起，不再遮挡底栏导出；画布加定位与 z-index 避免被 `.stage__backdrop` 盖住 |
| 引擎快照契约 | `Assets/Scripts/App/SimulationBridgeAdapter.cs` | `state.snapshot` 补 `robot.tcp`（mm/deg/toolName）与 `bridge` 计数器；`velocities`/`torques` 取实例真实值（deg/s、N·m），不再写死 0 |
| 遥测导出 | `Assets/Scripts/App/SimulationBridgeAdapter.cs`、`Assets/Scripts/App/Bootstrap/SimulationBootstrap.cs` | 启动 `TelemetryRecorder`；`telemetry.export` 用 `CsvExporter.ExportToBytes` 生成 CSV 并按 32 KiB base64 分块 `EmitImmediate` 发 `telemetry.data` |
| 暂停态命令死锁 | `Assets/Scripts/App/Bootstrap/SimulationScheduler.cs`、`SimulationHost.cs` | `ProcessPendingCommands()` 抽出；`Clock.State != Running` 的帧也排空命令队列（修复 `sim.step` 暂停后 `sim.resume`/`telemetry.export` 卡死） |
| 可视机器人与碰撞注册 | `Assets/Scripts/App/Bootstrap/SimulationBootstrap.cs`、`Assets/Scenes/SampleScene.scene` | 新增 `_robotPrefab` 序列化字段（SampleScene 绑定 `IRB1200.prefab`）；实例化 `RobotFactory`、`CollisionWorld.RegisterRobot` 注册碰撞体、挂 `RobotView` 并驱动 J1–J6（消除每步 `ERR-M5-001`） |
| WebGL 着色器变体 | `Assets/Shaders/HDRPStandard/HDRPStandardAuxPasses.hlsl` | 补 `LODCrossFade.hlsl` 条件包含，修复 gles3 DepthNormals 变体 `LODFadeCrossFade` 未声明编译错误 |
| 仓库忽略 | `.gitignore`、`ignore.conf` | 忽略 `/BuildTools/`、`/web/assets/`（WebGL 构建与部署产物不入库） |

### 6.2 验证记录

- EditMode：`PhaseABBehaviorTests`（含新增 `P01_StateSnapshot_CarriesContractTcpBridgeAndRealState`、`P01_TelemetryExport_EmitsDecodableCsvChunks`、`P01_PausedClock_StillExecutesQueuedCommands`）与 `RobotModelLoaderTests` 共 20 项全部通过。
- Web：`npm run typecheck` 0 错误；`npm test` 13 文件 209 项全部通过（含新增 `pageHost.test.ts`）。
- WebGL 构建：`BuildTools/WebGL` 构建成功（86.59 MB），部署到 `web/assets/WebGL`（`Build.*`）与 `web/dist/assets/WebGL`。
- Playwright 主路径 `web/tests/webgl-main-path.cjs`：7/7 通过（页面加载 → `boot.ready` 就绪 → 进入仿真 → `state.snapshot` 渲染 → `sim.step` 回执 ok → `telemetry.export` 触发 CSV 下载 → 无页面运行时错误）。
- Play Mode（编辑器 SampleScene）：`RobotView` 已挂载；J1 点动到 2.503 rad 时 J1 Transform 同步为 143.41°；控制台无 `ERR-M1-*` / `ERR-M5-001` / 着色器错误（仅 `ERR-M9-003` 性能告警）。

### 6.3 已知残留（已转 issue，后续调整）

- 可视机器人在 WebGL 构建中不可见：`IRB1200.prefab` 的 `MeshFilter.sharedMesh` 在编辑器加载即为空，且 FBX meta 的 GUID 表示与 Prefab 引用不一致；需要做 Addressables/AssetBundle 或修复网格引用链后再验证（不在本轮继续展开）。
- WebGL 下 `scenario.load` 仍走同步 `File`（`ScenarioConfigLoader.Load` / `ProgramSerializer.Load`），`scenario.json` 与 `Programs/*.roboprogram` 尚未镜像 `StreamingAssets` 异步加载，本轮 Playwright 主路径未包含场景载入。
