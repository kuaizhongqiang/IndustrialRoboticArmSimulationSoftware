# tbd 待决事项汇总（等你填写决定）

> 生成：2026-12-14　依据：GitHub open + `tbd` 标签共 21 项
> 用法：在每个「**你的决定**」后写 `A` / `B` / `C`，或直接一句话。填完告诉我，我按你的决定改契约/文档/代码并关闭对应 issue。

---

## A 组｜本轮 M9/M11 直接相关（建议优先定，影响契约与代码）

### A1 · #74 时间缩放（FR-M9-04 裁剪 vs 设计文档）

**现状**：`需求规格说明.md:290` 明确本期裁剪 FR-M9-04（时间缩放，FR-M10-04 控件随之裁剪）。但 `M10 §6`、`M11 §3` 消息表、mockup 控制栏仍有 `sim.timeScale`。当前实现：契约保留消息、Web 不渲染控件。

**选项**
- **A**：按需求裁剪 → 删 M10 §6/§11 的 timeScale 描述、M11 消息表该行标「本期裁剪」，契约保留消息但注明未启用
- **B**：保留功能 → 回写需求规格说明的裁剪清单（FR 状态变更）

**建议 A**：需求文档是权威，且 UI 已不渲染，删文档描述成本最低、无需改代码。

**你的决定**：
按照需求文档来
---

### A2 · #75 内核 CLI「只引用 Core」与「复用算法」的架构冲突

**现状**：M12 要求 CLI 只引用 `Robo.Core` 且复用引擎同一套运动学/动力学。但 `RoboSim.Robot` 引用 `World.Abstractions`，后者 `ICollisionWorld.cs:28` / `CollisionTypes.cs:83` 用了 `UnityEngine.Collider`，纯 .NET 进程无法引用。现 CLI 只做了 `model validate` 自建最小校验，`sim run` 未实现。

**选项**
- **A**：把 `Collider` 依赖从 `World.Abstractions` 剥到引擎层（`RoboSim.World`），让 `World.Abstractions`/`Robot` 变纯 C#；CLI 引用 Robot，并把 M12「只引用 Robo.Core」改述为「只引用无 Unity 依赖的程序集」
- **B**：把纯算法与 `RobotModelLoader` 下沉进 `Robo.Core`（满足文档字面，但改动已完成的 M2–M4）
- **C**：CLI 永远只做 validate/inspect，`sim run` 不实现

**建议 A**：改动面最小（2 个文件挪类型 + asmdef 调引用），能真正复用算法；M12 措辞放宽一句即可，不必重构核心层。B 风险大、收益低。

**你的决定**：
按照文档来 选B
---

### A3 · #76 示教 `waypoint.rename/delete/move`、`program.step` 消息缺失

**现状**：M10 §7 要求点位重命名/删除/上下移、程序单步；但 M11 §3 与 `bridge.json` 只有 `waypoint.record/list`、`program.play/pause/stop`。当前实现：点位编辑是**前端本地状态**（刷新即失），程序单步复用 `sim.step{count:1}`。

**选项**
- **A**：补 4 条消息（`waypoint.rename/delete/move` + `program.step`），同批改契约+生成+引擎实现
- **B**：补 3 条 `waypoint.*`（持久化必需），`program.step` 继续复用 `sim.step`（语义近似可接受）
- **C**：维持现状（本地状态），接受刷新丢失

**建议 B**：点位编辑不持久化是真实缺陷（学员白做），必须补；程序单步用 `sim.step` 语义够用且省一条消息。C 不可接受。

**你的决定**：
选A
---

### A4 · #79 M11 §5 两条降级策略未实现（握手门控、ERR-M11-002）

**现状**：`BridgeHub.Receive` 只做信封校验，无会话状态 → 握手前发命令会被正常执行（M11 §5 要求丢弃计数）；`ERR-M11-002` 桥缺失无 Fatal 自检（仅 `console.warn` + 计数）。

**选项**
- **A**：本轮补 —— Hub 加 opt-in `EnforceHandshake`（**默认 false**，不影响 26 个公开 API 与 32 条用例）+ `MarkHandshakeComplete()`，握手前命令回 `command.result{ok:false, code:bridge.handshake_required}`；`BridgeBehaviour` 在 `#if UNITY_WEBGL && !UNITY_EDITOR` 下检 `transport.IsAttached`，缺失时 `Debug.LogError` ERR-M11-002 一次。约 30 行 + 3 用例
- **B**：登记延后，把 M11 §5 两行改成「当前阶段不实现」

**建议 A**：成本小、opt-in 零回归，且能补上「一边有码无用（ERR-M11-002）、一边有用码无档」的两处不一致。

**你的决定**：
选A
---

### A5 · #80 桥内部错误码（`bridge.no_handler` / `bridge.handler_exception` / `bridge.empty_type`）

