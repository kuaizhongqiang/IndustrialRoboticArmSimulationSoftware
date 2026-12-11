using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Unity;
using UnityEngine;

namespace RoboSim.Tests.EditMode.Collision
{
    /// <summary>Simulation-core to Unity coordinate mapping (architecture §6.6, Q-13).</summary>
    public sealed class CoordinateMapperTests
    {
        [Test]
        public void PositionMapping_UsesCoreXYZToUnityXZYNegated()
        {
            Vector3 unity = SimulationCoordinateMapper.ToUnityPosition(new Double3(1d, 2d, 3d));
            Assert.That(unity.x, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(unity.y, Is.EqualTo(3f).Within(1e-6f));
            Assert.That(unity.z, Is.EqualTo(-2f).Within(1e-6f));
        }

        [Test]
        public void PositionMapping_RoundTrips()
        {
            var original = new Double3(0.3d, -0.7d, 1.2d);
            Double3 roundTrip = SimulationCoordinateMapper.ToSimulationPosition(
                SimulationCoordinateMapper.ToUnityPosition(original));
            // The round trip passes through UnityEngine.Vector3 (float).
            Assert.That(roundTrip.X, Is.EqualTo(original.X).Within(1e-6));
            Assert.That(roundTrip.Y, Is.EqualTo(original.Y).Within(1e-6));
            Assert.That(roundTrip.Z, Is.EqualTo(original.Z).Within(1e-6));
        }

        [Test]
        public void RotationMapping_IdentityStaysIdentity()
        {
            Quaternion unity = SimulationCoordinateMapper.ToUnityRotation(QuaternionD.Identity);
            Assert.That(Quaternion.Angle(unity, Quaternion.identity), Is.LessThanOrEqualTo(1e-4f));
        }

        [Test]
        public void RotationMapping_CoreZRotationBecomesUnityYRotation()
        {
            QuaternionD core = QuaternionD.FromAxisAngle(Double3.UnitZ, Mathf.PI / 2f);
            Quaternion unity = SimulationCoordinateMapper.ToUnityRotation(core);

            Vector3 coreXinUnity = SimulationCoordinateMapper.ToUnityDirection(Double3.UnitX);
            Vector3 rotated = unity * coreXinUnity;
            Vector3 expected = SimulationCoordinateMapper.ToUnityDirection(Double3.UnitY);

            Assert.That(Vector3.Angle(rotated, expected), Is.LessThanOrEqualTo(1e-4f));
        }

        [Test]
        public void RotationMapping_RoundTrips()
        {
            QuaternionD original = QuaternionD.FromAxisAngle(
                new Double3(0.2d, 0.5d, 0.8d).Normalized(), 0.9d);
            QuaternionD roundTrip = SimulationCoordinateMapper.ToSimulationRotation(
                SimulationCoordinateMapper.ToUnityRotation(original));

            double dot = original.X * roundTrip.X + original.Y * roundTrip.Y
                         + original.Z * roundTrip.Z + original.W * roundTrip.W;
            dot = dot < 0d ? -dot : dot;
            double angle = 2d * System.Math.Acos(System.Math.Min(1d, dot));
            Assert.That(angle, Is.LessThanOrEqualTo(1e-6));
        }
    }
}
