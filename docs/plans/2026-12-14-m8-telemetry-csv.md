# M8 数据记录与导出 Implementation Plan

> **For Claude:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** 关闭 GitHub issue #28（实时遥测 `ILiveTelemetry`）与 #29（分块缓冲 + 确定性 CSV 导出），使 milestone MS8「数据可导出」可验收。

**Architecture:** M8 是被动数据出口（L6 数据基础层），自身只依赖 `RoboSim.Core`，不引用任何上层程序集。分三条独立通道实现：① 记录通道 `ITelemetryRecorder`（按分频写入分块缓冲，达 20 万样本停止并告警）；② 实时通道 `ILiveTelemetry`（每个子步更新，与记录开关无关，无分配读取）；③ 导出通道 `ICsvExporter`（纯字节序列化 + 可选落盘包装，UTF-8 BOM、30 列、确定性格式）。子步末尾的采集/记录调度以最小改动接入已有 `ISimulationClock.SetStepCallback`，不新增并行机制、不改变 AR-09 相位顺序。

**Tech Stack:** C# / .NET Standard 2.1（Tuanjie 1.10.4，Unity 2022.3 API 兼容）、NUnit（EditMode）、`RoboSim.*` asmdef、无新增第三方依赖。

---

## 0. 现状差距与硬边界（动手前必读）

### 0.1 代码 vs 权威契约差距（来源：探查 + `docs/02-架构/模块接口契约.md` §9）

| 项 | 代码现状 | 目标（契约 §9 / M08 设计文档） |
| --- | --- | --- |
| `TelemetrySample` | 3 字段：`long FrameIndex`、`double SimulationTime`、`double[] JointsRad` | 10 字段：`SimulationTime/FrameIndex/RobotId/Joints/JointVelocities/JointTorques`（`JointVector`）、`TcpPose`（`Pose`）、`CycleTime`、`int CycleId`、`SampleFlags` |
| `ITelemetryRecorder` | `Start()` / `Stop()` / `bool Record(in)` / `int Count` | `Start(int robotId, TelemetryOptions)` / `Stop()` / `Clear()` / `void Record(in)` / `IsRecording` / `long SampleCount` / `TelemetrySample? Latest` / `IReadOnlyList<> Buffer` / `event Action BufferFull` |
| `ILiveTelemetry` | `TelemetrySample Latest { get; }` | `bool TryGetLatest(int robotId, out TelemetrySample sample)` |
| 缓冲实现 | 无 | 分块 `TelemetrySample[4096][]`，20 万上限，`ERR-M8-002` |
| CSV 导出 | 无 | `ICsvExporter`，UTF-8 BOM，30 列，文件头，逐字节确定性 |
| `ERR-M8-001` | `ErrorCodes.cs` 缺失 | 「导出路径不可写」 |
| `SampleFlags` / `TelemetryOptions` / `ExportMetadata` / `ITelemetrySource` / `ICsvExporter` | 无 | 按契约 §9 与 M08 §4 定义 |
| 子步遥测相位 | `SimulationHost` 仅 DI 容器；生产代码零处调用 `SetStepCallback` | 每个子步末尾更新 live、按分频写记录 |
| 测试替身 | `Assets/Tests/EditMode/Scenarios/Support/ScenarioTestSupport.cs:103-117` 的 `NullTelemetry : ITelemetryRecorder` | 随接口签名更新，保持编译通过 |

**重要**：全库无 `new TelemetrySample(...)` 调用点（仅接口声明），因此字段重构安全；但必须同步更新 `NullTelemetry` 与所有 `ITelemetryRecorder` 实现，否则 EditMode asmdef 编译失败。

### 0.2 不可协商边界（来自 `AGENTS.md`）

