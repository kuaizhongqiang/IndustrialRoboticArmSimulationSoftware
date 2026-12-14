# MS0 依赖验证记录（Q-16 / Q-06）

> 文档编号：DOC-REF-MS0-DEPS
> 状态：已验证（2026-12-11）
> 关联：MS0 issue #11、[参考资料与待确认事项](参考资料与待确认事项.md) Q-16

---

## 1. Newtonsoft.Json（Q-16）

| 项 | 结果 |
| --- | --- |
| 直接声明 | `Packages/manifest.json` 当前**无** `com.unity.nuget.newtonsoft-json` |
| 实际解析 | `Library/PackageCache/com.unity.nuget.newtonsoft-json@3.2.1` 已存在；`packages-lock.json` 记录为 MCP 包传递依赖 3.0.2 |
| 编译探针 | `Assets/Tests/EditMode/NewtonsoftAvailabilityProbe.cs` 使用 `JsonConvert.SerializeObject` / `DeserializeObject`。首次仅靠传递依赖时 `RoboSim.Tests.EditMode` 报 **CS0246**（asmdef 未引用该程序集）；显式声明后消除 |
| 修正 | `Packages/manifest.json` 新增直接依赖 `com.unity.nuget.newtonsoft-json: 3.2.1`；`RoboSim.Tests.EditMode.asmdef` 的 `precompiledReferences` 加入 `Newtonsoft.Json.dll`（该 UPM 包只带 DLL、无 asmdef，故不能写进 `references`）。包版本由 lock 的 3.0.2 对齐到缓存实际 3.2.1 |
| 结论 | **可用**，但必须显式声明依赖与 asmdef 的 precompiledReferences；不可依赖 MCP 包的传递依赖。清空控制台强制重编译后 0 错误 |

## 2. 输入包（Q-06）

| 项 | 结果 |
| --- | --- |
| `com.unity.inputsystem` | `manifest.json` 与包缓存均**不存在** |
| 替代 | 项目使用 Tuanjie 自带旧版 Input（`cn.tuanjie.codely.bridge` 提供接入）；`docs/05-工程/工程结构与编码规范.md` 未硬依赖 InputSystem |
| 结论 | **未安装 InputSystem，MS0 不需要它**。若后续 M10 需要新输入系统，需单独走依赖引入流程并更新 `AGENTS.md` 第 9 节。此项保留 Q-06 待确认，不在 MS0 阻断。 |

**后续更新（2026-12-14，Q-06 关闭）**：已按用户决定引入新输入系统，上表为 MS0 当时的历史实测，不作废。

| 项 | 现状 |
| --- | --- |
| 直接声明 | `Packages/manifest.json` 含 `com.unity.inputsystem: 1.14.4-t1`（depth 0，直接依赖）；`packages-lock.json` 同步 |
| 后端设置 | `ProjectSettings.asset` 的 `activeInputHandler: 2`（Both，新旧并行） |
| 代码影响 | **零改动**：`Assets/Scripts/**` 无 `Input.GetKey/GetAxis/GetMouseButton` 调用，也无 `UnityEngine.InputSystem` 调用。按 AR-15 业务界面已移出引擎，M10 的相机与快捷键在 Web 侧用原生 `pointer`/`keyboard` 事件实现（M10 §11.3） |
| 第三方插件 | `Assets/Plugin/HighlightPlus/Runtime/Scripts/InputProxy.cs` 自带 `#if ENABLE_INPUT_SYSTEM` 分支，切换后自动走新 API，无需干预 |
| 编译 | 切换后 `refresh_unity` + `read_console(error)` = 0 条 |
| 结论 | Q-06 关闭。保留 `Both` 是为了不破坏任何仍用旧 Input 的第三方资源；若后续确认无旧 API 依赖，可收窄为 `Input System Package (New)` |

## 3. 测试框架

- `com.unity.test-framework 1.1.33` 已安装。
- `RoboSim.Tests.EditMode.asmdef` 已生成 `Library/ScriptAssemblies/RoboSim.Tests.EditMode.dll`，编译通过。
- EditMode 实际运行结果未在本会话中读取（MCP 测试工具需重连激活），须人工在 Test Runner 执行确认。

---

## 变更记录

| 版本 | 日期 | 变更内容 |
| --- | --- | --- |
| v0.1 | 2026-12-11 | 记录 Newtonsoft 可用性实测与 InputSystem 缺失结论 |
| v0.2 | 2026-12-14 | 补 Q-06 后续更新：InputSystem 1.14.4-t1 已引入（activeInputHandler=Both），代码零改动，编译 0 error；Q-06 关闭 |
