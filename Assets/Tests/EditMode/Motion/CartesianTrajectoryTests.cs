using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Motion.Support;

namespace RoboSim.Tests.EditMode.Motion
{
    /// <summary>M03 U-08..U-12 and D-01/D-02: Cartesian paths and orientation interpolation.</summary>
    public sealed class CartesianTrajectoryTests
    {
        private const double PathGate = 5e-5;

        [Test]
        public void PlanLinear_StraightMove_StaysOnLine()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            Pose to = new Pose(from.Position + new Double3(0.05, 0d, 0d), from.Rotation);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanLinear(
                solver, start, from, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.SCurve));

            double worst = 0d;
            MotionSample[] samples = MotionTestSupport.Sample(trajectory, 500);
            foreach (MotionSample sample in samples)
            {
                worst = Math.Max(worst, MotionTestSupport.DistanceToLine(
                    sample.TcpPose.Position, from.Position, to.Position));
            }

            Assert.That(worst, Is.LessThanOrEqualTo(PathGate),
                $"Path deviation {worst:E3} m exceeds the 0.05 mm gate.");
            Assert.That(trajectory.Evaluate(trajectory.Duration).TcpPose.Position.DistanceTo(to.Position),
                Is.LessThanOrEqualTo(1e-6));
        }

        [Test]
        public void PlanLinear_RealIrb1200_StaysOnLine()
        {
            IRobotModel model = KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json");
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            Pose to = new Pose(from.Position + new Double3(0.02, 0d, 0d), from.Rotation);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanLinear(
                solver, start, from, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.Trapezoid));

            double worst = 0d;
            foreach (MotionSample sample in MotionTestSupport.Sample(trajectory, 1000))
            {
                worst = Math.Max(worst, MotionTestSupport.DistanceToLine(
                    sample.TcpPose.Position, from.Position, to.Position));
            }

            Assert.That(worst, Is.LessThanOrEqualTo(PathGate),
                $"{model.ModelId}: path deviation {worst:E3} m exceeds the 0.05 mm gate.");
        }

        [Test]
        public void PlanCircular_ThreePointArc_KeepsRadius()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose startPose = solver.ForwardTcp(start);

            const double radius = 0.02;
            Double3 center = startPose.Position - new Double3(radius, 0d, 0d);
            Pose from = new Pose(center + new Double3(radius, 0d, 0d), startPose.Rotation);
            Pose via = new Pose(center + new Double3(0d, radius, 0d), startPose.Rotation);
            Pose to = new Pose(center - new Double3(radius, 0d, 0d), startPose.Rotation);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanCircular(
                solver, start, from, via, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.SCurve));

            double worst = 0d;
            foreach (MotionSample sample in MotionTestSupport.Sample(trajectory, 600))
            {
                double distance = (sample.TcpPose.Position - center).Length;
                worst = Math.Max(worst, Math.Abs(distance - radius));
                Assert.That(sample.TcpPose.Position.Z, Is.EqualTo(from.Position.Z).Within(1e-6),
                    "The arc must stay in the plane of the three points.");
            }

            Assert.That(worst, Is.LessThanOrEqualTo(PathGate),
                $"Arc radial deviation {worst:E3} m exceeds the 0.05 mm gate.");
        }

        [Test]
        public void PlanCircular_ViaOrientation_IsHonored()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose startPose = solver.ForwardTcp(start);

            const double radius = 0.02;
            Double3 center = startPose.Position - new Double3(radius, 0d, 0d);
            QuaternionD viaRotation = startPose.Rotation
                * QuaternionD.FromAxisAngle(Double3.UnitZ, 0.3);
            QuaternionD endRotation = startPose.Rotation
                * QuaternionD.FromAxisAngle(Double3.UnitZ, 0.6);
            Pose from = new Pose(center + new Double3(radius, 0d, 0d), startPose.Rotation);
            Pose via = new Pose(center + new Double3(0d, radius, 0d), viaRotation);
            Pose to = new Pose(center - new Double3(radius, 0d, 0d), endRotation);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanCircular(
                solver, start, from, via, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.Trapezoid));

            MotionSample atVia = trajectory.Evaluate(trajectory.Duration / 2d);
            Assert.That(atVia.TcpPose.Position.DistanceTo(via.Position), Is.LessThanOrEqualTo(PathGate));
            Assert.That(MotionTestSupport.RotationAngle(atVia.TcpPose.Rotation, viaRotation),
                Is.LessThanOrEqualTo(1e-4), "The via orientation must be interpolated segment by segment.");
        }

        [Test]
        public void PlanCircular_CollinearPoints_ReturnsM3Collinear()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            Pose via = new Pose(from.Position + new Double3(0.01, 0d, 0d), from.Rotation);
            Pose to = new Pose(from.Position + new Double3(0.02, 0d, 0d), from.Rotation);

            Result<ITrajectory> result = planner.PlanCircular(
                solver, start, from, via, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M3Collinear));
        }

        [Test]
        public void PlanLinear_PureRotation_FollowsFixedSlerpAxis()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);

            const double totalAngle = 0.5;
            QuaternionD target = from.Rotation * QuaternionD.FromAxisAngle(Double3.UnitZ, totalAngle);
            Pose to = new Pose(from.Position, target);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanLinear(
                solver, start, from, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.SCurve));

            Assert.That(MotionTestSupport.RotationAngle(trajectory.Evaluate(trajectory.Duration).TcpPose.Rotation,
                target), Is.LessThanOrEqualTo(1e-4));

            foreach (MotionSample sample in MotionTestSupport.Sample(trajectory, 200))
            {
                double angle = MotionTestSupport.RotationAngle(from.Rotation, sample.TcpPose.Rotation);
                if (angle < 0.05 || angle > totalAngle - 0.05)
                {
                    continue;
                }

                QuaternionD delta = from.Rotation.Conjugate * sample.TcpPose.Rotation;
                if (delta.W < 0d)
                {
                    delta = new QuaternionD(-delta.X, -delta.Y, -delta.Z, -delta.W);
                }
                double axisLength = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z);
                double axisZ = Math.Abs(delta.Z) / axisLength;
                Assert.That(axisZ, Is.EqualTo(1d).Within(1e-6),
                    "The rotation axis must stay fixed at Z within the segment.");
            }
        }

        [Test]
        public void Slerp_NegatedEndQuaternion_ChoosesShortArc()
        {
            QuaternionD start = QuaternionD.FromAxisAngle(Double3.UnitZ, 3d);
            QuaternionD end = QuaternionD.FromAxisAngle(Double3.UnitZ, -3d);
            var negated = new QuaternionD(-end.X, -end.Y, -end.Z, -end.W);

            QuaternionD direct = QuaternionD.Slerp(start, end, 0.5);
            QuaternionD flipped = QuaternionD.Slerp(start, negated, 0.5);

            double angle = MotionTestSupport.RotationAngle(start, direct);
            Assert.That(angle, Is.EqualTo((2d * Math.PI - 6d) / 2d).Within(1e-9));
            Assert.That(MotionTestSupport.RotationAngle(direct, flipped), Is.LessThanOrEqualTo(1e-12));
        }
    }
}