- **AR-13**：WebGL 目标路径**禁止** `System.IO` 直写。因此 CSV 必须拆成「纯字节/Stream 序列化（全平台）」与「落盘包装（Editor/Standalone/CLI）」两层；落盘实现用条件编译排除 WebGL，WebGL 侧只产出字节交页面 Blob 下载（页面侧属 M10/M11，本期不实现）。
- **AR-11**：内部一律 m / rad（`double`），导出边界转 mm / deg；姿态 RPY 为 Z-Y-X。
- **AR-04 / AR-09**：核心数学 `double`；采样相位以记录起始步为基准，禁止依赖字典遍历顺序，`CycleId` 为 `int`。
- **AR-12**：缓冲 20 万样本，溢出**停止并告警**，不静默丢弃（`SimConstants.DefaultMaxSamples = 200000` 已存在，直接用）。
- **AR-08 / AR-10**：`RoboSim.Telemetry` 只引用 `RoboSim.Core`；机型参数、步频、重力等由调用方经 `ExportMetadata` 传入，M8 不硬编码、不查配置。
- **AR-14**：本 milestone 不新增桥消息；`telemetry.data` / `telemetry.export` 属 MS9 的 M11，见 §7「不在本期」。
- issue #28 中的「面板 10 Hz / 上限 30 Hz」「上行 ≥50 ms 合并」是**消费侧（M10/M11）**职责；本期只交付每步更新的 `ILiveTelemetry.TryGetLatest` 数据通道，不在 M8 内做限频与合并。

### 0.3 权威文件优先级

`contracts/`/`web/` 尚不存在。接口签名以 `docs/02-架构/模块接口契约.md` §9（746–798 行）为准，列定义/格式以 `docs/04-物理与数据/数据字典.md` §5（356–419 行）为准，实现细节以 `docs/03-模块设计/M08-数据记录与导出.md` 为准。冲突时按此顺序裁决，并在任务 7 同步回文档。

### 0.4 工作区与分支纪律

- 工作区 `Assets/Scenes/RobotPreview.scene` 有未提交改动，**不得触碰**。
- `main` 受保护：从 `main` 拉分支 `feat/m8-telemetry-csv`，小步提交，全部完成后走 PR（squash），**禁止直推 main**。
- 双仓库：PR 合并后再做 Plastic（`cm`）同步；本计划不含 Plastic 步骤。
- 新增 `.cs` 的 `.meta` 由 Tuanjie 编辑器导入生成；提交前确认 `.meta` 与源文件同批入库。

---

## Task 1: 统一遥测数据契约（L6 Abstractions）

**Files:**
- Modify: `Assets/Scripts/Telemetry/Abstractions/ITelemetryRecorder.cs`（重构 `TelemetrySample`、`ITelemetryRecorder`）
- Create: `Assets/Scripts/Telemetry/Abstractions/TelemetryContracts.cs`（`SampleFlags`、`TelemetryOptions`、`ExportMetadata`、`ITelemetrySource`、`ICsvExporter`）
- Create: `Assets/Scripts/Telemetry/Abstractions/ILiveTelemetry.cs`
- Modify: `Assets/Scripts/Core/Diagnostics/ErrorCodes.cs`（补 `M8ExportFailed = "ERR-M8-001"`）
- Test: `Assets/Tests/EditMode/Telemetry/TelemetryContractTests.cs`（新目录 + asmdef 引用已覆盖）

**Step 1: 写失败测试**（锁定字段/接口存在性）

