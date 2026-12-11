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

## 3. 测试框架

- `com.unity.test-framework 1.1.33` 已安装。
- `RoboSim.Tests.EditMode.asmdef` 已生成 `Library/ScriptAssemblies/RoboSim.Tests.EditMode.dll`，编译通过。
- EditMode 实际运行结果未在本会话中读取（MCP 测试工具需重连激活），须人工在 Test Runner 执行确认。

---

## 变更记录

| 版本 | 日期 | 变更内容 |
| --- | --- | --- |
| v0.1 | 2026-12-11 | 记录 Newtonsoft 可用性实测与 InputSystem 缺失结论 |
