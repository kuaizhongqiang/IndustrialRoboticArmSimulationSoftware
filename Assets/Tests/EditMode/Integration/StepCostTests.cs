using System;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Teaching.Support;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// P-15 / #110: per-step cost accounting. A steady playback step must perform at most one FK
    /// and one collision query, and a stationary robot must skip pose/dynamics/collision work.
    /// </summary>
    public sealed class StepCostTests
    {
        [Test]
        public void SteadyPlaybackStep_DoesOneFkAndOneCollisionQuery()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            var realKinematics = KinematicsTestSupport.CreateSolver(model);
            var kinematics = new CountingKinematics(realKinematics);
            var collision = new CountingCollisionWorld();
            var dynamics = new CountingDynamics(new InverseDynamicsSolver(model));
            JointVector home = TeachingTestSupport.Home;
            JointVector target = home.Add(new JointVector(0.20d, 0.08d, -0.08d, 0d, 0.08d, 0.08d));
            var instance = new RobotInstance(
                1, model, kinematics, new MotionPlanner(model), dynamics, collision,
                new SimulationEventBus(), NullLogSink.Instance,
                new TeachingOptions { VelocityProfile = VelocityProfileKind.Trapezoid },
                home);

            Waypoint waypoint = new Waypoint(
                "wp1", "wp1", target, kinematics.ForwardTcp(target), true) { SpeedScale = 1.0d };
            var program = new RobotProgram("move", "Move", "FAKE_ABB", home, 1,
                new[] { Instruction.MoveL(waypoint) });
            Assert.That(instance.ProgramPlayer.Load(program).IsSuccess, Is.True);
            Assert.That(instance.ProgramPlayer.Play().IsSuccess, Is.True);

            // Sliced planning may spend several fixed steps in planning wait before motion starts.
            kinematics.Reset();
            for (int step = 0; step < 500; step++)
            {
                instance.AdvanceMotion(SimConstants.DeltaTime);
                instance.DetectCollision();
                instance.ComputeDynamics();
                if (kinematics.ForwardCalls > 0)
                {
                    break;
                }
            }
            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Playing));
            Assert.That(kinematics.ForwardCalls, Is.GreaterThan(0), "motion must have started");

            kinematics.Reset();
            collision.Reset();
            const int measuredSteps = 20;
            for (int step = 0; step < measuredSteps; step++)
            {
                int fkBefore = kinematics.ForwardCalls;
                int queryBefore = collision.CombinedQueries;
                instance.AdvanceMotion(SimConstants.DeltaTime);
                instance.DetectCollision();
                instance.ComputeDynamics();

                Assert.That(kinematics.ForwardCalls - fkBefore, Is.EqualTo(1),
                    "step " + step + " must perform exactly one FK");
                Assert.That(collision.CombinedQueries - queryBefore, Is.EqualTo(1),
                    "step " + step + " must perform exactly one combined collision query");
                Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Playing));
            }
        }

        [Test]
        public void SteadyPlaybackStep_DoesNotAllocate()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            var kinematics = new CountingKinematics(KinematicsTestSupport.CreateSolver(model));
            var collision = new CountingCollisionWorld();
            var dynamics = new CountingDynamics(new InverseDynamicsSolver(model));
            JointVector home = TeachingTestSupport.Home;
            JointVector target = home.Add(new JointVector(0.20d, 0.08d, -0.08d, 0d, 0.08d, 0.08d));
            var instance = new RobotInstance(
                1, model, kinematics, new MotionPlanner(model), dynamics, collision,
                new SimulationEventBus(), NullLogSink.Instance,
                new TeachingOptions { VelocityProfile = VelocityProfileKind.Trapezoid },
                home);

            Waypoint waypoint = new Waypoint(
                "wp1", "wp1", target, kinematics.ForwardTcp(target), true) { SpeedScale = 1.0d };
            var program = new RobotProgram("move", "Move", "FAKE_ABB", home, 1,
                new[] { Instruction.MoveL(waypoint) });
            instance.ProgramPlayer.Load(program);
            instance.ProgramPlayer.Play();

            for (int step = 0; step < 500; step++)
            {
                instance.AdvanceMotion(SimConstants.DeltaTime);
                instance.DetectCollision();
                instance.ComputeDynamics();
                if (kinematics.ForwardCalls > 0)
                {
                    break;
                }
            }
            Assert.That(kinematics.ForwardCalls, Is.GreaterThan(0), "motion must have started");

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int step = 0; step < 20; step++)
            {
                instance.AdvanceMotion(SimConstants.DeltaTime);
                instance.DetectCollision();
                instance.ComputeDynamics();
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Playing));
            Assert.That(allocated, Is.Zero, "steady playback step must not allocate managed memory");
        }

        [Test]
        public void StationaryRobot_SkipsPoseDynamicsAndCollisionWork()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            var kinematics = new CountingKinematics(KinematicsTestSupport.CreateSolver(model));
            var collision = new CountingCollisionWorld();
            var dynamics = new CountingDynamics(new InverseDynamicsSolver(model));
            var instance = new RobotInstance(
                1, model, kinematics, new MotionPlanner(model), dynamics, collision,
                new SimulationEventBus(), NullLogSink.Instance,
                new TeachingOptions { VelocityProfile = VelocityProfileKind.Trapezoid },
                TeachingTestSupport.Home);

            // Seed the caches with one step, then reset the counters.
            instance.AdvanceMotion(SimConstants.DeltaTime);
            instance.DetectCollision();
            instance.ComputeDynamics();
            kinematics.Reset();
            collision.Reset();
            dynamics.Reset();

            for (int step = 0; step < 10; step++)
            {
                instance.AdvanceMotion(SimConstants.DeltaTime);
                instance.DetectCollision();
                instance.ComputeDynamics();
            }

            Assert.That(kinematics.ForwardCalls, Is.Zero, "stationary robot must not recompute FK");
            Assert.That(kinematics.ForwardTcpCalls, Is.Zero, "TcpPose must use the cached pose");
            Assert.That(collision.CombinedQueries, Is.Zero, "stationary pose with unchanged scene must reuse collision");
            Assert.That(dynamics.ComputeCalls, Is.Zero, "stationary robot must reuse torques");
        }

        private sealed class CountingKinematics : IKinematicsSolver
        {
            private readonly IKinematicsSolver _inner;

            public CountingKinematics(IKinematicsSolver inner) => _inner = inner;

            public int ForwardCalls { get; private set; }
            public int ForwardTcpCalls { get; private set; }

            public void Reset()
            {
                ForwardCalls = 0;
                ForwardTcpCalls = 0;
            }

            public Pose Forward(JointVector joints, out Pose[] linkPoses)
            {
                ForwardCalls++;
                return _inner.Forward(joints, out linkPoses);
            }

            public Pose Forward(JointVector joints, Pose[] linkPosesBuffer)
            {
                ForwardCalls++;
                return _inner.Forward(joints, linkPosesBuffer);
            }

            public Pose ForwardTcp(JointVector joints)
            {
                ForwardTcpCalls++;
                return _inner.ForwardTcp(joints);
            }

            public Result<InverseSolutionSet> Inverse(Pose tcpPose, JointVector currentJoints) =>
                _inner.Inverse(tcpPose, currentJoints);

            public Jacobian ComputeJacobian(JointVector joints) => _inner.ComputeJacobian(joints);

            public double Manipulability(JointVector joints) => _inner.Manipulability(joints);

            public SingularityReport EvaluateSingularity(JointVector joints) =>
                _inner.EvaluateSingularity(joints);

            public LimitReport CheckLimits(JointVector joints) => _inner.CheckLimits(joints);
        }

        private sealed class CountingCollisionWorld : ICollisionWorld
        {
            public int CombinedQueries { get; private set; }
            public int SceneQueries { get; private set; }
            public int SelfQueries { get; private set; }

            public void Reset()
            {
                CombinedQueries = 0;
                SceneQueries = 0;
                SelfQueries = 0;
            }

            public long Revision => 0L;
            public IReadOnlyList<SceneObjectDescriptor> SceneObjects { get; } = Array.Empty<SceneObjectDescriptor>();
            public void RegisterSceneObject(SceneObjectDescriptor descriptor) { }
            public void UnregisterSceneObject(string objectId) { }
            public Result<bool> RegisterRobot(int robotId, IReadOnlyList<RobotColliderDescriptor> linkColliders) =>
                Result<bool>.Ok(true);
            public void UnregisterRobot(int robotId) { }
            public void SetLayerMatrix(CollisionLayerMatrix matrix) { }

            public CollisionQueryResult QueryRobot(int robotId, IReadOnlyList<CorePose> linkPoses)
            {
                SceneQueries++;
                return CollisionQueryResult.Empty;
            }

            public CollisionQueryResult QuerySelfCollision(int robotId, IReadOnlyList<CorePose> linkPoses)
            {
                SelfQueries++;
                return CollisionQueryResult.Empty;
            }

            public void QueryRobotAndSelf(
                int robotId,
                IReadOnlyList<CorePose> linkPoses,
                out CollisionQueryResult scene,
                out CollisionQueryResult self)
            {
                CombinedQueries++;
                scene = CollisionQueryResult.Empty;
                self = CollisionQueryResult.Empty;
            }
        }

        private sealed class CountingDynamics : IInverseDynamics
        {
            private readonly IInverseDynamics _inner;

            public CountingDynamics(IInverseDynamics inner) => _inner = inner;

            public int ComputeCalls { get; private set; }
            public void Reset() => ComputeCalls = 0;

            public IDynamicsOptions Options => _inner.Options;

            public Result<JointVector> Compute(
                JointVector joints, JointVector velocities, JointVector accelerations, PayloadState payload)
            {
                ComputeCalls++;
                return _inner.Compute(joints, velocities, accelerations, payload);
            }

            public JointVector GravityTorque(JointVector joints, PayloadState payload) =>
                _inner.GravityTorque(joints, payload);

            public double[,] MassMatrix(JointVector joints, PayloadState payload) =>
                _inner.MassMatrix(joints, payload);
        }
    }
}