```csharp
// Assets/Tests/EditMode/Telemetry/TelemetryContractTests.cs
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Telemetry.Abstractions;

namespace RoboSim.Tests.EditMode.Telemetry
{
    public sealed class TelemetryContractTests
    {
        [Test]
        public void TelemetrySample_AllContractFields_AreAccessible()
        {
            var s = new TelemetrySample(
                0.016667d, 4L, 1,
                new JointVector(1, 2, 3, 4, 5, 6),
                JointVector.Zero, JointVector.Zero,
                Pose.Identity, 0.25d, 7, SampleFlags.TorqueValid);
            Assert.That(s.CycleId, Is.EqualTo(7));
            Assert.That(s.Flags, Is.EqualTo(SampleFlags.TorqueValid));
            Assert.That(s.Joints.J1, Is.EqualTo(1d));
            Assert.That(s.TcpPose.IsFinite, Is.True);
        }

        [Test]
        public void TelemetryOptions_Defaults_MatchSpec()
        {
            var o = new TelemetryOptions();
            Assert.That(o.SampleEveryNSteps, Is.EqualTo(4));
            Assert.That(o.MaxSamples, Is.EqualTo(RoboSim.Core.SimConstants.DefaultMaxSamples));
        }
    }
}
```

**Step 2: 验证失败** — 编辑器 Console / Test Runner 显示编译错误（类型/字段不存在）。记录错误摘要。

**Step 3: 实现契约**（完整代码骨架，public 成员必须写 XML 注释）

`ITelemetryRecorder.cs` 重构为：

```csharp
public readonly struct TelemetrySample
{
    public readonly double SimulationTime;      // s
    public readonly long FrameIndex;
    public readonly int RobotId;
    public readonly JointVector Joints;          // rad
    public readonly JointVector JointVelocities; // rad/s
    public readonly JointVector JointTorques;    // N·m
    public readonly Pose TcpPose;                // m / rad
    public readonly double CycleTime;            // s，当前循环已用时
    public readonly int CycleId;
    public readonly SampleFlags Flags;

    public TelemetrySample(double simulationTime, long frameIndex, int robotId,
        JointVector joints, JointVector jointVelocities, JointVector jointTorques,
        Pose tcpPose, double cycleTime, int cycleId, SampleFlags flags) { /* 赋值 */ }
}

public interface ITelemetryRecorder
{
    void Start(int robotId, TelemetryOptions options);
    void Stop();
    void Clear();
    void Record(in TelemetrySample sample);
    bool IsRecording { get; }
    long SampleCount { get; }
    TelemetrySample? Latest { get; }
    IReadOnlyList<TelemetrySample> Buffer { get; }
    event Action BufferFull;
}
```

`TelemetryContracts.cs`：

```csharp
[Flags] public enum SampleFlags
{
    None = 0,
    TorqueValid = 1 << 0, CollisionActive = 1 << 1, NearSingularity = 1 << 2,
    Overload = 1 << 3, Aborted = 1 << 4
}

public sealed class TelemetryOptions
{
    public int SampleEveryNSteps { get; set; } = 4;
    public bool RecordTorque { get; set; } = true;
    public bool RecordTcpPose { get; set; } = true;
    public bool RecordCycleTime { get; set; } = true;
    public int MaxSamples { get; set; } = SimConstants.DefaultMaxSamples;
    public string TimeFormat { get; set; } = "F6";
    public bool IncludeHeader { get; set; } = true;
    public bool IncludeHeaderComment { get; set; } = true;   // 数据字典 §5.4
}

public readonly struct ExportMetadata
{
    public readonly string RobotModelId;
    public readonly int StepsPerSecond;
    public readonly int SampleEveryNSteps;
    public readonly string SimVersion;
    public readonly string Degraded;         // "none" 或降级项
    public readonly bool FrictionEnabled;
    public readonly Double3 Gravity;
    // 构造函数 + 全字段只读属性
}

public interface ITelemetrySource
{
    int RobotId { get; }
    TelemetrySample Capture(long frameIndex, double simulationTime, bool includeTorque);
}

public interface ICsvExporter
{
    Result<string> Export(IReadOnlyList<TelemetrySample> samples, ExportMetadata metadata,
        TelemetryOptions options, string directory, string fileNamePrefix);
}
```

`ILiveTelemetry.cs`：`bool TryGetLatest(int robotId, out TelemetrySample sample);`

