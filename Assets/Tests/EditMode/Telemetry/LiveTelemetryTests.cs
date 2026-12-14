using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;

namespace RoboSim.Tests.EditMode.Telemetry
{
    public sealed class LiveTelemetryTests
    {
        [Test]
        public void TryGetLatest_NoUpdate_ReturnsFalse()
        {
            var live = new LiveTelemetry();
            Assert.That(live.TryGetLatest(1, out _), Is.False);
        }

        [Test]
        public void TryGetLatest_AfterUpdate_ReturnsLatestSample()
        {
            var live = new LiveTelemetry();
            live.Update(1, Sample(3));
            live.Update(1, Sample(9));

            Assert.That(live.TryGetLatest(1, out var sample), Is.True);
            Assert.That(sample.FrameIndex, Is.EqualTo(9));
        }

        [Test]
        public void TryGetLatest_DifferentRobotIds_AreIsolated()
        {
            var live = new LiveTelemetry();
            live.Update(1, Sample(3));

            Assert.That(live.TryGetLatest(1, out _), Is.True);
            Assert.That(live.TryGetLatest(2, out _), Is.False);
        }

        [Test]
        public void UpdateAndTryGetLatest_TenThousandCalls_DoNotAllocate()
        {
            var live = new LiveTelemetry();
            live.Update(1, Sample(0));
            live.TryGetLatest(1, out _); // warm-up: dictionary entry allocated here

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i <= 10000; i++)
            {
                live.Update(1, Sample(i));
                live.TryGetLatest(1, out _);
            }

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        private static TelemetrySample Sample(long frameIndex)
        {
            return new TelemetrySample(
                frameIndex * 0.01d,
                frameIndex,
                1,
                JointVector.Zero,
                JointVector.Zero,
                JointVector.Zero,
                Pose.Identity,
                0d,
                0,
                SampleFlags.None);
        }
    }
}
