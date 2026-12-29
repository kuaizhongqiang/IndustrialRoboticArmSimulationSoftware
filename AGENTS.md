# AGENTS.md — 唯一真源手册

> **本文件是所有 AI agent（含 Codely CLI、Claude Code、Cursor、Copilot、Gemini CLI、Cline、Windsurf 等）在本仓库工作的唯一规则来源。**
> 任何其他 agent 手册文件只能是**指向本文件的指针**，不得复制、改写或另立规则。
> 与其他文档冲突时：**本文件 > `docs/` 设计文档 > 代码注释 > 其他任何人写的说明**。

| 项 | 值 |
| --- | --- |
| 项目 | 工业机械臂仿真软件（Industrial Robotic Arm Simulation） |
| 阶段 | 一阶段：单臂 6 轴 + 刚体动力学仿真；多臂预留 |
| 引擎 | Tuanjie 1.10.4（Unity API 兼容 2022.3.62t16） |
| 渲染 | URP 14.2.0-t1（引擎只渲染三维画面，**不含业务 UI**） |
| 界面 | Web 前端：Vite 5 + TypeScript 5.6，**零运行时依赖**（无 React/Vue） |
| 平台 | 浏览器 WebGL 2.0 为主；Electron 桌面外壳次之（复用同一份 `web/dist`） |
| CLI | 内核 CLI（复用仓库根 `Core/` 的 `RoboSim.Core` 无头仿真）+ 本地控制通道（Editor / Standalone） |
| 引擎外壳 | `0_Setup` → `1_MainContent` 两场景；`Setup` 启动链 + `GlobalXxxMgr` 全局管理器 + 纯 C# `Controllers`；Cinemachine 2.10.7；Addressables（local，不做热更） |
| 版本库 | Git，主分支 `main` |
| 手册版本 | v1.5（2026-12-15，阶段 R） |

---

## 1. 权威层级与手册指针规则（强制）

### 1.1 单一真源

1. 本文件是规则唯一载体。`docs/` 是**设计与需求**的唯一载体，不重复规则。
2. 其他 agent 的入口文件**只允许存在指针**，内容上限 10 行，且不得包含任何规则正文、命令清单、目录说明或架构说明。
3. 若发现某 agent 手册出现了本文件的拷贝内容（例如粘贴了「禁止 Time.deltaTime」条款），视为**违规**：删除该拷贝，替换为指针。
4. 新增规则只能写进本文件；写进别处即视为无效规则。

### 1.2 允许的指针文件与标准模板

下列文件**如果存在**，内容必须逐字等价于模板（可调整标题，不得增删条目）：

`CLAUDE.md`、`GEMINI.md`、`AGENT.md`、`.cursorrules`、`.cursor/rules/*.mdc`、`.windsurfrules`、`.clinerules`、`.github/copilot-instructions.md`、`.github/instructions/*.md`

```markdown
# <工具名> 入口（指针）

本仓库的全部规则以根目录 [AGENTS.md](./AGENTS.md) 为唯一真源。
动手前请完整阅读该文件；本文件不承载任何规则，请勿在此追加内容。
```

`.cursor/rules/*.mdc`、`.clinerules` 等非 Markdown 入口把上述两行作为正文即可。

### 1.3 私自新增规则的处理

agent 若认为需要新规则，**不要**写进自己的入口文件，而应：

1. 在回复中说明"建议新增规则 X，理由 Y"；
2. 等人工确认后由人工写入本文件。

### 1.4 全 agent 共享目录 `.agents/`

`.agents/` 是与工具无关的共享位置，任何 agent 都可读取；其中 `skills/<name>/SKILL.md` 存放**可执行的操作手册**（步骤、命令、故障排查），索引见 `.agents/README.md`。

- **授权例外**：技能允许包含操作步骤与命令，这是唯一允许"写正文"的 agent 手册形态。
- **边界**：技能只写"怎么做"，规则一律引用本文件编号（如 `AR-03`、§5.4），不得重述规则正文；冲突以本文件为准。
- 现有技能：`dual-repo-commit`（双仓库提交与 PR 门禁流程）。
- agent 入口文件（`CLAUDE.md`、`.cursorrules` 等）仍遵守 §1.2，只能是指针。

