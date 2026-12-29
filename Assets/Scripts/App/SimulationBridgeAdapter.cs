using System;
using System.Collections.Generic;
using RoboSim.App.Camera;
using RoboSim.App.Bootstrap;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App
{
    /// <summary>
    /// Vertical-slice adapter between the bridge (L2) and the simulation host (L3). P-01 / O-1:
    /// every declared command is registered and applied at a deterministic step boundary, engine
    /// events are translated to bridge facts, and state.snapshot is published on a throttled cadence.
    /// </summary>
    public sealed class SimulationBridgeAdapter
    {
        private const double SnapshotIntervalSeconds = 0.05d;
        private const double RadiansToDegrees = 180d / System.Math.PI;
        private const double MillimetresPerMetre = 1000d;
        private const int TelemetryChunkBytes = 32768;

        private readonly SimulationHost _host;
        private readonly BridgeHub _hub;
        private readonly IBridgeEmitter _emitter;
        private readonly IRobotInstance _robot;
        private readonly Action<string> _scenarioLoader;
        private readonly Func<double> _nowSeconds;
        private readonly ICameraOrbitTarget _camera;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private string _scenarioId = string.Empty;
        private int _scenarioRobotId = -1;
        private double _lastSnapshotSeconds = double.NegativeInfinity;
        private int _stepCount;

        /// <summary>Error code when <c>camera.set</c> cannot be applied (camera rig unavailable or parameters invalid).</summary>
        public const string CameraRejectedCode = "ERR-R5-002";

        /// <summary>Wires the adapter. Construct with the composition root's dependencies.</summary>
        public SimulationBridgeAdapter(
            SimulationHost host,
            BridgeHub hub,
            IBridgeEmitter emitter,
            IRobotInstance robot,
            Action<string> scenarioLoader,
            Func<double> nowSeconds = null,
            ICameraOrbitTarget camera = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _hub = hub ?? throw new ArgumentNullException(nameof(hub));
            _emitter = emitter ?? throw new ArgumentNullException(nameof(emitter));
            _robot = robot;
            _scenarioLoader = scenarioLoader;
            _nowSeconds = nowSeconds ?? DefaultNow;
            _camera = camera;
        }

        /// <summary>Registers all command handlers and event subscriptions. Idempotent.</summary>
        public void Wire()
        {
            // The bridge owns the current emitter (SetTransport may replace it at any time); only
            // adopt the constructor emitter when the hub has none yet (headless tests).
            if (_hub.Emitter == null)
            {
                _hub.AttachEmitter(_emitter);
            }

            _hub.MarkHandshakeComplete();

            Register(SimResumeType, SimPauseType, SimStepType, SimResetType,
                JogStartType, JogStopType, ProgramPlayType, ProgramPauseType,
                ProgramStopType, ProgramStepType, WaypointRecordType, WaypointRenameType,
                WaypointDeleteType, WaypointMoveType, ScenarioLoadType, TelemetryExportType,
                FocusObjectType, InteractPickType, StepJumpType);

            // Stage D / #126: time scale is validated before replying so invalid values get a
            // command.result failure instead of being silently ignored; it changes only how many
            // fixed steps a frame runs, never Δt.
            _hub.RegisterCommand(SimTimeScaleType, HandleTimeScale);

            // W5/Q25: camera.set is a real orbit position intent mapped onto the Cinemachine
            // virtual camera, applied immediately (presentation state, not simulation state).
            // Only when no camera service is injected does the legacy acknowledged no-op remain.
            if (_camera != null)
            {
                _hub.RegisterCommand(CameraSetType, HandleCameraSet);
            }
            else
            {
                Register(CameraSetType);
            }

            _subscriptions.Add(_host.EventBus.Subscribe<SafetyViolationEvent>(OnSafetyViolation));
            _subscriptions.Add(_host.EventBus.Subscribe<ProgramFinishedEvent>(OnProgramFinished));

            // Commands execute at the step boundary in FIFO order.
            _host.Scheduler.SetCommandExecutor(_host.CommandQueue, ExecuteCommand);
        }

        private IBridgeEmitter ActiveEmitter => _hub.Emitter ?? _emitter;

        private const string SimResumeType = BridgeProtocol.SimResumeType;
        private const string SimPauseType = BridgeProtocol.SimPauseType;
        private const string SimStepType = BridgeProtocol.SimStepType;
        private const string SimResetType = BridgeProtocol.SimResetType;
        private const string SimTimeScaleType = BridgeProtocol.SimTimeScaleType;
        private const string JogStartType = BridgeProtocol.JogStartType;
        private const string JogStopType = BridgeProtocol.JogStopType;
        private const string ProgramPlayType = BridgeProtocol.ProgramPlayType;
        private const string ProgramPauseType = BridgeProtocol.ProgramPauseType;
        private const string ProgramStopType = BridgeProtocol.ProgramStopType;
        private const string ProgramStepType = BridgeProtocol.ProgramStepType;
        private const string WaypointRecordType = BridgeProtocol.WaypointRecordType;
        private const string WaypointRenameType = BridgeProtocol.WaypointRenameType;
        private const string WaypointDeleteType = BridgeProtocol.WaypointDeleteType;
        private const string WaypointMoveType = BridgeProtocol.WaypointMoveType;
        private const string ScenarioLoadType = BridgeProtocol.ScenarioLoadType;
        private const string TelemetryExportType = BridgeProtocol.TelemetryExportType;
        private const string CameraSetType = BridgeProtocol.CameraSetType;
        private const string FocusObjectType = BridgeProtocol.FocusObjectType;
        private const string InteractPickType = BridgeProtocol.InteractPickType;
        private const string StepJumpType = BridgeProtocol.StepJumpType;

        private void Register(params string[] types)
        {
            for (int i = 0; i < types.Length; i++)
            {
                string type = types[i];
                _hub.RegisterCommand(type, envelope => Enqueue(envelope, type));
            }
        }

        private CommandResult Enqueue(BridgeEnvelope envelope, string type)
        {
            _host.CommandQueue.Enqueue(new SimulationCommand(
                envelope.Id, type, _host.Clock.FrameIndex, envelope.PayloadJson));
            return CommandResult.Success(null);
        }

        /// <summary>Executes one dequeued command. Returns true on success.</summary>
        /// <param name="command">Command to execute at the current step boundary.</param>
        /// <returns>True when applied.</returns>
        public bool ExecuteCommand(SimulationCommand command)
        {
            string type = command.Type;
            if (type == SimResumeType) { _host.Clock.Start(); return true; }
            if (type == SimPauseType) { _host.Clock.Pause(); return true; }
            if (type == SimStepType)
            {
                BridgePayloadReader reader;
                int count = 1;
                if (BridgePayloadReader.TryCreate(command.Payload, out reader, out _) &&
                    reader.TryGetInt("count", out int parsed) && parsed > 0)
                {
                    count = Math.Min(parsed, SimConstants.MaxSubStepsAtScale(_host.Clock.TimeScale));
                }
                for (int i = 0; i < count; i++) { _host.Clock.StepOnce(); }
                return true;
            }
            if (type == SimResetType)
            {
                _host.Clock.Stop();
                _robot?.ResetToInitial();
                return true;
            }
            if (type == ProgramPlayType) { _robot?.ProgramPlayer.Play(); return true; }
            if (type == ProgramPauseType) { _robot?.ProgramPlayer.Pause(); return true; }
            if (type == ProgramStopType) { _robot?.ProgramPlayer.Stop(); return true; }
            if (type == ProgramStepType) { _robot?.ProgramPlayer.StepInstruction(); return true; }

            if (type == JogStartType)
            {
                if (_robot == null || !BridgePayloadReader.TryCreate(command.Payload, out var r, out _))
                {
                    return false;
                }
                JogMode mode = r.TryGetString("frame", out string frame) &&
                               string.Equals(frame, "world", StringComparison.OrdinalIgnoreCase)
                    ? JogMode.Cartesian
                    : JogMode.Joint;
                if (r.TryGetInt("axis", out int axis) &&
                    r.TryGetInt("direction", out int dir) &&
                    r.TryGetDouble("speedScale", out double scale))
                {
                    _robot.Jog.Begin(mode, axis, dir, scale);
                    return true;
                }
                return false;
            }
            if (type == JogStopType)
            {
                if (_robot == null) { return false; }
                _robot.Jog.End();
                return true;
            }

            if (type == ScenarioLoadType)
            {
                if (_scenarioLoader == null ||
                    !BridgePayloadReader.TryCreate(command.Payload, out var r, out _) ||
                    !r.TryGetString("scenarioId", out string id))
                {
                    return false;
                }
                _scenarioLoader(id);
                return true;
            }

            if (type == TelemetryExportType)
            {
                return TryExportTelemetry();
            }

            // Waypoint / focus / interact / step.jump are accepted and
            // acknowledged; their domain effects are owned by their respective modules and are
            // deliberately no-ops here rather than fabricated state (AR-10 / P-27).
            return true;
        }

        /// <summary>
        /// Stage D / #126: applies <c>sim.timeScale {scale}</c> (0.25–8). Out-of-range or malformed
        /// payloads are rejected with <c>ERR-M11-001</c> so the page can surface a stable failure.
        /// </summary>
        private CommandResult HandleTimeScale(BridgeEnvelope envelope)
        {
            if (!BridgePayloadReader.TryCreate(envelope.PayloadJson, out BridgePayloadReader reader, out string parseError))
            {
                return CommandResult.Failure(envelope.Id, RoboSim.Core.Diagnostics.ErrorCodes.M11MalformedMessage,
                    "Payload of 'sim.timeScale' rejected: " + parseError + ".");
            }
            if (!reader.TryGetDouble("scale", out double scale)
                || double.IsNaN(scale) || double.IsInfinity(scale)
                || scale < SimConstants.MinTimeScale || scale > SimConstants.MaxTimeScale)
            {
                return CommandResult.Failure(envelope.Id, RoboSim.Core.Diagnostics.ErrorCodes.M11MalformedMessage,
                    "Payload of 'sim.timeScale' requires scale in ["
                    + SimConstants.MinTimeScale + ", " + SimConstants.MaxTimeScale + "].");
            }
            _host.Clock.SetTimeScale(scale);
            return CommandResult.Success(envelope.Id);
        }

        /// <summary>
        /// W5: applies a <c>camera.set {yaw, pitch, distance, target[3]}</c> command to the camera
        /// service and returns an immediate command reply (validated before replying ok).
        /// </summary>
        private CommandResult HandleCameraSet(BridgeEnvelope envelope)
        {
            if (!BridgePayloadReader.TryCreate(envelope.PayloadJson, out BridgePayloadReader reader, out string parseError))
            {
                return CommandResult.Failure(envelope.Id, RoboSim.Core.Diagnostics.ErrorCodes.M11MalformedMessage,
                    "Payload of 'camera.set' rejected: " + parseError + ".");
            }

            if (!reader.TryGetDouble("yaw", out double yaw) ||
                !reader.TryGetDouble("pitch", out double pitch) ||
                !reader.TryGetDouble("distance", out double distance) ||
                !reader.TryGetDoubleArray("target", out double[] target) ||
                target.Length != 3)
            {
                return CommandResult.Failure(envelope.Id, RoboSim.Core.Diagnostics.ErrorCodes.M11MalformedMessage,
                    "Payload of 'camera.set' requires yaw, pitch, distance and target[3].");
            }

            if (_camera == null || !_camera.ApplyOrbit(yaw, pitch, distance, new Double3(target[0], target[1], target[2])))
            {
                return CommandResult.Failure(envelope.Id, CameraRejectedCode,
                    "Orbit camera is unavailable or its parameters are invalid.");
            }

            return CommandResult.Success(envelope.Id);
        }

        /// <summary>
        /// P-01: serializes the recorded CSV with the deterministic exporter and emits it as
        /// <c>telemetry.data</c> chunks (base64) for the page Blob download (AR-13). No filesystem
        /// access; every chunk is emitted immediately so multi-chunk payloads cannot be merged away.
        /// </summary>
        private bool TryExportTelemetry()
        {
            ITelemetryRecorder recorder = _host.Recorder;
            IReadOnlyList<TelemetrySample> samples = recorder.Buffer;
            int divisor = recorder.SampleEveryNSteps > 0 ? recorder.SampleEveryNSteps : 1;
            var metadata = new ExportMetadata(
                _robot?.Model?.ModelId ?? string.Empty,
                SimConstants.StepsPerSecond,
                divisor,
                "0.1.0",
                string.Empty,
                false,
                new Double3(0d, 0d, -SimConstants.Gravity));
            var options = new TelemetryOptions
            {
                SampleEveryNSteps = divisor,
                RecordTorque = true,
                RecordTcpPose = true,
                RecordCycleTime = true,
                MaxSamples = SimConstants.DefaultMaxSamples,
            };

            byte[] document;
            try
            {
                document = new CsvExporter().ExportToBytes(samples, metadata, options);
            }
            catch (Exception)
            {
                return false;
            }

            int chunkCount = System.Math.Max(
                1, (document.Length + TelemetryChunkBytes - 1) / TelemetryChunkBytes);
            for (int index = 0; index < chunkCount; index++)
            {
                int offset = index * TelemetryChunkBytes;
                int length = System.Math.Min(TelemetryChunkBytes, document.Length - offset);
                string base64 = Convert.ToBase64String(document, offset, length);
                ActiveEmitter.EmitImmediate(BridgeProtocol.TelemetryDataType, new Dictionary<string, object>
                {
                    { "chunkIndex", index },
                    { "chunkCount", chunkCount },
                    { "encoding", "base64" },
                    { "bytes", base64 },
                });
            }
            return true;
        }

        /// <summary>Publishes boot.ready. Called by the composition root after model + scenario ready.</summary>
        public void PublishBootReady()
        {
            ActiveEmitter.EmitImmediate(BridgeProtocol.BootReadyType, new Dictionary<string, object>());
        }

        /// <summary>Publishes scenario.loaded with the real scenario id and robot id.</summary>
        public void PublishScenarioLoaded(string scenarioId, int robotId)
        {
            _scenarioId = scenarioId ?? string.Empty;
            _scenarioRobotId = robotId;
            ActiveEmitter.EmitImmediate(BridgeProtocol.ScenarioLoadedType, new Dictionary<string, object>
            {
                { "scenarioId", _scenarioId },
                { "robotId", robotId },
            });
        }

        /// <summary>Publishes state.snapshot at most once per 50 ms, and flushes due merged streams.</summary>
        public void Pump()
        {
            double now = _nowSeconds();
            if (now - _lastSnapshotSeconds >= SnapshotIntervalSeconds)
            {
                _lastSnapshotSeconds = now;
                EmitSnapshot();
            }
            // Merged-stream flushing is owned by BridgeBehaviour.Update per rendered frame.
        }

        private void EmitSnapshot()
        {
            var robot = new Dictionary<string, object>();
            if (_robot != null)
            {
                ISimulatedBody body = (ISimulatedBody)_robot;
                robot["robotId"] = _robot.RobotId;
                robot["jointsDeg"] = ToDegrees(body.Joints);
                robot["velocities"] = ToDegrees(_robot.JointVelocities);
                robot["torques"] = ToArray(_robot.JointTorques);

                Pose tcp = _robot.TcpPose;
                Double3 rpy = RotationToRpyDegrees(tcp.Rotation);
                robot["tcp"] = new Dictionary<string, object>
                {
                    { "xMm", tcp.Position.X * MillimetresPerMetre },
                    { "yMm", tcp.Position.Y * MillimetresPerMetre },
                    { "zMm", tcp.Position.Z * MillimetresPerMetre },
                    { "rxDeg", rpy.X },
                    { "ryDeg", rpy.Y },
                    { "rzDeg", rpy.Z },
                    { "toolName", _robot.Model?.Tool?.Name ?? string.Empty },
                };
            }

            BridgeStats stats = _hub.Stats;
            ActiveEmitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object>
            {
                { "phase", _host.Clock.State.ToString().ToLowerInvariant() },
                { "frameIndex", _host.Clock.FrameIndex },
                { "simTime", _host.Clock.SimulationTime },
                { "paused", _host.Clock.State != SimulationState.Running },
                { "timeScale", _host.Clock.TimeScale },
                { "lastSubSteps", _host.Clock.LastSubSteps },
                { "droppedFrames", _host.Clock.DroppedFrames },
                { "robot", robot },
                {
                    "bridge", new Dictionary<string, object>
                    {
                        { "sent", stats.Sent },
                        { "dropped", stats.Dropped },
                        { "malformed", stats.Malformed },
                        { "unknown", stats.Unknown },
                        { "unattached", stats.Unattached },
                    }
                },
                { "perf", BuildPerfSnapshot(_host.Profiler) },
            });
        }

        private static Dictionary<string, object> BuildPerfSnapshot(FrameProfiler profiler)
        {
            return new Dictionary<string, object>
            {
                { "stepMeanMs", profiler.StepMeanMs },
                { "stepP95Ms", profiler.StepP95Ms },
                { "stepP99Ms", profiler.StepP99Ms },
                { "stepMaxMs", profiler.StepMaxMs },
                { "frameMeanMs", profiler.FrameMeanMs },
                { "frameP95Ms", profiler.FrameP95Ms },
                { "frameP99Ms", profiler.FrameP99Ms },
                { "frameMaxMs", profiler.FrameMaxMs },
                { "stepSamples", profiler.StepSampleCount },
                { "frameSamples", profiler.FrameSampleCount },
            };
        }

        private static double[] ToDegrees(JointVector joints)
        {
            var result = new double[JointVector.Count];
            for (int i = 0; i < JointVector.Count; i++)
            {
                result[i] = joints[i] * RadiansToDegrees;
            }
            return result;
        }

        private static double[] ToArray(JointVector vector)
        {
            var result = new double[JointVector.Count];
            for (int i = 0; i < JointVector.Count; i++)
            {
                result[i] = vector[i];
            }
            return result;
        }

        /// <summary>Extracts intrinsic Z-Y-X (RPY) degrees from a rotation quaternion.</summary>
        private static Double3 RotationToRpyDegrees(QuaternionD rotation)
        {
            Matrix3 matrix = rotation.ToMatrix3();
            double sinPitch = -matrix[2, 0];
            if (sinPitch > 1d) sinPitch = 1d;
            if (sinPitch < -1d) sinPitch = -1d;
            double pitch = System.Math.Asin(sinPitch);
            double roll;
            double yaw;
            if (System.Math.Abs(sinPitch) < 1d - 1e-9d)
            {
                roll = System.Math.Atan2(matrix[2, 1], matrix[2, 2]);
                yaw = System.Math.Atan2(matrix[1, 0], matrix[0, 0]);
            }
            else
            {
                roll = System.Math.Atan2(-matrix[0, 1], matrix[1, 1]);
                yaw = 0d;
            }
            return new Double3(roll * RadiansToDegrees, pitch * RadiansToDegrees, yaw * RadiansToDegrees);
        }

        private void OnSafetyViolation(SafetyViolationEvent e)
        {
            ActiveEmitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object>
            {
                { "code", "ERR-M6-003" },
                { "severity", "error" },
                { "message", e.Message },
            });
        }

        private void OnProgramFinished(ProgramFinishedEvent e)
        {
            ActiveEmitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object>
            {
                { "code", "program.finished" },
                { "severity", "info" },
                { "message", e.ProgramId },
            });
        }

        /// <summary>Releases event subscriptions. Call from the owning MonoBehaviour's OnDestroy.</summary>
        public void Dispose()
        {
            for (int i = 0; i < _subscriptions.Count; i++)
            {
                _subscriptions[i].Dispose();
            }
            _subscriptions.Clear();
        }

        private static double DefaultNow() =>
            System.Diagnostics.Stopwatch.GetTimestamp() /
            (double)System.Diagnostics.Stopwatch.Frequency;
    }
}
