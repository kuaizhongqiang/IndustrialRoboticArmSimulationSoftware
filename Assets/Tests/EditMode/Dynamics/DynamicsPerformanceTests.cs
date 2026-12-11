using System.Diagnostics;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Dynamics
{
    /// <summary>M04 §8.3: RNEA hot-path budget.</summary>
    [Category("Performance")]
    public sealed class DynamicsPerformanceTests
    {
        private const double RneaBudgetSeconds = 20e-6;

        [Test]
        public void Compute_SixAxis_UnderTwentyMicroseconds()
        {
            var model = FakeRobotModel.CreateAbb();
            var solver = new InverseDynamicsSolver(model);
            var joints = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            var velocities = new JointVector(0.4, -0.2, 0.3, -0.1, 0.2, 0.5);
            var accelerations = new JointVector(-0.5, 0.3, 0.2, -0.4, 0.1, 0.3);

            for (int index = 0; index < 2000; index++)
            {
                solver.Compute(joints, velocities, accelerations, PayloadState.None);
            }

            const int iterations = 100000;
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < iterations; index++)
            {
                solver.Compute(joints, velocities, accelerations, PayloadState.None);
            }
            long end = Stopwatch.GetTimestamp();

            double seconds = (end - start) / (double)Stopwatch.Frequency / iterations;
            TestContext.WriteLine($"RNEA average {seconds * 1e6:F3} us");
            Assert.That(seconds, Is.LessThanOrEqualTo(RneaBudgetSeconds));
        }
    }
}