---

## 2. 项目速览

用 Unity 兼容引擎复现工业机械臂的**运动学、动力学与作业流程**，用于离线验证节拍、可达性、奇异性与关节力矩，不追求电机级/柔体级精度（保真等级 **L1 刚体动力学**）。

已明确**不做**：柔体与热效应、电机驱动级建模、多机协同、真实控制器通讯、VR / AR（含 WebXR 与头显）、**Unity 内的业务界面**（面板、图表、表单一律在 Web 前端，禁止用 UGUI / UI Toolkit 另起一套）。

用户角色：工艺/集成工程师（验证可达性与节拍）、教学与售前（演示与讲解）。

## 3. 硬性架构约束（不可协商）

违反任一条的实现会被判定为返工，不要"先实现再讨论"。

| 编号 | 约束 |
| --- | --- |
| AR-01 | 仿真时间只能来自 `ISimulationClock.SimulationTime`，且 `SimulationTime = FrameIndex × Δt`，**Δt 固定为 1/240 s**。 |
| AR-02 | 禁止用 `Time.deltaTime`、`Time.fixedDeltaTime`、`FixedUpdate` 推进仿真；渲染插值用 `RenderAlpha` 单独计算。 |
| AR-03 | 每个渲染帧最多 `MaxSubStepsAtScale(timeScale)` 个子步（基准 `MaxSubSteps = 8`，随交互倍率 `0.25–8` 线性放大，上限 64；帧预算按子步计数、不读墙钟，保持确定性），`MaxRealDelta = 0.1 s`；超限丢帧并计数（`DroppedFrames`）、不得静默累积。倍率只改变每帧步数，不改变 Δt（AR-01）。 |
| AR-04 | 核心数学（运动学、动力学、轨迹、碰撞几何）一律 `double`；仅在进入 Transform/Renderer/UI 时转 `float`。 |
| AR-05 | 运动学与动力学**自研**（解析 IK、RNEA）；Unity 物理只允许做**无状态碰撞查询**（`Overlap*` / `ComputePenetration`），禁止用刚体+关节驱动机械臂。 |
| AR-06 | 禁止使用 `MeshCollider` 做机器人连杆碰撞体；只用 Capsule / Box / Sphere。 |
| AR-07 | 跨模块通信只走 `ISimulationEventBus` 的强类型事件；禁止 `static event`、禁止模块间直接持有对方实现类。 |
| AR-08 | 分层依赖单向：L1 表现（Web）→ L2 接入（桥 / CLI）→ L3 应用 → L4 机器人实例 → L5 仿真世界 → L6 数据基础；同层只能依赖对方 `Abstractions`；L6 不得引用上层。 |
| AR-09 | 确定性：实例按 `robotId` 升序处理；子步内相位顺序固定为 运动 → FK → 碰撞 → 动力学 → 遥测 → 事件；禁止 `Parallel.For`、禁止依赖字典遍历顺序、随机数只来自带种子的 `IRandomSource`。 |
| AR-10 | 机型参数（DH、限位、质量、惯量、工具）一律来自 JSON 配置；**禁止把任何机型参数硬编码进 C#**。 |
| AR-11 | 所有对外数据单位：长度 m、角度 rad（导出边界转 mm / deg）；坐标系 Z-up 右手系，RPY 为 Z-Y-X，关节顺序 J1–J6。 |
| AR-12 | 遥测缓冲区默认 200 000 采样；溢出时**停止并告警**，不得静默丢弃。 |
| AR-13 | WebGL 约束：仿真不得依赖 `Thread` / `Task.Run` / `SharedArrayBuffer`；禁止 `System.IO` 直写（导出产出字节流，由页面 Blob 下载或 CLI 落盘）；长计算必须切分到子步。 |
| AR-14 | 桥规则：引擎与页面之间只传 JSON 信封（`v`/`type`/`id`/`payload`）；命令必带 `id` 且必回执；上行连续量 ≥50 ms 合并，禁止逐帧发送；新增/修改消息先改 `contracts/bridge.json` 再生成 C# 与 TS 类型，禁止手改生成物。桥层收发与上行刷出由事件/协程驱动：`BridgeBehaviour` 不得含 `Update`/`FixedUpdate`/`LateUpdate` 轮询，`Bridge` 对象名与 `OnBridgeMessage` 入口不变。 |
| AR-15 | UI 边界：业务界面只在 `web/`；引擎侧禁止新增 `Canvas`、`TextMeshPro`、面板脚本或任何业务文案。引擎只上报状态与接收命令。 |
| AR-16 | 引擎外壳：唯一入口 `0_Setup`（构建索引 0，built-in）→ additive 加载并激活 `1_MainContent` 后卸载 `0_Setup`。常驻 `Assets/Resources/Manager.prefab`（`ManagerRoot` + 显式顺序 `GlobalSceneMgr / GlobalCameraMgr / GlobalDataMgr / GlobalAssetsMgr / GlobalSimulationMgr` + 子对象 `Bridge`）与 `Assets/Resources/MainCamera.prefab`（Camera + AudioListener + CinemachineBrain，由 `GlobalCameraMgr` 直接 `Resources.Load` 解析）。禁止懒创建管理器、反射发现、`GameObject.Find("Bridge")` 接线；旧 `SimulationBootstrap` 已移除。每帧唯一仿真推进入口是 `GlobalSimulationMgr.Update` 中的 `Host.Tick(Time.unscaledDeltaTime)`（随后 `Gateway.Pump()`），其他代码不得直接 Tick。 |
| AR-17 | 相机与资产边界：`GlobalCameraMgr` 独占唯一常驻主相机与虚拟相机机位（稳定 id 登记、互斥激活、Cut/EaseInOut 混合）；`camera.set {yaw,pitch,distance,target}` 是真实 orbit 位置控制（Web 算意图，引擎映射到 `orbit` 虚拟相机），相机属表现层，不得回写仿真状态。Addressables 只用于重型资产/内容（local 部署，不做热更/远程内容更新），只经 `GlobalAssetsMgr` 薄门面访问；小配置 JSON 留在 StreamingAssets，只经 `GlobalDataMgr` 异步读取（`UnityWebRequest`）。除 Cinemachine 2.10.7 与 Addressables 外不新增第三方依赖；不引 DI 容器/UniTask。 |

