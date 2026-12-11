using System.Diagnostics;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>M2 performance gates from M02 section 8.3.</summary>
    [Category("Performance")]
    public sealed class KinematicsPerformanceTests
    {
        private const double ForwardBudgetSeconds = 1e-6;
        private const double InverseBudgetSeconds = 10e-6;
        private const double JacobianBudgetSeconds = 2e-6;

        [Test]
        public void Forward_HotPath_UnderOneMicrosecond()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            var buffer = new Pose[6];

            for (int i = 0; i < 2000; i++) solver.Forward(q, buffer);
            double seconds = Measure(200000, () => solver.Forward(q, buffer));

            TestContext.WriteLine($"FK average {seconds * 1e6:F3} us");
            Assert.That(seconds, Is.LessThanOrEqualTo(ForwardBudgetSeconds));
        }

        [Test]
        public void Inverse_UnderTenMicroseconds()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
            Pose target = ReferenceFk.Tcp(model, q);

            for (int i = 0; i < 500; i++) solver.Inverse(target, q);
            double seconds = Measure(20000, () => solver.Inverse(target, q));

            TestContext.WriteLine($"IK average {seconds * 1e6:F3} us");
            Assert.That(seconds, Is.LessThanOrEqualTo(InverseBudgetSeconds));
        }

        [Test]
        public void Jacobian_UnderTwoMicroseconds()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);

            for (int i = 0; i < 2000; i++) solver.ComputeJacobian(q);
            double seconds = Measure(200000, () => solver.ComputeJacobian(q));

            TestContext.WriteLine($"Jacobian average {seconds * 1e6:F3} us");
            Assert.That(seconds, Is.LessThanOrEqualTo(JacobianBudgetSeconds));
        }

        private static double Measure(int iterations, System.Action action)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++) action();
            long end = Stopwatch.GetTimestamp();
            return (end - start) / (double)Stopwatch.Frequency / iterations;
        }
    }
}
