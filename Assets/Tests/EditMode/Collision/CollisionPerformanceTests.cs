using System.Diagnostics;
using NUnit.Framework;
using RoboSim.Tests.EditMode.Collision.Support;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Collision
{
    /// <summary>M05 §8.2: robot query budget.</summary>
    [Category("Performance")]
    public sealed class CollisionPerformanceTests : CollisionTestBase
    {
        private const double QueryBudgetSeconds = 0.5e-3;

        [Test]
        public void QueryRobot_SixLinks_UnderHalfMillisecond()
        {
            CollisionWorld world = NewWorld();
            RobotColliderDescriptor[] colliders = NewSyntheticRobot(out _);
            RegisterRobot(world, 1, colliders);
            GameObject box = NewBox("table_1", CollisionLayers.Table, Vector3.zero,
                new Vector3(0.1f, 0.1f, 0.1f));
            RegisterBox(world, "table_1", box, CollisionLayers.Table);
            CorePose[] poses = LinkPosesAt(Vector3.zero);

            for (int index = 0; index < 200; index++)
            {
                world.QueryRobot(1, poses);
            }

            const int iterations = 2000;
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < iterations; index++)
            {
                world.QueryRobot(1, poses);
            }
            long end = Stopwatch.GetTimestamp();

            double seconds = (end - start) / (double)Stopwatch.Frequency / iterations;
            TestContext.WriteLine($"QueryRobot average {seconds * 1e6:F2} us");
            Assert.That(seconds, Is.LessThanOrEqualTo(QueryBudgetSeconds));
        }
    }
}
