using System;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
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
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// P-18 / #113: hot-path warnings are rate-limited before message construction and keep
    /// their diagnostic value (first failure is logged with its error code).
    /// </summary>
    public sealed class HotPathLoggingTests
    {
        [Test]
        public void CollisionWorld_QueryUnregisteredRobot_WarnsOnceAndDoesNotAllocate()
        {
            var log = new CountingLogSink();
            var world = new CollisionWorld(log: log);
            var poses = new CorePose[6];

            world.QueryRobot(7, poses);
            world.QueryRobot(7, poses);
            world.QuerySelfCollision(7, poses);
            Assert.That(log.Count, Is.EqualTo(1), "unregistered robot must warn once per id");
            Assert.That(log.LastCode, Is.EqualTo(ErrorCodes.M5NotInitialized));

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 1000; index++)
            {
                world.QueryRobot(7, poses);
                world.QuerySelfCollision(7, poses);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(log.Count, Is.EqualTo(1), "repeated queries must stay silent");
            Assert.That(allocated, Is.Zero, "repeated unregistered queries must not allocate messages.");
        }

        [Test]
        public void RobotInstance_ComputeDynamicsFailure_LogsOnceUntilSuccess()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver kinematics = KinematicsTestSupport.CreateSolver(model);
            var log = new CountingLogSink();
            var dynamics = new FailingDynamics(model);
            var instance = new RobotInstance(
                1, model, kinematics, new MotionPlanner(model), dynamics, null,
                new SimulationEventBus(), log,
                new TeachingOptions { VelocityProfile = VelocityProfileKind.Trapezoid },
                TeachingTestSupport.Home);

            instance.ComputeDynamics();
            instance.ComputeDynamics();
            instance.ComputeDynamics();

            Assert.That(log.Count, Is.EqualTo(1), "a sustained dynamics failure logs once");
            Assert.That(log.LastCode, Is.EqualTo(ErrorCodes.M4InvalidPayload));

            dynamics.Fail = false;
            instance.ComputeDynamics(); // success resets the latch
            // Change the state so the stationary-dynamics cache does not short-circuit the call.
            instance.ApplyJointState(
                TeachingTestSupport.Home.Add(new JointVector(0.01d, 0d, 0d, 0d, 0d, 0d)),
                JointVector.Zero, JointVector.Zero);
            dynamics.Fail = true;
            instance.ComputeDynamics();
            Assert.That(log.Count, Is.EqualTo(2), "a new failure stretch logs again after recovery");
        }

        private sealed class CountingLogSink : ILogSink
        {
            public int Count { get; private set; }
            public string LastCode { get; private set; } = string.Empty;

            public void Log(LogSeverity severity, string code, string message)
            {
                Count++;
                LastCode = code ?? string.Empty;
            }
        }

        private sealed class FailingDynamics : IInverseDynamics
        {
            public FailingDynamics(IRobotModel model)
            {
                Options = DynamicsOptions.Default;
            }

            public bool Fail { get; set; } = true;

            public IDynamicsOptions Options { get; }

            public Result<JointVector> Compute(
                JointVector joints,
                JointVector velocities,
                JointVector accelerations,
                PayloadState payload) =>
                Fail
                    ? Result<JointVector>.Fail(ErrorCodes.M4InvalidPayload, "scripted dynamics failure")
                    : Result<JointVector>.Ok(JointVector.Zero);

            public JointVector GravityTorque(JointVector joints, PayloadState payload) => JointVector.Zero;

            public double[,] MassMatrix(JointVector joints, PayloadState payload) => new double[6, 6];
        }
    }
}
