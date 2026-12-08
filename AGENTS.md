# AGENTS.md — 唯一真源手册

> **本文件是所有 AI agent（含 Codely CLI、Claude Code、Cursor、Copilot、Gemini CLI、Cline、Windsurf 等）在本仓库工作的唯一规则来源。**
> 任何其他 agent 手册文件只能是**指向本文件的指针**，不得复制、改写或另立规则。
> 与其他文档冲突时：**本文件 > `docs/` 设计文档 > 代码注释 > 其他任何人写的说明**。

| 项 | 值 |
| --- | --- |
| 项目 | 工业机械臂仿真软件（Industrial Robotic Arm Simulation） |
| 阶段 | 一阶段：单臂 6 轴 + 刚体动力学仿真；多臂预留 |
| 引擎 | Tuanjie 1.10.4（Unity API 兼容 2022.3.62t16） |
| 渲染 | URP 14.2.0-t1 / UGUI / TextMeshPro 3.0.9 |
| 平台 | Windows x64 桌面 |
| 版本库 | Git，主分支 `main` |
| 手册版本 | v1.2（2026-12-08） |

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

已明确**不做**：柔体与热效应、电机驱动级建模、多机协同、真实控制器通讯、VR。

用户角色：工艺/集成工程师（验证可达性与节拍）、教学与售前（演示与讲解）。

## 3. 硬性架构约束（不可协商）

违反任一条的实现会被判定为返工，不要"先实现再讨论"。

| 编号 | 约束 |
| --- | --- |
| AR-01 | 仿真时间只能来自 `ISimulationClock.SimulationTime`，且 `SimulationTime = FrameIndex × Δt`，**Δt 固定为 1/240 s**。 |
| AR-02 | 禁止用 `Time.deltaTime`、`Time.fixedDeltaTime`、`FixedUpdate` 推进仿真；渲染插值用 `RenderAlpha` 单独计算。 |
| AR-03 | 每个渲染帧最多 `MaxSubSteps = 8` 个子步，`MaxRealDelta = 0.1 s`；超限丢帧并记录，不得静默累积。 |
| AR-04 | 核心数学（运动学、动力学、轨迹、碰撞几何）一律 `double`；仅在进入 Transform/Renderer/UI 时转 `float`。 |
| AR-05 | 运动学与动力学**自研**（解析 IK、RNEA）；Unity 物理只允许做**无状态碰撞查询**（`Overlap*` / `ComputePenetration`），禁止用刚体+关节驱动机械臂。 |
| AR-06 | 禁止使用 `MeshCollider` 做机器人连杆碰撞体；只用 Capsule / Box / Sphere。 |
| AR-07 | 跨模块通信只走 `ISimulationEventBus` 的强类型事件；禁止 `static event`、禁止模块间直接持有对方实现类。 |
| AR-08 | 分层依赖单向：L1 应用 → L2 实例 → L3 世界 → L4 数据基础；同层只能依赖对方 `Abstractions`；L4 不得引用上层。 |
| AR-09 | 确定性：实例按 `robotId` 升序处理；子步内相位顺序固定为 运动 → FK → 碰撞 → 动力学 → 遥测 → 事件；禁止 `Parallel.For`、禁止依赖字典遍历顺序、随机数只来自带种子的 `IRandomSource`。 |
| AR-10 | 机型参数（DH、限位、质量、惯量、工具）一律来自 JSON 配置；**禁止把任何机型参数硬编码进 C#**。 |
| AR-11 | 所有对外数据单位：长度 m、角度 rad（导出边界转 mm / deg）；坐标系 Z-up 右手系，RPY 为 Z-Y-X，关节顺序 J1–J6。 |
| AR-12 | 遥测缓冲区默认 200 000 采样；溢出时**停止并告警**，不得静默丢弃。 |

## 4. 目录结构与文档地图

