using System;
using System.Collections.Generic;
using System.Diagnostics;
using RoboSim.App.Scenarios.Abstractions;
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

        /// <summary>Creates a scheduler over the shared instance registry.</summary>
        /// <param name="registry">Instance registry ordered by ascending robot id (AR-09).</param>
        /// <param name="profiler">Optional timing monitor; when supplied, each step is measured.</param>
        public SimulationScheduler(IRobotInstanceRegistry registry, FrameProfiler profiler = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _profiler = profiler;
        }

        /// <summary>Scenario advanced in the motion phase; null when only the raw clock runs.</summary>
        public IScenario Scenario => _scenario;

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

            IReadOnlyList<IRobotInstance> instances = _registry.SnapshotOrdered();

            if (_scenario != null)
            {
                if (_scenario.Status == ScenarioStatus.Running)
                {
                    _scenario.Advance(fixedDeltaTime);
                }

                for (int index = 0; index < instances.Count; index++)
                {
                    if (instances[index].RobotId != _scenarioRobotId)
                    {
                        instances[index].AdvanceMotion(fixedDeltaTime);
                    }
                }
            }
            else
            {
                for (int index = 0; index < instances.Count; index++)
                {
                    instances[index].AdvanceMotion(fixedDeltaTime);
                }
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
    }
}
