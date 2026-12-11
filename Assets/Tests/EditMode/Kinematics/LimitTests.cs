using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>U-06: joint-limit boundary semantics.</summary>
    public sealed class LimitTests
    {
        [Test]
        public void CheckLimits_ExactlyAtBounds_IsWithinLimits()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            JointDescriptor joint = model.Joints[2];

            var atMin = new JointVector(0d, 0d, joint.MinAngle, 0d, 0.5d, 0d);
            var atMax = new JointVector(0d, 0d, joint.MaxAngle, 0d, 0.5d, 0d);

            Assert.That(solver.CheckLimits(atMin).IsWithinLimits, Is.True);
            Assert.That(solver.CheckLimits(atMax).IsWithinLimits, Is.True);
        }

        [Test]
        public void CheckLimits_WithinTolerance_IsWithinLimits()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            JointDescriptor joint = model.Joints[0];

            var q = new JointVector(joint.MaxAngle + 5e-10, 0d, 0d, 0d, 0.5d, 0d);

            Assert.That(solver.CheckLimits(q).IsWithinLimits, Is.True);
        }

        [Test]
        public void CheckLimits_BelowMin_ReturnsNegativeSignedViolation()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            JointDescriptor joint = model.Joints[0];
            double angle = joint.MinAngle - 1e-6;

            LimitReport report = solver.CheckLimits(
                new JointVector(angle, 0d, 0d, 0d, 0.5d, 0d));

            Assert.That(report.IsWithinLimits, Is.False);
            Assert.That(report.ViolatingJoint, Is.EqualTo(0));
            Assert.That(report.ViolationAmount, Is.LessThan(0d));
            Assert.That(report.ViolationAmount, Is.EqualTo(angle - joint.MinAngle).Within(1e-12));
        }

        [Test]
        public void CheckLimits_AboveMax_ReturnsPositiveSignedViolation()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            JointDescriptor joint = model.Joints[5];
            double angle = joint.MaxAngle + 1e-6;

            LimitReport report = solver.CheckLimits(
                new JointVector(0d, 0d, 0d, 0d, 0.5d, angle));

            Assert.That(report.IsWithinLimits, Is.False);
            Assert.That(report.ViolatingJoint, Is.EqualTo(5));
            Assert.That(report.ViolationAmount, Is.GreaterThan(0d));
            Assert.That(report.ViolationAmount, Is.EqualTo(angle - joint.MaxAngle).Within(1e-12));
        }
    }
}