## 4. 目录结构与文档地图

```
Core/                    # 纯 C# 内核 RoboSim.Core 源码唯一位置（UPM 本地包；Unity 与 CLI 共用；noEngineReferences）
Assets/                  # 引擎资产（.meta 必须入库）
  Scenes/                # 0_Setup.scene（启动入口，构建索引 0）、1_MainContent.scene（常驻内容，additive）、RobotPreview.scene（机型预览）
  Resources/             # Manager.prefab（ManagerRoot + 5 个 GlobalXxxMgr + 子对象 Bridge）、MainCamera.prefab、BootConfig.asset
  Settings/              # URP 管线资产
  Icons/                 # 应用图标：AppIcon.ico（7 尺寸）+ AppIcon_1024.png
  Robots/                # 机型：IRB1200/、IRB2600/（Meshes、Materials、Prefab、配置 JSON）；Common/Textures 存放共用 PBR 贴图
  Editor/                # 编辑器工具（RobotPrefabBuilder、BuildPipeline：StageRAssetsBuilder、RoboSimWebGLBuilder）
  AddressableAssetsData/ # Addressables 分组与配置（local，WebGL；不做热更）
  Shaders/               # 自研 shader（HDRPStandard 材质家族）
  Plugin/                # 第三方插件（HighlightPlus、ShinySSRR）
  Metal Cubicmap V1/     # 第三方 cubemap 贴图
  Plugins/WebGL/         # 唯一 jslib 位置（RoboBridge.jslib）
  Scripts/               # 引擎运行时代码（Core 不在其中）
                         #   App/：Bootstrap（Setup/ManagerRoot 启动链）、Framework（AppState/SingletonBase/GlobalManagerBase）、
                         #          Managers（Camera/Data/Assets/Simulation/Scenes）、Controllers（纯 C# 控制器）、Gateway、
                         #          Presentation（RobotPresentation/RobotView）、Camera（OrbitCameraModel）、Scenarios
                         #   Bridge/：信封/契约/桥 Hub/Emitter/CommandHandlers/Generated（禁止手改）
                         #   Robot/、World/、Telemetry/、Unity/（坐标映射与 Unity 碰撞适配）
  Tests/                 # Assets/Tests/EditMode（含 Refactor/）、Assets/Tests/PlayMode（生命周期/装配）
ProjectSettings/         # 工程配置（入库）
Packages/                # manifest.json / packages-lock.json（入库）
web/                     # 浏览器前端（Vite + TypeScript，零运行时依赖）
                         #   src/{app,unity,stores,views,ui,styles,config}
                         #   app/：bootstrap（装配根）、engineBoot（loading→booting→ready 映射）、sessionContext（工况/限位）、camera、stage 等
                         #   contracts/  = 由 contracts/bridge.json 生成，禁止手改
                         #   tests/：Vitest 单元测试 + webgl-main-path.cjs（真实浏览器主路径 e2e）
cli/                     # CLI：内核无头仿真 + 本地控制通道（引用 Core/ 的 RoboSim.Core）
contracts/               # bridge.json —— 桥消息唯一真源
BuildTools/WebGL/        # WebGL + Addressables 内容构建输出目录（产物不入库）
docs/                    # 设计与需求文档（入库，唯一设计真源）
.agents/                 # 全 agent 共享技能（README.md + skills/*/SKILL.md）
Tools/                   # 机型资源管线 + 门禁（verify-contract.mjs、check-links.mjs、verify-addressables-build.mjs、verify-gates.mjs、GATES.md）
AGENTS.md                # 本文件（规则唯一真源）
LICENSE                  # MIT
THIRD_PARTY_NOTICES.md   # 第三方资产与许可登记
```

