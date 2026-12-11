using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Teaching.Support;

namespace RoboSim.Tests.EditMode.Teaching
{
    /// <summary>M06 §8.1: joint/Cartesian jog, ramping, limit clamping and collision escape.</summary>
    public sealed class JogTests
    {
        private static readonly double DeltaTime = SimConstants.DeltaTime;

        [Test]
        public void JointJog_OneSecond_MatchesRampedDistance()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            double start = instance.Joints.J1;
            instance.Jog.Begin(JogMode.Joint, 0, +1, 0.5d);
            for (int step = 0; step < 240; step++) instance.Jog.Update(DeltaTime);

            double traveledWhileHeld = instance.Joints.J1 - start;
            instance.Jog.End();
            for (int step = 0; step < 100 && instance.Jog.IsActive; step++) instance.Jog.Update(DeltaTime);
            double traveledAfterRelease = instance.Joints.J1 - start;

            double maxVelocity = 2d * 0.5d;
            double acceleration = 4d;
            double rampTime = maxVelocity / acceleration;
            double expectedWhileHeld = maxVelocity * 1d - 0.5d * maxVelocity * rampTime;

            Assert.That(traveledWhileHeld, Is.EqualTo(expectedWhileHeld).Within(2d * DeltaTime * maxVelocity));
            Assert.That(traveledAfterRelease, Is.EqualTo(expectedWhileHeld + 0.5d * maxVelocity * rampTime)
                .Within(2d * DeltaTime * maxVelocity));
        }

        [Test]
        public void JointJog_AtLimit_ClampsWithoutCrossing()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            JointVector nearLimit = TeachingTestSupport.Home.WithComponent(
                0, model.Joints[0].MaxAngle - 0.02d);
            RobotInstance instance = TeachingTestSupport.CreateInstance(initialJoints: nearLimit);

            instance.Jog.Begin(JogMode.Joint, 0, +1, 1.0d);
            for (int step = 0; step < 240; step++) instance.Jog.Update(DeltaTime);
            instance.Jog.End();

            Assert.That(instance.Joints.J1, Is.LessThanOrEqualTo(model.Joints[0].MaxAngle + 1e-12d));
            Assert.That(instance.Joints.J1, Is.GreaterThan(model.Joints[0].MaxAngle - 1e-6d));
        }

        [Test]
        public void JointJog_TowardsObstacle_StopsWithoutCollision()
        {
            // +J1 rotates the arm; treat |link3 Y| beyond 0.10 m as blocked.
            int queries = 0;
            double maxAbsY = 0d;
            var world = new TeachingTestSupport.ScriptedCollisionWorld
            {
                Query = poses =>
                {
                    queries++;
                    double absY = Math.Abs(poses[2].Position.Y);
                    if (absY > maxAbsY) maxAbsY = absY;
                    return absY > 0.10d
                        ? TeachingTestSupport.Contact()
                        : RoboSim.World.Collision.Abstractions.CollisionQueryResult.Empty;
                }
            };
            RobotInstance instance = TeachingTestSupport.CreateInstance(world);
            instance.Jog.Begin(JogMode.Joint, 0, +1, 1.0d);
            for (int step = 0; step < 480; step++) instance.AdvanceMotion(DeltaTime);
            instance.Jog.End();

            Assert.That(queries, Is.GreaterThan(0));
            Assert.That(maxAbsY, Is.GreaterThan(0.10d));
            Assert.That(instance.Joints.J1, Is.LessThan(2d));
        }

        [Test]
        public void CartesianJog_PositiveX_MovesTcpAlongX()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            Double3 start = instance.TcpPose.Position;
            instance.Jog.Begin(JogMode.Cartesian, 0, +1, 0.5d);
            for (int step = 0; step < 120; step++) instance.Jog.Update(DeltaTime);
            instance.Jog.End();

            Double3 delta = instance.TcpPose.Position - start;
            Assert.That(delta.X, Is.GreaterThan(0.002d));
            Assert.That(delta.X, Is.LessThan(0.02d));
            Assert.That(Math.Abs(delta.Y), Is.LessThan(1e-3d));
            Assert.That(Math.Abs(delta.Z), Is.LessThan(1e-3d));
        }

        [Test]
        public void WaypointStore_Record_CapturesCurrentJoints()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            instance.SetJoints(TeachingTestSupport.Home.Add(new JointVector(0.1d, 0d, 0d, 0d, 0d, 0d)));
            var store = new RoboSim.Robot.Teaching.WaypointStore(
                1, instance, KinematicsTestSupport.CreateSolver(instance.Model));

            var recorded = store.Record("Pick");

            Assert.That(recorded.IsSuccess, Is.True);
            Assert.That(recorded.Value.Joints.MaxAbsDifference(instance.Joints), Is.EqualTo(0d));
            Assert.That(store.Waypoints.Count, Is.EqualTo(1));
            Assert.That(recorded.Value.HasTcpPose, Is.True);
        }

        [Test]
        public void WaypointStore_UpdateRemoveMove_EditsList()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            var store = new RoboSim.Robot.Teaching.WaypointStore(
                1, instance, KinematicsTestSupport.CreateSolver(instance.Model));
            Waypoint first = store.Record("A").Value;
            Waypoint second = store.Record("B").Value;

            first.Name = "A2";
            Assert.That(store.Update(first).IsSuccess, Is.True);
            Assert.That(store.Waypoints[0].Name, Is.EqualTo("A2"));
            Assert.That(store.Move(second.Id, 0).IsSuccess, Is.True);
            Assert.That(store.Waypoints[0].Id, Is.EqualTo(second.Id));
            Assert.That(store.Remove(first.Id).IsSuccess, Is.True);
            Assert.That(store.Waypoints.Count, Is.EqualTo(1));
        }
    }
}
