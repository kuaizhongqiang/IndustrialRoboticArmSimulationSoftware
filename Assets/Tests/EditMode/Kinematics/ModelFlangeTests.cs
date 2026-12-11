using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>Both real configs must carry the composed link_6-tool0 flange rotation.</summary>
    public sealed class ModelFlangeTests
    {
        [Test]
        public void RealModels_Flange_IsNinetyDegreeYRotation()
        {
            IRobotModel[] models =
            {
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };
            Pose expected = Pose.FromXYZRPY(Double3.Zero, new Double3(0d, Math.PI / 2d, 0d));

            foreach (IRobotModel model in models)
            {
                KinematicsTestSupport.AssertPoseMatches(expected, model.Flange, 1e-12,
                    $"{model.ModelId} flange");
            }
        }

        [Test]
        public void RealModels_FlangePosition_IsZero()
        {
            IRobotModel[] models =
            {
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            foreach (IRobotModel model in models)
            {
                Assert.That(model.Flange.Position.Length, Is.LessThanOrEqualTo(1e-12),
                    $"{model.ModelId} flange translation");
            }
        }
    }
}
