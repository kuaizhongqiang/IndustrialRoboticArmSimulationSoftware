using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Collision
{
    /// <summary>M05 / #128: pure-math CPU collision backend behavior and determinism.</summary>
    public sealed class CpuCollisionWorldTests
    {
        private static RobotColliderDescriptor[] SixBoxes(double size = 0.1d)
        {
            var descriptors = new RobotColliderDescriptor[6];
            for (int link = 1; link <= 6; link++)
            {
                descriptors[link - 1] = new RobotColliderDescriptor(
                    link, CollisionShape.Box(new Double3(size, size, size)));
            }
            return descriptors;
        }

        private static CorePose[] FarPoses()
        {
            var poses = new CorePose[6];
            for (int index = 0; index < poses.Length; index++)
            {
                poses[index] = new CorePose(
                    new Double3(100d + index * 10d, 0d, 0d), QuaternionD.Identity);
            }
            return poses;
        }

        private static SceneObjectDescriptor Box(
            string id, int layer, Double3 position, Double3 size, SceneObjectCategory category = SceneObjectCategory.Table) =>
            new SceneObjectDescriptor(
                id, id, category, CollisionShape.Box(size), layer,
                new CorePose(position, QuaternionD.Identity), true, 1d);

        private static void RegisterSixBoxRobot(CpuCollisionWorld world, int robotId = 1)
        {
            Result<bool> result = world.RegisterRobot(robotId, SixBoxes());
            Assert.That(result.IsSuccess, Is.True, result.ErrorCode + ": " + result.Message);
        }

        [Test]
        public void QueryRobot_BoxOverlap_ReportsContactWithLinkAndObjectId()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.MaxPenetration, Is.EqualTo(0.1d).Within(1e-9d));
            Assert.That(result.Contacts.Count, Is.EqualTo(1));
            Assert.That(result.Contacts[0].LinkName, Is.EqualTo("link1"));
            Assert.That(result.Contacts[0].OtherObjectId, Is.EqualTo("table_1"));
            Assert.That(result.Contacts[0].RobotId, Is.EqualTo(1));
        }

        [Test]
        public void QueryRobot_NormalPointsFromOtherTowardRobot()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table,
                new Double3(0.04d, 0d, 0d), new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.MaxPenetration, Is.EqualTo(0.06d).Within(1e-9d));
            Assert.That(result.Contacts[0].Normal.X, Is.LessThan(-0.999d));
            Assert.That(result.Contacts[0].Normal.Length, Is.EqualTo(1d).Within(1e-9d));
        }

        [Test]
        public void QueryRobot_Gap_ReportsNoCollision()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table,
                new Double3(0.2d, 0d, 0d), new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.False);
            Assert.That(result.Contacts.Count, Is.EqualTo(0));
        }

        [Test]
        public void QueryRobot_ThresholdBelowTolerance_ReportsNoCollision()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            // Overlap 5e-5 m is below Tolerances.CollisionPenetration (1e-4 m).
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table,
                new Double3(0.09995d, 0d, 0d), new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.False);
        }

        [Test]
        public void QueryRobot_DisabledLayerPair_ReportsNoCollision()
        {
            CollisionLayerMatrix matrix = CollisionLayerMatrix.CreateDefault();
            matrix.Set(CollisionLayers.Robot1, CollisionLayers.Table, false);
            var world = new CpuCollisionWorld(layerMatrix: matrix);
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            Assert.That(world.QueryRobot(1, poses).HasCollision, Is.False);
        }

        [Test]
        public void SetPairIgnored_SuppressesAndRestoresContact()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("workpiece_1", CollisionLayers.Workpiece, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d), SceneObjectCategory.Workpiece));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            world.SetPairIgnored(1, "workpiece_1", true);
            Assert.That(world.QueryRobot(1, poses).HasCollision, Is.False);
            world.SetPairIgnored(1, "workpiece_1", false);
            Assert.That(world.QueryRobot(1, poses).HasCollision, Is.True);
        }

        [Test]
        public void QueryRobot_RepeatedQueries_KeepStableContactOrder()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_b", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            world.RegisterSceneObject(Box("table_a", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult first = world.QueryRobot(1, poses);
            Assert.That(first.Contacts.Count, Is.EqualTo(2));
            Assert.That(first.Contacts[0].OtherObjectId, Is.EqualTo("table_a"));
            Assert.That(first.Contacts[1].OtherObjectId, Is.EqualTo("table_b"));
            for (int repeat = 0; repeat < 50; repeat++)
            {
                CollisionQueryResult current = world.QueryRobot(1, poses);
                Assert.That(current.Contacts[0].OtherObjectId, Is.EqualTo("table_a"));
                Assert.That(current.Contacts[1].OtherObjectId, Is.EqualTo("table_b"));
            }
        }

        [Test]
        public void QuerySelfCollision_AdjacentIgnored_NonAdjacentReported()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);

            CorePose[] adjacent = FarPoses();
            adjacent[0] = new CorePose(Double3.Zero, QuaternionD.Identity);
            adjacent[1] = new CorePose(Double3.Zero, QuaternionD.Identity);
            Assert.That(world.QuerySelfCollision(1, adjacent).HasCollision, Is.False,
                "Adjacent links must be exempt.");

            CorePose[] remote = FarPoses();
            remote[0] = new CorePose(Double3.Zero, QuaternionD.Identity);
            remote[2] = new CorePose(Double3.Zero, QuaternionD.Identity);
            CollisionQueryResult result = world.QuerySelfCollision(1, remote);
            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.Contacts[0].LinkName, Is.EqualTo("link1"));
            Assert.That(result.Contacts[0].OtherObjectId, Is.EqualTo("robot1/link3"));
        }

        [Test]
        public void QueryRobot_OtherRobot_ReportsRobotScopedOtherId()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world, 1);
            RegisterSixBoxRobot(world, 2);
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.Contacts[0].OtherObjectId, Is.EqualTo("robot2/link1"));
        }

        [Test]
        public void QueryRobot_CapsuleAgainstBox_ReportsExactDepth()
        {
            var world = new CpuCollisionWorld();
            var descriptors = new[]
            {
                new RobotColliderDescriptor(1, CollisionShape.Capsule(0.05d, 0.2d, 2)),
            };
            Assert.That(world.RegisterRobot(1, descriptors).IsSuccess, Is.True);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table,
                new Double3(0.1d, 0d, 0d), new Double3(0.2d, 0.2d, 0.2d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.MaxPenetration, Is.EqualTo(0.05d).Within(1e-4d));
            Assert.That(result.Contacts[0].Normal.X, Is.LessThan(-0.99d));
        }

        [Test]
        public void QueryRobot_SphereAgainstCapsule_ReportsContact()
        {
            var world = new CpuCollisionWorld();
            var descriptors = new[]
            {
                new RobotColliderDescriptor(1, CollisionShape.Sphere(0.05d)),
            };
            Assert.That(world.RegisterRobot(1, descriptors).IsSuccess, Is.True);
            world.RegisterSceneObject(new SceneObjectDescriptor(
                "rod", "rod", SceneObjectCategory.Fixture,
                CollisionShape.Capsule(0.03d, 0.4d, 1), CollisionLayers.Fixture,
                new CorePose(new Double3(0.07d, 0d, 0d), QuaternionD.Identity), true, 1d));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult result = world.QueryRobot(1, poses);

            Assert.That(result.HasCollision, Is.True);
            Assert.That(result.MaxPenetration, Is.EqualTo(0.01d).Within(1e-9d));
            Assert.That(result.Contacts[0].Normal.X, Is.LessThan(-0.99d));
        }

        [Test]
        public void RegisterRobot_SlotRecycling_AndFifthFails()
        {
            var world = new CpuCollisionWorld();
            for (int robotId = 1; robotId <= 4; robotId++)
            {
                RegisterSixBoxRobot(world, robotId);
            }
            Result<bool> rejected = world.RegisterRobot(5, SixBoxes());
            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(rejected.ErrorCode, Is.EqualTo(ErrorCodes.M5LayerExhausted));

            world.UnregisterRobot(1);
            Result<bool> accepted = world.RegisterRobot(6, SixBoxes());
            Assert.That(accepted.IsSuccess, Is.True, accepted.Message);
        }

        [Test]
        public void RegisterRobot_InvalidShape_FailsAndReleasesSlot()
        {
            var world = new CpuCollisionWorld();
            var invalid = new[]
            {
                new RobotColliderDescriptor(1, CollisionShape.Box(new Double3(0d, 0.1d, 0.1d))),
            };
            Result<bool> rejected = world.RegisterRobot(1, invalid);
            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(world.QueryRobot(1, FarPoses()).HasCollision, Is.False);

            RegisterSixBoxRobot(world, 1);
            Assert.That(world.QueryRobot(1, FarPoses()).HasCollision, Is.False);
        }

        [Test]
        public void RegisterSceneObject_InvalidOrDuplicate_IsRejected()
        {
            var world = new CpuCollisionWorld();
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table, new Double3(1d, 0d, 0d),
                new Double3(0.1d, 0.1d, 0.1d)));
            world.RegisterSceneObject(Box("bad", CollisionLayers.Table, Double3.Zero,
                new Double3(0d, 0d, 0d)));
            world.RegisterSceneObject(Box("bad_layer", 99, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));

            Assert.That(world.SceneObjects.Count, Is.EqualTo(1));
        }

        [Test]
        public void SetPose_And_SetCollisionEnabled_UpdateQueriesAndRevision()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table,
                new Double3(0.5d, 0d, 0d), new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);
            Assert.That(world.QueryRobot(1, poses).HasCollision, Is.False);

            long revision = world.Revision;
            world.SetPose("table_1", new CorePose(Double3.Zero, QuaternionD.Identity));
            Assert.That(world.Revision, Is.GreaterThan(revision));
            Assert.That(world.QueryRobot(1, poses).HasCollision, Is.True);

            world.SetCollisionEnabled("table_1", false);
            Assert.That(world.QueryRobot(1, poses).HasCollision, Is.False);

            world.RegisterSceneObject(Box("table_2", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            world.UnregisterSceneObject("table_2");
            Assert.That(world.SceneObjects.Count, Is.EqualTo(1));
        }

        [Test]
        public void QueryRobotAndSelf_MatchesSeparateQueries()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);
            poses[2] = new CorePose(Double3.Zero, QuaternionD.Identity);

            CollisionQueryResult sceneOnly = world.QueryRobot(1, poses);
            CollisionQueryResult selfOnly = world.QuerySelfCollision(1, poses);
            world.QueryRobotAndSelf(1, poses, out CollisionQueryResult scene, out CollisionQueryResult self);

            Assert.That(scene.HasCollision, Is.EqualTo(sceneOnly.HasCollision));
            Assert.That(scene.Contacts.Count, Is.EqualTo(sceneOnly.Contacts.Count));
            Assert.That(self.HasCollision, Is.EqualTo(selfOnly.HasCollision));
            Assert.That(self.Contacts.Count, Is.EqualTo(selfOnly.Contacts.Count));
            Assert.That(self.Contacts[0].OtherObjectId, Is.EqualTo("robot1/link3"));
        }

        [Test]
        public void QueryRobot_Unregistered_ReturnsEmptyAndWarnsOnce()
        {
            var log = new CountingLogSink();
            var world = new CpuCollisionWorld(log: log);
            CollisionQueryResult result = world.QueryRobot(42, FarPoses());
            Assert.That(result.HasCollision, Is.False);
            Assert.That(result.Contacts.Count, Is.EqualTo(0));
            Assert.That(log.Warnings, Is.EqualTo(1));
        }

        [Test]
        public void QueryRobot_SteadyState_DoesNotAllocate()
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table, Double3.Zero,
                new Double3(0.1d, 0.1d, 0.1d)));
            world.RegisterSceneObject(Box("table_2", CollisionLayers.Table,
                new Double3(0.4d, 0d, 0d), new Double3(0.1d, 0.1d, 0.1d)));
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(Double3.Zero, QuaternionD.Identity);
            for (int warmup = 0; warmup < 64; warmup++)
            {
                world.QueryRobotAndSelf(1, poses, out _, out _);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 500; iteration++)
            {
                world.QueryRobotAndSelf(1, poses, out CollisionQueryResult scene, out CollisionQueryResult self);
                Assert.That(scene.HasCollision || self.HasCollision, Is.True);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0L), "CPU collision queries must not allocate in steady state.");
        }

        [Test]
        public void QueryRobot_RepeatedRuns_AreBitIdentical()
        {
            CorePose[] poses = FarPoses();
            poses[0] = new CorePose(new Double3(0.01d, 0.002d, 0.003d),
                QuaternionD.FromAxisAngle(Double3.UnitZ, 0.3d));
            poses[1] = new CorePose(new Double3(0.02d, -0.01d, 0.02d),
                QuaternionD.FromAxisAngle(Double3.UnitX, -0.4d));

            string first = RunScript(poses, 0);
            string second = RunScript(poses, 0);
            Assert.That(second, Is.EqualTo(first));
        }

        private static string RunScript(CorePose[] poses, int seed)
        {
            var world = new CpuCollisionWorld();
            RegisterSixBoxRobot(world);
            world.RegisterSceneObject(Box("table_1", CollisionLayers.Table,
                new Double3(0.03d, 0.01d, 0d), new Double3(0.1d, 0.1d, 0.1d)));
            world.RegisterSceneObject(Box("table_2", CollisionLayers.Table,
                new Double3(0.05d, -0.02d, 0.01d), new Double3(0.1d, 0.1d, 0.1d)));
            _ = seed;
            var builder = new System.Text.StringBuilder();
            world.QueryRobotAndSelf(1, poses, out CollisionQueryResult scene, out CollisionQueryResult self);
            Append(builder, scene);
            Append(builder, self);
            return builder.ToString();
        }

        private static void Append(System.Text.StringBuilder builder, CollisionQueryResult result)
        {
            builder.Append(result.HasCollision).Append('|')
                .Append(result.MaxPenetration.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            for (int index = 0; index < result.Contacts.Count; index++)
            {
                ContactInfo contact = result.Contacts[index];
                builder.Append(';').Append(contact.LinkName).Append(':').Append(contact.OtherObjectId)
                    .Append(':').Append(contact.Penetration.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(':').Append(contact.Normal.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        private sealed class CountingLogSink : RoboSim.Core.Events.ILogSink
        {
            public int Warnings;
            public void Log(RoboSim.Core.Events.LogSeverity severity, string code, string message)
            {
                if (severity == RoboSim.Core.Events.LogSeverity.Warning)
                {
                    Warnings++;
                }
            }
        }
    }
}
