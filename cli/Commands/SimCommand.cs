using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using RoboSim.Cli.Infrastructure;
using RoboSim.Cli.Simulation;
using RoboSim.Cli.Validation;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;

namespace RoboSim.Cli.Commands
{
    /// <summary>
    /// Implements <c>sim run</c> (M12 §2): headless fixed-step run of one model with the engine's own
    /// kinematics and dynamics, sampled into the engine's own CSV format.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The step loop is the M12 §2 contract: Δt comes from <see cref="SimConstants.DeltaTime"/> (1/240 s,
    /// AR-01/AR-02), never from a wall clock, so two runs of the same arguments produce identical CSV rows.
    /// </para>
    /// <para>
    /// Collision queries are <b>not</b> enabled in this release: the CLI would have to use Core analytic
    /// geometry instead of the engine's Unity colliders, and M12 §2 rule 4 requires that difference to be
    /// stated in the output rather than silently approximated. The declaration is printed by both
    /// <c>doctor</c> and <c>sim run</c>, and travels inside the CSV header comment (<c>degraded=</c>).
    /// </para>
    /// </remarks>
    public static class SimCommand
    {
        /// <summary>Run length used when <c>--duration</c> is absent, seconds.</summary>
        public const double DefaultDurationSeconds = 1.0d;

        /// <summary>Amplitude of the built-in joint trajectory, degrees (never exceeds a quarter of travel).</summary>
        public const double TrajectoryAmplitudeDeg = 2.0d;

        /// <summary>Frequency of the built-in joint trajectory, hertz.</summary>
        public const double TrajectoryFrequencyHz = 0.25d;

        /// <summary>
        /// Stated in the legacy synthetic <c>--model</c> mode and in <c>doctor</c> (M12 §2 rule 4).
        /// The scenario mode runs the pure CPU collision backend and does not use this notice.
        /// </summary>
        public const string CollisionQueryNotice =
            "sim run --model 合成轨迹模式未启用碰撞查询；真实工况请使用 --scenario（纯数学 CPU 碰撞后端）。";

        /// <summary>Notice used by doctor and scenario runs when the CPU collision backend is active.</summary>
        public const string CpuCollisionNotice =
            "已启用纯数学 CPU 碰撞后端：与引擎共用同一套碰撞形状描述与层矩阵，跨运行时数值按 |Δ| ≤ 1e-9 容差口径比对（#120）。";

        /// <summary>Runs <c>sim &lt;sub&gt;</c>.</summary>
        public static int Run(IReadOnlyList<string> positionals, CliArgs args, CliOutput output)
        {
            if (positionals.Count < 2)
            {
                output.Error("ERR-M12-022", "sim 需要子命令：run | replay。");
                return CliExitCode.Argument;
            }

            string subcommand = positionals[1];
            if (string.Equals(subcommand, "run", StringComparison.Ordinal))
            {
                return RunSim(args, output);
            }

            if (string.Equals(subcommand, "replay", StringComparison.Ordinal))
            {
                return PendingCommands.Run("sim replay", args, output);
            }

            output.Error("ERR-M12-022", "未知子命令 'sim " + subcommand + "'；允许 run / replay。");
            return CliExitCode.Argument;
        }

