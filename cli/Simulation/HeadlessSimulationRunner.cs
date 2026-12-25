using System;
using System.Collections.Generic;
using System.IO;
using RoboSim.App.Bootstrap;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.App.Scenarios.ProgramReplay;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Model;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Collision;
using RoboSim.World.Simulation;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.Cli.Simulation
{
    /// <summary>One captured log line from a headless run.</summary>
    public readonly struct HeadlessLogEntry
    {
        /// <summary>Severity.</summary>
        public readonly LogSeverity Severity;
        /// <summary>Stable error/log code.</summary>
        public readonly string Code;
        /// <summary>Developer-facing message.</summary>
        public readonly string Message;

        /// <summary>Constructs a captured log entry.</summary>
        public HeadlessLogEntry(LogSeverity severity, string code, string message)
        {
            Severity = severity;
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
        }
    }

    /// <summary>Outcome of one headless scenario run (also carries the exported CSV bytes).</summary>
    public sealed class HeadlessSimulationOutcome
    {
        /// <summary>True when the run executed, the scenario completed and the CSV was produced.</summary>
        public bool IsSuccess;
        /// <summary>Stable error code; empty on success.</summary>
        public string ErrorCode = string.Empty;
        /// <summary>Developer-facing failure detail; empty on success.</summary>
        public string Message = string.Empty;
        /// <summary>Scenario id from the configuration.</summary>
        public string ScenarioId = string.Empty;
        /// <summary>Absolute path of the executed scenario.json or program file.</summary>
        public string ScenarioPath = string.Empty;
        /// <summary>Model identifier reported in the CSV header.</summary>
        public string ModelId = string.Empty;
        /// <summary>Model configuration path used for the run.</summary>
        public string ModelConfigPath = string.Empty;
        /// <summary>Sampling divisor actually used (CSV header).</summary>
        public int SampleEveryNSteps = 4;
        /// <summary>Executed fixed steps (clock frame index).</summary>
        public long Steps;
        /// <summary>Simulation time in seconds (steps * 1/240).</summary>
        public double SimulationTimeSeconds;
        /// <summary>Final scenario lifecycle status.</summary>
        public ScenarioStatus ScenarioStatus;
        /// <summary>Scenario metrics snapshot after the run.</summary>
        public ScenarioMetrics Metrics;
        /// <summary>Number of telemetry samples in the CSV.</summary>
        public int SampleCount;
        /// <summary>Peak absolute joint torque observed over the recorded samples (N*m).</summary>
        public double MaxAbsTorqueNm;
        /// <summary>Zero-based joint index of <see cref="MaxAbsTorqueNm"/>; -1 when no samples.</summary>
        public int MaxAbsTorqueJointIndex = -1;
        /// <summary>Number of samples that carried a non-zero cycle id (from ScenarioMetrics).</summary>
        public int SamplesWithCycleId;
        /// <summary>Number of samples whose flags were non-zero.</summary>
        public int SamplesWithNonZeroFlags;
        /// <summary>Number of samples that reported an active collision flag.</summary>
        public int SamplesWithCollisionFlag;
        /// <summary>Exported CSV bytes (UTF-8 BOM, CRLF, same CsvExporter as the engine).</summary>
        public byte[] CsvBytes = Array.Empty<byte>();
        /// <summary>Log lines captured during the run in order.</summary>
        public readonly List<HeadlessLogEntry> Logs = new List<HeadlessLogEntry>();
    }

    /// <summary>
    /// Headless scenario runner (M12 §2 / #99, built on the #128 pure kernel): composes the same
    /// <see cref="SimulationHost"/>, fixed-step <see cref="SimulationClock"/>, phase scheduler,
    /// ProgramPlayer/SafetyGuard/Scenario and telemetry sink as the engine, but with the pure CPU
    /// collision backend and no Unity. The Unity backend consumes the same
    /// <see cref="RoboSim.World.Collision.Abstractions.ICollisionWorld"/> contract and geometry.
    /// </summary>
    public static class HeadlessSimulationRunner
    {
        /// <summary>Error code: scenario configuration could not be resolved or parsed.</summary>
        public const string ScenarioConfigErrorCode = ErrorCodes.M1ConfigInvalid;

        /// <summary>Error code: scenario did not reach Completed within the step/duration bound.</summary>
        public const string ScenarioIncompleteCode = "ERR-M12-027";

        /// <summary>Error code: scenario stopped in Faulted state.</summary>
        public const string ScenarioFaultedCode = ErrorCodes.M6SafetyAbort;

        /// <summary>Simulator version written to the CSV header (matches the engine export contract).</summary>
        public const string SimVersion = "0.1.0";

        /// <summary>Runs one scenario configuration from a <c>scenario.json</c> file at full speed.</summary>
        /// <param name="scenarioJsonPath">Path to the scenario.json file.</param>
        /// <param name="maxSimulationSeconds">Optional maximum simulated seconds; null uses the hard step cap.</param>
        /// <param name="sampleEveryNSteps">Telemetry sampling divisor; defaults to the engine's 4.</param>
        /// <param name="maxSteps">Hard step cap when no duration is supplied.</param>
        /// <returns>Run outcome including exported CSV bytes.</returns>
        public static HeadlessSimulationOutcome RunScenario(
            string scenarioJsonPath,
            double? maxSimulationSeconds = null,
            int sampleEveryNSteps = 4,
            long maxSteps = 5000000L)
        {
            var outcome = new HeadlessSimulationOutcome
            {
                ScenarioPath = string.IsNullOrEmpty(scenarioJsonPath)
                    ? string.Empty
                    : Path.GetFullPath(scenarioJsonPath),
                SampleEveryNSteps = sampleEveryNSteps > 0 ? sampleEveryNSteps : 4,
            };
            var log = new CapturingLogSink();
            if (string.IsNullOrEmpty(scenarioJsonPath) || !File.Exists(scenarioJsonPath))
            {
                return Fail(outcome, ScenarioConfigErrorCode,
                    "scenario.json not found: " + (scenarioJsonPath ?? string.Empty), log);
            }

            string text;
            try
            {
                text = File.ReadAllText(scenarioJsonPath);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return Fail(outcome, ScenarioConfigErrorCode,
                    "scenario.json could not be read: " + exception.Message, log);
            }

            Result<ScenarioConfig> parsed = new ScenarioConfigLoader().LoadFromJson(
                text, Path.GetDirectoryName(Path.GetFullPath(scenarioJsonPath)) ?? string.Empty);
            if (!parsed.IsSuccess)
            {
                return Fail(outcome, parsed.ErrorCode, parsed.Message, log);
            }

            return RunConfigured(parsed.Value, outcome, maxSimulationSeconds, sampleEveryNSteps, maxSteps, log);
        }

        /// <summary>Runs an arbitrary <c>.roboprogram</c> against a model configuration (no work-cell objects).</summary>
        /// <param name="modelConfigPath">Path to the robot model configuration JSON.</param>
        /// <param name="programPath">Path to the <c>.roboprogram</c> file.</param>
        /// <param name="robotId">Robot id for the run; must be positive.</param>
        /// <param name="maxSimulationSeconds">Optional maximum simulated seconds; null uses the hard step cap.</param>
        /// <param name="sampleEveryNSteps">Telemetry sampling divisor; defaults to the engine's 4.</param>
        /// <param name="maxSteps">Hard step cap when no duration is supplied.</param>
        /// <returns>Run outcome including exported CSV bytes.</returns>
        public static HeadlessSimulationOutcome RunProgram(
            string modelConfigPath,
            string programPath,
            int robotId = 1,
            double? maxSimulationSeconds = null,
            int sampleEveryNSteps = 4,
            long maxSteps = 5000000L)
        {
            string modelFull = string.IsNullOrEmpty(modelConfigPath)
                ? string.Empty
                : Path.GetFullPath(modelConfigPath);
            string programFull = string.IsNullOrEmpty(programPath)
                ? string.Empty
                : Path.GetFullPath(programPath);
            var outcome = new HeadlessSimulationOutcome
            {
                ScenarioId = ProgramReplayScenario.Id,
                ScenarioPath = programFull,
                ModelConfigPath = modelFull,
                SampleEveryNSteps = sampleEveryNSteps > 0 ? sampleEveryNSteps : 4,
            };
            var log = new CapturingLogSink();
            if (robotId <= 0)
            {
                return Fail(outcome, ErrorCodes.M9InvalidRobotId, "Robot id must be positive.", log);
            }
            if (string.IsNullOrEmpty(modelFull) || !File.Exists(modelFull))
            {
                return Fail(outcome, ScenarioConfigErrorCode,
                    "Model configuration not found: " + modelFull, log);
            }
            if (string.IsNullOrEmpty(programFull) || !File.Exists(programFull))
            {
                return Fail(outcome, ScenarioConfigErrorCode,
                    "Program file not found: " + programFull, log);
            }

            var config = new ScenarioConfig
            {
                ScenarioId = ProgramReplayScenario.Id,
                DisplayName = "Program replay",
                ModelConfigPath = modelFull,
                ProgramPath = programFull,
                RobotId = robotId,
                TargetCycleTime = 0d,
            };
            return RunConfigured(config, outcome, maxSimulationSeconds, sampleEveryNSteps, maxSteps, log);
        }

        private static HeadlessSimulationOutcome RunConfigured(
            ScenarioConfig config,
            HeadlessSimulationOutcome outcome,
            double? maxSimulationSeconds,
            int sampleEveryNSteps,
            long maxSteps,
            CapturingLogSink log)
        {
            int divisor = sampleEveryNSteps > 0 ? sampleEveryNSteps : 4;
            outcome.ScenarioId = config.ScenarioId;
            outcome.ModelConfigPath = config.ModelConfigPath;
            outcome.SampleEveryNSteps = divisor;
            IScenario? scenario = null;
            ScenarioSceneObjectRegistrar? registrar = null;
            SimulationClock? clock = null;
            try
            {
                clock = new SimulationClock(log);
                var registry = new RobotInstanceRegistry();
                var collisionWorld = new CpuCollisionWorld(log: log);
                var recorder = new TelemetryRecorder(log);
                var events = new SimulationEventBus();
                SimulationHost host = null!;
                host = new SimulationHost(
                    clock,
                    registry,
                    collisionWorld,
                    recorder,
                    new LiveTelemetry(),
                    events,
                    new SimulationCommandQueue(),
                    log,
                    robotId =>
                    {
                        IScenario? active = host.Scheduler?.Scenario;
                        if (active == null)
                        {
                            return (0d, 0);
                        }
                        // Matches GlobalSimulationMgr.ProvideCycleTiming: scenario metrics stay
                        // observable after completion so the final sample carries cycle time/id.
                        ScenarioMetrics metrics = active.Metrics;
                        return (metrics.LastCycleTime, metrics.CycleCount);
                    });
                host.InitializeStepHooks();

                var factory = new RobotInstanceFactory(new RobotModelLoader(log), collisionWorld, events, log);
                Result<RoboSim.Robot.Instance.Abstractions.IRobotInstance> created =
                    factory.Create(config.ModelConfigPath, config.RobotId, null);
                if (!created.IsSuccess)
                {
                    return Fail(outcome, created.ErrorCode, created.Message, log);
                }
                outcome.ModelId = created.Value.Model.ModelId;
                registry.Register(created.Value);

                Result<IReadOnlyList<RoboSim.World.Collision.Abstractions.RobotColliderDescriptor>> geometry =
                    RobotColliderGeometryLoader.LoadFromModelPath(config.ModelConfigPath);
                if (!geometry.IsSuccess)
                {
                    return Fail(outcome, geometry.ErrorCode, geometry.Message, log);
                }
                Result<bool> registered = collisionWorld.RegisterRobot(config.RobotId, geometry.Value);
                if (!registered.IsSuccess || !registered.Value)
                {
                    return Fail(outcome,
                        string.IsNullOrEmpty(registered.ErrorCode) ? ErrorCodes.M5NullReference : registered.ErrorCode,
                        string.IsNullOrEmpty(registered.Message) ? "Robot collision registration failed." : registered.Message,
                        log);
                }

                registrar = new ScenarioSceneObjectRegistrar(collisionWorld);
                registrar.Register(config);

                var context = new ScenarioContext(
                    registry, collisionWorld, collisionWorld, recorder, events);
                try
                {
                    scenario = ScenarioFactory.Create(config);
                }
                catch (Exception exception)
                {
                    return Fail(outcome, ScenarioConfigErrorCode, exception.Message, log);
                }

                scenario.Initialize(context);
                if (scenario.Status == ScenarioStatus.Uninitialized)
                {
                    string detail = (scenario as ScenarioBase)?.Message ?? "Scenario initialization failed.";
                    return Fail(outcome, ScenarioConfigErrorCode, detail, log);
                }
                host.SetScenario(scenario, config.RobotId);

                recorder.Start(config.RobotId, new TelemetryOptions { SampleEveryNSteps = divisor });
                scenario.Start();
                if (scenario.Status == ScenarioStatus.Faulted)
                {
                    string detail = (scenario as ScenarioBase)?.Message ?? "Scenario failed to start.";
                    outcome.ScenarioStatus = scenario.Status;
                    return Fail(outcome, ScenarioFaultedCode, detail, log);
                }

                long stepBudget = maxSteps;
                if (maxSimulationSeconds.HasValue && maxSimulationSeconds.Value > 0d)
                {
                    double capSteps = Math.Round(maxSimulationSeconds.Value * SimConstants.StepsPerSecond,
                        MidpointRounding.AwayFromZero);
                    stepBudget = capSteps >= 1d ? (long)capSteps : 1L;
                }

                clock.Start();
                long guard = 0L;
                while (scenario.Status == ScenarioStatus.Running && guard < stepBudget)
                {
                    // Exactly one fixed step per tick: Tick(Δt) with TimeScale 1 accumulates one Δt.
                    host.Tick(SimConstants.DeltaTime);
                    guard++;
                }

                outcome.Steps = clock.FrameIndex;
                outcome.SimulationTimeSeconds = clock.SimulationTime;
                outcome.ScenarioStatus = scenario.Status;
                outcome.Metrics = scenario.Metrics;

                bool bufferFull = !recorder.IsRecording;
                if (scenario.Status == ScenarioStatus.Running)
                {
                    return Fail(outcome, ScenarioIncompleteCode,
                        "Scenario '" + config.ScenarioId + "' did not complete within "
                        + stepBudget.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " steps (" + outcome.SimulationTimeSeconds.ToString("F2",
                            System.Globalization.CultureInfo.InvariantCulture) + " s).", log);
                }
                if (scenario.Status == ScenarioStatus.Faulted)
                {
                    string detail = (scenario as ScenarioBase)?.Message ?? "Scenario faulted.";
                    return Fail(outcome, ScenarioFaultedCode, detail, log);
                }
                if (bufferFull)
                {
                    return Fail(outcome, ErrorCodes.M8BufferFull,
                        "Telemetry buffer reached MaxSamples=" + SimConstants.DefaultMaxSamples
                        + " and stopped recording (AR-12); the scenario was not complete.", log);
                }

                recorder.Stop();
                int exportDivisor = recorder.SampleEveryNSteps > 0 ? recorder.SampleEveryNSteps : divisor;
                var metadata = new ExportMetadata(
                    outcome.ModelId,
                    SimConstants.StepsPerSecond,
                    exportDivisor,
                    SimVersion,
                    string.Empty,
                    false,
                    new Double3(0d, 0d, -SimConstants.Gravity));
                var options = new TelemetryOptions
                {
                    SampleEveryNSteps = exportDivisor,
                    RecordTorque = true,
                    RecordTcpPose = true,
                    RecordCycleTime = true,
                    MaxSamples = SimConstants.DefaultMaxSamples,
                };
                outcome.CsvBytes = new CsvExporter().ExportToBytes(recorder.Buffer, metadata, options);
                outcome.SampleCount = recorder.Buffer.Count;
                outcome.SampleEveryNSteps = exportDivisor;
                SummarizeSamples(recorder.Buffer, outcome);
                outcome.IsSuccess = true;
                CopyLogs(outcome, log);
                return outcome;
            }
            catch (Exception exception)
            {
                return Fail(outcome, ErrorCodes.M9Performance,
                    "Headless scenario run failed: " + exception, log);
            }
            finally
            {
                clock?.Stop();
                try
                {
                    scenario?.Dispose();
                }
                catch (Exception)
                {
                    // Best-effort cleanup; the outcome already reflects the run.
                }
                registrar?.ReleaseAll();
            }
        }

        private static void SummarizeSamples(IReadOnlyList<TelemetrySample> samples, HeadlessSimulationOutcome outcome)
        {
            double peak = 0d;
            int peakJoint = -1;
            int withCycleId = 0;
            int withFlags = 0;
            int withCollision = 0;
            for (int index = 0; index < samples.Count; index++)
            {
                TelemetrySample sample = samples[index];
                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double magnitude = Math.Abs(sample.JointTorques[joint]);
                    if (magnitude > peak)
                    {
                        peak = magnitude;
                        peakJoint = joint;
                    }
                }
                if (sample.CycleId > 0)
                {
                    withCycleId++;
                }
                if (sample.Flags != SampleFlags.None)
                {
                    withFlags++;
                }
                if ((sample.Flags & SampleFlags.CollisionActive) != 0)
                {
                    withCollision++;
                }
            }
            outcome.MaxAbsTorqueNm = peak;
            outcome.MaxAbsTorqueJointIndex = peakJoint;
            outcome.SamplesWithCycleId = withCycleId;
            outcome.SamplesWithNonZeroFlags = withFlags;
            outcome.SamplesWithCollisionFlag = withCollision;
        }

        private static HeadlessSimulationOutcome Fail(
            HeadlessSimulationOutcome outcome, string code, string message, CapturingLogSink log)
        {
            outcome.IsSuccess = false;
            outcome.ErrorCode = code ?? string.Empty;
            outcome.Message = message ?? string.Empty;
            CopyLogs(outcome, log);
            return outcome;
        }

        private static void CopyLogs(HeadlessSimulationOutcome outcome, CapturingLogSink log)
        {
            outcome.Logs.Clear();
            outcome.Logs.AddRange(log.Entries);
        }

        private sealed class CapturingLogSink : ILogSink
        {
            internal readonly List<HeadlessLogEntry> Entries = new List<HeadlessLogEntry>();

            public void Log(LogSeverity severity, string code, string message)
            {
                Entries.Add(new HeadlessLogEntry(severity, code, message));
            }
        }
    }
}