`ErrorCodes.cs`：在 M8 区块补 `public const string M8ExportFailed = "ERR-M8-001";`（保留已有 `M8BufferFull`）。

**Step 4: 更新测试替身** — `ScenarioTestSupport.cs:103-117` 的 `NullTelemetry` 按新接口补齐：`Start(int, TelemetryOptions)`、`Clear()`、`IsRecording`、`SampleCount`、`Latest`、`Buffer`、`BufferFull` 事件（空实现）。

**Step 5: 验证通过** — Console 零编译错误；Test Runner 中 `TelemetryContractTests` 2/2 PASS。

**Step 6: 提交**

```bash
git add Assets/Scripts/Telemetry Assets/Scripts/Core/Diagnostics/ErrorCodes.cs Assets/Tests/EditMode/Telemetry Assets/Tests/EditMode/Scenarios/Support/ScenarioTestSupport.cs
git commit -m "feat(M08): 统一遥测数据契约并补 ERR-M8-001"
```

---

## Task 2: 分块缓冲与记录器

**Files:**
- Create: `Assets/Scripts/Telemetry/Implementation/TelemetryBuffer.cs`
- Create: `Assets/Scripts/Telemetry/Implementation/TelemetryRecorder.cs`
- Test: `Assets/Tests/EditMode/Telemetry/TelemetryRecorderTests.cs`

**Step 1: 写失败测试**（U-05/U-06/U-07）

```csharp
[Test]
public void Record_AtMaxSamples_StopsAndRaisesBufferFullOnce()
{
    var r = new TelemetryRecorder();
    int full = 0; r.BufferFull += () => full++;
    r.Start(1, new TelemetryOptions { MaxSamples = 8, SampleEveryNSteps = 1 });
    for (int i = 0; i < 10; i++) r.Record(Sample(i));
    Assert.That(r.SampleCount, Is.EqualTo(8));
    Assert.That(r.IsRecording, Is.False);
    Assert.That(full, Is.EqualTo(1));
}

[Test]
public void Clear_AfterRecord_ResetsCountAndLatest()
{
    var r = new TelemetryRecorder();
    r.Start(1, new TelemetryOptions()); r.Record(Sample(0)); r.Clear();
    Assert.That(r.SampleCount, Is.Zero);
    Assert.That(r.Latest, Is.Null);
}

[Test]
public void Record_TenThousandCalls_DoesNotAllocate()
{
    var r = new TelemetryRecorder();
    r.Start(1, new TelemetryOptions { MaxSamples = 20000, SampleEveryNSteps = 1 });
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10000; i++) r.Record(Sample(i));
    Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
}
```

**Step 2: 验证失败** — `TelemetryRecorder` 类型不存在，编译失败。

**Step 3: 实现 `TelemetryBuffer`**（M08 §4.3 原文算法）

```csharp
private const int ChunkSize = 4096;
private readonly List<TelemetrySample[]> _chunks = new List<TelemetrySample[]>();
private readonly int _maxSamples;
private int _count;

public void Add(in TelemetrySample sample)   // 达上限返回 false，不写
public TelemetrySample this[int index] => _chunks[index / ChunkSize][index % ChunkSize];
public int Count => _count;
public IReadOnlyList<TelemetrySample> AsReadOnly()  // 只包装一次，避免每次分配
```

**Step 4: 实现 `TelemetryRecorder`** — `Record` 用 `in` 参数；内部维护 `long _sampleCount`、`TelemetrySample? _latest`；满时只触发一次 `BufferFull` 并置 `IsRecording=false`；`Start` 清空旧缓冲；`Buffer` 返回缓存的只读视图。日志用注入的 `ILogSink`（可选构造参数）报 `ErrorCodes.M8BufferFull`。

**Step 5: 验证通过** — 3/3 PASS；EditMode 全量无回归。

**Step 6: 提交** — `git commit -m "feat(M08): 实现分块遥测缓冲与记录器"`

---

## Task 3: 确定性 CSV 序列化与导出

