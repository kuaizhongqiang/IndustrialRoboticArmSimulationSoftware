# robo-cli（M12 内核 CLI + 本地控制通道）

无头 .NET 8 控制台程序。规则真源见根目录 `AGENTS.md`，模块设计见 `docs/03-模块设计/M12-CLI控制通道.md`。

## 构建与运行

```powershell
dotnet build cli                                             # 0 错误 0 警告
dotnet run --project cli -- doctor
dotnet run --project cli -- model validate Assets/Robots/IRB1200/irb1200_5_90.json
dotnet run --project cli -- sim run --model Assets/Robots/IRB1200/irb1200_5_90.json --duration 0.1 --out $env:TEMP\sim.csv
```

## 项目布局（为何共享项目在子目录）

| 文件 | 作用 |
| --- | --- |
| `cli/RoboSim.Cli.csproj` | 可执行文件 `robo-cli` |
| `cli/Core/RoboSim.Core.csproj` | 把仓库根 `Core/**` 编译成 `RoboSim.Core.dll`（只读引用源码，排除 `Editor/`）；Unity 经本地 UPM 包 `com.robosim.core`（`file:../Core`）编译同一份源码 |
| `cli/Telemetry/RoboSim.Telemetry.csproj` | 把 `Assets/Scripts/Telemetry/**` 编译成 `RoboSim.Telemetry.dll` |

两个共享项目**必须**放在子目录：

1. `dotnet build cli` 需要一个目录内只有单一项目文件，否则报 MSB1050「包含多个项目」；
2. 多个项目共用 `cli/obj` 会互相覆盖 `project.assets.json`。

Unity 端两个 asmdef 均为 `noEngineReferences: true`、零引擎程序集引用，因此纯 .NET 目标可直接编译；
`Newtonsoft.Json 13.0.3` 与 Unity 项目同一版本。

## 算法复用状态（issue #75 决策 = 选项 B）

| 能力 | 实现 | 复用 |
| --- | --- | --- |
| 机型加载 / V-01..V-12 | `RoboSim.Robot.Model.RobotModelLoader` | 是 |
| 正逆运动学 / 奇异性 / 限位 | `RoboSim.Robot.Kinematics.AnalyticKinematicsSolver` | 是 |
| 逆动力学（RNEA） | `RoboSim.Robot.Dynamics.InverseDynamicsSolver` | 是 |
| CSV 导出（30 列） | `RoboSim.Telemetry.Implementation.CsvExporter` | 是 |
| 碰撞查询 | — | 否（本期未启用，见下） |

`sim run` 的定步推进使用 `SimConstants.DeltaTime = 1/240 s`（AR-01/AR-02），轨迹为内置关节正弦
（振幅 2°，不超过各轴行程 1/4；频率 0.25 Hz），同参数两次运行的 CSV 逐字节一致。

## 已知限制

- **碰撞查询未启用**：CLI 只能用 Core 解析几何，引擎用 Unity Collider，结论可能不同（M12 §2 rule 4）。
  `doctor` 与 `sim run` 均显式声明，CSV 头注释写 `degraded=collision_query_disabled`。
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
