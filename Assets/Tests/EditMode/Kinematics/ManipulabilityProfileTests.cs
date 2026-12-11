using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>Calibrated kinematics blocks must load and enable manipulability thresholds.</summary>
    public sealed class ManipulabilityProfileTests
    {
        [Test]
        public void RealModels_LoadCalibratedProfile()
        {
            IRobotModel[] models =
            {
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            foreach (IRobotModel model in models)
            {
                KinematicsProfile profile = model.KinematicsProfile;
                Assert.That(profile.IsCalibrated, Is.True, $"{model.ModelId} is not calibrated");
                Assert.That(profile.CharacteristicLengthM, Is.GreaterThan(0d));
                Assert.That(profile.ManipulabilityWarning, Is.GreaterThan(profile.ManipulabilityFault));
                Assert.That(profile.ManipulabilityFault, Is.GreaterThan(0d));
                Assert.That(profile.CalibrationSource, Is.Not.Null.And.Not.Empty);
            }
        }

        [Test]
        public void RealModels_CalibratedThresholdsAreOperational()
        {
            IRobotModel[] models =
            {
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            foreach (IRobotModel model in models)
            {
                IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
                var q = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);
                SingularityReport report = solver.EvaluateSingularity(q);
                Assert.That(double.IsFinite(report.Manipulability), Is.True);
                Assert.That(report.Manipulability, Is.GreaterThan(0d));
                Assert.That(double.IsFinite(report.Margin), Is.True);
            }
        }
    }
}
