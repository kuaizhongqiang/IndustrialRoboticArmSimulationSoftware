using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Motion.Support;

namespace RoboSim.Tests.EditMode.Motion
{
    /// <summary>M03 U-13..U-15: clamping, zero travel and fallback behavior.</summary>
    public sealed class JointTrajectoryTests
    {
        private static JointVector One(double value) => new JointVector(value, value, value, value, value, value);

        [Test]
        public void PlanJoint_ZeroTravel_ReturnsZeroDuration()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector joints = MotionTestSupport.SafeJoints;

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver, joints, joints, One(1d), One(2d), One(10d),
                VelocityProfileKind.Trapezoid));

            Assert.That(trajectory.Duration, Is.EqualTo(0d));
            Assert.That(trajectory.IsFinished(0d), Is.True);

            MotionSample sample = trajectory.Evaluate(0d);
            Assert.That(sample.Joints.MaxAbsDifference(joints), Is.EqualTo(0d));
            Assert.That(sample.JointVelocities.MaxAbsDifference(JointVector.Zero), Is.EqualTo(0d));
        }

        [Test]
        public void PlanJoint_OutOfRangeTime_ClampsWithoutException()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            var from = new JointVector(0.1, 0.2, 0.3, 0.4, 0.5, 0.6);
            var to = new JointVector(0.4, 0.1, 0.6, 0.2, 0.8, 0.3);
            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver, from, to, One(1.5), One(3d), One(20d),
                VelocityProfileKind.Trapezoid));

            MotionSample before = trajectory.Evaluate(-1d);
            Assert.That(before.Joints.MaxAbsDifference(from), Is.EqualTo(0d));
            Assert.That(before.JointVelocities.MaxAbsDifference(JointVector.Zero), Is.EqualTo(0d));

            MotionSample after = trajectory.Evaluate(trajectory.Duration + 1d);
            Assert.That(after.Joints.MaxAbsDifference(to), Is.LessThanOrEqualTo(1e-12));
            Assert.That(after.JointVelocities.MaxAbsDifference(JointVector.Zero), Is.EqualTo(0d));

            Assert.That(trajectory.IsFinished(trajectory.Duration), Is.True);
            Assert.That(trajectory.IsFinished(trajectory.Duration - 1e-6), Is.False);
        }

        [Test]
        public void PlanJoint_SCurveWithNonPositiveJerk_FallsBackToTrapezoid()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            Result<ITrajectory> result = planner.PlanJoint(
                solver,
                JointVector.Zero,
                new JointVector(0.4, 0d, 0d, 0d, 0d, 0d),
                One(1d), One(2d), One(0d),
                VelocityProfileKind.SCurve);

            Assert.That(result.IsSuccess, Is.True, result.Message);
            Assert.That(result.Value.Duration, Is.GreaterThan(0d));
            Assert.That(result.Value.Evaluate(result.Value.Duration).Joints.J1,
                Is.EqualTo(0.4).Within(1e-12));
        }
    }
}