**现状**：`BridgeHub.cs:16/19/137` 会回这三个 code，但都不在 `contracts/bridge.json` 的 `errorCodes[]`。页面若按登记码映射文案，会显示「未知错误」。

**选项**
- **A**：契约 `errorCodes[]` 补 `bridge.no_handler`、`bridge.handler_exception`（`bridge.empty_type` 并入 `ERR-M11-001`，因被 TryParse 前置拦截、无实际触发面），M11 §3 补语义
- **B**：明确「桥内部码不进契约」，页面统一按 `ok=false` + 通用文案

**建议 A**：页面要按 code 映射就必须可枚举；只补 2 个、跑一次 `verify-contract` 即可。

**你的决定**：
A
---

### A6 · #81 jslib 位置与 M11 §1 表不一致

**现状**：M11 §1 表写 `Assets/Plugins/WebGL/*.jslib`，实际在 `Assets/Scripts/Bridge/WebGL/RoboBridge.jslib`（全项目唯一一份）。Unity 2019+ 对 Assets 下任意位置 `.jslib` 均按 WebGL 插件导入，功能正常。

**选项**
- **A**：移文件到 `Assets/Plugins/WebGL/`（换 GUID、需同批改 ignore 与文档）
- **B**：改 M11 §1 表为「`Assets/Scripts/Bridge/WebGL/*.jslib`（或 `Plugins/WebGL`）」

**建议 B**：只改文档一处，模块内聚更好；A 纯为迁就旧措辞，无功能收益。

**你的决定**：
A
---

### A7 · #86 `interact.pick` 拾取消息缺失

**现状**：M10 §4 写「点击 → `interact.pick`（归一化坐标）→ 引擎射线 → 回报对象 id」，但 `bridge.json` 29 条消息、M11 §3、生成物均无此消息。按 AR-14 前端不能先写，故拾取未实现。告警定位走 `focus.object` 已可用。

**选项**
- **A**：补 `interact.pick`（页面→引擎 command，`{xNdc, yNdc, button?}`）+ 事实 `interact.picked`（`{objectId: string|null}`，与 `focus.done` 同形态）
- **B**：本期裁剪，M10 §4 拾取行标「本期不做」

**建议 A**：拾取是「点选对象看详情/定位」的入口，缺它交互不完整；一条 command + 一条 fact 成本可控。

**你的决定**：
A
---

## B 组｜历史待确认项（多数已被实现隐式确定，建议批量关闭）

> 这批是 `docs/07-参考/参考资料与待确认事项.md` 迁移来的，多数「关闭条件」已随实现满足。**建议整体选 A：按下述结论关闭**；若某条你想保留追踪，单独标出编号。

### B1 · #50 Q-02 物理引擎与自研动力学分工

**现状**：已实现自研 RNEA（`InverseDynamicsSolver`），物理只做无状态碰撞查询（AD-02）。
**建议**：关闭——架构已定型为自研动力学，无 ArticulationBody 依赖。

**你的决定**：
可以
---

### B2 · #51 Q-03 三类工况与机型对应

**现状**：`Assets/Scenarios/*/scenario.json` 已写入：PickAndPlace→IRB1200_5_09、Welding→IRB1200_5_09、Palletizing→IRB2600_12_165，配置驱动 + `recommended_model` 作默认。
**建议**：关闭——关闭条件「工况实现时写入 scenario.json」已满足。

**你的决定**：
可以
---

### B3 · #52 Q-04 固定步长 1/240 s

**现状**：`SimConstants.StepsPerSecond = 240`，全链路（时钟、遥测、CSV）已固定使用。
**建议**：关闭——暂定值已成为稳定实现事实。

**你的决定**：
可以
---

### B4 · #53 Q-05 数值精度策略

**现状**：核心 double、边界 float，已实现并跑通。
**建议**：关闭——保持现状。

**你的决定**：
可以
---

### B5 · #54 Q-06 输入系统选择

**现状**：MS0 确认 manifest 无 `com.unity.inputsystem`，用旧输入。但按 AR-15 界面已移出引擎，M10 的相机/快捷键在 **Web 侧用原生 pointer/keyboard 事件**实现（已完成），不再依赖 Unity 输入系统。
**建议**：关闭——该问题因「界面移出引擎」而失效。

**你的决定**：
应该是用inputsystem 这个我自己来操作 因为要重启
---

### B6 · #55 Q-07 数据记录缓冲上限

**现状**：已实现 `DefaultMaxSamples = 200000`（约 48 MB）、溢出告警 `ERR-M8-002`。
**建议**：关闭——本期 20 万，长时记录（流式写文件）另案。

**你的决定**：
可以
---

### B7 · #56 Q-08 工具坐标系是否支持多工具

