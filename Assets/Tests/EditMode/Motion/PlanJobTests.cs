using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Teaching.Support;

namespace RoboSim.Tests.EditMode.Motion
{
    /// <summary>
    /// P-13 / #108: sliced planning must produce bit-identical trajectories to synchronous
    /// planning, respect the per-step work budget, and expose planning-wait metrics.
    /// </summary>
    public sealed class PlanJobTests
    {
        [Test]
        public void Step_SlicedLinearAndSync_ProduceIdenticalTrajectory()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver kinematics = KinematicsTestSupport.CreateSolver(model);
            var planner = new MotionPlanner(model);
            JointVector start = TeachingTestSupport.Home;
            JointVector target = start.Add(new JointVector(0.15d, 0.06d, -0.05d, 0d, 0.06d, 0.05d));
            var options = new TeachingOptions();
            MotionLimits limits = options.CreateCartesianLimits(1.0d);
            Pose from = kinematics.ForwardTcp(start);
            Pose to = kinematics.ForwardTcp(target);

            Result<ITrajectory> sync = planner.PlanLinear(
                kinematics, start, from, to, limits, VelocityProfileKind.SCurve);
            Assert.That(sync.IsSuccess, Is.True, sync.Message);

            IPlanJob job = planner.BeginPlanLinear(
                kinematics, start, from, to, limits, VelocityProfileKind.SCurve);
            int steps = 0;
            while (!job.Step(8))
            {
                steps++;
                Assert.That(steps, Is.LessThan(10000));
            }
            Assert.That(steps, Is.GreaterThan(0), "a linear plan must be sliced across multiple steps");
            Assert.That(job.Result.IsSuccess, Is.True, job.Result.Message);

            Assert.That(job.Result.Value.Duration, Is.EqualTo(sync.Value.Duration));
            for (int index = 0; index <= 20; index++)
            {
                double time = sync.Value.Duration * index / 20d;
                sync.Value.EvaluateJoints(time, out JointVector q1, out JointVector v1, out JointVector a1);
                job.Result.Value.EvaluateJoints(time, out JointVector q2, out JointVector v2, out JointVector a2);
                Assert.That(q2.MaxAbsDifference(q1), Is.EqualTo(0d), "joints at t=" + time);
                Assert.That(v2.MaxAbsDifference(v1), Is.EqualTo(0d), "velocities at t=" + time);
                Assert.That(a2.MaxAbsDifference(a1), Is.EqualTo(0d), "accelerations at t=" + time);
            }
        }

        [Test]
        public void ProgramPlayer_SlicedPlanning_RespectsBudgetAndIsDeterministic()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            JointVector home = TeachingTestSupport.Home;
            JointVector mid = home.Add(new JointVector(0.10d, 0.04d, -0.04d, 0d, 0.04d, 0.04d));
            JointVector end = mid.Add(new JointVector(0.08d, -0.03d, 0.03d, 0d, -0.03d, 0.03d));
            var program = BuildTwoSegmentProgram(model, home, mid, end);

            RunResult first = Run(program, model, home);
            RunResult second = Run(program, model, home);

            Assert.That(first.FinalState, Is.EqualTo(PlaybackState.Idle));
            Assert.That(first.WaitSteps, Is.GreaterThan(0L), "a linear instruction must wait for slices");
            Assert.That(first.MaxIkPerStep, Is.LessThanOrEqualTo(8), "per-step IK budget must be respected");
            Assert.That(second.WaitSteps, Is.EqualTo(first.WaitSteps));
            Assert.That(second.FinalJoints.MaxAbsDifference(first.FinalJoints), Is.EqualTo(0d));
        }

        private static RobotProgram BuildTwoSegmentProgram(
            IRobotModel model, JointVector home, JointVector mid, JointVector end)
        {
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var first = new Waypoint("wp1", "wp1", mid, solver.ForwardTcp(mid), true) { SpeedScale = 1.0d };
            var second = new Waypoint("wp2", "wp2", end, solver.ForwardTcp(end), true) { SpeedScale = 1.0d };
            return new RobotProgram("two_segments", "Two Segments", "FAKE_ABB", home, 1,
                new[] { Instruction.MoveL(first), Instruction.MoveL(second) });
        }

        private static RunResult Run(RobotProgram program, IRobotModel model, JointVector home)
        {
            var kinematics = new CountingKinematics(KinematicsTestSupport.CreateSolver(model));
            var options = new TeachingOptions
            {
                VelocityProfile = VelocityProfileKind.Trapezoid,
                PlanIkBudgetPerStep = 8
            };
            var instance = new RobotInstance(
                1, model, kinematics, new MotionPlanner(model), new InverseDynamicsSolver(model), null,
                new SimulationEventBus(), NullLogSink.Instance, options, home);
            Assert.That(instance.ProgramPlayer.Load(program).IsSuccess, Is.True);
            Assert.That(instance.ProgramPlayer.Play().IsSuccess, Is.True);

            int maxIk = 0;
            for (int step = 0; step < 200000 && instance.ProgramPlayer.State == PlaybackState.Playing; step++)
            {
                int before = kinematics.InverseCalls;
                instance.AdvanceMotion(SimConstants.DeltaTime);
                int used = kinematics.InverseCalls - before;
                if (used > maxIk)
                {
                    maxIk = used;
                }
            }

            return new RunResult(
                instance.ProgramPlayer.State,
                instance.ProgramPlayer.PlanningWaitSteps,
                maxIk,
                instance.Joints);
        }

        private readonly struct RunResult
        {
            internal readonly PlaybackState FinalState;
            internal readonly long WaitSteps;
            internal readonly int MaxIkPerStep;
            internal readonly JointVector FinalJoints;

            internal RunResult(PlaybackState finalState, long waitSteps, int maxIkPerStep, JointVector finalJoints)
            {
                FinalState = finalState;
                WaitSteps = waitSteps;
                MaxIkPerStep = maxIkPerStep;
                FinalJoints = finalJoints;
            }
        }

        private sealed class CountingKinematics : IKinematicsSolver
        {
            private readonly IKinematicsSolver _inner;

            internal CountingKinematics(IKinematicsSolver inner) => _inner = inner;

            internal int InverseCalls { get; private set; }

            public Pose Forward(JointVector joints, out Pose[] linkPoses) =>
                _inner.Forward(joints, out linkPoses);

            public Pose Forward(JointVector joints, Pose[] linkPosesBuffer) =>
                _inner.Forward(joints, linkPosesBuffer);

            public Pose ForwardTcp(JointVector joints) => _inner.ForwardTcp(joints);

            public Result<InverseSolutionSet> Inverse(Pose tcpPose, JointVector currentJoints)
            {
                InverseCalls++;
                return _inner.Inverse(tcpPose, currentJoints);
            }

            public Jacobian ComputeJacobian(JointVector joints) => _inner.ComputeJacobian(joints);

            public double Manipulability(JointVector joints) => _inner.Manipulability(joints);

            public SingularityReport EvaluateSingularity(JointVector joints) =>
                _inner.EvaluateSingularity(joints);

            public LimitReport CheckLimits(JointVector joints) => _inner.CheckLimits(joints);
        }
    }
}
