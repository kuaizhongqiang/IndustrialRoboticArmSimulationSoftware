using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;

namespace RoboSim.Tests.EditMode.Kinematics
{
    /// <summary>Core numerics used by M2: Pose composition, quaternion/matrix conversion, eigen, angle wrapping.</summary>
    public sealed class NumericsTests
    {
        [Test]
        public void Pose_MultiplyThenInverse_ReturnsIdentity()
        {
            var pose = new Pose(
                new Double3(0.4, -0.2, 0.9),
                QuaternionD.FromAxisAngle(new Double3(1d, 2d, 3d), 0.7d));

            Pose identity = pose.Multiply(pose.Inverse());
            Pose expected = Pose.Identity;

            Assert.That((identity.Position - expected.Position).Length, Is.LessThan(1e-12));
            Assert.That((identity.Rotation.X * identity.Rotation.X
                         + identity.Rotation.Y * identity.Rotation.Y
                         + identity.Rotation.Z * identity.Rotation.Z
                         + identity.Rotation.W * identity.Rotation.W), Is.EqualTo(1d).Within(1e-12));
            Assert.That(Math.Abs(Math.Abs(identity.Rotation.W) - 1d), Is.LessThan(1e-12));
        }

        [Test]
        public void Quaternion_FromMatrix3_RoundTrips()
        {
            var axes = new[]
            {
                new Double3(0d, 0d, 1d),
                new Double3(0d, 1d, 0d),
                new Double3(1d, 0d, 0d),
            };
            foreach (Double3 axis in axes)
            {
                QuaternionD original = QuaternionD.FromAxisAngle(axis, 0.9d);
                QuaternionD roundTrip = QuaternionD.FromMatrix3(original.ToMatrix3());
                double dot = Math.Abs(original.X * roundTrip.X + original.Y * roundTrip.Y
                                      + original.Z * roundTrip.Z + original.W * roundTrip.W);
                Assert.That(dot, Is.EqualTo(1d).Within(1e-12));
            }
        }

        [Test]
        public void SymmetricEigen6_DiagonalMatrix_ReturnsSortedEigenvalues()
        {
            Span<double> matrix = stackalloc double[36];
            for (int i = 0; i < 36; i++) matrix[i] = 0d;
            matrix[0] = 1d; matrix[7] = 4d; matrix[14] = 9d;
            matrix[21] = 16d; matrix[28] = 25d; matrix[35] = 36d;

            Span<double> eigenvalues = stackalloc double[6];
            SymmetricEigen6.Decompose(matrix, eigenvalues);

            for (int i = 0; i < 6; i++)
            {
                Assert.That(eigenvalues[i], Is.EqualTo((6 - i) * (6 - i)).Within(1e-12));
            }
        }

        [Test]
        public void SymmetricEigen6_BlockDiagonal_HandlesOffDiagonalTerms()
        {
            Span<double> matrix = stackalloc double[36];
            for (int i = 0; i < 36; i++) matrix[i] = 0d;
            for (int block = 0; block < 3; block++)
            {
                int row = block * 2;
                matrix[row * 6 + row] = 2d;
                matrix[row * 6 + row + 1] = 1d;
                matrix[(row + 1) * 6 + row] = 1d;
                matrix[(row + 1) * 6 + row + 1] = 2d;
            }

            Span<double> eigenvalues = stackalloc double[6];
            SymmetricEigen6.Decompose(matrix, eigenvalues);

            for (int i = 0; i < 3; i++)
            {
                Assert.That(eigenvalues[i], Is.EqualTo(3d).Within(1e-12), $"eigen[{i}]");
            }
            for (int i = 3; i < 6; i++)
            {
                Assert.That(eigenvalues[i], Is.EqualTo(1d).Within(1e-12), $"eigen[{i}]");
            }
        }

        [Test]
        public void JointVector_IndexerAndMaxAbsDifference_AreConsistent()
        {
            var a = new JointVector(1d, 2d, 3d, 4d, 5d, 6d);
            var b = new JointVector(0d, 2d, 3d, 4d, 5d, 8d);

            Assert.That(a[0], Is.EqualTo(1d));
            Assert.That(a[5], Is.EqualTo(6d));
            Assert.That(a.MaxAbsDifference(b), Is.EqualTo(2d));
        }

        [Test]
        public void AngleMath_NearestLimitRepresentative_HandlesJ3Case()
        {
            double min = -200d * Math.PI / 180d;
            double max = 70d * Math.PI / 180d;
            double current = -190d * Math.PI / 180d;

            bool found = AngleMath.TryNearestLimitRepresentative(
                AngleMath.Normalize(current), current, min, max, out double representative);

            Assert.That(found, Is.True);
            Assert.That(representative, Is.EqualTo(current).Within(1e-12));
        }

        [Test]
        public void AngleMath_Normalize_MapsMinusPiToPi()
        {
            Assert.That(AngleMath.Normalize(-Math.PI), Is.EqualTo(Math.PI).Within(1e-12));
            Assert.That(AngleMath.Normalize(3d * Math.PI), Is.EqualTo(Math.PI).Within(1e-12));
        }
    }
}
