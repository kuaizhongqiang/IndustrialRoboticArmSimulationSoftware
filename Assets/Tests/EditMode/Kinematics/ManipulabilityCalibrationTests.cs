using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>
    /// Explicit calibration run: samples 100,000 Halton poses per model and prints
    /// manipulability percentiles used for the kinematics block in the model JSON.
    /// </summary>
    public sealed class ManipulabilityCalibrationTests
    {
        private const int SampleCount = 100000;

        [Test]
        [Explicit]
        [Category("Calibration")]
        public void Calibrate_RealModels()
        {
            Calibrate("IRB1200", "irb1200_5_90.json");
            Calibrate("IRB2600", "irb2600_12_165.json");
        }

        private static void Calibrate(string modelName, string file)
        {
            IRobotModel model = KinematicsTestSupport.LoadReal(modelName, file);
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);

            var values = new double[SampleCount];
            for (int i = 0; i < SampleCount; i++)
            {
                values[i] = solver.Manipulability(HaltonSequence.Joints(i, model));
            }
            Array.Sort(values);

            double p01 = values[(int)(SampleCount * 0.01)];
            double p05 = values[(int)(SampleCount * 0.05)];
            double median = values[SampleCount / 2];
            double p95 = values[(int)(SampleCount * 0.95)];
            double characteristicLength = CharacteristicLength(model);

            TestContext.WriteLine(
                $"CALIB|{model.ModelId}|samples={SampleCount}|Lc={characteristicLength:R}" +
                $"|min={values[0]:R}|p01={p01:R}|p05={p05:R}|median={median:R}" +
                $"|p95={p95:R}|max={values[SampleCount - 1]:R}");
        }

        private static double CharacteristicLength(IRobotModel model)
        {
            double a1 = model.Joints[1].Origin.X;
            double a2 = model.Joints[2].Origin.Z;
            double a3 = model.Joints[3].Origin.Z;
            double d4 = model.Joints[4].Origin.X;
            double d6 = model.Joints[5].Origin.X;
            return a1 + a2 + Math.Sqrt(a3 * a3 + d4 * d4) + d6;
        }
    }
}