**Files:**
- Create: `Assets/Scripts/Telemetry/Implementation/CsvFormat.cs`（静态格式化：单位换算、RPY、负零归零）
- Create: `Assets/Scripts/Telemetry/Implementation/CsvExporter.cs`（实现 `ICsvExporter`）
- Modify: `Assets/Scripts/Telemetry/RoboSim.Telemetry.asmdef`（保持 `noEngineReferences: true`；确认不引入 `System.IO.File` 到 WebGL 编译路径）
- Test: `Assets/Tests/EditMode/Telemetry/CsvExporterTests.cs`

**Step 1: 写失败测试**（U-01/U-02/U-03/U-04/U-08/U-09/U-10 + D-01）

```csharp
[Test]
public void Export_1000Samples_WritesBomHeaderAnd30Columns()
{
    var path = Export(Samples(1000));
    byte[] bytes = File.ReadAllBytes(path);
    Assert.That(bytes[0], Is.EqualTo(0xEF));
    Assert.That(bytes[1], Is.EqualTo(0xBB));
    Assert.That(bytes[2], Is.EqualTo(0xBF));
    var lines = File.ReadAllLines(path);
    Assert.That(lines[3].Split(',').Length, Is.EqualTo(30));   // 3 行注释后是表头
    Assert.That(lines.Length - 4, Is.EqualTo(1000));
}

[Test]
public void Export_TwiceSameInput_IsByteIdentical()
{
    Assert.That(Export(Samples(64)), Is.EqualTo(Export(Samples(64)))); // 比对文件内容字节
}

[Test]
public void Export_UnderGermanCulture_UsesDotDecimal()
{
    var prev = CultureInfo.CurrentCulture;
    try { CultureInfo.CurrentCulture = new CultureInfo("de-DE");
          Assert.That(File.ReadAllText(Export(Samples(1))), Does.Contain("0.016667")); }
    finally { CultureInfo.CurrentCulture = prev; }
}

[Test]
public void Export_NegativeZero_RendersAsZero()
{
    var s = Sample(0); // Joints J1 = -1e-12
    Assert.That(File.ReadAllText(Export(new[] { s })), Does.Not.Contain("-0.0000"));
}
```

**Step 2: 验证失败** — 类型不存在或断言不成立，记录摘要。

**Step 3: 实现 `CsvFormat`**（关键规则，逐字落实）

- 所有数值 `ToString("F6"/"F4"/"F3", CultureInfo.InvariantCulture)`，禁科学计数法。
- 舍入：先 `Math.Round(value, digits, MidpointRounding.AwayFromZero)` 再格式化，消除 Mono/IL2CPP 与 .NET Core 的中点差异。
- 负零：`if (rounded == 0d) rounded = 0d;` 显式归零后再 `ToString`。
- `NaN`/`Inf`：非空走上一有效值（由调用方在 `Capture` 阶段处理并清 `TorqueValid`）；此处兜底输出空字符串。
- 单位：关节角/角速度 `rad → deg`（`×180/π`），TCP 位置 `m → mm`（`×1000`），姿态由 `QuaternionD.ToMatrix3()` 按 Z-Y-X 求 RPY 后转 deg（与 `ProgramSerializer.RotationToRpyDegrees` 同算法，但**在 Telemetry 程序集内重写**，禁止跨层依赖 Robot）。
- 未启用的列（如 `RecordTorque=false`）输出空字符串，**不删列**。

**Step 4: 实现 `CsvExporter`**