`docs/` 阅读顺序（按任务选一条，不要全量通读）：

| 你的任务 | 必读 |
| --- | --- |
| 了解产品与术语 | `docs/00-概览/项目概述.md`、`术语表.md` |
| 实现某个模块 | `docs/03-模块设计/M0X-*.md` + `docs/02-架构/模块接口契约.md` |
| 改需求或加需求 | `docs/01-需求/需求规格说明.md` + `需求追溯矩阵.md` |
| 定接口/查错误码 | `docs/02-架构/模块接口契约.md` |
| 处理机型/资产 | `docs/04-物理与数据/机型建模管线.md`、`数据字典.md` |
| 建工程/写代码规范 | `docs/05-工程/工程结构与编码规范.md` |
| 阶段 R 重构决策与执行 | `docs/08-评审/2026-12-15-重构方向讨论与待答问题.md`、`docs/08-评审/2026-12-15-四参考项目CSharp架构移植评估.md`、`docs/plans/2026-12-15-refactor-execution.md` |
| 门禁与验收 | `Tools/GATES.md`、`docs/05-工程/测试与验收策略.md` |
| 排期/评估风险 | `docs/06-计划/阶段路线与里程碑.md`、`风险登记册.md` |
| 未决问题 | `docs/07-参考/参考资料与待确认事项.md` |

文档编号规则：`FR-M<n>-<nn>` 功能需求（89 条，M1–M12）、`NFR-<类别>-<nn>`（16 条，6 类：PERF/EXT/PLAT/IF/REPRO/MAINT）、`DR-<nn>`（5 条）、`ERR-<模块>-<三位>`（24 个）。**编号一经发布不得复用或重排**。

## 5. 开发与校验

### 5.1 环境

