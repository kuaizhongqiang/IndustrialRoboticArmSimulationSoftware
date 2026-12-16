using System;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.Core.Events;
using RoboSim.Tests.EditMode.Integration.Support;
using RoboSim.World.Simulation;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// P-14 / #109: fixed-step data structures must not allocate on the steady path. These tests
    /// measure managed allocations directly so a future regression fails with a concrete number.
    /// </summary>
    public sealed class StepAllocationTests
    {
        [Test]
        public void Registry_SnapshotAndGet_DoNotAllocate()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                var registry = (RobotInstanceRegistry)rig.Host.Registry;

                // Warm up any lazy runtime/JIT helpers before measuring.
                registry.SnapshotOrdered();
                registry.Get(1);

                const int calls = 10000;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int index = 0; index < calls; index++)
                {
                    IReadOnlyList<RoboSim.Robot.Instance.Abstractions.IRobotInstance> snapshot =
                        registry.SnapshotOrdered();
                    _ = snapshot.Count;
                    _ = registry.Get(1);
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.That(allocated, Is.Zero, "SnapshotOrdered/Get must not allocate in the steady state.");
            }
        }

        [Test]
        public void Registry_RegistersInAscendingRobotIdOrder_EvenAfterRemoval()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 3);
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 2);
                var registry = (RobotInstanceRegistry)rig.Host.Registry;

                IReadOnlyList<RoboSim.Robot.Instance.Abstractions.IRobotInstance> snapshot = registry.SnapshotOrdered();
                Assert.That(snapshot.Count, Is.EqualTo(3));
                Assert.That(snapshot[0].RobotId, Is.EqualTo(1));
                Assert.That(snapshot[1].RobotId, Is.EqualTo(2));
                Assert.That(snapshot[2].RobotId, Is.EqualTo(3));

                registry.Unregister(2);
                Assert.That(registry.Get(2), Is.Null);
                Assert.That(registry.SnapshotOrdered().Count, Is.EqualTo(2));
                Assert.That(registry.SnapshotOrdered()[1].RobotId, Is.EqualTo(3));
            }
        }

        [Test]
        public void CommandQueue_DequeueDueWithBuffer_DoesNotAllocate()
        {
            var queue = new SimulationCommandQueue();
            var buffer = new SimulationCommand[64];
            queue.Enqueue(new SimulationCommand("a", "sim.pause", 1, "{}"));
            queue.Enqueue(new SimulationCommand("b", "sim.step", 2, "{}"));
            queue.Enqueue(new SimulationCommand("c", "telemetry.export", 3, "{}"));

            long before = GC.GetAllocatedBytesForCurrentThread();
            int due = queue.DequeueDue(2, buffer);
            for (int index = 0; index < 1000; index++)
            {
                _ = queue.DequeueDue(1, buffer);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(due, Is.EqualTo(2));
            Assert.That(buffer[0].Id, Is.EqualTo("a"));
            Assert.That(buffer[1].Id, Is.EqualTo("b"));
            Assert.That(queue.Count, Is.EqualTo(1));
            Assert.That(allocated, Is.Zero, "DequeueDue(frame, buffer) must not allocate.");
        }
    }
}
