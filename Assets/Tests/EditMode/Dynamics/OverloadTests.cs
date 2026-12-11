using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Tests.EditMode.Dynamics.Support;

namespace RoboSim.Tests.EditMode.Dynamics
{
    /// <summary>FR-M4-05: payload overload and center-of-mass warnings.</summary>
    public sealed class OverloadTests
    {
        [Test]
        public void EvaluateOverload_AboveRated_FlagsOverload()
        {
            var solver = new InverseDynamicsSolver(new TwoLinkRobotModel());
            var payload = new PayloadState(6d, Double3.Zero, true);

            OverloadStatus status = solver.EvaluateOverload(payload);

            Assert.That(status.IsOverloaded, Is.True);
            Assert.That(status.PayloadMass, Is.EqualTo(6d));
            Assert.That(status.RatedPayload, Is.EqualTo(5d));
            Assert.That(status.Ratio, Is.EqualTo(1.2d).Within(1e-12));
        }

        [Test]
        public void EvaluateOverload_ToleranceApplied()
        {
            var solver = new InverseDynamicsSolver(
                new TwoLinkRobotModel(),
                new DynamicsOptions(new Double3(0d, 0d, -9.81d), overloadTolerance: 0.1d));

            Assert.That(solver.EvaluateOverload(new PayloadState(5.4d, Double3.Zero, true)).IsOverloaded,
                Is.False);
            Assert.That(solver.EvaluateOverload(new PayloadState(5.6d, Double3.Zero, true)).IsOverloaded,
                Is.True);
        }

        [Test]
        public void EvaluateOverload_FarCenterOfMass_FlagsRange()
        {
            var solver = new InverseDynamicsSolver(new TwoLinkRobotModel());
            var payload = new PayloadState(1d, new Double3(0d, 0d, 0.6d), true);

            OverloadStatus status = solver.EvaluateOverload(payload);

            Assert.That(status.CenterOfMassDistanceM, Is.EqualTo(0.6d).Within(1e-12));
            Assert.That(status.IsCenterOfMassOutOfRange, Is.True);
        }

        [Test]
        public void EvaluateOverload_DetachedPayload_IsNotOverloaded()
        {
            var solver = new InverseDynamicsSolver(new TwoLinkRobotModel());
            var payload = new PayloadState(100d, Double3.Zero, false);

            OverloadStatus status = solver.EvaluateOverload(payload);

            Assert.That(status.IsOverloaded, Is.False);
            Assert.That(status.PayloadMass, Is.EqualTo(0d));
        }
    }
}