- 编辑器：Tuanjie 1.10.4（路径示例 `D:/Unity/2022.3.62t16/Editor/Tuanjie.exe`）
- 引擎侧：编译与资产导入由编辑器完成。
- 前端：Node ≥ 20；`npm run dev` / `build` / `typecheck` / `test`（Vite + Vitest）
- 契约：`node Tools/verify-contract.mjs`（C# 与 TS 生成物一致性门禁）
- 门禁：`node Tools/verify-gates.mjs`（契约 / 链接 / web typecheck·test·build / Addressables 校验 / CLI 一键，清单见 `Tools/GATES.md`）
- Addressables/WebGL 构建校验：`node Tools/verify-addressables-build.mjs`
- 真实浏览器主路径：`web/tests/webgl-main-path.cjs`（Playwright + Chromium/Edge；前置与步骤见 `Tools/GATES.md` §4）
- CLI：`dotnet run --project cli -- model validate <path>`（内核无头，不依赖编辑器）

### 5.2 修改代码/资产后的校验顺序

1. 让编辑器重新导入与编译，**读控制台错误摘要**（不是猜）。
2. 跑相关 EditMode / PlayMode 测试。
3. 行为类改动必须在 Play Mode 下用脚本读回结构化状态（`enabled` / `isVisible` / `bounds` / 力矩值等）验证，不以"看起来对"收工。
4. 改接口或数据结构：同步更新 `docs/02-架构/模块接口契约.md` / `docs/04-物理与数据/数据字典.md`。
5. 阶段门禁：EditMode 全量 + PlayMode 全量 + `node Tools/verify-gates.mjs`；Addressables / WebGL 变更后重建并跑 `node Tools/verify-addressables-build.mjs`。门禁清单与阶段验收记录见 `Tools/GATES.md`。

### 5.3 提交规范

Conventional Commits，中文正文：

```
feat(M02): 实现 6 轴解析逆解与 8 组解筛选
fix(M09): 修正子步超限时的丢帧计数
docs(arch): 补充碰撞层矩阵
chore(repo): 更新忽略规则
```

- 一个提交只做一件事；不要提交 `Library/`、`Temp/`、`Logs/`、`UserSettings/`、`.codely-cli/`。
- 提交前 `git status` 必须干净可控；`.meta` 与资产同一次提交。
- 禁止 `--no-verify` 跳过校验；禁止强推 `main`。

### 5.4 `main` 分支门禁（GitHub）

`main` 受分支保护，**任何人（含仓库所有者）都不能直接推送**，只能通过 PR 合并：

1. 保护内容：必需 PR、必需解决会话、禁止强推、禁止删除分支、规则对所有人生效（含 admin）。
2. 必需批准数 = **0**（单人项目可自行合并；契约仍强制走 PR）。
3. 标准流程：

```bash
git switch -c feat/m02-ik          # 从 main 拉分支
# ... 修改、测试 ...
git commit -m "feat(M02): 实现 6 轴解析逆解"
git push -u origin feat/m02-ik
gh pr create --fill                # 或 --title/--body 显式指定
gh pr merge --squash --delete-branch
git switch main && git pull
```

4. **不允许**用 `git push origin main`、`gh api` 绕过保护；如需紧急修改，先临时调整规则并在 PR 中说明原因，事后恢复。
5. 合并方式统一 **squash**，保持 `main` 线性历史；PR 标题即是最终提交信息，需符合 Conventional Commits。

### 5.5 双仓库同步（GitHub + Tuanjie Cloud Plastic）

同一份工作副本同时归属两个版本库，**两边都要提交**：

| 仓库 | 远端 | 分支 | 客户端 |
| --- | --- | --- | --- |
| GitHub | `origin` → github.com/kuaizhongqiang/IndustrialRoboticArmSimulationSoftware | `main`（受保护） | `git` / `gh` |
| Tuanjie Cloud | `IndustrialRoboticArmSimulationSoftware@tj_kuaiprojcet@cloud.cn` | `/main` | `cm` 11.x |

- Plastic 的忽略规则在 `ignore.conf`（**不是** `.gitignore`），新增生成目录时两处都要加。
- 提交顺序：先 Git（走 PR）→ 合并后再 `cm add` / `cm ci`，避免两边内容不一致。
- Plastic 不参与 PR 门禁，但仍禁止把 `Library/`、`Temp/`、`.codely-cli/` 纳入版本控制。
- 若两边出现冲突，**以 Git `main` 为准**，再用 `cm` 覆盖提交并注明原因。

