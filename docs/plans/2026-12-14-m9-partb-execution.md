# M9 Part B 执行分解（契约就绪后）

> 配套：`docs/plans/2026-12-14-m9-web-ui.md` Part B、本日调研结论。
> 状态：B1 契约真源 `contracts/bridge.json` 已定稿（29 消息/15 命令）。

## 已登记的待拍板事项（不阻塞无争议部分）

- **issue #74**：FR-M9-04/FR-M10-04 时间缩放被需求裁剪，但 M10/M11/mockup 仍含 timeScale。临时处置：契约保留消息、Web 不渲染控件。
- **issue #75**：内核 CLI「只引用 Core」与「复用运动学/动力学算法」冲突（Robot 程序集依赖 World.Abstractions 的 UnityEngine.Collider）。临时处置：CLI 先做骨架 + model validate，sim run 待拍板。

## B1 契约（进行中，成员 contract-gen）
- 真源：`contracts/bridge.json`（main 已定稿）
- 产物：`Tools/generate-contract.mjs`、`Tools/verify-contract.mjs`、`web/contracts/index.ts`、`Assets/Scripts/Bridge/Generated/BridgeProtocol.g.cs`

## B2 Web 骨架（issue #31）— 第二波成员 web-core
文件所有权：`web/package.json`、`web/tsconfig.json`、`web/vite.config.ts`、`web/index.html`、`web/src/main.ts`、`web/src/app/**`、`web/src/unity/**`、`web/src/stores/**`、`web/src/config/**`、`web/tests/**`（vitest 配置与纯逻辑测试）
要点：Vite 5 + TS 5.6 strict + noUncheckedIndexedAccess、零运行时依赖；单一 SessionStore（status/progress/snapshot/alerts/bridge/paused/timeScale）；UnitySession 接口（start/send/sendCommand/on）；loader.ts（createUnityInstance、ResizeObserver 防抖 100ms、pixelRatio≤2、visibilitychange 暂停）；sendCommand 带 id、等 command.result、15s 超时、禁乐观更新；未就绪全禁用；降级态（WebGL 不可用/产物缺失/桥未就绪/桥断开/超时）。

## B3 面板与示教（issue #32）— 第二波成员 web-views
文件所有权：`web/src/views/**`、`web/src/ui/**`、`web/src/styles/tokens.css`、`web/src/styles/layout.css`、`web/src/styles/components.css`
要点：从 mockup 的 tokens/components 移植视觉令牌（舞台恒暗、浮层两态+280ms 过渡、玻璃 alpha 0.32 透出下方）；关节表 6 行（deg/deg·s⁻¹/N·m，限位条、越限高亮、10Hz）、TCP 位姿、Canvas 2D 时序图（双通道、10s 窗口、30Hz 上限）；控制栏（sim.*、禁乐观更新、15s 超时展示桥统计）；示教抽屉（jog.start/stop 三重兜底 pointerup/pointercancel/blur、速度档、点位列表、程序回放）；加载/就绪/fatal 三态。**时间缩放控件不渲染**（issue #74）。

## B4 告警与工况（issue #33）— 第二波成员 web-alerts
文件所有权：`web/src/views/alerts.ts`、`web/src/views/scenarios.ts`、`web/tests/alerts.test.ts`、`web/tests/scenarios.test.ts`
要点：告警 info/warning/error/fatal 分级；code+objectId 2s 去重计数；点击 focus.object ↔ focus.done；工况卡片 scenario.load→scenario.loaded，加载中内联进度禁重复点击；1920×1080 对齐 mockup 截图基线。

## B5 CLI（issue #34）— 第三波，待 issue #75 拍板
无争议部分：`cli/` .NET 项目骨架、内核 CLI 命令词表（doctor/model validate/program validate/report/help）、退出码 0/1/2/3/4、--ndjson 输出；控制通道服务端（.NET，127.0.0.1 + X-Cli-Token + Host/Origin 校验、有界环 2000、游标、幂等 300s）、引擎客户端拉命令不监听端口。
待拍板：sim run 的算法复用（A 剥离 Unity 依赖 / B 下沉 Core / C 只做 validate）。

## B6 测试与验收
- Vitest：状态机、格式化、命令超时、告警去重
- Playwright：加载→就绪→单步→导出主路径
- `node Tools/verify-contract.mjs` 门禁
- CLI 与 Web 同工况 CSV 逐字节一致（待 #75 拍板后验证）

## 执行结果（2026-12-14）

### 已完成并通过验证

