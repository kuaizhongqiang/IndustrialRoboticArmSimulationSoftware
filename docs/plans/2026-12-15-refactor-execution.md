# 阶段 R 重构执行计划（2026-12-15）

> 类型：执行计划（`docs/plans/`，按日期归档）
> 状态：用户已逐题答复并授权开工（DOC-REV-004 v1.0），本文供承接重构的实现会话（impl）执行
> 决策依据：[重构方向讨论与待答问题](../08-评审/2026-12-15-重构方向讨论与待答问题.md)（DOC-REV-004 v1.0）、[四个参考项目的 C# 架构移植评估](../08-评审/2026-12-15-四参考项目CSharp架构移植评估.md)（DOC-REV-005 v1.0）
> GitHub：milestone **#19「阶段 R 架构重构：Unity Manager 外壳与 AA/Cinemachine 基础设施」**；重构 issue **#143–#154（R1–R12）**；另案缺口 **#142、#155**

---

## 1. 目标（完整 goal）

在一个 Web ↔ 一个 Unity 实例、当前单臂（接口保留多臂）的工业机械臂仿真项目中，完成**阶段 R 代码重构**：

1. **Unity 外壳换骨**：从 `SimulationBootstrap` 上帝入口迁到 Rehab 风格的 **`Setup` + `GlobalXxxMgr` + 纯 C# `Controllers`** 混合架构；`0_Setup` + `1_MainContent` 两场景（additive → 卸载启动场景）；`Assets/Resources/Manager.prefab`、`MainCamera.prefab` 与 `BootConfig`（ScriptableObject）到位；管理器显式创建/初始化顺序（不用懒创建、不用反射）。
2. **基础设施纳入**：`com.unity.cinemachine@2.10.7`（唯一主相机 + CinemachineBrain + 多机位体系，本轮落地 `camera.set` orbit 位置控制）与 `com.unity.addressables`（1.22.4-t1 优先，不可用则 1.22.3；**local 部署、不做热更**；重资源与内容场景走 AA；小配置 JSON 留 StreamingAssets；启动场景与最小必需资源 built-in）。
3. **内核边界加固**：纯 C# 内核 `RoboSim.Core` 源码迁至**仓库根 `Core/`**（唯一来源，不再放 `Assets/Scripts/Core/`）；Unity 与 CLI 共用同一份；收口碰撞/可达性计算对 `UnityEngine` 的依赖（纯计算留 Core/World，Unity 类型只在适配层）。
4. **桥层去 Update 轮询**：保持 `Bridge` 对象名与 `OnBridgeMessage`（WebGL jslib 依赖）；桥的收发/上行刷出改事件或协程驱动，不依赖 `BridgeBehaviour.Update`。
5. **Unity + Web 全栈同步重构**（Q3=B）：`web/` 按新契约/新边界同步调整；Web 仍零运行时依赖、业务 UI 只在 Web。
6. **保留不变量**：保持 C# 内核（不换 Rust/Python/TS 运行时）；保持 `ISimulationEventBus`（不引静态 `EventBus<T>`，不改 AR-07）；保持固定步时钟 AR-01/02/03、double 内核 AR-04、自研运动学/动力学 AR-05、分层 AR-08、确定性 AR-09、桥契约 AR-14、Web-only UI AR-15；保留多实例接口能力（一个 Web 对一个 Unity 实例）。
7. **流程**：按 Phase 1 → 2 → 3 分阶段推进；**每阶段通过门禁后停下等用户验收，再进入下一阶段**；提交走 GitHub 分支 + PR + squash 并同步 Tuanjie Cloud Plastic（AGENTS.md §5.4/§5.5）。

**完成标准**：milestone #19 的 R1–R12 全部交付并验收；全量门禁通过（EditMode、PlayMode、Web typecheck/test/build、`verify-contract.mjs`、`check-links.mjs`、Addressables catalog/构建产物校验）；旧入口清理完成；AGENTS.md 与 docs/02、docs/05 修订经用户确认生效；GitHub 与 Plastic 双端同步到一致状态。

---

## 2. 本交接前已完成

- 用户对 DOC-REV-004 的 Q1–Q20、DOC-REV-005 的 Q21–Q27 已逐题答复，结论已收敛进两份 v1.0 文档并合并 main（PR #156，squash `8db1333`；Plastic `cs:39`）。
- milestone #19 建立；重构任务 issue #143–#154（R1–R12）建立并加入 milestone；另案缺口 issue #155 建立（不加入 milestone）；既有 #142 保留为另案。
- 未开始任何代码/资产改动；当前分支 `main` 干净。

---

## 3. 工作约束与硬门槛

- **唯一规则真源 AGENTS.md**：开工先读 `AGENTS.md`。提交前读 `.agents/skills/dual-repo-commit/SKILL.md`。
- **提交**：禁止直接推 `main`；GitHub 分支 → PR → squash 合并；合并后同步 Plastic（先 Git 后 Plastic，明确路径、不提交生成物；不手写 `.meta`，用编辑器刷新/生成）。不提交 `Library/`、`Temp/`、`Logs/`、`UserSettings/`、`obj/`、`*.csproj`、`*.sln`、`.codely-cli/`、`web/dist/`、`cli/bin/` 等生成目录。
- **每阶段硬门槛**（DOC-REV-004 Q18=A）：EditMode 全量 + 新增 PlayMode 生命周期/装配用例 + Web `typecheck`/`test`/`build` + `node Tools/verify-contract.mjs` + `node Tools/check-links.mjs`；R1 完成后增加 Addressables catalog/bundles 与 WebGL 构建校验。**不得修改既有断言来变绿；未运行过的命令不能声称通过**；行为改动必须给出结构化验证证据。
- **行为/范围**：不修复既有缺口 #142（`scenario.load` 的 WebGL 同步 IO）与 #155（`focus.object` / `interact.pick` / `waypoint.*` / `step.jump` 等 ack-only 命令）；`camera.set` orbit 位置控制按 Q25 属于本轮相机基础设施落地范围，不属于 #155。若新架构自然替换旧同步路径（如旧 `LoadScenario` 被新异步入口取代），在对应 issue 说明，但不要把 #142/#155 标为已修复。
- **用户验收点**：Phase 1（W1–W4）完成 → 停下汇报等用户确认；Phase 2（W5–W8）完成 → 停下等确认；Phase 3（W9–W12）→ 最终验收。若遇到必须由人决策的问题（规格矛盾、契约变化影响用户可感知行为等），先 `ask_user_question` 报告，不要擅自改设计。
- 工作区细节：当前仓库 `F:\Project\IndustrialRoboticArmSimulationSoftware`；Tuanjie 编辑器 1.10.4（`D:\Unity\2022.3.62t16\Editor\Tuanjie.exe` 路径示例，以实际为准）；工程内已有 Unity MCP 工具可按需使用（同一时刻只开一个编辑器实例；改脚本后先看控制台）。四个参考工程（`F:\Project\Framework_1130`、`F:\Project\RehabilitationProject_TK_2027`、`F:\Project\VRFInstallationCommissioningTrainingSimulation\trunk`、`F:\Project\MechanicalDesignManufacturingAutomationVirtualMuseum\MechanicalMuseum`）**只读参考，不得修改**。

---

## 4. 执行分工

### 4.1 冻结输入（实现阶段不得修改）

- `AGENTS.md`：规则唯一真源；除 R11 按 Q19=A 起草修订稿放入 PR 并由用户确认外，不得在本轮其他工作项中改。
- `docs/08-评审/2026-12-15-重构方向讨论与待答问题.md`（DOC-REV-004 v1.0）与 `docs/08-评审/2026-12-15-四参考项目CSharp架构移植评估.md`（DOC-REV-005 v1.0）：已定稿决策，不改。
- 既有需求编号、错误码、章节锚点（`docs/01`…`docs/07`）：不得删除或重排（AGENTS §8.2）。
- 现有公共契约与行为语义（本轮做架构迁移，不改语义）：`RoboSim.Core` 对外接口、`ISimulationClock`（1/240 s 固定步、MaxSubSteps=8、MaxRealDelta=0.1 s）、`ISimulationEventBus`、`SimulationHost`/`SimulationScheduler` 相位顺序、`IRobotInstanceRegistry` 多实例接口、遥测/CSV 字段、机型与工况 JSON schema、AR-01–AR-15。
- 桥协议唯一真源 `contracts/bridge.json` 及生成物 `Assets/Scripts/Bridge/Generated/BridgeProtocol.g.cs`、`web/contracts/index.ts`：**不得手改生成物**；确需变更时由 Lead 统一按 Q4=A 流程（改 `bridge.json` → 重新生成 C#/TS → `verify-contract.mjs`）执行；信封格式 `v/type/id/payload`、对象名 `Bridge`、方法名 `OnBridgeMessage` 不变。
- 依赖约束：仅新增 Cinemachine 2.10.7 与 Addressables（1.22.4-t1 或 1.22.3）；不新增其它第三方/运行时依赖；不引 DI 容器/UniTask；C# 内核仍无 Unity 依赖；Web 零运行时依赖；不换语言。
- 既有缺口不在本轮修复：#142、#155（详见 DOC-REV-004 §0.1 Q5 与 §7）。

### 4.2 工作项

| id | GitHub issue | 目标 | 写入范围（独占；例外见 4.3） | 依赖 | 验收方式 | 并行 |
| --- | --- | --- | --- | --- | --- | --- |
| W1 | #143 | 接入 Cinemachine 2.10.7 + Addressables（local，不做热更）；AA 配置/分组、WebGL 内容构建与门禁 | `Packages/`、`ProjectSettings/`、`Assets/AddressableAssetsData/`、`Tools/`、`BuildTools/`、`docs/07-参考/参考资料与待确认事项.md` | 无 | Tuanjie 编译 0 error；Editor + WebGL 的 AA catalog/bundles 经 HTTP 最小加载证据；门禁可重复 | 可（与 W2） |
| W2 | #144 | `RoboSim.Core` 源码迁至仓库根 `Core/`，Unity 与 CLI 单一来源 | `Core/`、`Assets/Scripts/Core/`（迁移后删除）、`cli/`、`.gitignore`、`ignore.conf` | 无（若需改 `Packages/` 由 W1 执行） | 仓库仅一处 Core 源码；Unity 编译 + CLI 可用；Core 相关 EditMode 通过 | 可（与 W1） |
| W3 | #145 | 收口碰撞/可达性计算对 `UnityEngine` 的依赖 | `Assets/Scripts/World/`、`Assets/Scripts/Unity/SimulationCoordinateMapper.cs` | W2 | 纯计算程序集不依赖 UnityEngine（`noEngineReferences`）；Collision/Reachability/CoordinateMapper 测试通过 | 可（W1、W2 后与 W4） |
| W4 | #146 | `0_Setup` / `1_MainContent` 场景、Setup 启动链、`Resources/Manager.prefab`、`BootConfig`、Singleton 基类、`GlobalSceneMgr` | `Assets/Scenes/`、`Assets/Scripts/App/Bootstrap/`、`Assets/Scripts/App/Framework/`、`Assets/Scripts/App/Scenes/`、`Assets/Resources/Manager.prefab` | W1、W2 | PlayMode：启动→`1_MainContent` 活动→`0_Setup` 卸载；失败路径；结构化断言；0 error | 可（与 W3） |
| W5 | #147 | `GlobalCameraMgr`：Cinemachine 主相机 + 多机位体系；落地 `camera.set` orbit 位置控制 | `Assets/Scripts/App/Managers/Camera/`、`Assets/Resources/MainCamera.prefab`、`Assets/Scripts/App/Camera/`（如需要） | W1、W4 | PlayMode：唯一 MainCamera、跨场景保留、`camera.set` 生效、机位切换 API；Tuanjie 0 error | 可（与 W6、W7） |
| W6 | #148 | `GlobalDataMgr` / `GlobalAssetsMgr`：统一异步读取（StreamingAssets JSON）+ AA 薄门面、资产分组接入 | `Assets/Scripts/App/Managers/Data/`、`Assets/Scripts/App/Managers/Assets/`、`Assets/AddressableAssetsData/AssetGroups/`、`Assets/Scripts/Robot/Model/Unity/` | W1、W4 | 异步/缓存/Release 测试；WebGL 至少一个 AA 资产 + 一个 JSON 成功；新路径无同步 File | 可（与 W5、W7） |
| W7 | #149 | 拆分 `SimulationBootstrap`：`GlobalSimulationMgr` + 纯 C# Controllers；固定步/单入口帧驱动 | `Assets/Scripts/App/Managers/Simulation/`、`Assets/Scripts/App/Controllers/`、`Assets/Scripts/App/Presentation/`、`Assets/Scripts/App/Scenarios/` | W4；与 W5、W6 接口对齐 | PlayMode 固定步/相位/生命周期/工况切换；`SimulationBootstrap` 移除；无 `GameObject.Find("Bridge")` | 可（与 W5、W6 的独立目录并行） |
| W8 | #150 | 桥层去 `Update` 轮询，改事件/协程驱动收发与刷出 | `Assets/Scripts/Bridge/`、`Assets/Scripts/App/Gateway/` | W7 | 桥层无 Update 轮询；回执/合并/暂停不丢事件；契约门禁 | 串行（依赖 W7 接口） |
| W9 | #151 | Web 全栈同步重构（Q3=B） | `web/` | W5、W6、W8 接口定稿 | Web `typecheck`/`test`/`build`；契约验证；联调主路径或说明 | 串行（与 Unity 契约耦合；可早期设计） |
| W10 | #152 | 验收网与门禁：PlayMode 生命周期/装配测试 + 每阶段全量检查 | `Assets/Tests/PlayMode/`、`Assets/Tests/EditMode/Refactor/`、`.github/`（各工作项自己的测试文件随其工作项提交；W10 负责收口 harness/清单） | 随 W4–W9 推进；最终收口串行 | 新测试真实运行通过；每阶段验收报告 | 串行/随阶段 |
| W11 | #153 | 文档与规则同步：AGENTS.md / docs/02-架构 / docs/05-工程 / docs/README.md（先起草，PR 经用户确认） | `AGENTS.md`、`docs/02-架构/`、`docs/05-工程/`、`docs/README.md` | 随实现；W1–W4 后起草，最终按实际接口复核 | `check-links` 通过；PR 标注待用户确认项；经确认后合并 | 可（写域与实现互斥；内容依赖实现定稿） |
| W12 | #154 | 清理旧入口并做全量回归收尾 | 旧入口残留（由 Lead 在开工时写明）：旧 `SampleScene.scene` 等旧场景、旧脚本、过时引用 | W1–W11 全部完成并验收 | 全量门禁通过；旧入口清单完成；双仓库同步 | 串行（最后） |

> **关于并行写入的说明**：只有 4.3 判定为可并行的组合允许同时写；其它工作项（W8–W12 等）必须按依赖串行。若某工作项需要修改其「写入范围」之外的文件（如 `Assets/Resources/Manager.prefab`、`contracts/`、`Packages/`、共享测试 harness 等），**先向 Lead 报告**，由 Lead 决定串行安排或统一修改，不得并行写入。
>
> **`Manager.prefab` 的最终接线**：W4 只建立骨架与 `Assets/Resources/Manager.prefab` 初始实例；W5–W7 完成后，由 Lead（或 W12 收口）统一把各 Global Manager 的引用补齐到 `Manager.prefab`，避免并行写同一预制体。

### 4.3 并行安全判定

- **可并行组 A：W1 ∥ W2** — 写入范围互斥（W1：`Packages/ProjectSettings/AA/Tools/BuildTools`；W2：`Core/cli/.gitignore/ignore.conf`）；共享契约已冻结（版本/分层/Core 程序集名）；验收可机械判定。约束：W2 若需改 `Packages/`，必须先交给 W1 或等 W1 完成后串行处理。
- **可并行组 B：W3 ∥ W4**（W1、W2 验收后）— 写入范围互斥（W3：`World/`、`SimulationCoordinateMapper.cs`；W4：`Scenes/`、`App/Bootstrap/`、`App/Framework/`、`App/Scenes/`、`Resources/Manager.prefab`）；共享契约已冻结；验收机械。
- **可并行组 C：W5 ∥ W6 ∥ W7**（W4 验收后）— 各自子目录互斥；不改 `Assets/Resources/Manager.prefab`（最终接线由 Lead 统一补）；不改 `contracts/` 或生成物；共享契约已冻结（接口以 R4 骨架与 DOC-REV 为准）；验收可机械判定。如某工作项需要改公共文件，先向 Lead 报告，交由 Lead 串行处理。
- **必须串行**：W8 依赖 W7；W9 依赖 W5/W6/W8 的接口定稿；W10 最终收口依赖各实现；W11 随实现但最终复核；W12 在所有工作项完成后。W11 可提前起草，但不得与其它工作项并行提交同一文件。
- 建议并行路数：**2–3 路**（Lead 兼集成与契约协调；同一时刻最多 3 个写入成员）。并行只在上述已判定的组合内进行，计划外不得并发写。

### 4.4 阶段与用户验收点

| 阶段 | 工作项 | 结束条件 |
| --- | --- | --- |
| Phase 1 基础 | W1、W2、W3、W4 | 以上验收均过，提交阶段报告（证据 + 未验证项），**等用户确认后**进入 Phase 2 |
| Phase 2 服务归位 | W5、W6、W7、W8 | 以上验收均过，提交阶段报告，**等用户确认后**进入 Phase 3 |
| Phase 3 Web/验收/文档/收尾 | W9、W10、W11、W12 | 全量门禁通过、文档经用户确认、旧入口清理完成，用户最终验收 |

> 每个阶段在 GitHub PR/issue 中汇报证据（命令、退出码、测试摘要、未验证项）；不要越过阶段边界。用户验收前不要合并下一阶段的代码。

---

## 5. 开工前必读与参考位置

- `AGENTS.md`（唯一规则真源）；`.agents/skills/dual-repo-commit/SKILL.md`（提交与双仓库流程）。
- DOC-REV-004 v1.0 §0.1（决议摘要）、§7（milestone/issue 跟踪）。
- DOC-REV-005 v1.0 §4.2（AA/CM 接入要点）、§5（目标形态）、§6（Q21–Q27 决议）。
- GitHub milestone #19 与 issue #143–#154；另案 #142、#155。
- 参考工程可读位置（只读）：Rehab `F:\Project\RehabilitationProject_TK_2027\Assets\Scripts`、`Assets\Resources\{Manager,MainCamera}.prefab`、`docs\design\06-camera.md`、`docs\architecture.md`；VRF `F:\Project\VRFInstallationCommissioningTrainingSimulation\trunk\Assets\Scripts\Managers\GlobalControllerMgr.cs`、`Assets\Resources\Manager.prefab`（被 `0_Setup.scene` 引用）；Framework_1130 `Assets\Framework\Docs\architecture.md`（骨架态，仅参考思想）。
- 当前仓库的既有事实：`Assets/Scripts/App/Bootstrap/SimulationBootstrap.cs`、`Assets/Scripts/Bridge/BridgeBehaviour.cs`、`Assets/Scripts/App/SimulationBridgeAdapter.cs`、`Assets/Scripts/App/Bootstrap/SimulationHost.cs`、`Assets/Scripts/Core/*`、`Assets/Tests/EditMode/*`、`web/src/app/camera.ts`、`web/src/app/bootstrap.ts`、`Packages/manifest.json`。

---

## 变更记录

| 版本 | 日期 | 变更内容 | 作者 |
| --- | --- | --- | --- |
| v0.1 | 2026-12-15 | 初版：依据 DOC-REV-004/005 v1.0 与用户答复，给出阶段 R 完整目标、工作项 W1–W12、执行分工、并行判定与阶段验收点 | AI 协作 |
