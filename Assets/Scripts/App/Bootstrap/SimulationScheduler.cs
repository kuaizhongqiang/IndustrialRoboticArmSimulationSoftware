using System;
using System.Collections.Generic;
using System.Diagnostics;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Runs the fixed phase order of AR-09 once per fixed step: motion (scenario or per-instance
    /// advance) then collision then dynamics. Telemetry and event publication run after this
    /// listener because the clock invokes listeners in registration order, which keeps the
    /// documented phase sequence without adding a second scheduling mechanism.
    /// </summary>
    public sealed class SimulationScheduler
    {
        private readonly IRobotInstanceRegistry _registry;
        private readonly FrameProfiler _profiler;
        private IScenario _scenario;
        private int _scenarioRobotId = -1;
        private ISimulationCommandQueue _commandQueue;
        private System.Func<SimulationCommand, bool> _commandExecutor;
        private readonly ISimulationClock _clock;
        private readonly ILogSink _log;
        // Phase tracking uses enum + id (no string allocation on the step hot path); the text
        // form is built only when a fault is reported or CurrentPhase is read.
        private StepPhase _phase = StepPhase.Idle;
        private int _phaseRobotId = -1;
        private SimulationCommand[] _dueBuffer = new SimulationCommand[64];

        private enum StepPhase
        {
            Idle,
            Commands,
            Snapshot,
            Scenario,
            Motion,
            Collision,
            Dynamics,
            Profiler,
        }

        /// <summary>Creates a scheduler over the shared instance registry.</summary>
        /// <param name="registry">Instance registry ordered by ascending robot id (AR-09).</param>
        /// <param name="profiler">Optional timing monitor; when supplied, each step is measured.</param>
        /// <param name="clock">Authoritative clock used to resolve due commands.</param>
        /// <param name="log">Optional log sink; receives phase context when a step phase throws.</param>
        public SimulationScheduler(
            IRobotInstanceRegistry registry,
            FrameProfiler profiler = null,
            ISimulationClock clock = null,
            ILogSink log = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _profiler = profiler;
            _clock = clock;
            _log = log;
        }

        /// <summary>Name of the phase currently executing inside <see cref="OnStep"/>.</summary>
        public string CurrentPhase => FormatPhase();

        /// <summary>Scenario advanced in the motion phase; null when only the raw clock runs.</summary>
        public IScenario Scenario => _scenario;

        /// <summary>
        /// Installs the deferred command queue and its executor. Commands are dequeued at the
        /// step boundary so their effective frame is deterministic (P-01 / O-1).
        /// </summary>
        /// <param name="queue">Command queue; null disables command processing.</param>
        /// <param name="executor">Executes one command; returns false on a handled failure.</param>
        public void SetCommandExecutor(
            ISimulationCommandQueue queue, System.Func<SimulationCommand, bool> executor)
        {
            _commandQueue = queue;
            _commandExecutor = executor;
        }

        /// <summary>
        /// Attaches the scenario driven by this scheduler. The robot id is needed because
        /// <see cref="IScenario.Advance"/> already advances its own instance; the remaining
        /// instances are advanced here so multi-instance scenes keep working.
        /// </summary>
        /// <param name="scenario">Scenario to advance; null detaches.</param>
        /// <param name="robotId">Robot id owned by the scenario.</param>
        public void SetScenario(IScenario scenario, int robotId)
        {
            _scenario = scenario;
            _scenarioRobotId = scenario == null ? -1 : robotId;
        }

        /// <summary>Clock step listener: motion → collision → dynamics for every instance.</summary>
        /// <param name="fixedDeltaTime">Fixed step duration in seconds.</param>
        public void OnStep(double fixedDeltaTime)
        {
            try
            {
                StepCore(fixedDeltaTime);
            }
            catch (Exception exception)
            {
                // Issue #165: carry the failing phase and the full exception so a runtime fault
                // names its origin (the clock listener wrapper only knows that a listener threw).
                _log?.Log(LogSeverity.Error, ErrorCodes.M9Performance,
                    "Scheduler step failed in phase '" + FormatPhase() + "': " + exception);
                throw;
            }
            finally
            {
                _phase = StepPhase.Idle;
                _phaseRobotId = -1;
            }
        }

        private void StepCore(double fixedDeltaTime)
        {
            long startTimestamp = _profiler != null ? Stopwatch.GetTimestamp() : 0L;

            // P-01: execute due commands at the step boundary, before motion, in FIFO order.
            _phase = StepPhase.Commands;
            ProcessPendingCommands();

            _phase = StepPhase.Snapshot;
            IReadOnlyList<IRobotInstance> instances = _registry.SnapshotOrdered();

            // P-06: every registered instance advances motion every step, regardless of the
            // scenario status. Scenario supervision (cycle timing, IO, completion) only runs
            // while Running, and ScenarioBase.Advance must no longer own robot motion.
            if (_scenario != null && _scenario.Status == ScenarioStatus.Running)
            {
                _phase = StepPhase.Scenario;
                _scenario.Advance(fixedDeltaTime);
            }

            for (int index = 0; index < instances.Count; index++)
            {
                _phase = StepPhase.Motion;
                _phaseRobotId = instances[index].RobotId;
                instances[index].AdvanceMotion(fixedDeltaTime);
            }

            for (int index = 0; index < instances.Count; index++)
            {
                _phase = StepPhase.Collision;
                _phaseRobotId = instances[index].RobotId;
                instances[index].DetectCollision();
                _phase = StepPhase.Dynamics;
                instances[index].ComputeDynamics();
            }

            if (_profiler != null)
            {
                _phase = StepPhase.Profiler;
                _phaseRobotId = -1;
                double milliseconds =
                    (Stopwatch.GetTimestamp() - startTimestamp) * 1000d / Stopwatch.Frequency;
                _profiler.RecordStep(milliseconds);
            }
        }

        private string FormatPhase()
        {
            switch (_phase)
            {
                case StepPhase.Idle: return "idle";
                case StepPhase.Commands: return "commands";
                case StepPhase.Snapshot: return "snapshot";
                case StepPhase.Scenario: return "scenario";
                case StepPhase.Motion: return "motion#" + _phaseRobotId;
                case StepPhase.Collision: return "collision#" + _phaseRobotId;
                case StepPhase.Dynamics: return "dynamics#" + _phaseRobotId;
                case StepPhase.Profiler: return "profiler";
                default: return "unknown";
            }
        }

        /// <summary>
        /// Executes commands that are due at the current frame in FIFO order. Called by
        /// <see cref="OnStep"/> at the step boundary while Running, and directly by the host on
        /// frames where the clock produces no step (Paused/Stopped) so that <c>sim.resume</c>,
        /// <c>sim.step</c>, <c>telemetry.export</c> and other commands cannot deadlock in the queue.
        /// </summary>
        public void ProcessPendingCommands()
        {
            if (_commandQueue == null || _commandExecutor == null)
            {
                return;
            }

            long frame = _clock != null ? _clock.FrameIndex : long.MaxValue;
            // Size the buffer to cover every currently queued command exactly like the old
            // drain-then-execute semantics, without allocating in the steady state.
            int pending = _commandQueue.Count;
            if (pending > _dueBuffer.Length)
            {
                int capacity = _dueBuffer.Length;
                while (capacity < pending)
                {
                    capacity *= 2;
                }
                _dueBuffer = new SimulationCommand[capacity];
            }
            int dueCount = _commandQueue.DequeueDue(frame, _dueBuffer);
            for (int i = 0; i < dueCount; i++)
            {
                _commandExecutor(_dueBuffer[i]);
            }
        }
    }
}
