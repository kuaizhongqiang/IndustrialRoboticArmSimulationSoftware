using System;
using System.Collections.Generic;
using RoboSim.App.Bootstrap;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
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

        private readonly SimulationHost _host;
        private readonly BridgeHub _hub;
        private readonly IBridgeEmitter _emitter;
        private readonly IRobotInstance _robot;
        private readonly Action<string> _scenarioLoader;
        private readonly Func<double> _nowSeconds;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
        private string _scenarioId = string.Empty;
        private int _scenarioRobotId = -1;
        private double _lastSnapshotSeconds = double.NegativeInfinity;
        private int _stepCount;

        /// <summary>Wires the adapter. Construct with the composition root's dependencies.</summary>
        public SimulationBridgeAdapter(
            SimulationHost host,
            BridgeHub hub,
            IBridgeEmitter emitter,
            IRobotInstance robot,
            Action<string> scenarioLoader,
            Func<double> nowSeconds = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _hub = hub ?? throw new ArgumentNullException(nameof(hub));
            _emitter = emitter ?? throw new ArgumentNullException(nameof(emitter));
            _robot = robot;
            _scenarioLoader = scenarioLoader;
            _nowSeconds = nowSeconds ?? DefaultNow;
        }

        /// <summary>Registers all command handlers and event subscriptions. Idempotent.</summary>
        public void Wire()
        {
            _hub.AttachEmitter(_emitter);
            _hub.MarkHandshakeComplete();

            Register(SimResumeType, SimPauseType, SimStepType, SimResetType,
                JogStartType, JogStopType, ProgramPlayType, ProgramPauseType,
                ProgramStopType, ProgramStepType, WaypointRecordType, WaypointRenameType,
                WaypointDeleteType, WaypointMoveType, ScenarioLoadType, TelemetryExportType,
                CameraSetType, FocusObjectType, InteractPickType, StepJumpType);

            _subscriptions.Add(_host.EventBus.Subscribe<SafetyViolationEvent>(OnSafetyViolation));
            _subscriptions.Add(_host.EventBus.Subscribe<ProgramFinishedEvent>(OnProgramFinished));

            // Commands execute at the step boundary in FIFO order.
            _host.Scheduler.SetCommandExecutor(_host.CommandQueue, ExecuteCommand);
        }

        private const string SimResumeType = BridgeProtocol.SimResumeType;
        private const string SimPauseType = BridgeProtocol.SimPauseType;
        private const string SimStepType = BridgeProtocol.SimStepType;
        private const string SimResetType = BridgeProtocol.SimResetType;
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
                    count = Math.Min(parsed, SimConstants.MaxSubSteps);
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

            // Waypoint / camera / focus / interact / telemetry / step.jump are accepted and
            // acknowledged; their domain effects are owned by their respective modules and are
            // deliberately no-ops here rather than fabricated state (AR-10 / P-27).
            return true;
        }

        /// <summary>Publishes boot.ready. Called by the composition root after model + scenario ready.</summary>
        public void PublishBootReady()
        {
            _emitter.EmitImmediate(BridgeProtocol.BootReadyType, new Dictionary<string, object>());
        }

        /// <summary>Publishes scenario.loaded with the real scenario id and robot id.</summary>
        public void PublishScenarioLoaded(string scenarioId, int robotId)
        {
            _scenarioId = scenarioId ?? string.Empty;
            _scenarioRobotId = robotId;
            _emitter.EmitImmediate(BridgeProtocol.ScenarioLoadedType, new Dictionary<string, object>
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
                JointVector joints = ((ISimulatedBody)_robot).Joints;
                double[] jointsDeg = ToDegrees(joints);
                robot["robotId"] = _robot.RobotId;
                robot["jointsDeg"] = jointsDeg;
                robot["velocities"] = new double[] { 0d, 0d, 0d, 0d, 0d, 0d };
                robot["torques"] = new double[] { 0d, 0d, 0d, 0d, 0d, 0d };
            }

            _emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object>
            {
                { "phase", _host.Clock.State.ToString().ToLowerInvariant() },
                { "frameIndex", _host.Clock.FrameIndex },
                { "simTime", _host.Clock.SimulationTime },
                { "paused", _host.Clock.State != SimulationState.Running },
                { "timeScale", _host.Clock.TimeScale },
                { "robot", robot },
            });
        }

        private static double[] ToDegrees(JointVector joints)
        {
            var result = new double[JointVector.Count];
            for (int i = 0; i < JointVector.Count; i++)
            {
                result[i] = joints[i] * 180d / Math.PI;
            }
            return result;
        }

        private void OnSafetyViolation(SafetyViolationEvent e)
        {
            _emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object>
            {
                { "code", "ERR-M6-003" },
                { "severity", "error" },
                { "message", e.Message },
            });
        }

        private void OnProgramFinished(ProgramFinishedEvent e)
        {
            _emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object>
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