- 序列化目标为 `Stream`（`StreamWriter` + `new UTF8Encoding(true)` + `bufferSize: 65536`），逐行写，内存峰值 < 1 MB；提供 `ExportToBytes(...)` 返回 `byte[]`（WebGL / 页面 Blob 用）。
- `Export(...)` 落盘版本：目录不存在则创建；文件名 `$"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}"`，重名追加序号；异常返回 `Result<string>.Fail(ErrorCodes.M8ExportFailed, ex.Message)`。
- 文件头 3 行（可用 `IncludeHeaderComment` 关闭）+ 固定 30 列表头（数据字典 §5.1 原文），`\r\n` 换行。
- **WebGL 边界**：落盘实现置于 `#if !UNITY_WEBGL || UNITY_EDITOR`；WebGL 下 `Export(...)` 返回 `Result<string>.Fail(ErrorCodes.M8ExportFailed, "Use ExportToBytes on WebGL.")`，`ExportToBytes` 始终可用。

**Step 5: 验证通过** — 7 项 PASS；20 万行导出内存 < 10 MB、耗时 < 2 s（U-08）；D-01 两文件 SHA-256 相同。

**Step 6: 提交** — `git commit -m "feat(M08): 实现确定性 CSV 导出与字节流通道"`

---

## Task 4: 实时通道 LiveTelemetry

**Files:**
- Create: `Assets/Scripts/Telemetry/Implementation/LiveTelemetry.cs`
- Test: `Assets/Tests/EditMode/Telemetry/LiveTelemetryTests.cs`

**Step 1: 写测试**

```csharp
[Test]
public void TryGetLatest_AfterUpdate_ReturnsLatestWithoutAllocating()
{
    var live = new LiveTelemetry();
    Assert.That(live.TryGetLatest(1, out _), Is.False);      // 未更新返回 false
    live.Update(1, Sample(3));
    live.Update(1, Sample(9));
    Assert.That(live.TryGetLatest(1, out var s), Is.True);
    Assert.That(s.FrameIndex, Is.EqualTo(9));
    Assert.That(live.TryGetLatest(2, out _), Is.False);      // 按 robotId 隔离
}
```

**Step 2: 实现** — `Dictionary<int, TelemetrySample>` 只在**首次**写入时分配；`Update` 覆盖值类型不分配；`TryGetLatest` 不分配。不使用 `static event`（AR-07）。若需线程可见性，仅依赖主线程串行（AR-09），不加锁。

**Step 3: 验证通过 / 提交** — `git commit -m "feat(M08): 实现多机器人实时遥测通道"`

---

## Task 5: 子步遥测相位接线（最小侵入）

**Files:**
- Modify: `Assets/Scripts/App/Bootstrap/SimulationHost.cs`（暴露 `StepTelemetry` 方法或修改构造以挂接回调）
- 可能 Modify: 场景装配入口（探查确认生产 DI 装配点；当前代码库未找到显式装配，需在 Tuanjie 场景中确认 `SimulationHost` 的构造调用位置）
- 可能 Modify: `Assets/Scripts/Robot/Instance/RobotInstance.cs` + 对应 asmdef（实现 `ITelemetrySource.Capture`，若 `IRobotInstance` 已声明则直接补方法）
- Test: `Assets/Tests/EditMode/Telemetry/StepPhaseTests.cs`

**Step 1: 先读后改** — 依次读取：`docs/03-模块设计/M09-仿真核心与时钟.md` §194–225（6 相位）、`docs/02-架构/模块接口契约.md` §835–839（`ISimulationStepListener`）、M07 `ScenarioMetrics`/`CycleTimer`（`CycleTime`/`CycleId` 来源）。确认 `IRobotInstance` 是否已继承 `ITelemetrySource`；若未继承，**不要擅自改 L4 契约**，改为在 App 层提供一个 `CaptureAll` 适配器从 `RobotInstance` 公开属性组装 `TelemetrySample`。

**Step 2: 写测试**

```csharp
[Test]
public void StepTelemetry_EveryStepUpdatesLive_RecordOnlyOnSampledSteps()
{
    // 用 SimulationClock(SetStepCallback) + LiveTelemetry + TelemetryRecorder
    // SampleEveryNSteps = 4，驱动 12 步：live 最新步号 = 12，记录数 = 3
}
```

