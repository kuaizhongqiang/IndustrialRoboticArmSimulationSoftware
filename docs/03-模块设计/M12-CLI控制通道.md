# M12 CLI 控制通道

> 文档编号：DOC-MOD-012
> 版本：v0.1
> 状态：草稿
> 最后更新：2026-12-08
> 所属层：L2 接入层
> 需求：[FR-M12-01 ～ FR-M12-07](../01-需求/需求规格说明.md)
> 上游：[总体架构设计](../02-架构/总体架构设计.md)、[M11 桥接与契约](M11-桥接与契约.md)

---

## 1. 定位

CLI 有两个模式，共用一套词表与错误码，但**面向不同问题**：

| 模式 | 面向 | 是否需要引擎 | 典型用途 |
| --- | --- | --- | --- |
| **内核 CLI**（无头） | CI / 批处理 / 教师批改 | 不需要 | 校验机型配置、跑完一次工况、导出 CSV、生成报告 |
| **控制通道** | 开发 / 调试 / 自动化验收 | 需要（Editor 或 Standalone） | 观测运行态、下发命令、断言事件 |

**为什么内核 CLI 必须存在**：WebGL 目标下，浏览器里的仿真无法被 CI 直接驱动。若"批改作业 / 回归比对"只能靠人点页面，确定性验证就无法自动化。内核 CLI 直接引用 `Robo.Core`，在 .NET 进程内跑同一套算法（AD-09）。

**不做什么**：不做 WebGL 下的控制通道（浏览器无法监听本地端口）、不做远程网络（仅 `127.0.0.1`）、不做编辑器资产操作（那是另一条工具链）。

---

## 2. 内核 CLI

```
robo-cli model validate <path>              # 机型配置校验（V-01..V-12）
robo-cli model inspect <path>               # 打印 DH、限位、质量、惯量摘要
robo-cli program validate <path>            # 程序文件校验（点位越限、类型）
robo-cli sim run --scenario <id|path> [--duration <max-s>] [--out <csv>] [--json|--ndjson]
                                            # 真实工况：scenario.json（model/程序/循环）+ CPU 碰撞 + 守卫/动力学/遥测
robo-cli sim run --model <path> --program <path> [--duration <max-s>] [--out <csv>]
                                            # 通用程序回放（ProgramReplay，无场景对象）
robo-cli sim run --model <path> [--duration <s>] [--out <csv>]
                                            # 兼容旧合成轨迹模式（内置关节正弦，不启用碰撞）
robo-cli sim replay <csv-or-json>           # 复现一次历史运行
robo-cli report <run-dir>                   # 生成周期/误差/峰值力矩报告
robo-cli doctor                             # 环境自检（.NET 版本、Core 版本、数据目录、碰撞后端）
```

**实现约束**：

1. 只引用**无引擎依赖**的内核程序集（`Core/`、`Telemetry`、`World`、`Robot` 及 `App/Scenarios`、`App/Bootstrap` 纯 C# 片段的包装项目 `cli/*/*.csproj`，直接编译 `Assets/Scripts` 同一份源码、不复制），**不引用 `UnityEngine`**；若某能力只在引擎里，应先下沉到无引擎程序集，而不是在 CLI 里重写。
2. 时间推进用与引擎相同的 `SimulationClock`/`SimulationScheduler`/`SimulationHost`（同一份代码），`Δt = 1/240 s`，相位顺序 运动→FK→碰撞→动力学→遥测→事件。
3. 输出与界面导出共用同一 `CsvExporter`、同一 `InvariantCulture`、同一列顺序（FR-M12-03）。一致性按两层口径判定（见 `docs/05-工程/测试与验收策略.md` §5.3.1）：同一构建与平台上**逐字节一致**；跨运行时（CLI .NET 8 vs 引擎 Mono/IL2CPP/WebGL）时间/帧/id 列逐位相同、数值列绝对容差 `|Δ| ≤ 1e-9`，用 `node Tools/compare-csv.mjs <expected.csv> <actual.csv>` 比对（退出码 0/1）。

   说明：本条原写"逐位一致（FR-M12-06）"，编号与措辞均误——FR-M12-06 是命令幂等，导出一致性为 FR-M12-03。阶段 C（P-25/#120）起明确跨运行时不做逐字节承诺，改为上述两层口径。
