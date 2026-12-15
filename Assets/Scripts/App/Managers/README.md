# App 全局管理器（阶段 R · Phase 2 实现说明）

> 伴随实现说明（W5–W8）。规则唯一真源仍是仓库根 `AGENTS.md`；设计与计划见 `docs/`（本轮未改动）。

## 1. 启动链与接线

`Assets/Resources/Manager.prefab` 为常驻 `ManagerRoot`，`_managers` 显式顺序：

1. `GlobalSceneMgr`（W4）— 内容场景 additive 加载 / 激活 / 保护常驻场景
2. `GlobalCameraMgr`（W5, #147）— 唯一主相机 + Cinemachine 机位体系
3. `GlobalDataMgr`（W6, #148）— StreamingAssets JSON 异步读取 + 缓存
4. `GlobalAssetsMgr`（W6, #148）— Addressables 薄门面
5. `GlobalSimulationMgr`（W7, #149）— 仿真组合根与单入口帧驱动

`Manager` 根下子对象 `Bridge` 挂 `BridgeBehaviour`（对象名与方法名 `OnBridgeMessage` 不变），
`GlobalSimulationMgr` 通过序列化引用注入 `GlobalDataMgr` / `GlobalAssetsMgr` / `GlobalCameraMgr` /
`BridgeBehaviour` / `BootConfig`，**不再使用 `GameObject.Find("Bridge")`**，也没有静态 `Instance` 或反射创建。

`Assets/Resources/MainCamera.prefab` = `Camera` + `AudioListener` + `CinemachineBrain`，由
`GlobalCameraMgr` 在初始化时直接 `Resources.Load<GameObject>("MainCamera")` 解析并实例化到
`Manager` 下（随 `DontDestroyOnLoad` 跨场景保留）；`Manager.prefab` 上不再保存冗余的相机预制体引用。

重建预制体 / 场景（幂等）：

```
RoboSim.EditorTools.StageRAssetsBuilder.BuildBootAssets()
```

该构建器同时把 `EditorBuildSettings` 的首个场景切为 `0_Setup`、`1_MainContent` 第二。W12 已删除旧
`SampleScene.scene` 与其构建条目，构建列表现在只有 `0_Setup`、`1_MainContent`。

## 2. W5 相机（`App/Camera`、`App/Managers/Camera`）

- `OrbitCameraModel`：纯 C# double 数学。状态 = `yaw`（rad，绕仿真 Z 轴，yaw=0 在目标 +X 侧）、
  `pitch`（rad，俯视角；**负 pitch = 相机位于目标上方**，仰角 = −pitch）、`distance`（m）、
  `target`（仿真 Z-up 米）。默认值与 Web `CAMERA_DEFAULT` 一致：45° / −20° / 2.5 m / (0,0,0.8)。
  限位同 Web `CAMERA_LIMITS`：|pitch| ≤ 89°，distance ∈ [0.2, 10]。
- 只传 JSON 意图：`camera.set {yaw,pitch,distance,target[3]}`。`SimulationBridgeAdapter` 把该命令
  直接路由到 `ICameraOrbitTarget.ApplyOrbit`（校验后立即生效，失败回执 `ERR-M11-001` 或 `ERR-R5-002`）。
  `target` 经 `SimulationCoordinateMapper` 映射到 Unity；`camera.set` 使内置 `orbit` 机位成为活动机位。
- 多机位：`RegisterCameraRig(id, CinemachineVirtualCamera, activate)`、`UnregisterCameraRig`、
  `SwitchCamera(id, blendSeconds)`（0 = Cut，>0 = EaseInOut 混合，写入 Brain 的默认混合）、
  `ActiveCameraId`、`CameraIds`、`CameraActivated` 实例事件。互斥激活：仅活动机位 Priority=100，其余 0。
- 收敛重复相机：初始化时与每次 `SceneManager.sceneLoaded` 后禁用非托管 `Camera` 及其 `AudioListener`。
- 错误码：`ERR-R5-001` 主相机预制体缺失；`ERR-R5-002` orbit 意图被拒绝/相机不可用。

## 3. W6 数据与资产（`App/Managers/Data`、`App/Managers/Assets`）

- `GlobalDataMgr`（实现 `ITextDataService`）：`ReadText(key)` / `ReadText(key, callback)`。
  所有平台统一走 `UnityWebRequest`（WebGL 无同步 File、无线程）；key 相对 `Application.streamingAssetsPath`
  （兼容 `Assets/`、`Assets/StreamingAssets/` 前缀，拒绝 `..`）；按 key 缓存成功文本；
  同 key 并发请求合并为一次读取；`Cancel(key)` / `CancelAll()`；`ReleaseCache` / `ClearCache`。
  错误码：`ERR-R6-001` 非法 key，`ERR-R6-002` 读取失败，`ERR-R6-003` 已取消。
  `ITextFetcher` 可注入假实现供测试。
- `GlobalAssetsMgr`（实现 `IAssetService`）：`LoadAsset<T>(key, cb, progress)`、`Instantiate(...)`、
  `TryGetLoaded<T>`、`Release(key)`、`ReleaseInstance(key, instance)`。句柄按 key 登记；同 key 并发加载
  合并；进度回调；失败显式回执。错误码：`ERR-R6-101` 空 key，`ERR-R6-102` 加载失败/返回空，
  `ERR-R6-103` 同 key 类型冲突。底层 `Addressables.LoadAssetAsync` / `InstantiateAsync` /
  `Release` / `ReleaseInstance`，初始化在 `OnInitRoutine` 调用 `Addressables.InitializeAsync(false)`。
  `IAssetBackend` 可注入假实现供测试。