```
Assets/                  # 引擎资产（.meta 必须入库）
  Scenes/                # 场景
  Settings/              # URP 管线资产
  Icons/                 # 应用图标：AppIcon.ico（7 尺寸）+ AppIcon_1024.png
  Scripts/               # 计划：Core / Robot / World / Telemetry / App（尚未创建）
ProjectSettings/         # 工程配置（入库）
Packages/                # manifest.json / packages-lock.json（入库）
docs/                    # 设计与需求文档（入库，唯一设计真源）
.agents/                 # 全 agent 共享技能（README.md + skills/*/SKILL.md）
Tools/                   # 计划：urdf2config.py、blender_stl2fbx.py 等
AGENTS.md                # 本文件（规则唯一真源）
LICENSE                  # MIT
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
| 排期/评估风险 | `docs/06-计划/阶段路线与里程碑.md`、`风险登记册.md` |
| 未决问题 | `docs/07-参考/参考资料与待确认事项.md` |

文档编号规则：`FR-M<n>-<nn>` 功能需求（73 条）、`NFR-<类别>-<nn>`（16 条）、`DR-<nn>`（5 条）、`ERR-<模块>-<三位>`（24 个）。**编号一经发布不得复用或重排**。

## 5. 开发与校验

### 5.1 环境

- 编辑器：Tuanjie 1.10.4（路径示例 `D:/Unity/2022.3.62t16/Editor/Tuanjie.exe`）
- 无独立构建脚本；编译与资产导入由编辑器完成。

### 5.2 修改代码/资产后的校验顺序

1. 让编辑器重新导入与编译，**读控制台错误摘要**（不是猜）。
2. 跑相关 EditMode / PlayMode 测试。
3. 行为类改动必须在 Play Mode 下用脚本读回结构化状态（`enabled` / `isVisible` / `bounds` / 力矩值等）验证，不以"看起来对"收工。
4. 改接口或数据结构：同步更新 `docs/02-架构/模块接口契约.md` / `docs/04-物理与数据/数据字典.md`。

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
8. 中文 TMP 文本若出现方块/空白，需配置 Noto Sans SC 字体回退后再排查其他原因。
9. 新增第三方依赖必须先确认（写进本文件第 9 节待办），不得静默引入。

## 7. 测试与验收

- 单元测试覆盖目标：M02 运动学、M04 动力学 ≥ 90%，其余 ≥ 70%。
- 命名：`方法名_场景_期望`。
- 动力学验证必须用**两连杆解析解**做基准；逆解必须做正解回代（位置误差 ≤ 1e-9 m 级）。
- 确定性验证：同输入两次运行 CSV 哈希一致；30/60/120 FPS 下轨迹一致；单步与连续运行结果一致。
- 性能门槛：单子步 ≤ 4 ms，单帧仿真 ≤ 8 ms，FK ≤ 1 μs，IK ≤ 10 μs，RNEA ≤ 20 μs。
- 判定细节与验收用例见 `docs/05-工程/测试与验收策略.md`。

## 8. 明确禁止

1. 编造机型参数（DH 值、限位、质量、惯量、工具重心）——一律 `TBD`，按 `docs/04-物理与数据/机型建模管线.md` 校核后填入，并在数据中记录 `source`。
2. 删除或重排 `docs/` 中的需求编号、错误码、章节锚点（外部文档已引用）。
3. 用 `FixedUpdate` 或 `Time.deltaTime` "凑"仿真步进。
4. 在仿真主路径使用 `float`、`Parallel.For`、LINQ 每帧查询、字典遍历决定执行顺序。
5. 用 `MeshCollider`、用刚体关节链假装机械臂动力学。
6. 提交 `Library/`、`Temp/`、`Logs/`、`.codely-cli/`、`*.csproj`、`*.sln`。
7. 未经确认更换渲染管线、UI 框架（UGUI → UI Toolkit）或引擎版本。
8. 把规则写进本文件之外的任何 agent 手册。

## 9. 当前状态与下一步

**已完成**：`docs/` 全套 V0.2 文档（26 篇）、仓库初始化与首次提交、忽略规则。

**代码状态**：`Assets/Scripts/` 尚未创建，无任何业务代码。

**下一步（按 `docs/06-计划/阶段路线与里程碑.md` §2.2 WBS 顺序）**：

1. 1.1–1.5：建立 `Assets/Scripts/{Core,Robot,World,Telemetry,App}` 与 asmdef、`SimConstants` / `Tolerances` / `ErrorCodes`、`Double3` / `Matrix3` / `QuaternionD`、`ISimulationEventBus`、`SimulationClock` / `RobotInstanceRegistry`、测试框架与 `TestModels`。
2. 运动学（M02）→ 动力学（M04）→ 时钟（M09）→ 碰撞（M05）→ 轨迹（M03）→ 示教（M06）→ 遥测（M08）→ 界面（M10）→ 工况（M07）→ 模型（M01）。

**阻塞项**：无真实机型参数（全部 `TBD`）；4 层 10 模块的具体归属为推导结果，若与原始定义不符只需改 `docs/02-架构/总体架构设计.md` §2。待确认问题 Q-01～Q-10 见 `docs/07-参考/参考资料与待确认事项.md`，**在获得答复前不要替用户决定**。

## 10. 自检清单（提交前逐条确认）

- [ ] 仿真时间只来自 `ISimulationClock`，无 `Time.deltaTime` / `FixedUpdate`
- [ ] 核心数学为 `double`，引擎边界才转 `float`
- [ ] 未硬编码机型参数；未编造数值
- [ ] 跨模块只经事件总线，无静态事件
- [ ] 子步执行顺序与相位顺序未被改动
- [ ] 无每帧分配、无并行归约、无依赖字典顺序
- [ ] 新增/修改的接口已同步 `docs/02-架构/模块接口契约.md`
- [ ] 测试通过；行为改动有 Play Mode 结构化证据
- [ ] 提交信息符合 Conventional Commits；无生成目录入库
- [ ] 未在任何其他 agent 手册里新增规则正文
