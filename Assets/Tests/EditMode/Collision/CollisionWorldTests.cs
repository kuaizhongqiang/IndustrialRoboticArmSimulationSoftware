using NUnit.Framework;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Tests.EditMode.Collision.Support;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Collision
{
    /// <summary>M05 U-01..U-06, U-11..U-16: scene queries, filtering, sorting and slots.</summary>
    public sealed class CollisionWorldTests : CollisionTestBase
    {
        [Test]
        public void LayerMatrix_Default_MatchesDesignTable()
        {
            CollisionLayerMatrix matrix = CollisionLayerMatrix.CreateDefault();

            Assert.That(matrix.ShouldDetect(CollisionLayers.Robot1, CollisionLayers.Robot2), Is.True);
            Assert.That(matrix.ShouldDetect(CollisionLayers.Robot1, CollisionLayers.Robot1), Is.False);
            Assert.That(matrix.ShouldDetect(CollisionLayers.Robot1, CollisionLayers.Table), Is.True);
            Assert.That(matrix.ShouldDetect(CollisionLayers.Workpiece, CollisionLayers.Fence), Is.False);
            Assert.That(matrix.ShouldDetect(CollisionLayers.RobotTcp, CollisionLayers.Workpiece), Is.True);
            Assert.That(matrix.ShouldDetect(CollisionLayers.RobotTcp, CollisionLayers.Robot1), Is.False);
            Assert.That(matrix.GetMask(CollisionLayers.Table) & (1 << CollisionLayers.Robot1), Is.Not.EqualTo(0));
        }

        [Test]
        public void QueryRobot_Overlap_ReportsContactWithLinkAndObjectId()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("table_1", CollisionLayers.Table, Vector3.zero, new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "table_1", box, CollisionLayers.Table);

            CollisionQueryResult result = world.QueryRobot(1, LinkPosesAt(Vector3.zero));

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.Contacts.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(result.MaxPenetration, Is.GreaterThan(0d));

            bool matched = false;
            foreach (ContactInfo contact in result.Contacts)
            {
                if (contact.LinkName == "link1" && contact.OtherObjectId == "table_1")
                {
                    matched = true;
                }
            }
            Assert.That(matched, Is.True, "Expected link1/table_1 contact.");
        }

        [Test]
        public void QueryRobot_GapAboveThreshold_ReportsNoCollision()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("table_1", CollisionLayers.Table, new Vector3(0.2f, 0f, 0f),
                new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "table_1", box, CollisionLayers.Table);

            CollisionQueryResult result = world.QueryRobot(1, LinkPosesAt(Vector3.zero));

            Assert.That(result.HasCollision, Is.False);
            Assert.That(result.Contacts.Count, Is.EqualTo(0));
        }

        [Test]
        public void QueryRobot_DisabledLayerPair_ReportsNoCollision()
        {
            CollisionLayerMatrix matrix = CollisionLayerMatrix.CreateDefault();
            matrix.Set(CollisionLayers.Robot1, CollisionLayers.Table, false);
            CollisionWorld world = NewWorld(matrix: matrix);
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("table_1", CollisionLayers.Table, Vector3.zero, new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "table_1", box, CollisionLayers.Table);

            CollisionQueryResult result = world.QueryRobot(1, LinkPosesAt(Vector3.zero));

            Assert.That(result.HasCollision, Is.False);
        }

        [Test]
        public void SetPairIgnored_SuppressesAndRestoresContact()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("workpiece_1", CollisionLayers.Workpiece, Vector3.zero,
                new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "workpiece_1", box, CollisionLayers.Workpiece);

            world.SetPairIgnored(1, "workpiece_1", true);
            Assert.That(world.QueryRobot(1, LinkPosesAt(Vector3.zero)).HasCollision, Is.False);

            world.SetPairIgnored(1, "workpiece_1", false);
            Assert.That(world.QueryRobot(1, LinkPosesAt(Vector3.zero)).HasCollision, Is.True);
        }

        [Test]
        public void QueryRobot_RepeatedQueries_KeepStableContactOrder()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject boxB = NewBox("table_b", CollisionLayers.Table, Vector3.zero, new Vector3(0.1f, 0.1f, 0.1f));
            GameObject boxA = NewBox("table_a", CollisionLayers.Table, Vector3.zero, new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "table_b", boxB, CollisionLayers.Table);
            RegisterBox(world, "table_a", boxA, CollisionLayers.Table);

            CorePose[] poses = LinkPosesAt(Vector3.zero);
            CollisionQueryResult first = world.QueryRobot(1, poses);
            Assert.That(first.Contacts.Count, Is.EqualTo(2));
            Assert.That(first.Contacts[0].OtherObjectId, Is.EqualTo("table_a"));
            Assert.That(first.Contacts[1].OtherObjectId, Is.EqualTo("table_b"));

            for (int repeat = 0; repeat < 100; repeat++)
            {
                CollisionQueryResult current = world.QueryRobot(1, poses);
                Assert.That(current.Contacts[0].OtherObjectId, Is.EqualTo(first.Contacts[0].OtherObjectId));
                Assert.That(current.Contacts[1].OtherObjectId, Is.EqualTo(first.Contacts[1].OtherObjectId));
            }
        }

        [Test]
        public void QueryRobot_DoesNotMoveSceneObjectsOrRenderRoot()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out GameObject root);
            root.transform.position = new Vector3(3f, 2f, 1f);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("table_1", CollisionLayers.Table, new Vector3(5f, 5f, 5f),
                new Vector3(0.1f, 0.1f, 0.1f));
            SceneObjectDescriptor registered = RegisterBox(world, "table_1", box, CollisionLayers.Table);

            world.QueryRobot(1, LinkPosesAt(Vector3.zero));
            world.QueryRobot(1, LinkPosesAt(new[] { 1, 3 }, new[] { Vector3.zero, Vector3.zero }));

            Assert.That(root.transform.position, Is.EqualTo(new Vector3(3f, 2f, 1f)));
            Assert.That(box.transform.position, Is.EqualTo(new Vector3(5f, 5f, 5f)));
            Assert.That(world.SceneObjects[0].Pose.Position.X, Is.EqualTo(registered.Pose.Position.X));
        }

        [Test]
        public void QuerySelfCollision_AdjacentIgnored_NonAdjacentReported()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);

            CollisionQueryResult adjacent = world.QuerySelfCollision(1,
                LinkPosesAt(new[] { 1, 2 }, new[] { Vector3.zero, Vector3.zero }));
            Assert.That(adjacent.HasCollision, Is.False, "Adjacent links must be exempt.");

            CollisionQueryResult remote = world.QuerySelfCollision(1,
                LinkPosesAt(new[] { 1, 3 }, new[] { Vector3.zero, Vector3.zero }));
            Assert.That(remote.HasCollision, Is.True);
            Assert.That(remote.Contacts[0].LinkName, Is.EqualTo("link1"));
            Assert.That(remote.Contacts[0].OtherObjectId, Is.EqualTo("robot1/link3"));
        }

        [Test]
        public void RegisterRobot_SlotRecycling_WorksAndFifthAliveFails()
        {
            CollisionWorld world = NewWorld();
            for (int robotId = 1; robotId <= 4; robotId++)
            {
                RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
                RegisterRobot(world, robotId, colliders);
            }

            RobotColliderDescriptor[] fifth = NewSyntheticRobot(out _);
            var rejected = world.RegisterRobot(5, fifth);
            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(rejected.ErrorCode, Is.EqualTo(ErrorCodes.M5LayerExhausted));

            world.UnregisterRobot(1);
            RobotColliderDescriptor[] sixth = NewSyntheticRobot(out _);
            var accepted = world.RegisterRobot(6, sixth);
            Assert.That(accepted.IsSuccess, Is.True, accepted.Message);
            world.UnregisterRobot(6);
        }

        [Test]
        public void QueryRobot_UnregisteredRobot_ReturnsEmpty()
        {
            CollisionWorld world = NewWorld();
            CollisionQueryResult result = world.QueryRobot(42, LinkPosesAt(Vector3.zero));
            Assert.That(result.HasCollision, Is.False);
            Assert.That(result.Contacts.Count, Is.EqualTo(0));
        }

        [Test]
        public void QueryRobot_NormalPointsFromOtherTowardRobot()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("table_1", CollisionLayers.Table, new Vector3(0.04f, 0f, 0f),
                new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "table_1", box, CollisionLayers.Table);

            CollisionQueryResult result = world.QueryRobot(1, LinkPosesAt(Vector3.zero));

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.Contacts[0].Normal.X, Is.LessThan(-0.5));
        }
    }
}
