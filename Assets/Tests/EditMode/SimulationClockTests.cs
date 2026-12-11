using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.World.Simulation;

namespace RoboSim.Tests.EditMode
{
    /// <summary>MS0 smoke tests for deterministic clock semantics.</summary>
    public sealed class SimulationClockTests
    {
        private sealed class NullLog : ILogSink
        {
            public void Log(LogSeverity severity, string code, string message) { }
        }

        [Test]
        public void StepOnce_FromStopped_ExecutesExactlyOneStep()
        {
            var clock = new SimulationClock(new NullLog());
            int steps = 0;
            clock.SetStepCallback(_ => steps++);

            clock.StepOnce();

            Assert.That(steps, Is.EqualTo(1));
            Assert.That(clock.FrameIndex, Is.EqualTo(1L));
            Assert.That(clock.SimulationTime, Is.EqualTo(SimConstants.DeltaTime));
            Assert.That(clock.State, Is.EqualTo(RoboSim.World.Simulation.Abstractions.SimulationState.Paused));
        }

        [Test]
        public void Tick_ClampsToMaxSubSteps()
        {
            var clock = new SimulationClock(new NullLog());
            int steps = 0;
            clock.SetStepCallback(_ => steps++);
            clock.Start();

            clock.Tick(10d);

            Assert.That(steps, Is.EqualTo(SimConstants.MaxSubSteps));
            Assert.That(clock.RenderAlpha, Is.EqualTo(0d));
        }
    }
}
