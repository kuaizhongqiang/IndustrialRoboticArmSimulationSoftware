using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Tests.EditMode.Dynamics.Support;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Dynamics
{
    /// <summary>M04 U-02/U-03: mass-matrix symmetry and positive definiteness.</summary>
    public sealed class MassMatrixTests
    {
        [Test]
        public void MassMatrix_TwoLink_MatchesClosedForm()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model,
                new DynamicsOptions(new Double3(0d, -9.81, 0d)));

            for (int sample = 0; sample < 100; sample++)
            {
                double q2 = -Math.PI + (2d * Math.PI) * sample / 99d;
                var joints = new JointVector(0.3, q2, 0d, 0d, 0d, 0d);
                double[,] matrix = solver.MassMatrix(joints, PayloadState.None);

                TwoLinkReference.MassTerms(model, q2, out double m11, out double m12, out double m22);
                Assert.That(matrix[0, 0], Is.EqualTo(m11).Within(1e-9));
                Assert.That(matrix[0, 1], Is.EqualTo(m12).Within(1e-9));
                Assert.That(matrix[1, 0], Is.EqualTo(m12).Within(1e-9));
                Assert.That(matrix[1, 1], Is.EqualTo(m22).Within(1e-9));
                Assert.That(matrix[0, 2], Is.EqualTo(0d).Within(1e-12));
            }
        }

        [Test]
        public void MassMatrix_SixAxis_IsExactlySymmetric()
        {
            var model = FakeRobotModel.CreateAbb();
            var solver = new InverseDynamicsSolver(model, DynamicsOptions.Default);
            var joints = new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);

            double[,] matrix = solver.MassMatrix(joints, PayloadState.None);
            for (int row = 0; row < 6; row++)
            {
                for (int column = 0; column < 6; column++)
                {
                    Assert.That(matrix[row, column], Is.EqualTo(matrix[column, row]).Within(1e-12));
                }
            }
        }

        [Test]
        public void MassMatrix_SixAxis_IsPositiveDefinite()
        {
            var model = FakeRobotModel.CreateAbb();
            var solver = new InverseDynamicsSolver(model, DynamicsOptions.Default);
            var random = new Random(20261212);

            for (int sample = 0; sample < 50; sample++)
            {
                JointVector joints = KinematicsTestSupport.RandomJoints(random, model, 2d);
                double[,] matrix = solver.MassMatrix(joints, PayloadState.None);

                var flattened = new double[36];
                for (int row = 0; row < 6; row++)
                {
                    for (int column = 0; column < 6; column++)
                    {
                        flattened[row * 6 + column] = matrix[row, column];
                    }
                }

                var eigenvalues = new double[6];
                SymmetricEigen6.Decompose(flattened, eigenvalues);
                for (int index = 0; index < 6; index++)
                {
                    Assert.That(eigenvalues[index], Is.GreaterThan(0d),
                        $"eigenvalue {index} at sample {sample} is not positive");
                }
            }
        }
    }
}