- 机器人可视化预制体地址由 `RobotAddressResolver` 从模型 key 推导：`Robots/<Model>/...` → `robots/<model小写>`
  （如 `Robots/IRB1200/irb1200_5_90.json` → `robots/irb1200`）。

## 4. W7 仿真拆分（`App/Controllers`、`App/Managers/Simulation`、`App/Presentation`、`App/Scenarios`）

- `GlobalSimulationMgr : GlobalManagerBase`：组合 `SimulationHost`（1/240 s 固定步、MaxSubSteps=8、
  MaxRealDelta=0.1 s、相位顺序与遥测语义不变），在自身 `Update` 中唯一一次调用
  `Host.Tick(Time.unscaledDeltaTime)`，再 `Gateway.Pump()`；`BootConfig.StartClockOnReady` 时在
  `AppState` 变为 `Ready` 后的第一帧启动时钟（`Clock.Start()`）。
- 纯 C# Controllers（显式构造注入）：
  - `RobotStartupController`：经 `ITextDataService` 异步读模型 JSON → `RobotInstanceFactory.CreateFromJson`
    → 注册 + 启动遥测。
  - `ScenarioController`：异步读 `Scenarios/<id>/scenario.json` → `ScenarioConfigLoader.LoadFromJson(json, baseDir)`
    → `ApplyConfig`（先释放旧工况 P-07，创建/初始化/启动新工况并挂到调度器 P-06），
    事件 `ScenarioLoaded` / `ScenarioLoadFailed`。`RequestScenarioLoad(id)` 供桥层 `scenario.load` 使用。
    编辑器/单机下相对路径以 `Assets/Scenarios/<id>` 为基准（可读 Programs），WebGL 仍以 StreamingAssets 为基准
    —— WebGL 同步读 program 文件是既有缺口 #142，本轮未修。
  - `SimulationStartupController`：编排 机器人 → 经 AA 读可视化 prefab → `IRobotPresenter` → 初始工况。
  - `Presentation/RobotPresentation` + `RobotView`：实例化 prefab、注册碰撞代理、绑定视图（LateUpdate 用 RenderAlpha）。
- `SimulationBootstrap` 已删除；`SimulationHost` 等仍在 `App/Bootstrap`（命名空间不变，测试兼容）。
- `App/Gateway/SimulationGateway`：连接桥与仿真（显式注入 `BridgeBehaviour`），安装 `robot.limits` 提供者，
  在 `boot.ready` 与 `scenario.loaded` 后按契约补发 `robot.limits`，并承载 `Pump()`（快照 ≥ 50 ms）。
- 错误码：`ERR-R7-001` 空模型 key；`ERR-R7-101` 工况切换进行中；`ERR-R7-102` 空工况 id；
  `ERR-R7-103` 空配置；`ERR-R7-201` 机器人启动未完成；`ERR-R7-202` 模型 key 无法映射地址；
  `ERR-R7-203` 无可视化 prefab；`ERR-R7-204` 可视化装配失败；`ERR-R7-205` 初始工况加载失败；
  `ERR-R7-301` 缺 BootConfig；`ERR-R7-302` 缺 Data/Assets 注入；`ERR-R7-303` 启动未完成；`ERR-R7-304` 未注入桥。

## 5. W8 桥去 Update（`Assets/Scripts/Bridge`、`App/Gateway`）

- `BridgeBehaviour` **无 `Update` / `FixedUpdate` / `LateUpdate`**；`OnBridgeMessage` 仍是唯一入站入口。
- `BridgeEmitter` 新增实例事件 `PendingScheduled` 与 `SecondsUntilNextDue()`；首个连续量立即发出，窗口内
  合并，`BridgeBehaviour` 由该事件启动协程，用 `WaitForSecondsRealtime` 等到最早到期时刻后 `FlushDue()`，
  空闲即退出（无逐帧轮询）。`EmitImmediate` / 非合并类型（事实、告警、回执、握手）始终立即发送，
  因此 `Time.timeScale = 0` 暂停时也不丢事件。
- 命令必带 `id`（缺失按 malformed 丢弃计数）且 `BridgeHub` 必回 `command.result`；`SetTransport` 之后
  适配器通过 `Hub.Emitter` 动态取当前 emitter，回执与事实仍可达。
- 契约未改：`contracts/bridge.json` 与生成物保持原样，`node Tools/verify-contract.mjs` 通过。

## 6. 已知不修缺口

- #142（`scenario.load` 在 WebGL 的同步 program 读取）与 #155（`focus.object` / `interact.pick` /
  `waypoint.*` / `step.jump` ack-only）按计划不在本轮修复。

## 7. W12 旧入口清理说明

- 删除 `Assets/Scripts/Unity/AsyncTextLoader.cs`（无引用）：运行时文本读取统一经 `GlobalDataMgr`（`UnityWebRequest` 异步）。
- 删除 `ScenarioConfigLoader.Load(string path)` 同步读盘重载：运行时只保留 `LoadFromJson(json, baseDirectory)`，由 `ScenarioController` 经 `GlobalDataMgr` 异步取文本后调用；编辑器工具用 `Assets/Editor/ScenarioConfigFile.cs`，EditMode 测试用 `ScenarioTestSupport.LoadScenarioFile(path)`（两者都只是对 `LoadFromJson` 的测试/编辑器侧文件读取便捷封装，不进入运行时/WebGL 路径）。
- 删除旧 `SampleScene.scene`（原 `SimulationBootstrap` 入口场景）及其 `.meta`、`EditorBuildSettings` 条目与构建器的禁用分支；`RobotPreview.scene` 保留为机型预览资产（不在构建列表）。
- `GameObject.Find("Bridge")` 在运行时已无调用（仅注释中说明禁止）；编辑器 `FactoryBuilder` 内的 `GameObject.Find` 是场景装配工具，不参与运行时接线。
