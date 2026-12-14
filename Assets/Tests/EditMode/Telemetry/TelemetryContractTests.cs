using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Telemetry.Abstractions;

namespace RoboSim.Tests.EditMode.Telemetry
{
    public sealed class TelemetryContractTests
    {
        [Test]
        public void TelemetrySample_AllContractFields_AreAccessible()
        {
            var s = new TelemetrySample(
                0.016667d, 4L, 1,
                new JointVector(1, 2, 3, 4, 5, 6),
                JointVector.Zero, JointVector.Zero,
                Pose.Identity, 0.25d, 7, SampleFlags.TorqueValid);
            Assert.That(s.CycleId, Is.EqualTo(7));
            Assert.That(s.Flags, Is.EqualTo(SampleFlags.TorqueValid));
            Assert.That(s.Joints.J1, Is.EqualTo(1d));
            Assert.That(s.TcpPose.IsFinite, Is.True);
        }

        [Test]
        public void TelemetryOptions_Defaults_MatchSpec()
        {
            var o = new TelemetryOptions();
            Assert.That(o.SampleEveryNSteps, Is.EqualTo(4));
            Assert.That(o.MaxSamples, Is.EqualTo(RoboSim.Core.SimConstants.DefaultMaxSamples));
        }
    }
}