        private static int RunSim(CliArgs args, CliOutput output)
        {
            bool hasScenario = args.Has("--scenario");
            bool hasModel = args.Has("--model");
            bool hasProgram = args.Has("--program");
            if (hasScenario && (hasModel || hasProgram))
            {
                output.Error("ERR-M12-026", "sim run 的 --scenario 不能与 --model / --program 同时使用。");
                return CliExitCode.Argument;
            }
            if (hasScenario)
            {
                return RunScenario(args, output);
            }
            if (hasModel && hasProgram)
            {
                return RunProgramReplay(args, output);
            }
            if (hasProgram)
            {
                output.Error("ERR-M12-026", "--program 需要同时指定 --model <机型配置路径>（程序回放模式）。");
                return CliExitCode.Argument;
            }

            string? requestedModel = args.Get("--model");
            if (string.IsNullOrWhiteSpace(requestedModel))
            {
                output.Error("ERR-M12-023", "sim run 需要 --scenario <id|path> 或 --model <机型配置路径>。");
                return CliExitCode.Argument;
            }

            double duration = DefaultDurationSeconds;
            string? rawDuration = args.Get("--duration");
            if (rawDuration != null)
            {
                if (!double.TryParse(rawDuration, NumberStyles.Float, CultureInfo.InvariantCulture, out duration)
                    || double.IsNaN(duration) || double.IsInfinity(duration) || !(duration > 0d))
                {
                    output.Error("ERR-M12-024", "--duration 必须是有限正数（秒），实际为 '" + rawDuration + "'。");
                    return CliExitCode.Argument;
                }
            }

            // Steps are integral by construction (AR-01): time = step * 1/240 s.
            int steps = (int)Math.Round(duration * SimConstants.StepsPerSecond, MidpointRounding.AwayFromZero);
            if (steps < 1)
            {
                output.Error("ERR-M12-024", "--duration 至少覆盖一个仿真步（1/240 s）。");
                return CliExitCode.Argument;
            }

            long sampleCount = steps + 1L;
            if (sampleCount > SimConstants.DefaultMaxSamples)
            {
                output.Error("ERR-M12-025",
                    "样本数 " + sampleCount.ToString(CultureInfo.InvariantCulture)
                    + " 超过遥测缓冲上限 " + SimConstants.DefaultMaxSamples.ToString(CultureInfo.InvariantCulture)
                    + "（AR-12）；请缩短 --duration。");
                return CliExitCode.Argument;
            }

            string path = ResolveConfigPath(requestedModel);
            MachineConfigResult config = MachineConfigValidator.Load(path);
            if (!config.Ok)
            {
                foreach (ValidationFinding finding in config.Report.Findings)
                {
                    if (finding.Severity == FindingSeverity.Error)
                    {
                        output.Error(finding.Code, finding.Location + " — " + finding.Message);
                    }
                }

                return CliExitCode.Validation;
            }

            foreach (ValidationFinding finding in config.Report.Findings)
            {
                if (finding.Severity == FindingSeverity.Warning)
                {
                    output.Warn(finding.Code, finding.Location + " — " + finding.Message);
                }
            }

            IRobotModel? model = config.Model;
            if (model == null)
            {
                output.Error(ErrorCodes.M1ConfigInvalid, "模型加载成功但未返回 IRobotModel（内部不一致）。");
                return CliExitCode.Unclassified;
            }

            Result<IKinematicsSolver> kinematics = KinematicsFactory.Create(model);
            if (!kinematics.IsSuccess)
            {
                output.Error(kinematics.ErrorCode, "机型几何不受支持，无法创建运动学求解器：" + kinematics.Message);
                return CliExitCode.Validation;
            }

            IKinematicsSolver solver = kinematics.Value;
            var dynamics = new InverseDynamicsSolver(model, DynamicsOptions.Default);

            var samples = new List<TelemetrySample>(steps + 1);
            string[] jointNames = new string[JointVector.Count];
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                jointNames[joint] = model.Joints[joint].Name;
            }

            double amplitudeRad = TrajectoryAmplitudeDeg * (Math.PI / 180d);
            double omega = 2d * Math.PI * TrajectoryFrequencyHz;
            double[] amplitudes = BuildAmplitudes(model, amplitudeRad);

            double maxAbsTorque = 0d;
            int maxAbsTorqueJoint = 0;
            Pose finalTcp = Pose.Identity;

            for (int step = 0; step <= steps; step++)
            {
                double time = step * SimConstants.DeltaTime;

                var joints = new double[JointVector.Count];
                var velocities = new double[JointVector.Count];
                var accelerations = new double[JointVector.Count];
                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double phase = omega * time;
                    joints[joint] = amplitudes[joint] * Math.Sin(phase);
                    velocities[joint] = amplitudes[joint] * omega * Math.Cos(phase);
                    accelerations[joint] = -amplitudes[joint] * omega * omega * Math.Sin(phase);
                }

                JointVector q = JointVector.FromArray(joints);
                JointVector qd = JointVector.FromArray(velocities);
                JointVector qdd = JointVector.FromArray(accelerations);

                Pose tcp = solver.ForwardTcp(q);
                Result<JointVector> torque = dynamics.Compute(q, qd, qdd, PayloadState.None);
                if (!torque.IsSuccess)
                {
                    output.Error(torque.ErrorCode,
                        "逆动力学在第 " + step.ToString(CultureInfo.InvariantCulture) + " 步失败：" + torque.Message);
                    return CliExitCode.Unclassified;
                }

                JointVector jointTorques = torque.Value;
                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double magnitude = Math.Abs(jointTorques[joint]);
                    if (magnitude > maxAbsTorque)
                    {
                        maxAbsTorque = magnitude;
                        maxAbsTorqueJoint = joint;
                    }
                }

