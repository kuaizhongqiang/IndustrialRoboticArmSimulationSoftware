using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.Core.Events;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>M09 §8 / NFR-PERF-02: step and frame timing monitor.</summary>
    public sealed class FrameProfilerTests
    {
        [Test]
        public void RecordStep_TracksLastAndPercentile()
        {
            var profiler = new FrameProfiler();
            for (int index = 0; index < 100; index++)
            {
                profiler.RecordStep(0.5d);
            }
            profiler.RecordStep(1d);

            Assert.That(profiler.LastStepMs, Is.EqualTo(1d).Within(1e-9d));
            Assert.That(profiler.StepP95Ms, Is.InRange(0.5d, 1d));
        }

        [Test]
        public void RecordStep_IgnoresInvalidSamples()
        {
            var profiler = new FrameProfiler();
            profiler.RecordStep(double.NaN);
            profiler.RecordStep(-1d);

            Assert.That(profiler.StepP95Ms, Is.EqualTo(0d));
            Assert.That(profiler.LastStepMs, Is.EqualTo(0d));
        }

        [Test]
        public void RecordFrame_ExposesFramePercentile()
        {
            var profiler = new FrameProfiler();
            for (int index = 0; index < 50; index++)
            {
                profiler.RecordFrame(2d);
            }
            profiler.RecordFrame(9d);

            Assert.That(profiler.LastFrameMs, Is.EqualTo(9d).Within(1e-9d));
            Assert.That(profiler.FrameP95Ms, Is.GreaterThanOrEqualTo(2d));
        }

        [Test]
        public void OverloadWarning_IsRateLimited()
        {
            var sink = new CountingLogSink();
            var profiler = new FrameProfiler(sink);

            profiler.RecordStep(FrameProfiler.StepWarnMs + 1d);
            profiler.RecordStep(FrameProfiler.StepWarnMs + 1d);
            profiler.RecordFrame(FrameProfiler.FrameWarnMs + 1d);

            Assert.That(sink.Count, Is.EqualTo(1), "warnings inside the cooldown window are suppressed");
            Assert.That(sink.LastCode, Is.EqualTo(RoboSim.Core.Diagnostics.ErrorCodes.M9Performance));
        }

        [Test]
        public void HostTick_FeedsProfiler()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                IntegrationTestSupport.RunToFrame(rig.Host, 1d / 60d, 60);

                Assert.That(rig.Host.Profiler.LastFrameMs, Is.GreaterThanOrEqualTo(0d));
                Assert.That(rig.Host.Profiler.StepP95Ms, Is.GreaterThan(0d),
                    "the scheduler must record one step sample per fixed step");
                Assert.That(rig.Host.Profiler.StepP95Ms, Is.LessThan(FrameProfiler.StepBudgetMs));
            }
        }

        private sealed class CountingLogSink : ILogSink
        {
            public int Count { get; private set; }
            public string LastCode { get; private set; } = string.Empty;

            public void Log(LogSeverity severity, string code, string message)
            {
                Count++;
                LastCode = code;
            }
        }
    }
}