4. 无头模式不启用渲染相关模块；`--scenario`/`--program` 启用 `RoboSim.World.Collision.CpuCollisionWorld`（不依赖 `Physics.Overlap*`），与引擎共用同一套 `CollisionShape`/`RobotColliderDescriptor` 描述与 `<model>.colliders.json` 几何。`doctor` 报告 `collisionQuery.enabled=true` 与后端类型；仅兼容的 `--model` 合成模式声明 `degraded=collision_query_disabled`。
5. 场景模式的无头装配由 `cli/Simulation/HeadlessSimulationRunner.cs` 完成：`CpuCollisionWorld` + `RobotColliderGeometryLoader` + `ScenarioSceneObjectRegistrar` + `SimulationHost` + `ProgramPlayer/SafetyGuard` + `TelemetryRecorder`，并与引擎端 `GlobalSimulationMgr` 使用同一 `ScenarioMetrics`（cycle_time/cycle_id）口径。无头全速循环由 `RoboSim.App.Bootstrap.SimulationRunner.RunUntil(host, until, stepBudget)` 以 1× 固定步直接驱动同一 `SimulationHost.Tick`（与逐帧运行同 `FrameIndex` 逐字节一致，阶段 D #126）。`Tools/test-cli.mjs` 是 CLI 集成门禁（三工况 + 程序回放 + 确定性 + 错误码）。

**两后端为何能一致**：引擎侧 `CollisionWorld`（Unity Physics，float）与 CPU 侧 `CpuCollisionWorld`（解析几何，double）消费同一描述符与导出的碰撞 JSON；`CollisionBackendParityTests` 在真实机型随机姿态与 3×3 形状对上断言接触判定一致、最大穿透深度差 ≤ 1e-3 m；同工况导出按 #120 容差口径比对（`PickAndPlace` / `Welding` 已实测通过）。CPU 后端用于无头/WebGL 可切换路径，不依赖 `Physics.SyncTransforms`。


---

## 3. 控制通道拓扑

```
外部 CLI / 脚本 / CI ──HTTP(127.0.0.1)──► 控制服务（Node 或 .NET，二者其一）
                                            ▲   ├─ 命令队列（FIFO，全序 seq）
                                            │   ├─ 结果环 / 事件环（有界）
                                            │   └─ 状态快照表（按 instanceId）
                                轮询/上报   │
                                            ▼
                                  Unity（Editor / Standalone 客户端）
```

- **服务端是权威**：持有队列、结果、事件、实例表；外部与引擎都只跟它说话。
- **引擎是客户端**：定时拉命令（默认 500 ms）、状态变化即上报、5 s 心跳；**不监听端口**。
- 服务端由引擎拉起（Standalone）或人工启动（Editor）。
- 端口默认 `8766`，`--port auto` 在 `8766..8799` 内顺延。
- `port.json`（含 `port`、`token`、`pid`、`protocol`）写在用户本地状态目录，引擎与 CLI 都从这里读，**不读 Assets**。
- 同工程第二个编辑器接入 → 返回 `duplicate_editor` 并拒绝，遵守单实例约定。

---

## 4. 端点与命令表

### 4.1 HTTP 端点

