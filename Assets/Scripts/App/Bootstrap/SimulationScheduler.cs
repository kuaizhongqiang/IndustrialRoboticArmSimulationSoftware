using System;
using System.Collections.Generic;
using System.Diagnostics;
using RoboSim.App.Scenarios.Abstractions;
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

        /// <summary>Creates a scheduler over the shared instance registry.</summary>
        /// <param name="registry">Instance registry ordered by ascending robot id (AR-09).</param>
        /// <param name="profiler">Optional timing monitor; when supplied, each step is measured.</param>
        public SimulationScheduler(
            IRobotInstanceRegistry registry,
            FrameProfiler profiler = null,
            ISimulationClock clock = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _profiler = profiler;
            _clock = clock;
        }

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
            long startTimestamp = _profiler != null ? Stopwatch.GetTimestamp() : 0L;

            // P-01: execute due commands at the step boundary, before motion, in FIFO order.
            ProcessPendingCommands();

            IReadOnlyList<IRobotInstance> instances = _registry.SnapshotOrdered();

            // P-06: every registered instance advances motion every step, regardless of the
            // scenario status. Scenario supervision (cycle timing, IO, completion) only runs
            // while Running, and ScenarioBase.Advance must no longer own robot motion.
            if (_scenario != null && _scenario.Status == ScenarioStatus.Running)
            {
                _scenario.Advance(fixedDeltaTime);
            }

            for (int index = 0; index < instances.Count; index++)
            {
                instances[index].AdvanceMotion(fixedDeltaTime);
            }

            for (int index = 0; index < instances.Count; index++)
            {
                instances[index].DetectCollision();
                instances[index].ComputeDynamics();
            }

            if (_profiler != null)
            {
                double milliseconds =
                    (Stopwatch.GetTimestamp() - startTimestamp) * 1000d / Stopwatch.Frequency;
                _profiler.RecordStep(milliseconds);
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
            SimulationCommand[] due = _commandQueue.DequeueDue(frame);
            for (int i = 0; i < due.Length; i++)
            {
                _commandExecutor(due[i]);
            }
        }
    }
}
