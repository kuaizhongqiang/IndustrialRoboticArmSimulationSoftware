using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>U-01, U-02, U-10: forward kinematics against an independent URDF reference.</summary>
    public sealed class ForwardKinematicsTests
    {
        [Test]
        public void Forward_ZeroPose_MatchesIndependentReference_AllModels()
        {
            IRobotModel[] models =
            {
                FakeRobotModel.CreateAbb(),
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            foreach (IRobotModel model in models)
            {
                IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
                Pose actual = solver.ForwardTcp(JointVector.Zero);
                Pose expected = ReferenceFk.Tcp(model, JointVector.Zero);
                KinematicsTestSupport.AssertPoseMatches(expected, actual, 1e-9,
                    $"{model.ModelId} zero pose");
            }
        }

        [Test]
        public void Forward_RandomJoints_MatchesIndependentReference()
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
                for (int sample = 0; sample < 200; sample++)
                {
                    JointVector q = KinematicsTestSupport.RandomJoints(random, model);
                    Pose actualFlange = solver.Forward(q, out _);
                    Pose expectedFlange = ReferenceFk.Flange(model, q);
                    KinematicsTestSupport.AssertPoseMatches(expectedFlange, actualFlange, 1e-9,
                        $"{model.ModelId} flange sample {sample}");

                    Pose actualTcp = solver.ForwardTcp(q);
                    Pose expectedTcp = ReferenceFk.Tcp(model, q);
                    KinematicsTestSupport.AssertPoseMatches(expectedTcp, actualTcp, 1e-9,
                        $"{model.ModelId} tcp sample {sample}");
                }
            }
        }

        [Test]
        public void Forward_BufferOverload_WritesSixLinkPosesAndReturnsFlange()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var buffer = new Pose[6];

            Pose flange = solver.Forward(new JointVector(0.1, 0.2, -0.3, 0.4, 0.5, 0.6), buffer);

            Assert.That(buffer.Length, Is.EqualTo(6));
            KinematicsTestSupport.AssertPoseMatches(
                flange, buffer[5].Multiply(model.Flange), 1e-12, "link6 to flange");
        }

        [Test]
        public void ForwardTcp_EqualsFlangeTimesToolFrame()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var q = new JointVector(0.2, -0.4, 0.3, 0.1, 0.6, -0.5);

            Pose expected = solver.Forward(q, out _).Multiply(model.Tool.FlangeToTcp);
            KinematicsTestSupport.AssertPoseMatches(expected, solver.ForwardTcp(q), 1e-12, "tool composition");
        }
    }
}
