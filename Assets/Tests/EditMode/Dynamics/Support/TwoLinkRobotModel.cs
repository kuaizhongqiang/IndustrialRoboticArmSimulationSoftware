using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode.Dynamics.Support
{
    /// <summary>
    /// Planar two-link arm embedded in a six-axis model. Joints 3..6 carry no mass and sit at
    /// the TCP, so joints 1 and 2 match the classical two-link closed form exactly.
    /// </summary>
    public sealed class TwoLinkRobotModel : IRobotModel
    {
        private readonly JointDescriptor[] _joints;
        private readonly LinkInertia[] _links;

        /// <summary>Link 1 length (m).</summary>
        public readonly double L1;
        /// <summary>Link 2 length (m).</summary>
        public readonly double L2;
        /// <summary>Link 1 COM distance (m).</summary>
        public readonly double Lc1;
        /// <summary>Link 2 COM distance (m).</summary>
        public readonly double Lc2;
        /// <summary>Link 1 mass (kg).</summary>
        public readonly double M1;
        /// <summary>Link 2 mass (kg).</summary>
        public readonly double M2;
        /// <summary>Link 1 inertia about Z (kg·m^2).</summary>
        public readonly double I1;
        /// <summary>Link 2 inertia about Z (kg·m^2).</summary>
        public readonly double I2;

        /// <summary>Constructs a planar two-link fixture.</summary>
        public TwoLinkRobotModel(
            double l1 = 0.5d,
            double l2 = 0.4d,
            double lc1 = 0.25d,
            double lc2 = 0.2d,
            double m1 = 2d,
            double m2 = 1.5d,
            double i1 = 0.02d,
            double i2 = 0.01d)
        {
            L1 = l1;
            L2 = l2;
            Lc1 = lc1;
            Lc2 = lc2;
            M1 = m1;
            M2 = m2;
            I1 = i1;
            I2 = i2;

            _joints = new[]
            {
                Joint(0, new Double3(0d, 0d, 0d)),
                Joint(1, new Double3(l1, 0d, 0d)),
                Joint(2, new Double3(l2, 0d, 0d)),
                Joint(3, Double3.Zero),
                Joint(4, Double3.Zero),
                Joint(5, Double3.Zero),
            };

            _links = new[]
            {
                Link(0, "base_link", 0d, Double3.Zero, ZeroInertia()),
                Link(1, "link1", m1, new Double3(lc1, 0d, 0d), new Matrix3(
                    0d, 0d, 0d,
                    0d, 0d, 0d,
                    0d, 0d, i1)),
                Link(2, "link2", m2, new Double3(lc2, 0d, 0d), new Matrix3(
                    0d, 0d, 0d,
                    0d, 0d, 0d,
                    0d, 0d, i2)),
                Link(3, "link3", 0d, Double3.Zero, ZeroInertia()),
                Link(4, "link4", 0d, Double3.Zero, ZeroInertia()),
                Link(5, "link5", 0d, Double3.Zero, ZeroInertia()),
                Link(6, "link6", 0d, Double3.Zero, ZeroInertia()),
            };
        }

        /// <inheritdoc/>
        public string ModelId => "TWO_LINK";
        /// <inheritdoc/>
        public string DisplayName => "Planar Two-Link";
        /// <inheritdoc/>
        public IReadOnlyList<JointDescriptor> Joints => _joints;
        /// <inheritdoc/>
        public IReadOnlyList<LinkInertia> Links => _links;
        /// <inheritdoc/>
        public double RatedPayload => 5d;
        /// <inheritdoc/>
        public double? TotalMass => M1 + M2;
        /// <inheritdoc/>
        public double BaseMass => 0d;
        /// <inheritdoc/>
        public Pose Flange => Pose.Identity;
        /// <inheritdoc/>
        public IToolFrame Tool { get; } = new ToolFrame("Flange", Pose.Identity, 0d, Double3.Zero);
        /// <inheritdoc/>
        public KinematicsProfile KinematicsProfile => KinematicsProfile.Uncalibrated;
        /// <inheritdoc/>
        public Result<bool> Validate() => Result<bool>.Ok(true);

        private static JointDescriptor Joint(int index, Double3 origin) =>
            new JointDescriptor(
                index, $"J{index + 1}", Double3.UnitZ, origin, QuaternionD.Identity,
                -Math.PI, Math.PI, 2d, 4d, 40d, false, null);

        private static LinkInertia Link(int index, string name, double mass, Double3 com, Matrix3 inertia) =>
            new LinkInertia(index, name, mass, com, inertia);

        private static Matrix3 ZeroInertia() =>
            new Matrix3(0d, 0d, 0d, 0d, 0d, 0d, 0d, 0d, 0d);
    }
}
