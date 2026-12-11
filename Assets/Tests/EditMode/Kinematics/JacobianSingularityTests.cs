using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>U-08/U-09: Jacobian finite-difference validation and singularity semantics.</summary>
    public sealed class JacobianSingularityTests
    {
        [Test]
        public void Jacobian_MatchesCentralFiniteDifference()
        {
            var random = new Random(4242);
            IRobotModel[] models =
            {
                FakeRobotModel.CreateAbb(),
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
            };

            const double step = 1e-6;
            foreach (IRobotModel model in models)
            {
                IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
                for (int sample = 0; sample < 50; sample++)
                {
                    JointVector q = KinematicsTestSupport.RandomJoints(random, model, 5d);
                    if (solver.EvaluateSingularity(q).IsSingular) continue;
                    Jacobian jacobian = solver.ComputeJacobian(q);

                    for (int joint = 0; joint < 6; joint++)
                    {
                        JointVector plus = q;
                        JointVector minus = q;
                        plus = WithJoint(plus, joint, q[joint] + step);
                        minus = WithJoint(minus, joint, q[joint] - step);

                        Pose posePlus = solver.ForwardTcp(plus);
                        Pose poseMinus = solver.ForwardTcp(minus);
                        Double3 linear = (posePlus.Position - poseMinus.Position) / (2d * step);
                        QuaternionD delta = posePlus.Rotation * poseMinus.Rotation.Conjugate;
                        Double3 angular = KinematicsTestSupport.RotationVector(delta) / (2d * step);

                        double linearError = (linear - jacobian.Column(joint).Linear).Length;
                        double angularError = (angular - jacobian.Column(joint).Angular).Length;
                        Assert.That(linearError, Is.LessThanOrEqualTo(1e-6),
                            $"{model.ModelId} J{joint + 1} linear FD error {linearError:E3}");
                        Assert.That(angularError, Is.LessThanOrEqualTo(1e-6),
                            $"{model.ModelId} J{joint + 1} angular FD error {angularError:E3}");
                    }
                }
            }
        }

        [Test]
        public void EvaluateSingularity_WristZero_ReportsWristSingular()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0d, 0.6);

            SingularityReport report = solver.EvaluateSingularity(q);

            Assert.That(report.IsSingular, Is.True);
            Assert.That(report.Kind, Is.EqualTo(SingularityKind.Wrist));
        }

        [Test]
        public void EvaluateSingularity_ElbowUsesGeometricAngle_NotJointQ3()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            double theta0 = KinematicsTestSupport.Theta0(model);

            var straight = new JointVector(0.2, 0.3, -theta0, 0.5, 0.7, 0.6);
            SingularityReport straightReport = solver.EvaluateSingularity(straight);
            Assert.That(straightReport.IsSingular, Is.True);
            Assert.That(straightReport.Kind, Is.EqualTo(SingularityKind.Elbow));

            var zeroQ3 = new JointVector(0.2, 0.3, 0d, 0.5, 0.7, 0.6);
            SingularityReport zeroReport = solver.EvaluateSingularity(zeroQ3);
            Assert.That(zeroReport.Kind, Is.Not.EqualTo(SingularityKind.Elbow),
                "q3 = 0 is the ABB zero pose and must not be treated as an elbow singularity.");
        }

        [Test]
        public void EvaluateSingularity_WristCenterOnAxis_ReportsShoulder()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);

            double a2 = model.Joints[2].Origin.Z;
            double l3 = KinematicsTestSupport.L3(model);
            double theta0 = KinematicsTestSupport.Theta0(model);
            double q2 = Math.PI / 2d;
            double delta = Math.Acos(-a2 / l3);
            double q3 = delta - theta0;

            var q = new JointVector(0d, q2, q3, 0.2, 0.7, 0.3);
            SingularityReport report = solver.EvaluateSingularity(q);

            Assert.That(report.IsSingular, Is.True);
            Assert.That(report.Kind, Is.EqualTo(SingularityKind.Shoulder));
        }

        [Test]
        public void EvaluateSingularity_CalibratedProfile_EnablesManipulabilityFault()
        {
            var profile = new KinematicsProfile(1d, 2e9, 1e9, true, "unit-test");
            IRobotModel model = FakeRobotModel.CreateAbb(profile: profile);
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);

            SingularityReport report = solver.EvaluateSingularity(q);

            Assert.That(report.IsSingular, Is.True);
            Assert.That(report.Kind, Is.EqualTo(SingularityKind.None));
        }

        [Test]
        public void Manipulability_InteriorPose_IsPositiveAndFinite()
        {
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(FakeRobotModel.CreateAbb());
            var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);

            double manipulability = solver.Manipulability(q);
            SingularityReport report = solver.EvaluateSingularity(q);

            Assert.That(manipulability, Is.GreaterThan(0d));
            Assert.That(double.IsFinite(manipulability), Is.True);
            Assert.That(report.ConditionNumber, Is.GreaterThanOrEqualTo(1d));
            Assert.That(report.Margin, Is.GreaterThan(0d));
        }

        private static JointVector WithJoint(JointVector q, int index, double value)
        {
            switch (index)
            {
                case 0: return new JointVector(value, q.J2, q.J3, q.J4, q.J5, q.J6);
                case 1: return new JointVector(q.J1, value, q.J3, q.J4, q.J5, q.J6);
                case 2: return new JointVector(q.J1, q.J2, value, q.J4, q.J5, q.J6);
                case 3: return new JointVector(q.J1, q.J2, q.J3, value, q.J5, q.J6);
                case 4: return new JointVector(q.J1, q.J2, q.J3, q.J4, value, q.J6);
                case 5: return new JointVector(q.J1, q.J2, q.J3, q.J4, q.J5, value);
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }
}
