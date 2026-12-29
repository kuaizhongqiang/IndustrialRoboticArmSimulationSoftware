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

        [Test]
        public void SetTimeScale_AcceptsConfiguredRange_AndRejectsOutOfRange()
        {
            var clock = new SimulationClock(new NullLog());
            foreach (double accepted in new[] { SimConstants.MinTimeScale, 0.5d, 1d, 2d, 4d, SimConstants.MaxTimeScale })
            {
                clock.SetTimeScale(accepted);
                Assert.That(clock.TimeScale, Is.EqualTo(accepted));
            }

            foreach (double rejected in new[] { 0d, -1d, 0.1d, 8.1d, double.NaN, double.PositiveInfinity })
            {
                Assert.Throws<System.ArgumentOutOfRangeException>(() => clock.SetTimeScale(rejected),
                    "scale " + rejected + " must be rejected");
            }
            Assert.That(clock.TimeScale, Is.EqualTo(SimConstants.MaxTimeScale));
        }

        [Test]
        public void Tick_FastForward_ScalesSubStepsWithoutChangingDeltaTime()
        {
            var clock = new SimulationClock(new NullLog());
            int steps = 0;
            clock.SetStepCallback(_ => steps++);
            clock.Start();
            clock.SetTimeScale(4d);

            clock.Tick(1d / 60d);

            Assert.That(steps, Is.EqualTo(16), "4x at 60 FPS is 16 fixed sub-steps");
            Assert.That(clock.LastSubSteps, Is.EqualTo(16));
            Assert.That(clock.FrameIndex, Is.EqualTo(16L));
            Assert.That(clock.DeltaTime, Is.EqualTo(1d / 240d), "fast-forward never scales the fixed step");
            Assert.That(clock.DroppedFrames, Is.EqualTo(0L));

            clock.SetTimeScale(8d);
            clock.Tick(1d / 30d);
            Assert.That(clock.LastSubSteps, Is.EqualTo(64), "8x at 30 FPS hits the scaled budget exactly");
            Assert.That(clock.DroppedFrames, Is.EqualTo(0L));
        }

        [Test]
        public void Tick_ExceedsScaledBudget_DropsAndCountsWithoutAccumulating()
        {
            var clock = new SimulationClock(new NullLog());
            int steps = 0;
            clock.SetStepCallback(_ => steps++);
            clock.Start();
            clock.SetTimeScale(8d);

            clock.Tick(1d); // capped to MaxRealDelta 0.1 s * 8 = 0.8 s = 192 requested steps

            int expected = SimConstants.MaxSubStepsAtScale(8d);
            Assert.That(expected, Is.EqualTo(64));
            Assert.That(steps, Is.EqualTo(expected));
            Assert.That(clock.LastSubSteps, Is.EqualTo(expected));
            Assert.That(clock.DroppedFrames, Is.EqualTo(1L));
            Assert.That(clock.RenderAlpha, Is.EqualTo(0d), "excess real time is discarded, not accumulated");

            clock.Tick(0d);
            Assert.That(clock.LastSubSteps, Is.EqualTo(0), "no backlog is carried into the next frame");
            Assert.That(clock.DroppedFrames, Is.EqualTo(1L));

            clock.Stop();
            Assert.That(clock.DroppedFrames, Is.EqualTo(0L));
            Assert.That(clock.LastSubSteps, Is.EqualTo(0));
        }
    }
}
