# robo-cli（M12 内核 CLI + 本地控制通道）

无头 .NET 8 控制台程序。规则真源见根目录 `AGENTS.md`，模块设计见 `docs/03-模块设计/M12-CLI控制通道.md`。

## 构建与运行

```powershell
dotnet build cli                                             # 0 错误 0 警告
dotnet run --project cli -- doctor
dotnet run --project cli -- model validate Assets/Robots/IRB1200/irb1200_5_90.json
# 真实工况（与界面同一份 scenario.json / 程序 / 调度 / 守卫 / 动力学 / 遥测）
dotnet run --project cli -- sim run --scenario PickAndPlace --out out/pick.csv --json
dotnet run --project cli -- sim run --scenario Palletizing --duration 300 --out out/pallet.csv
# 指定机型与程序回放（无场景对象）
dotnet run --project cli -- sim run --model Assets/Robots/IRB1200/irb1200_5_90.json --program Assets/Scenarios/PickAndPlace/Programs/pick_and_place.roboprogram --duration 60 --out out/replay.csv
# 兼容旧合成轨迹模式（不启用碰撞）
dotnet run --project cli -- sim run --model Assets/Robots/IRB1200/irb1200_5_90.json --duration 0.1 --out $env:TEMP\sim.csv
```

`sim run --scenario <id|path>`：`id` 解析到 `Assets/Scenarios/<id>/scenario.json`；`--duration` 是最大仿真秒数上限（只用于截断，超时返回 exit 3 + `ERR-M12-027`）；`--out` 缺省写 `out/<scenarioId>_sim.csv`。
`sim run --model ... --program ...`：通用程序回放（`ProgramReplay` 场景，不加载任何场景对象）。

## 项目布局（为何共享项目在子目录）

| 文件 | 作用 |
| --- | --- |
| `cli/RoboSim.Cli.csproj` | 可执行文件 `robo-cli` |
| `cli/Core/RoboSim.Core.csproj` | 把仓库根 `Core/**` 编译成 `RoboSim.Core.dll`（只读引用源码，排除 `Editor/`）；Unity 经本地 UPM 包 `com.robosim.core`（`file:../Core`）编译同一份源码 |
| `cli/Telemetry/RoboSim.Telemetry.csproj` | 把 `Assets/Scripts/Telemetry/**` 编译成 `RoboSim.Telemetry.dll` |
| `cli/WorldAbstractions` `cli/World` `cli/RobotAbstractions` `cli/Robot` `cli/AppScenarios` `cli/AppKernel` | 编译 `Assets/Scripts` 中 `noEngineReferences: true` 的同一份源码（无复制），提供无头 `SimulationHost`、工况与纯 CPU 碰撞后端（#128） |
| `cli/Simulation/HeadlessSimulationRunner.cs` | 无头工况/程序回放装配：1/240 s 定步、相位顺序、ProgramPlayer/SafetyGuard、遥测采样与 CSV 导出 |

共享项目**必须**放在子目录：

1. `dotnet build cli` 需要一个目录内只有单一项目文件，否则报 MSB1050「包含多个项目」；
2. 多个项目共用 `cli/obj` 会互相覆盖 `project.assets.json`。

Unity 端各共享 asmdef 均为 `noEngineReferences: true`、零引擎程序集引用，因此纯 .NET 目标可直接编译；
`Newtonsoft.Json 13.0.3` 与 Unity 项目同一版本。

## 算法复用状态（issue #75 决策 = 选项 B；#128/#99 补齐无头内核）

| 能力 | 实现 | 复用 |
| --- | --- | --- |
| 机型加载 / V-01..V-12 | `RoboSim.Robot.Model.RobotModelLoader` | 是 |
| 正逆运动学 / 奇异性 / 限位 | `RoboSim.Robot.Kinematics.AnalyticKinematicsSolver` | 是 |
| 逆动力学（RNEA） | `RoboSim.Robot.Dynamics.InverseDynamicsSolver` | 是 |
| 轨迹规划 / 解码 / 播放 | `MotionPlanner` / `ProgramPlayer` / `SafetyGuard` | 是 |
| 工况与场景对象 | `ScenarioFactory` / `ScenarioSceneObjectRegistrar` | 是 |
| 碰撞查询（场景模式） | `RoboSim.World.Collision.CpuCollisionWorld`（纯数学 CPU，double） | 是（与引擎同一契约/同一 `*.colliders.json` 几何） |
| CSV 导出（30 列） | `RoboSim.Telemetry.Implementation.CsvExporter` | 是 |

`sim run --scenario` 的定步推进使用 `SimConstants.DeltaTime = 1/240 s`（AR-01/AR-02），采样除数 4、
`robot_id`/`cycle_time`/`cycle_id`/`flags` 来自真实工况与实例状态，CSV 头 `degraded=none`。
同参数两次运行逐字节一致；与引擎同工况按 #120 容差口径比对：

```powershell
node Tools/compare-csv.mjs Temp/engine-pick.csv Temp/cli-pick.csv   # |Δ| ≤ 1e-9，标识/时间/帧列逐位相同
node Tools/test-cli.mjs                                             # CLI 集成门禁（22 项）
```

## 已知限制

- **旧 `--model` 合成轨迹模式不启用碰撞查询**：该兼容模式只跑内置关节正弦，CSV 头写
  `degraded=collision_query_disabled`；真实工况请用 `--scenario`（CPU 碰撞后端，`degraded=none`）。
- **脚本工况中的被操纵工件整周期保持配对豁免**：机型配置的机器人没有夹爪/工具偏移，抓取/释放点位下
  腕部连杆会与工件碰撞体必然重叠，因此 `PickAndPlace` / `Palletizing` 对搬运对象保持
  `SetPairIgnored`（与 M05“有意接触豁免”一致）；静态台面/夹具/托盘仍参与碰撞。
- `sim replay` / `report` 本期未实现（exit 1 + `not_implemented`）。
- Prefab 与配置一致性（ERR-M1-007）需要 Unity 资产，CLI 不校验。
- WebGL 不支持控制通道（FR-M12-07），帮助信息明示。

## `model validate` 与上一版自建校验的行为差异

上一版是 System.Text.Json 的最小重实现；现在改为调用引擎同一个 `RobotModelLoader`，因此：

| 项 | 上一版（自建） | 现在（RobotModelLoader） |
| --- | --- | --- |
| 报错数量 | 逐项收集全部 finding | **首次失败即返回**（一条 error） |
| `links` 数量 | 6 允许（告警），7 允许 | **必须 7**（base + 6），否则 ERR-M1-005 |
| 网格文件缺失 | 仅告警 | **error ERR-M1-006**（`resourceRoot/base.fbx` 必须存在） |
| `tool` 块缺失 | error | 容错为 `Flange` + 单位变换 |
| `rated_torque_nm` | 原样读 JSON | 由 `JointDescriptor.RatedTorque` 回填，缺失为 null |
| 展示字段（manufacturer / variant / repeatability_mm / visual.*） | 参与校验 | 仅用于展示，不参与校验 |

`model inspect --ndjson` 的字段与列不变；`ratedTorqueNm` 在配置提供该字段时输出真实数值。