| 方法 | 路径 | 用途 |
| --- | --- | --- |
| GET | `/health` | 就绪检查，回 `{ok, pid, protocol, clientId}` |
| POST | `/v1/instance` | 引擎注册实例 |
| GET | `/v1/instances` | 实例表 |
| POST | `/v1/state` | 引擎上报快照 |
| GET | `/v1/state?instance=` | 读最近快照 |
| POST | `/v1/command` | 外部入队命令，回 `{id, seq}` |
| GET | `/v1/commands?since=N` | 引擎拉命令（NDJSON） |
| POST | `/v1/result` | 引擎回传结果 |
| GET | `/v1/results?since=N` | 读结果（NDJSON） |
| POST | `/v1/event` | 引擎上报事件 |
| GET | `/v1/events?since=N` | 读事件（NDJSON） |
| GET | `/v1/stat` | 运行统计 |

- **NDJSON**：`Content-Type: application/x-ndjson`，每行一条完整 JSON；半截响应只消费到最后一个 `\n`。
- **游标**：响应头 `X-Cursor: N`；`since` 无状态，每个客户端自带游标。
- **鉴权**：头 `X-Cli-Token`，启动时随机生成；仅监听 `127.0.0.1`，并校验 `Host`/`Origin`。
- **环上限** 2000 条；`since` 早于环首时回 `X-Overflow: 1`，客户端据此判定"事件可能已漏"。

### 4.2 命令表（复用 M11 词表）

| type | 参数 | 说明 |
| --- | --- | --- |
| `state.query` | `{}` | 未进 Play/未加载时回 `not_ready` |
| `sim.resume` / `sim.pause` | `{}` | 命令 |
| `sim.step` | `{count}` | 命令 |
| `sim.reset` | `{keepProgram?}` | 命令 |
| `scenario.load` | `{scenarioId}` | 命令 |
| `step.jump` | `{process, step}` | 0 基；越界拒绝，不钳制 |
| `log.query` | `{since, level}` | 查询，回 `log.entries` |

---

## 5. 退出码与输出

| 退出码 | 含义 |
| --- | --- |
| 0 | 成功 |
| 1 | 未分类错误（含未捕获异常） |
| 2 | 参数错误（缺参、未知子命令、非法值） |
| 3 | 校验失败（模型/程序不合法，或断言不通过） |
| 4 | 不可达（服务未启动、引擎不在运行态） |

**输出格式**：

- 默认人类可读（表格 + 颜色，管道输出时自动关闭颜色）。
- `--ndjson` 每条一行 JSON，供脚本消费；进度与日志走 `stderr`，结果走 `stdout`。

```json
{"event":"run.start","scenario":"pick-and-place","model":"irb1200-5-09","seed":0}
{"event":"run.done","cycleTimeS":8.42,"samples":2018,"csv":"out/telemetry_1.csv"}
```

**幂等**：同一 `id` 重复入队返回缓存结果（窗口 300 s），不二次执行。

---

## 6. 平台限制

| 平台 | 内核 CLI | 控制通道 |
| --- | --- | --- |
| 浏览器（WebGL） | 不适用（无进程） | **不支持**，帮助信息与文档必须明示（FR-M12-07） |
| Windows Standalone | 可用 | 可用（随包附带启动器，自动读 `port.json`） |
| Editor（Play） | 可用 | 可用（服务由人/Agent 启动） |

**禁止**：在 WebGL 构建里塞入"看起来能用"的控制通道入口；不可用时必须显式说明，而不是点了没反应。

---

## 7. 未决事项

| 编号 | 事项 | 当前倾向 |
| --- | --- | --- |
| U-01 | 控制服务用 Node 还是 .NET 实现 | .NET（与 Core 同栈，少一套运行时依赖） |
| U-02 | 内核 CLI 是否需要批量清单（一次跑多个工况） | 需要，`sim run --matrix <file>` |
| U-03 | 报告格式（HTML / Markdown / JSON） | JSON + Markdown 双出 |

---

## 变更记录

| 版本 | 日期 | 变更内容 | 作者 |
| --- | --- | --- | --- |
| v0.1 | 2026-12-08 | 初版：内核 CLI + 控制通道双模式、端点、退出码与平台限制 | — |
