using System;
using NUnit.Framework;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>U-03..U-08, U-10: analytic inverse kinematics and selection.</summary>
    public sealed class InverseKinematicsTests
    {
        private const double PoseTolerance = 1e-9;
        private const double JointTolerance = 1e-6;

        [Test]
        public void Inverse_ClosedLoop_RandomJoints_RecoversJoints()
        {
            var random = new Random(20261211);
            IRobotModel[] models =
            {
                FakeRobotModel.CreateAbb(),
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            foreach (IRobotModel model in models)
            {
                IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
                int verified = 0;
                int attempts = 0;
                while (verified < 1000 && attempts < 5000)
                {
                    attempts++;
                    JointVector q = KinematicsTestSupport.RandomJoints(random, model, 1.5d);
                    if (solver.EvaluateSingularity(q).IsSingular) continue;

                    Pose target = ReferenceFk.Tcp(model, q);
                    var result = solver.Inverse(target, q);
                    Assert.That(result.IsSuccess, Is.True,
                        $"{model.ModelId}: IK failed for sample {attempts}: {result.ErrorCode} {result.Message}");

                    JointVector selected = result.Value.Selected;
                    double jointError = selected.MaxAbsDifference(q);
                    Assert.That(jointError, Is.LessThanOrEqualTo(JointTolerance),
                        $"{model.ModelId}: joint recovery {jointError:E3} at sample {attempts}");

                    KinematicsTestSupport.AssertPoseMatches(target, solver.ForwardTcp(selected),
                        PoseTolerance, $"{model.ModelId} closed loop sample {attempts}");
                    verified++;
                }

                Assert.That(verified, Is.EqualTo(1000), $"{model.ModelId}: only {verified} valid samples");
            }
        }

        [Test]
        public void Inverse_GenericPose_ReturnsEightBranches()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.3, 0.4, -0.5, 0.6, 0.7, 0.8);
            Pose target = ReferenceFk.Tcp(model, q);

            var result = solver.Inverse(target, q);

            Assert.That(result.IsSuccess, Is.True, result.Message);
            Assert.That(result.Value.Solutions.Count, Is.EqualTo(8), "Expected eight analytic branches.");
            Assert.That(result.Value.SelectedIndex, Is.GreaterThanOrEqualTo(0));

            foreach (JointVector solution in result.Value.Solutions)
            {
                KinematicsTestSupport.AssertPoseMatches(target, solver.ForwardTcp(solution),
                    PoseTolerance, $"branch {solution}");
            }
        }

        [Test]
        public void Inverse_Unreachable_ReturnsM2UnreachableWithoutException()
        {
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(FakeRobotModel.CreateAbb());
            var target = new Pose(new Double3(10d, 0d, 0d), QuaternionD.Identity);

            var result = solver.Inverse(target, JointVector.Zero);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M2Unreachable));
        }

        [Test]
        public void Inverse_AllBranchesOutOfLimits_ReturnsM2NoValidBranch()
        {
            var limits = new[]
            {
                new[] { 0d, 1d },
                new[] { -100d, 130d },
                new[] { -200d, 70d },
                new[] { -270d, 270d },
                new[] { -130d, 130d },
                new[] { -360d, 360d },
            };
            IRobotModel model = FakeRobotModel.CreateWithLimits(
                limits, 1d, 0.3991, 0d, 0.448, 0.042, 0.451, 0.082);
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var source = new JointVector(Math.PI / 2d, 0.3, 0.4, 0.5, 0.6, 0.7);
            Pose target = ReferenceFk.Tcp(model, source);

            var result = solver.Inverse(target, JointVector.Zero);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M2NoValidBranch));
        }

        [Test]
        public void Inverse_J3BeyondMinusPi_UsesLimitAwareRepresentative()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            double q3 = -190d * Math.PI / 180d;
            var q = new JointVector(0.2, 0.3, q3, 0.4, 0.5, 0.6);
            Pose target = ReferenceFk.Tcp(model, q);

            var result = solver.Inverse(target, q);

            Assert.That(result.IsSuccess, Is.True, result.Message);
            Assert.That(result.Value.Selected.J3, Is.EqualTo(q3).Within(JointTolerance));
        }

        [Test]
        public void Inverse_PeriodicJoints_RecoversNearestRepresentatives()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(
                0.3, 0.2, -0.4,
                260d * Math.PI / 180d,
                0.6,
                350d * Math.PI / 180d);
            Pose target = ReferenceFk.Tcp(model, q);

            var result = solver.Inverse(target, q);

            Assert.That(result.IsSuccess, Is.True, result.Message);
            Assert.That(result.Value.Selected.MaxAbsDifference(q), Is.LessThanOrEqualTo(JointTolerance));
        }

        [Test]
        public void Inverse_OffsetGeometries_ClosedLoop()
        {
            var random = new Random(9988);
            IRobotModel[] models =
            {
                FakeRobotModel.CreateAbb(a1: 0.15d, a3: 0d, d4: 0.795d, d6: 0.085d, a2: 0.7d, d1: 0.445d),
                FakeRobotModel.CreateAbb(a1: 0d, a3: 0.115d, d4: 0.795d, d6: 0.085d, a2: 0.7d, d1: 0.445d),
                FakeRobotModel.CreateAbb(a1: 0.15d, a3: 0.115d, d4: 0.795d, d6: 0.085d, a2: 0.7d, d1: 0.445d),
            };

            foreach (IRobotModel model in models)
            {
                IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
                int verified = 0;
                for (int attempt = 0; attempt < 2000 && verified < 300; attempt++)
                {
                    JointVector q = KinematicsTestSupport.RandomJoints(random, model, 2d);
                    if (solver.EvaluateSingularity(q).IsSingular) continue;
                    Pose target = ReferenceFk.Tcp(model, q);
                    var result = solver.Inverse(target, q);
                    Assert.That(result.IsSuccess, Is.True, result.Message);
                    Assert.That(result.Value.Selected.MaxAbsDifference(q), Is.LessThanOrEqualTo(JointTolerance));
                    verified++;
                }
                Assert.That(verified, Is.EqualTo(300), "Not enough non-singular offset samples.");
            }
        }

        [Test]
        public void Inverse_RearBranch_ProducesPiSeparatedQ1()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(1.0, 0.5, -0.6, 0.2, 0.7, 0.3);
            Pose target = ReferenceFk.Tcp(model, q);

            var result = solver.Inverse(target, q);

            Assert.That(result.IsSuccess, Is.True, result.Message);
            bool hasRear = false;
            foreach (JointVector solution in result.Value.Solutions)
            {
                double difference = Math.Abs(Math.Abs(solution.J1 - q.J1) - Math.PI);
                if (difference < 1e-9) hasRear = true;
            }
            Assert.That(hasRear, Is.True, "Expected a q1 + pi rear branch.");
        }

        [Test]
        public void Inverse_NonUnitQuaternion_IsNormalizedAndSucceeds()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.6, 0.7);
            Pose target = ReferenceFk.Tcp(model, q);
            var scaled = new Pose(target.Position, new QuaternionD(
                target.Rotation.X * 2d, target.Rotation.Y * 2d,
                target.Rotation.Z * 2d, target.Rotation.W * 2d));

            var result = solver.Inverse(scaled, q);

            Assert.That(result.IsSuccess, Is.True, result.Message);
            Assert.That(result.Value.Selected.MaxAbsDifference(q), Is.LessThanOrEqualTo(JointTolerance));
        }

        [Test]
        public void Inverse_NaNInput_ReturnsM2Numerical()
        {
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(FakeRobotModel.CreateAbb());
            var target = new Pose(new Double3(double.NaN, 0d, 0d), QuaternionD.Identity);

            var result = solver.Inverse(target, JointVector.Zero);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M2Numerical));
        }
    }
}
