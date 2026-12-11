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
    /// <summary>M03 section 7: planning failures return stable codes, never partial trajectories.</summary>
    public sealed class MotionPlanningValidationTests
    {
        [Test]
        public void PlanLinear_CoincidentPoses_ReturnM3Coincident()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose pose = solver.ForwardTcp(start);

            Result<ITrajectory> result = planner.PlanLinear(
                solver, start, pose, pose, MotionTestSupport.DefaultLimits, VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M3Coincident));
        }

        [Test]
        public void PlanLinear_NonPositiveVelocityLimit_ReturnM3InvalidParameters()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            Pose to = new Pose(from.Position + new Double3(0.01, 0d, 0d), from.Rotation);
            var limits = new MotionLimits(-1d, 0.5d, 1d, 1d, 2d, 5d);

            Result<ITrajectory> result = planner.PlanLinear(
                solver, start, from, to, limits, VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M3InvalidParameters));
        }

        [Test]
        public void PlanLinear_FeasibleSpeedBelowMinimum_ReturnsM3Infeasible()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            Pose to = new Pose(from.Position + new Double3(0.05, 0d, 0d), from.Rotation);
            var limits = new MotionLimits(0.001d, 0.5d, 1d, 1d, 2d, 5d);

            Result<ITrajectory> result = planner.PlanLinear(
                solver, start, from, to, limits, VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M3Infeasible));
        }

        [Test]
        public void PlanLinear_UnreachableTarget_ReturnsM2Code()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            Pose to = new Pose(from.Position + new Double3(2d, 0d, 0d), from.Rotation);

            Result<ITrajectory> result = planner.PlanLinear(
                solver, start, from, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Does.StartWith("ERR-M2-"),
                $"Expected an M2 code, got {result.ErrorCode}: {result.Message}");
        }

        [Test]
        public void PlanJoint_NonPositiveLimitOnMovingAxis_ReturnsM3InvalidParameters()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            var velocities = new JointVector(-1d, 1d, 1d, 1d, 1d, 1d);
            var accelerations = new JointVector(2d, 2d, 2d, 2d, 2d, 2d);
            var jerks = new JointVector(10d, 10d, 10d, 10d, 10d, 10d);

            Result<ITrajectory> result = planner.PlanJoint(
                solver,
                JointVector.Zero,
                new JointVector(0.5, 0d, 0d, 0d, 0d, 0d),
                velocities, accelerations, jerks,
                VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M3InvalidParameters));
        }

        [Test]
        public void PlanLinear_NonUnitPoseRotation_IsNormalizedBySolver()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);
            JointVector start = MotionTestSupport.SafeJoints;
            Pose from = solver.ForwardTcp(start);
            var scaled = new QuaternionD(from.Rotation.X * 2d, from.Rotation.Y * 2d,
                from.Rotation.Z * 2d, from.Rotation.W * 2d);
            Pose to = new Pose(from.Position + new Double3(0.01, 0d, 0d), scaled);

            Result<ITrajectory> result = planner.PlanLinear(
                solver, start, from, to, MotionTestSupport.DefaultLimits, VelocityProfileKind.Trapezoid);

            Assert.That(result.IsSuccess, Is.True, $"{result.ErrorCode}: {result.Message}");
        }
    }
}