## 6. 编码规范要点

完整版见 `docs/05-工程/工程结构与编码规范.md`，以下为不可违反的部分：

1. 命名：类型 `PascalCase`，接口 `I` 前缀，私有字段 `_camelCase`，常量 `PascalCase`；**带单位的量加单位后缀**（`maxVelocityRadPerSec`、`tcpPositionMm`）。
2. 数值类型：几何与动力学用 `double`；提供 `Double3` / `Matrix3` / `QuaternionD`；`UnityEngine.Vector3` 只出现在引擎边界。
3. 结构体默认 `readonly struct`；不可变优先；避免每帧分配（子步路径内 0 GC）。
4. 错误用 `Result<T>` / 明确异常返回，不返回 `null` 表示失败，不用 `Debug.Log` 代替错误处理。
5. 禁止魔法数字：阈值集中在 `SimConstants` / `Tolerances`，并注明来源。
6. 每个 `public` 成员写 XML 注释（`<summary>`、`<param>`、`<returns>`、单位）。
7. 日志分级与模块前缀（`[M02]`），热路径禁止字符串拼接日志。
8. 中文文案只在 Web（界面文案在各 `web/src/views/*.ts`，常量与码表在 `web/src/config/app.ts`）；引擎不承载业务文案。若调试叠层出现方块，才按 TMP 字体回退排查。
9. 新增第三方依赖必须先确认（登记到 `docs/07-参考/参考资料与待确认事项.md` 待确认事项，未答复前不得静默引入）。

## 7. 测试与验收

- 单元测试覆盖目标：M02 运动学、M04 动力学 ≥ 90%，其余 ≥ 70%。
- 命名：`方法名_场景_期望`。
- 动力学验证必须用**两连杆解析解**做基准；逆解必须做正解回代（位置误差 ≤ 1e-9 m 级）。
- 确定性验证（两层口径，见 `docs/05-工程/测试与验收策略.md` §5.3）：同平台/同构建下同输入两次运行 CSV 逐字节一致（SHA-256）；30/60/120/144 FPS 下轨迹一致；单步与连续运行结果一致。跨运行时（CLI .NET 8 vs 引擎 Mono/IL2CPP/WebGL）不承诺逐字节一致：时间/帧/id 列逐位相同，数值列按绝对容差 `|Δ| ≤ 1e-9` 比较（`node Tools/compare-csv.mjs <expected.csv> <actual.csv>`，退出码 0/1）。
- 性能门槛：单子步 ≤ 4 ms，单帧仿真 ≤ 8 ms，FK ≤ 1 μs，IK ≤ 10 μs，RNEA ≤ 20 μs。
- Web 端：Vitest 覆盖启动状态机、相机/工况/限位/导出、格式化与命令超时（`web/tests/*.test.ts`）；真实浏览器 e2e `web/tests/webgl-main-path.cjs` 覆盖"加载 → loading/booting/ready → 快照 → 相机 camera.set 回执 → 单步 → 导出"主路径（Playwright + Chromium/Edge，前置见 `Tools/GATES.md` §4）。
- 阶段门禁：EditMode 全量、PlayMode 全量、web `typecheck`/`test`/`build`、`node Tools/verify-contract.mjs`、`node Tools/check-links.mjs`、`node Tools/test-compare-csv.mjs`、`node Tools/verify-addressables-build.mjs`、CLI build/doctor；宿主侧一键 `node Tools/verify-gates.mjs`，完整清单与阶段验收记录见 `Tools/GATES.md`。
- 文档门禁：`node Tools/check-links.mjs`（相对链接 + `#anchor`，断链退出码 1）。
- 契约门禁：`Tools/verify-contract.mjs` 必须在本地与 CI 通过（C#/TS 生成物与 `contracts/bridge.json` 一致）。
- 跨端一致（FR-M12-03）：CLI 与界面共用同一 `CsvExporter`、同一列顺序与 `InvariantCulture`。同平台/同构建下逐字节一致；跨运行时按上述两层口径做容差比对（`Tools/compare-csv.mjs`），不承诺逐位一致（幂等缓存为 FR-M12-06）。
- 判定细节与验收用例见 `docs/05-工程/测试与验收策略.md`。

