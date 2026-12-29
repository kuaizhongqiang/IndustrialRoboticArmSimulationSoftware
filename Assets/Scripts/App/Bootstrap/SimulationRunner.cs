using System;
using RoboSim.Core;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Headless full-speed driver (stage D / #126): calls the same <see cref="SimulationHost.Tick"/>
    /// and fixed-step scheduler as the render loop without any rendering, for CLI and batch
    /// verification. Each call advances one fixed step (Δt, TimeScale 1) so a run reaches the
    /// same frame sequence as frame-by-frame execution for the same input.
    /// </summary>
    public static class SimulationRunner
    {
        /// <summary>Default hard step budget (about 5.8 hours of simulated time at 240 Hz).</summary>
        public const long DefaultStepBudget = 5000000L;

        /// <summary>Runs fixed steps until <paramref name="until"/> returns true or the budget is reached.</summary>
        /// <param name="host">Composition root whose clock/scheduler/managers are already wired.</param>
        /// <param name="until">Stop predicate evaluated before each step (e.g. scenario finished).</param>
        /// <param name="stepBudget">Maximum fixed steps to execute (non-negative).</param>
        /// <returns>Number of fixed steps actually executed.</returns>
        public static long RunUntil(SimulationHost host, Func<bool> until, long stepBudget = DefaultStepBudget)
        {
            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }
            if (until == null)
            {
                throw new ArgumentNullException(nameof(until));
            }
            if (stepBudget < 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(stepBudget), "Step budget must be non-negative.");
            }

            // Headless full-speed is defined at the canonical 1x rate: the same Δt and the same
            // frame sequence as frame-by-frame execution (interactive fast-forward is separate).
            if (host.Clock.TimeScale != 1d)
            {
                host.Clock.SetTimeScale(1d);
            }
            if (host.Clock.State != SimulationState.Running)
            {
                host.Clock.Start();
            }

            long steps = 0L;
            while (steps < stepBudget && !until())
            {
                long before = host.Clock.FrameIndex;
                host.Tick(SimConstants.DeltaTime);
                long advanced = host.Clock.FrameIndex - before;
                steps += advanced;
                if (advanced == 0L && host.Clock.State != SimulationState.Running)
                {
                    break;
                }
            }
            return steps;
        }

        /// <summary>Runs exactly <paramref name="stepBudget"/> fixed steps (or stops if the clock leaves Running).</summary>
        /// <param name="host">Composition root whose clock/scheduler/managers are already wired.</param>
        /// <param name="stepBudget">Number of fixed steps to execute.</param>
        /// <returns>Number of fixed steps actually executed.</returns>
        public static long RunSteps(SimulationHost host, long stepBudget) =>
            RunUntil(host, () => false, stepBudget);
    }
}