**Step 3: 实现** — 在 `SimulationHost` 增加 `InitializeStepHooks()`（或等价）：`Clock.SetStepCallback(dt => { CaptureAll → LiveTelemetry.Update(每个实例) → if (Recorder.IsRecording && ++counter % N == 0) Recorder.Capture(...) })`。严格保持 AR-09 相位：此回调位于子步末尾（动力学之后、事件派发之前）。**不**新增 `Thread`/`Task.Run`/`Parallel.For`。

**Step 4: 验证** — 测试 PASS；Play Mode 结构化证据：运行若干步后读取 `LiveTelemetry.TryGetLatest` 与 `Recorder.SampleCount` 断言，不以"看起来对"收工。

**Step 5: 提交** — `git commit -m "feat(M08): 接入子步遥测相位与采样分频"`

---

## Task 6: 测试收口与文档同步

**Files:**
- Modify: `docs/04-物理与数据/数据字典.md` §5（若实现中调整了列顺序/格式，按实现回写；未调整则不动）
- Modify: `docs/02-架构/模块接口契约.md` §9（补 `ExportMetadata`、`IncludeHeaderComment`、`ExportToBytes` 的实现级说明）
- Test: `Assets/Tests/EditMode/Telemetry/*`（补齐 U-01…U-10、D-01–D-04 中尚未覆盖项）

**Step 1: 映射矩阵自检** — 逐项打勾：U-01 行数/列数、U-02 采样间隔、U-03 区域性、U-04 BOM、U-05 溢出、U-06 清空、U-07 零分配、U-08 20 万行、U-09 数值格式、U-10 帧号、D-01 逐字节一致、D-02/D-03/D-04 与 M2/M4/M7 同源比对。

**Step 2: 确定性交叉验证** — 同一构建连续导出两次比对 SHA-256；若不一致，优先排查：字典遍历顺序、`DateTime.Now` 是否误入文件**内容**、区域性、浮点舍入。

**Step 3: 文档同步** — 只在实现与文档确有差异时改；改后复核零残留。禁止删除/重排既有需求编号、错误码、章节锚点。

**Step 4: 全量验证** — EditMode 全量测试 PASS；Console 零错误；Code review 检查 AR 清单逐条。

**Step 5: 提交** — `git commit -m "docs(M08): 同步遥测契约并补齐确定性测试"`

---

## 7. 不在本期（明确边界）

- Web 面板、10 Hz 刷新 / 30 Hz 上限、≥50 ms 上行合并、桥消息 `telemetry.data`/`telemetry.export`（MS9 的 M10/M11；`web/` 与 `contracts/bridge.json` 当前不存在）。
- CLI 落盘入口（M12，`cli/` 目录当前不存在）；本期只保证 `ICsvExporter.Export` 可在 Editor/Standalone 调用。
- 实时曲线、多机器人分文件导出、CSV 回放、HDF5/Parquet（M08 §10）。
- 阶段二/三（多臂）：issue #41/#43。
- 未决 `tbd` issue #50–#63：`Q-17` 加加速度依据直接影响 `JointVelocities`/`CycleId` 语义；若实施中发现阻塞，**登记评论到对应 issue，不自行拍板、不在代码里留 TODO**。

---

## 8. 交付判定（Definition of Done）

- [ ] issue #28、#29 关闭，MS8 `open_issues = 0`
- [ ] EditMode 测试 U-01…U-10 + D-01 全 PASS，无回归
- [ ] 确定性：同一构建两次 CSV 内容 SHA-256 相同
- [ ] Console 零编译错误；行为改动有 Play Mode 结构化状态证据
- [ ] `docs/02-架构/模块接口契约.md` / `docs/04-物理与数据/数据字典.md` 与实现一致
- [ ] PR 经 squash 合并进 `main`；随后 Plastic 同步另起任务
- [ ] 未触碰 `Assets/Scenes/RobotPreview.scene` 未提交改动