                SampleFlags flags = SampleFlags.TorqueValid;
                SingularityReport singularity = solver.EvaluateSingularity(q);
                if (singularity.IsSingular || singularity.IsNearSingular)
                {
                    flags |= SampleFlags.NearSingularity;
                }

                samples.Add(new TelemetrySample(time, step, 0, q, qd, jointTorques, tcp, time, 0, flags));
                finalTcp = tcp;
            }

            var metadata = new ExportMetadata(
                model.ModelId,
                SimConstants.StepsPerSecond,
                1,
                CliInfo.Version,
                "collision_query_disabled",
                false,
                new Double3(0d, 0d, -SimConstants.Gravity));
            var options = new TelemetryOptions { SampleEveryNSteps = 1 };

            string outPath = ResolveOutPath(args.Get("--out"), model.ModelId);
            try
            {
                string? directory = Path.GetDirectoryName(Path.GetFullPath(outPath));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                // Same CsvExporter as the engine (M12 §2 rule 3 / FR-M12-03), so a CLI export and an
                // in-engine export of the same state are byte-identical: 30 fixed columns, UTF-8 BOM, CRLF.
                byte[] document = new CsvExporter().ExportToBytes(samples, metadata, options);
                File.WriteAllBytes(outPath, document);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                output.Error(ErrorCodes.M8ExportFailed, "CSV 写入失败（" + outPath + "）：" + ex.Message);
                return CliExitCode.Unclassified;
            }

            Report(output, args, model, path, duration, steps, samples.Count, outPath,
                maxAbsTorque, jointNames[maxAbsTorqueJoint], finalTcp);

            return CliExitCode.Success;
        }

        private static int RunScenario(CliArgs args, CliOutput output)
        {
            string? rawScenario = args.Get("--scenario");
            if (string.IsNullOrWhiteSpace(rawScenario))
            {
                output.Error("ERR-M12-026", "--scenario 需要 <工况 id 或 scenario.json 路径>。");
                return CliExitCode.Argument;
            }

            if (!TryReadMaxSimulationSeconds(args, output, out double? maxSimulationSeconds))
            {
                return CliExitCode.Argument;
            }

            string scenarioPath = ResolveScenarioPath(rawScenario);
            if (!File.Exists(scenarioPath))
            {
                output.Error("ERR-M12-026",
                    "找不到工况配置：'" + rawScenario + "'（已尝试 " + scenarioPath + "）。");
                return CliExitCode.Argument;
            }

            output.Event("sim.start",
                ("mode", CliOutput.Val("scenario")),
                ("scenario", CliOutput.Val(scenarioPath)),
                ("maxSimulationSeconds", CliOutput.Val(maxSimulationSeconds)));

            HeadlessSimulationOutcome outcome =
                HeadlessSimulationRunner.RunScenario(scenarioPath, maxSimulationSeconds);
            return FinishScenarioOutcome(args, output, outcome);
        }

        private static int RunProgramReplay(CliArgs args, CliOutput output)
        {
            string? rawModel = args.Get("--model");
            string? rawProgram = args.Get("--program");
            if (string.IsNullOrWhiteSpace(rawModel) || string.IsNullOrWhiteSpace(rawProgram))
            {
                output.Error("ERR-M12-026", "程序回放模式需要 --model <机型配置路径> 与 --program <程序路径>。");
                return CliExitCode.Argument;
            }
            if (!TryReadMaxSimulationSeconds(args, output, out double? maxSimulationSeconds))
            {
                return CliExitCode.Argument;
            }

            string modelPath = ResolveConfigPath(rawModel);
            if (!File.Exists(modelPath))
            {
                output.Error("ERR-M12-026", "找不到机型配置：'" + rawModel + "'（已尝试 " + modelPath + "）。");
                return CliExitCode.Argument;
            }
            string programPath = ResolveProjectPath(rawProgram);
            if (!File.Exists(programPath))
            {
                output.Error("ERR-M12-026", "找不到程序文件：'" + rawProgram + "'（已尝试 " + programPath + "）。");
                return CliExitCode.Argument;
            }

            output.Event("sim.start",
                ("mode", CliOutput.Val("program")),
                ("model", CliOutput.Val(modelPath)),
                ("program", CliOutput.Val(programPath)),
                ("maxSimulationSeconds", CliOutput.Val(maxSimulationSeconds)));

            HeadlessSimulationOutcome outcome =
                HeadlessSimulationRunner.RunProgram(modelPath, programPath, 1, maxSimulationSeconds);
            return FinishScenarioOutcome(args, output, outcome);
        }

        private static bool TryReadMaxSimulationSeconds(
            CliArgs args, CliOutput output, out double? maxSimulationSeconds)
        {
            maxSimulationSeconds = null;
            string? rawDuration = args.Get("--duration");
            if (rawDuration == null)
            {
                return true;
            }
            if (!double.TryParse(rawDuration, NumberStyles.Float, CultureInfo.InvariantCulture,
                    out double duration)
                || double.IsNaN(duration) || double.IsInfinity(duration) || !(duration > 0d))
            {
                output.Error("ERR-M12-024", "--duration 必须是有限正数（秒），实际为 '" + rawDuration + "'。");
                return false;
            }
            maxSimulationSeconds = duration;
            return true;
        }

        private static int FinishScenarioOutcome(
            CliArgs args, CliOutput output, HeadlessSimulationOutcome outcome)
        {
            if (!outcome.IsSuccess)
            {
                output.Error(outcome.ErrorCode, outcome.Message);
                for (int index = 0; index < outcome.Logs.Count; index++)
                {
                    HeadlessLogEntry entry = outcome.Logs[index];
                    if (entry.Severity == RoboSim.Core.Events.LogSeverity.Error
                        || entry.Severity == RoboSim.Core.Events.LogSeverity.Warning)
                    {
                        output.Note("  [" + entry.Severity + "] " + entry.Code + " " + entry.Message);
                    }
                }
                output.Event("sim.failed",
                    ("ok", CliOutput.Val(false)),
                    ("code", CliOutput.Val(outcome.ErrorCode)),
                    ("message", CliOutput.Val(outcome.Message)));
                return MapScenarioFailure(outcome);
            }

            string outPath = ResolveOutPath(args.Get("--out"), outcome.ScenarioId);
            try
            {
                string? directory = Path.GetDirectoryName(Path.GetFullPath(outPath));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllBytes(outPath, outcome.CsvBytes);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                output.Error(ErrorCodes.M8ExportFailed, "CSV 写入失败（" + outPath + "）：" + ex.Message);
                return CliExitCode.Unclassified;
            }

            ReportScenario(output, args, outcome, outPath);
            return CliExitCode.Success;
        }

        private static int MapScenarioFailure(HeadlessSimulationOutcome outcome)
        {
            string code = outcome.ErrorCode ?? string.Empty;
            if (code.StartsWith("ERR-M1", StringComparison.Ordinal)
                || code.StartsWith("ERR-M6", StringComparison.Ordinal)
                || string.Equals(code, HeadlessSimulationRunner.ScenarioIncompleteCode, StringComparison.Ordinal)
                || string.Equals(code, ErrorCodes.M8BufferFull, StringComparison.Ordinal))
            {
                return CliExitCode.Validation;
            }
            return CliExitCode.Unclassified;
        }

        private static void ReportScenario(
            CliOutput output, CliArgs args, HeadlessSimulationOutcome outcome, string outPath)
        {
            string mode = string.Equals(outcome.ScenarioId, "ProgramReplay", StringComparison.Ordinal)
                ? "program"
                : "scenario";
            string maxTorqueJoint = outcome.MaxAbsTorqueJointIndex >= 0
                ? "J" + (outcome.MaxAbsTorqueJointIndex + 1).ToString(CultureInfo.InvariantCulture)
                : "—";
            if (output.NdJson)
            {
                output.Event("sim.done",
                    ("ok", CliOutput.Val(true)),
                    ("mode", CliOutput.Val(mode)),
                    ("scenarioId", CliOutput.Val(outcome.ScenarioId)),
                    ("modelId", CliOutput.Val(outcome.ModelId)),
                    ("steps", CliOutput.Val(outcome.Steps)),
                    ("simulationTimeS", CliOutput.Val(outcome.SimulationTimeSeconds)),
                    ("samples", CliOutput.Val(outcome.SampleCount)),
                    ("cycleCount", CliOutput.Val(outcome.Metrics.CycleCount)),
                    ("lastCycleTimeS", CliOutput.Val(outcome.Metrics.LastCycleTime)),
                    ("maxAbsTorqueNm", CliOutput.Val(outcome.MaxAbsTorqueNm)),
                    ("csv", CliOutput.Val(outPath)),
                    ("collisionQuery", CliOutput.Val(true)));
            }

            if (args.Has("--json"))
            {
                var summary = new JsonObject
                {
                    ["ok"] = true,
                    ["mode"] = mode,
                    ["scenarioId"] = outcome.ScenarioId,
                    ["scenarioPath"] = outcome.ScenarioPath,
                    ["modelId"] = outcome.ModelId,
                    ["modelConfig"] = outcome.ModelConfigPath,
                    ["steps"] = outcome.Steps,
                    ["simulationTimeS"] = outcome.SimulationTimeSeconds,
                    ["sampleEveryNSteps"] = outcome.SampleEveryNSteps,
                    ["samples"] = outcome.SampleCount,
                    ["status"] = outcome.ScenarioStatus.ToString(),
                    ["cycleCount"] = outcome.Metrics.CycleCount,
                    ["lastCycleTimeS"] = outcome.Metrics.LastCycleTime,
                    ["averageCycleTimeS"] = outcome.Metrics.AverageCycleTime,
                    ["minCycleTimeS"] = outcome.Metrics.MinCycleTime,
                    ["maxCycleTimeS"] = outcome.Metrics.MaxCycleTime,
                    ["pathDeviationMaxM"] = outcome.Metrics.PathDeviationMax,
                    ["torquePeakNm"] = outcome.Metrics.TorquePeak,
                    ["maxAbsTorqueNm"] = outcome.MaxAbsTorqueNm,
                    ["maxAbsTorqueJoint"] = maxTorqueJoint,
                    ["samplesWithCycleId"] = outcome.SamplesWithCycleId,
                    ["samplesWithNonZeroFlags"] = outcome.SamplesWithNonZeroFlags,
                    ["samplesWithCollisionFlag"] = outcome.SamplesWithCollisionFlag,
                    ["collisionQuery"] = true,
                    ["degraded"] = "none",
                    ["csv"] = outPath,
                };
                Console.Out.WriteLine(JsonIo.Text(summary));
                return;
            }

            output.Human("工况        " + outcome.ScenarioId + "（" + outcome.ScenarioPath + "）");
            output.Human("机型        " + outcome.ModelId);
            output.Human("碰撞        纯数学 CPU 后端（与引擎共用碰撞形状描述；degraded=none）");
            output.Human("步/样本     " + outcome.Steps.ToString(CultureInfo.InvariantCulture) + " 步 / "
                + outcome.SampleCount.ToString(CultureInfo.InvariantCulture) + " 样本（每 "
                + outcome.SampleEveryNSteps.ToString(CultureInfo.InvariantCulture) + " 步 1 个）");
            output.Human("仿真时间    " + CsvFormat.FormatFixed(outcome.SimulationTimeSeconds, 3) + " s");
            output.Human("周期        " + outcome.Metrics.CycleCount.ToString(CultureInfo.InvariantCulture)
                + " 个，末周期 " + CsvFormat.FormatFixed(outcome.Metrics.LastCycleTime, 3)
                + " s，平均 " + CsvFormat.FormatFixed(outcome.Metrics.AverageCycleTime, 3)
                + " s，范围 " + CsvFormat.FormatFixed(outcome.Metrics.MinCycleTime, 3) + ".."
                + CsvFormat.FormatFixed(outcome.Metrics.MaxCycleTime, 3) + " s");
            output.Human("峰值力矩    " + CsvFormat.FormatTorque(outcome.MaxAbsTorqueNm) + " N·m（"
                + maxTorqueJoint + "，遥测 flag 非零样本 " + outcome.SamplesWithNonZeroFlags + "，碰撞样本 "
                + outcome.SamplesWithCollisionFlag + "）");
            output.Human("CSV         " + outPath + "（30 列，UTF-8 BOM，CRLF）");
            output.Note("note: " + CpuCollisionNotice);
        }

        private static string ResolveProjectPath(string raw)
        {
            if (File.Exists(raw))
            {
                return Path.GetFullPath(raw);
            }

            string root = RepoLayout.FindRoot() ?? Environment.CurrentDirectory;
            string direct = RepoLayout.Resolve(root, raw);
            return File.Exists(direct) ? Path.GetFullPath(direct) : raw;
        }

        private static string ResolveScenarioPath(string raw)
        {
            if (File.Exists(raw))
            {
                return Path.GetFullPath(raw);
            }

            string root = RepoLayout.FindRoot() ?? Environment.CurrentDirectory;
            string byId = Path.Combine(root, "Assets", "Scenarios", raw, "scenario.json");
            if (File.Exists(byId))
            {
                return Path.GetFullPath(byId);
            }

            string direct = RepoLayout.Resolve(root, raw);
            return File.Exists(direct) ? Path.GetFullPath(direct) : raw;
        }

        private static void Report(
            CliOutput output,
            CliArgs args,
            IRobotModel model,
            string configPath,
            double duration,
            int steps,
            int sampleCount,
            string outPath,
            double maxAbsTorque,
            string maxAbsTorqueJoint,
            Pose finalTcp)
        {
            if (output.NdJson)
            {
                output.Event("sim.start",
                    ("model", CliOutput.Val(model.ModelId)),
                    ("config", CliOutput.Val(configPath)),
                    ("durationS", CliOutput.Val(duration)),
                    ("steps", CliOutput.Val(steps)),
                    ("stepsPerSecond", CliOutput.Val(SimConstants.StepsPerSecond)));
                output.Event("sim.done",
                    ("ok", CliOutput.Val(true)),
                    ("samples", CliOutput.Val(sampleCount)),
                    ("csv", CliOutput.Val(outPath)),
                    ("maxAbsTorqueNm", CliOutput.Val(maxAbsTorque)),
                    ("maxAbsTorqueJoint", CliOutput.Val(maxAbsTorqueJoint)),
                    ("collisionQuery", CliOutput.Val(false)),
                    ("collisionQueryNotice", CliOutput.Val(CollisionQueryNotice)));
            }

            if (args.Has("--json"))
            {
                var summary = new JsonObject
                {
                    ["ok"] = true,
                    ["modelId"] = model.ModelId,
                    ["config"] = configPath,
                    ["durationS"] = duration,
                    ["steps"] = steps,
                    ["stepsPerSecond"] = SimConstants.StepsPerSecond,
                    ["samples"] = sampleCount,
                    ["csv"] = outPath,
                    ["maxAbsTorqueNm"] = maxAbsTorque,
                    ["maxAbsTorqueJoint"] = maxAbsTorqueJoint,
                    ["collisionQuery"] = false,
                    ["collisionQueryNotice"] = CollisionQueryNotice,
                };
                Console.Out.WriteLine(JsonIo.Text(summary));
                return;
            }

            output.Human("机型        " + model.ModelId + "（" + model.DisplayName + "）");
            output.Human("配置        " + configPath);
            output.Human("Δt          1/" + SimConstants.StepsPerSecond + " s（SimConstants，AR-01）");
            output.Human("轨迹        关节正弦：振幅 "
                + CsvFormat.FormatFixed(TrajectoryAmplitudeDeg, 1) + "°（不超过行程 1/4）、频率 "
                + CsvFormat.FormatFixed(TrajectoryFrequencyHz, 2) + " Hz，零位起步");
            output.Human("步/样本     " + steps.ToString(CultureInfo.InvariantCulture) + " 步 / "
                + sampleCount.ToString(CultureInfo.InvariantCulture) + " 样本（每步 1 个）");
            output.Human("峰值力矩    " + CsvFormat.FormatTorque(maxAbsTorque) + " N·m（" + maxAbsTorqueJoint + "）");
            output.Human("末位 TCP    " + CsvFormat.FormatMetresAsMillimetres(finalTcp.Position.X) + " / "
                + CsvFormat.FormatMetresAsMillimetres(finalTcp.Position.Y) + " / "
                + CsvFormat.FormatMetresAsMillimetres(finalTcp.Position.Z) + " mm");
            output.Human("CSV         " + outPath + "（30 列，UTF-8 BOM，CRLF）");
            output.Note("note: " + CollisionQueryNotice);
        }

        /// <summary>Amplitude per joint, capped so a narrow joint travel can never be exceeded.</summary>
        private static double[] BuildAmplitudes(IRobotModel model, double requestedRad)
        {
            var amplitudes = new double[JointVector.Count];
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                JointDescriptor descriptor = model.Joints[joint];
                double quarterTravel = 0.25d * (descriptor.MaxAngle - descriptor.MinAngle);
                amplitudes[joint] = Math.Min(requestedRad, quarterTravel);
            }

            return amplitudes;
        }

        private static string ResolveOutPath(string? requested, string modelId)
        {
            if (!string.IsNullOrWhiteSpace(requested))
            {
                return requested;
            }

            string root = RepoLayout.FindRoot() ?? Environment.CurrentDirectory;
            return Path.Combine(root, "out", modelId + "_sim.csv");
        }

        private static string ResolveConfigPath(string path)
        {
            if (File.Exists(path))
            {
                return path;
            }

            string? root = RepoLayout.FindRoot();
            if (root != null)
            {
                string candidate = RepoLayout.Resolve(root, path);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return path;
        }
    }
}
