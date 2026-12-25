using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Model.Unity;
using RoboSim.Tests.EditMode.Collision.Support;
using RoboSim.Unity;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Collision
{
    /// <summary>M05 U-07..U-10: reachability and real-prefab collision.</summary>
    public sealed class ReachabilityTests : CollisionTestBase
    {
        [Test]
        public void Reachability_FreeSpace_IsReachable()
        {
            (IRobotModel model, IKinematicsSolver solver, RobotSpawn spawn) = LoadIrb1200();
            CollisionWorld world = NewWorld();
            RegisterRobot(world, 1, ExtractColliders(spawn));

            var joints = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            CorePose target = solver.ForwardTcp(joints);
            var checker = new ReachabilityChecker(world, solver, 1);

            ReachabilityResult result = checker.Check(target, joints);

            Assert.That(result.IsReachable, Is.True, result.Detail);
            Assert.That(result.Failure, Is.EqualTo(ReachabilityFailure.None));
            Assert.That(model.ModelId, Is.Not.Empty);
        }

        [Test]
        public void Reachability_TargetCollidingWithTable_ReportsCollision()
        {
            (IRobotModel model, IKinematicsSolver solver, RobotSpawn spawn) = LoadIrb1200();
            CollisionWorld world = NewWorld();
            RegisterRobot(world, 1, ExtractColliders(spawn));

            var joints = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            CorePose target = solver.ForwardTcp(joints);
            Vector3 tcpUnity = SimulationCoordinateMapper.ToUnityPosition(target.Position);
            GameObject box = NewBox("table_1", CollisionLayers.Table, tcpUnity,
                new Vector3(0.6f, 0.6f, 0.6f));
            RegisterBox(world, "table_1", box, CollisionLayers.Table);

            var checker = new ReachabilityChecker(world, solver, 1);
            ReachabilityResult result = checker.Check(target, joints);

            Assert.That(result.IsReachable, Is.False);
            Assert.That(result.Failure, Is.EqualTo(ReachabilityFailure.Collision));
            Assert.That(model.ModelId, Is.Not.Empty);
        }

        [Test]
        public void Reachability_OutsideWorkspace_ReportsNoSolution()
        {
            (IRobotModel model, IKinematicsSolver solver, RobotSpawn spawn) = LoadIrb1200();
            CollisionWorld world = NewWorld();
            RegisterRobot(world, 1, ExtractColliders(spawn));

            var joints = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            CorePose reachable = solver.ForwardTcp(joints);
            CorePose far = new CorePose(
                reachable.Position + new Double3(3d, 0d, 0d), reachable.Rotation);

            var checker = new ReachabilityChecker(world, solver, 1);
            ReachabilityResult result = checker.Check(far, joints);

            Assert.That(result.IsReachable, Is.False);
            Assert.That(result.Failure, Is.EqualTo(ReachabilityFailure.NoSolution));
            Assert.That(model.ModelId, Is.Not.Empty);
        }

        [Test]
        public void PrefabMapping_FkWireMatchesPrefabTransformsAtZero()
        {
            (IRobotModel model, IKinematicsSolver solver, RobotSpawn spawn) = LoadIrb1200();
            var joints = JointVector.Zero;
            var linkPoses = new CorePose[6];
            CorePose tcp = solver.ForwardTcp(joints);
            solver.Forward(joints, linkPoses);

            for (int link = 0; link < 6; link++)
            {
                Vector3 expected = SimulationCoordinateMapper.ToUnityPosition(linkPoses[link].Position);
                Assert.That(Vector3.Distance(spawn.JointTransforms[link].position, expected),
                    Is.LessThanOrEqualTo(2e-3f), $"J{link + 1} position mismatch at zero");
            }

            Vector3 tcpExpected = SimulationCoordinateMapper.ToUnityPosition(tcp.Position);
            Assert.That(Vector3.Distance(spawn.TcpAnchor.position, tcpExpected),
                Is.LessThanOrEqualTo(2e-3f), "TCP position mismatch at zero");
            Assert.That(model.ModelId, Is.Not.Empty);
        }

        [Test]
        public void QueryRobot_RealPrefabBox_ReportsLinkContact()
        {
            (IRobotModel model, IKinematicsSolver solver, RobotSpawn spawn) = LoadIrb1200();
            CollisionWorld world = NewWorld();
            RegisterRobot(world, 1, ExtractColliders(spawn));

            var joints = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            var linkPoses = new CorePose[6];
            solver.Forward(joints, linkPoses);
            Vector3 link2Unity = SimulationCoordinateMapper.ToUnityPosition(linkPoses[1].Position);
            GameObject box = NewBox("table_big", CollisionLayers.Table, link2Unity,
                new Vector3(0.5f, 0.5f, 0.5f));
            RegisterBox(world, "table_big", box, CollisionLayers.Table);

            CollisionQueryResult result = world.QueryRobot(1, linkPoses);

            Assert.That(result.HasCollision, Is.True, "The prefab proxy should hit the table box.");
            bool linkContact = false;
            foreach (ContactInfo contact in result.Contacts)
            {
                if (contact.LinkName == "link2")
                {
                    linkContact = true;
                }
            }
            Assert.That(linkContact, Is.True);
            Assert.That(model.ModelId, Is.Not.Empty);
        }
    }
}