---

## 9. 执行记录（2026-12-14）

### 9.1 团队与产出
用 team `m8-telemetry` 五名成员并行实现：contract（数据契约）、recorder（缓冲+记录器）、csv（CSV 导出）、live（实时通道）、wiring（子步接线）。全部产出已落地，文件所有权隔离，未触碰 `RobotPreview.scene`。

### 9.2 集成期复核修复（主 agent）
1. `IncludeHeader` 开关未生效：`CsvExporter.WriteDocument` 无条件写列头 → 补 `if (options.IncludeHeader)` 守卫。
2. `validate_script` 对 `#if/#else` 两个同名 `Export` 的文本误报 → csv 合并为单方法、条件编译移入方法体；已核实单一声明。
3. **真实编译错误**：`TelemetryStepSink.cs:125` 的 `instance.Joints` 在 `ISimulatedBody` 与 `IJointMotionSink` 间有歧义（CS0229）→ 显式转 `((ISimulatedBody)instance).Joints`。该错误 `validate_script` 未报出，由 MCP `read_console` 捕获——证明文本校验器不能替代真实编译。

### 9.3 验证证据（原生 UnityMCP）
- `refresh_unity`（force/all/compile）后 `read_console` error=0。
- `run_tests` EditMode 全量：**154 总 / 152 通过 / 1 显式跳过 / 1 失败**。遥测相关 18 项全通过（契约 2、记录器 3、live 4、CSV 9 中 8 通过、接线 3）。
- 唯一失败：U-08 `Export_200kRows_StreamsWithinBudget`，断言 < 2 s，实测波动 2.01–2.37 s。
- **复测澄清**：单独跑 U-08 连续 2 次均 PASS；全量 154 项连续跑时反复卡在 2.01–2.37 s 险败（最一次 2.013 s，仅超 13 ms）。故根因不是外部视频导出抢资源，而是**门槛贴着实测值、测量不稳定**：全量执行时前序测试的 GC/JIT/编辑器负载残留即可让它掉出门槛。

### 9.4 U-08 性能根因调查（系统化调试）
- 微基准（Unity 内 `execute_code`）：20 万次 `Math.Round+ToString("F4")`=92ms；纯 `StreamWriter` 写=4ms；`RotationToRpy`=4ms；`Math.Round`=5ms。
- 每行约 26 个浮点字段 × 20 万行 ≈ 520 万次格式化。定位到 `FormatFixed` 每次调用都拼接 `"F"+decimals.ToString()`，520 万次分配额外耗时约 **1172ms**（真实代码缺陷）→ 已修为静态缓存 `FixedFormats[]`，耗时从 3.08s 降至约 2.07–2.37s。
- 剩余开销是 Mono 运行时 `double.ToString("F*")` 的固有成本（520 万次约 2.5s），非代码缺陷。写调用方式（逐字段 vs StringBuilder 行缓冲）差异仅 14ms，RPY/Round 均可忽略。

### 9.5 待人工拍板（不自行改需求/门槛）
U-08 的 2 s 门槛来自 `docs/03-模块设计/M08-数据记录与导出.md` §9.3，是设计目标值；同文档承认格式化行为依运行时而异，且性能参考硬件未定（**tbd issue #61 Q-14**）。当前机器实测 2.07–2.37s 属临界波动。三个选项待定：
- A：接受现状，U-08 标注为环境相关、在参考硬件确定后复测（推荐，代码缺陷已修）。
- B：将门槛按本机实测放宽（需改设计文档 §9.3，属需求变更，须人工批准）。
- C：继续深度优化格式化（如定点整数查表），改动大且可能牺牲跨运行时确定性，性价比低。

### 9.6 未提交
按 §0.4 未提交、未推分支、未走 PR、未做 Plastic 同步。 Functional 代码已就绪，待 U-08 决策后一并提交。