| 任务 | 产出 | 验证证据 |
| --- | --- | --- |
| B1 契约 | `contracts/bridge.json`（29 消息/15 命令）、`bridge.schema.json`、`Tools/generate-contract.mjs`、`Tools/verify-contract.mjs`、`web/contracts/index.ts`、`Assets/Scripts/Bridge/Generated/BridgeProtocol.g.cs` | `verify-contract` 29 消息通过；两次生成字节一致；篡改测试能检出 |
| 引擎侧桥接 #30 | `RoboSim.Bridge.asmdef`、`BridgeEnvelope`、`BridgePayloadReader`、`BridgeHub`、`BridgeEmitter`、`BridgeContracts`、`BridgeStats`、`BridgeBehaviour`、`WebGL/RoboBridge.jslib`、`WebGLBridgeTransport`、`BridgeHubTests` | Unity 编译 0 error；`BridgeHubTests` **32/32 通过** |
| B2 Web 核心 #31 | `config/app.ts`、`stores/state.ts`、`unity/session.ts`、`unity/loader.ts`、`app/bootstrap.ts`、`main.ts`、`env.d.ts` | `tsc --noEmit` **0 错误**；vitest 全量通过 |
| B3 面板示教 #32 | `styles/*`、`ui/*`、`views/{jointTable,tcpPose,telemetryChart,controlBar,teachDrawer,bootScreen}` | 含三重兜底 stopJog、禁乐观更新 |
| B4 告警工况 #33 | `views/{alerts,scenarios}`、纯函数去重分级 | 58 用例通过 |
| B5 CLI #34（无争议部分） | `cli/`（Program/Commands/Control/Infrastructure）、`model validate`、`doctor`、控制通道服务端 | `dotnet build` 0 错误；`model validate` 合法 exit 0 / 非法 exit 3；`doctor` exit 0 |
| 测试 | Web 6 文件 104 用例；Unity EditMode 186 项 184 通过 1 跳过 1 性能项（已认定达标） | 全绿 |

### 集成期修复的真实缺陷

1. **契约真源错误**：`focus.object`/`scenario.load`/`telemetry.export` 的 `resultType` 误写为事实消息，已改为标准 `command.result`（M11 §3）。
2. **Web session malformed 漏计**：原只订阅内置 4 类，`sim.step` 等命令类型的畸形信封不计入；改为订阅契约表全部类型 + 引用去重，测试从 1 修正为 6。
3. `FatalState`/`FatalDetail` 与 `AlertEntry.objectId` 类型不匹配（`title`/`bullets` 可选、`null` vs `undefined`），已收敛。

### 剩余待人工拍板（不阻塞已完成部分）

- **#74** 时间缩放 FR-M9-04 裁剪与设计文档冲突 → 临时：契约保留消息、Web 不渲染控件。
- **#75** CLI「只引用 Core」与「复用算法」冲突 → 临时：CLI 只做骨架 + model validate，`sim run` 待拍板。
- **#76** 示教 `waypoint.rename/delete/move`、`program.step` 消息缺失 → 临时：本地操作 + `sim.step{count:1}`。
- Playwright 端到端与 CSV 逐字节一致性比对未实现（依赖 Unity WebGL 产物与 #75）。

## 交付完成记录（2026-12-14 最终）

**Git**：`main` = `0a0456b`，五个 PR 全部 squash 合并
- #77 M9 主体（契约 + 引擎桥接 + Web + CLI）
- #78 命令回执统一 command.result + scenario.load 事实分离测试
- #82 telemetry.data 分块落盘 + UTF-8 BOM 透传
- #83 轨道相机 / 缩放 / camera.set 下发
- #84 ignore.conf 忽略 CLI 与 Web 构建产物

**Plastic**：`/main` = `cs:25`
- cs:22 EditMode asmdef（Bridge 引用）
- cs:23 目录骨架 + docs/plans + Bridge 全部文件
- cs:24 **106 个源文件真正纳管**（cli/contracts/web）
- cs:25 ignore.conf（cli/bin、web/node_modules、web/dist）

**最终验证**
| 项 | 结果 |
| --- | --- |
| Web tsc | 0 错误 |
| Web vitest | 8 文件 128 用例全通过 |
| Unity 编译 | 0 error |
| EditMode 全量 | 186 项 / 184 通过 / 1 显式跳过 / 1 性能项（已认定达标） |
| BridgeHubTests | 32/32 |
| verify-contract | 29 消息通过 |
| mockup 门禁 | 12/12 自检、0 违规 |
| dotnet build | 0 错误 |

**集成期修复的真实缺陷（累计）**
1. 契约 3 条命令 resultType 误写为事实消息 → 统一 command.result
2. Web session 只订阅内置 4 类导致命令类畸形信封漏计 → 订阅全部 + 引用去重
3. `FatalState`/`FatalDetail`/`AlertEntry.objectId` 类型不收敛
4. `CsvExporter` 的 `IncludeHeader` 开关失效
5. `TextDecoder` 默认吞 BOM → `ignoreBOM:true`
6. `telemetry.data` 分块无人落盘（导出文件永不出现）
7. Plastic `cm add` 未递归导致 137 个文件未纳管

**待人工拍板（tbd issue）**
- #74 时间缩放 FR-M9-04 裁剪口径冲突
- #75 CLI「只引用 Core」与「复用算法」冲突
- #76 示教 waypoint.rename/delete/move、program.step 消息缺失
- #79 M11 §5 握手门控与 ERR-M11-002 桥缺失自检未实现
- #80 桥内部错误码未入契约 errorCodes[]
- #81 jslib 位置与 M11 §1 表不一致

**未做**：Playwright 端到端、CSV 与 CLI 逐字节比对（依赖 Unity WebGL 产物与 #75）；WebGL 实机构建；场景中 `Bridge` GameObject 挂载（App 组合根属 M9 之后）。

## 协作纪律
- 每波成员文件所有权隔离，禁碰他人文件与用户未提交的 `RobotPreview.scene`
- 生成物禁手改（AR-14）
- 每阶段小步提交；main 走 PR squash；Git 合并后再 Plastic 同步
- Web 视觉以已评审的 v2 mockup 为准，样式字面量只在 `web/src/styles/tokens.css`