## 8. 明确禁止

> **TODO / TBD / 待确认事项纪律（强制）**：所有 `TODO`、`TBD`、`待确认`、`未决`、`待拍板` 事项一律登记为 GitHub issue，**不在 `docs/`、代码注释或配置中维护清单、状态、负责人或关闭记录**。文档与数据文件只保留指向 issue 的索引（如 `Q-xx` → issue 编号）；关闭以 issue 状态为准。Label 约定：`todo` = 明确要执行的任务，`tbd` = 需人工拍板/确认后才能推进；两者必居其一，新建此类 issue 时必须打标。既有 `Q-xx` 编号仅作 issue 标题前缀，不再是文档内的状态载体。

1. 编造机型参数（DH 值、限位、质量、惯量、工具重心）——缺失项不填猜测值，登记为 `tbd` issue 并按 `docs/04-物理与数据/机型建模管线.md` 校核后填入，在数据中记录 `source`。
2. 删除或重排 `docs/` 中的需求编号、错误码、章节锚点（外部文档已引用）。
3. 用 `FixedUpdate` 或 `Time.deltaTime` "凑"仿真步进。
4. 在仿真主路径使用 `float`、`Parallel.For`、LINQ 每帧查询、字典遍历决定执行顺序。
5. 用 `MeshCollider`、用刚体关节链假装机械臂动力学。
6. 提交 `Library/`、`Temp/`、`Logs/`、`.codely-cli/`、`*.csproj`、`*.sln`。
7. 未经确认更换渲染管线、界面技术栈（Web → 框架）或引擎版本。
8. 把规则写进本文件之外的任何 agent 手册。
9. 在 Unity 内新增业务 UI（`Canvas`、`TextMeshPro`、面板脚本）或把业务文案写进引擎。
10. 绕过 `contracts/bridge.json` 直接拼 JSON 字段，或手改生成物（`BridgeProtocol.g.cs`、`web/contracts/index.ts`）。
11. 在 WebGL 目标路径使用 `Thread` / `Task.Run` / `System.IO` 直写文件。
12. 提交 `BuildTools/WebGL/` 下的构建产物（`*.wasm` / `*.data` / `*.framework.js` / `*.loader.js`）。
13. 在 `BridgeBehaviour` 上用 `Update` / `FixedUpdate` / `LateUpdate` 轮询桥收发或上行刷出。
14. 在引擎外壳中懒创建或反射发现管理器、用 `GameObject.Find("Bridge")` 接线，或绕过 `GlobalCameraMgr` / `GlobalDataMgr` / `GlobalAssetsMgr` 直接操作相机、读配置、加载资产。

## 9. 自检清单（提交前逐条确认）

- [ ] 仿真时间只来自 `ISimulationClock`，无 `Time.deltaTime` / `FixedUpdate`
- [ ] 核心数学为 `double`，引擎边界才转 `float`
- [ ] 未硬编码机型参数；未编造数值
- [ ] 跨模块只经事件总线，无静态事件
- [ ] 子步执行顺序与相位顺序未被改动
- [ ] 无每帧分配、无并行归约、无依赖字典顺序
- [ ] 新增/修改的接口已同步 `docs/02-架构/模块接口契约.md`
- [ ] 测试通过；行为改动有 Play Mode 结构化证据
- [ ] 桥层无 Update 轮询；外壳经显式引用与 Resources 键装配（无 GameObject.Find / 反射 / 懒创建）
- [ ] 阶段门禁已运行并记录（EditMode、PlayMode、`node Tools/verify-gates.mjs`；AA/WebGL 变更含构建校验与浏览器 e2e）
- [ ] 提交信息符合 Conventional Commits；无生成目录入库
- [ ] 未在任何其他 agent 手册里新增规则正文
