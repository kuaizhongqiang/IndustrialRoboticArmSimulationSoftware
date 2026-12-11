using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Tests.EditMode.Dynamics.Support;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Dynamics
{
    /// <summary>
    /// M04 U-11: general six-axis states compared against the independent world-frame
    /// implementation in <see cref="ReferenceRnea"/> (4x4 homogeneous transforms).
    /// </summary>
    public sealed class CrossValidationTests
    {
        private const double TorqueTolerance = 1e-8;

        [Test]
        public void Compute_RealModels_MatchIndependentWorldFrameRnea()
        {
            IRobotModel[] models =
            {
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            var random = new Random(20261212);
            foreach (IRobotModel model in models)
            {
                var solver = new InverseDynamicsSolver(model);
                for (int sample = 0; sample < 1000; sample++)
                {
                    JointVector joints = KinematicsTestSupport.RandomJoints(random, model, 1.5d);
                    JointVector velocities = RandomVector(random, 1.5d);
                    JointVector accelerations = RandomVector(random, 2d);
                    PayloadState payload = sample % 3 == 0
                        ? new PayloadState(2.5d, new Double3(0.01d, 0d, 0.05d), true)
                        : PayloadState.None;

                    Result<JointVector> result = solver.Compute(joints, velocities, accelerations, payload);
                    Assert.That(result.IsSuccess, Is.True, result.Message);

                    double[] expected = ReferenceRnea.Compute(
                        model, joints, velocities, accelerations, payload, 0d, 0d, -SimConstants.Gravity);

                    for (int joint = 0; joint < JointVector.Count; joint++)
                    {
                        Assert.That(result.Value[joint], Is.EqualTo(expected[joint]).Within(TorqueTolerance),
                            $"{model.ModelId}: joint {joint + 1}, sample {sample}");
                    }
                }
            }
        }

        private static JointVector RandomVector(Random random, double amplitude)
        {
            var values = new double[JointVector.Count];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = (random.NextDouble() * 2d - 1d) * amplitude;
            }
            return JointVector.FromArray(values);
        }
    }
}