**现状**：单 TCP。
**建议**：关闭——本期单工具，接口预留。

**你的决定**：
可以
---

### B8 · #57 Q-09 重复定位精度用途

**现状**：仅文档记录，仿真不模拟随机误差。
**建议**：关闭——本期不模拟。

**你的决定**：
按需求文档来 如果需求文档没写就关闭掉
---

### B9 · #58 Q-10 外部控制接口协议

**现状**：本地控制通道已定型（M12：127.0.0.1 + `X-Cli-Token` + NDJSON）。外部工业协议（OPC UA / TCP 等）本期不做。
**建议**：关闭——本期不实现外部协议，契约保持最小；有集成需求时另开。

**你的决定**：
可以
---

### B10 · #59 Q-12 关节额定力矩与超载判据

**现状**：ABB 数据表未公开关节力矩曲线。M8 CSV 已记录**实际计算**力矩，M10 关节表有力矩列 + 越限高亮，但无 `rated_torque` 基准 → 越限高亮永不触发。
**选项**
- **A**：不设 `rated_torque`，力矩只展示**不判越限**；UI 的力矩越限高亮标「待基准值提供后启用」
- **B**：由额定负载最不利位形静态力矩推导参考值，并在文档标注「估算值」

**建议 A**：不编造基准值（符合 AR-10 不硬编码/编造参数）；高亮保留但标注未启用，比给一个假门槛诚实。

**你的决定**：
不行 这个数据应该要有 可以网络调研 
---

### B11 · #60 Q-13 坐标/手性映射实测确认

**现状**：架构 §6.6 推荐 `p_u=(x,z,y)`、`q_u=(-qx,-qz,-qy,qw)`，需用 MV-13/IT-11 实测确认。另注：IRB1200/2600 视觉网格 link_6 偏大 10 倍，已用碰撞网格修正。
**建议**：**保留 open**——这必须靠实际场景渲染目视确认，工具无法替代。如果你已在编辑器里确认过映射正确，告诉我即可关闭。

**你的决定**：
可以 这个实际看一下
---

### B12 · #61 Q-14 性能参考硬件配置

**现状**：NFR-PERF-01 未填具体硬件，导致 U-08「20 万行 <2 s」这类门槛缺依据（当前机器实测 2.01–2.37 s 临界）。
**建议**：填你实际使用的机器配置（CPU 核数/主频、内存、GPU、OS、IL2CPP Release），回填 NFR-PERF-01 注释并关闭。这样 U-08 与后续性能门槛都有锚点。**需要你给一个配置**。

**你的决定**（可直接写机器配置）：
按照常见的来 
---

### B13 · #62 Q-15 机型/工况资源的运行时加载方式

**现状**：FBX/Prefab 不能从 StreamingAssets 直接运行时加载；免构建需 Addressables/AssetBundle，本期不做。
**建议**：关闭——确认「零代码可接受需重新构建」。

**你的决定**：
本期直接到场景中直接运行
---

### B14 · #63 Q-17 加速度/加加速度取值依据与节拍可比性

**现状**：按 `v_max/0.25s`、`10×a_max` 估算，已写入 `source.estimated`；M7 节拍 KPI 依赖它们。
**建议**：关闭——只需在 M7 文档声明「节拍为估算值，不可与真机直接比较」，并用手册 36 m/s² 做量级校核（我会一并补）。

**你的决定**：
可以
---

## 汇总表（填写后我据此执行）

| # | 主题 | 我的建议 | 你的决定 |
| --- | --- | --- | --- |
| 74 | 时间缩放裁剪 | A 按需求裁剪 | |
| 75 | CLI 架构冲突 | A 剥离 Collider 依赖 | |
| 76 | 示教消息缺失 | B 补 3 条 waypoint | |
| 79 | 握手门控/ERR-M11-002 | A 本轮补（opt-in） | |
| 80 | 桥内部错误码 | A 补 2 个进契约 | |
| 81 | jslib 位置 | B 改文档 | |
| 86 | interact.pick | A 补消息 | |
| 50 | 物理引擎分工 | 关闭 | |
| 51 | 工况-机型对应 | 关闭 | |
| 52 | 固定步长 | 关闭 | |
| 53 | 数值精度 | 关闭 | |
| 54 | 输入系统 | 关闭 | |
| 55 | 缓冲上限 | 关闭 | |
| 56 | 多工具 | 关闭 | |
| 57 | 定位精度 | 关闭 | |
| 58 | 外部协议 | 关闭 | |
| 59 | 额定力矩 | A 不设基准 | |
| 60 | 坐标映射实测 | **保留 open**（需实测） | |
| 61 | 性能参考硬件 | **需要你给配置** | |
| 62 | 资源运行时加载 | 关闭 | |
| 63 | 加速度估算 | 关闭（补声明） | |
