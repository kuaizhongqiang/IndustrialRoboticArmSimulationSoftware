using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode.Kinematics.Support
{
    /// <summary>Synthetic ABB-like model with configurable geometry and limits for U-01..U-10.</summary>
    public sealed class FakeRobotModel : IRobotModel
    {
        private readonly JointDescriptor[] _joints;
        private readonly LinkInertia[] _links;
        private readonly IToolFrame _tool;
        private readonly KinematicsProfile _profile;

        private FakeRobotModel(JointDescriptor[] joints, Pose flange, IToolFrame tool, KinematicsProfile profile)
        {
            _joints = joints;
            Flange = flange;
            _tool = tool;
            _profile = profile;
            _links = new LinkInertia[7];
            for (int i = 0; i < _links.Length; i++)
            {
                _links[i] = new LinkInertia(i, i == 0 ? "base_link" : $"link{i}", 1d,
                    Double3.Zero, Matrix3.Identity);
            }
        }

        public string ModelId => "FAKE_ABB";
        public string DisplayName => "Fake ABB";
        public IReadOnlyList<JointDescriptor> Joints => _joints;
        public IReadOnlyList<LinkInertia> Links => _links;
        public double RatedPayload => 5d;
        public double? TotalMass => 54d;
        public double BaseMass => 0d;
        public Pose Flange { get; }
        public IToolFrame Tool => _tool;
        public KinematicsProfile KinematicsProfile => _profile;
        public Result<bool> Validate() => Result<bool>.Ok(true);

        public static FakeRobotModel CreateAbb(
            double d1 = 0.3991,
            double a1 = 0d,
            double a2 = 0.448,
            double a3 = 0.042,
            double d4 = 0.451,
            double d6 = 0.082,
            double limitScale = 1d,
            KinematicsProfile profile = default)
        {
            return CreateWithLimits(new[]
            {
                new[] { -170d, 170d },
                new[] { -100d, 130d },
                new[] { -200d, 70d },
                new[] { -270d, 270d },
                new[] { -130d, 130d },
                new[] { -360d, 360d },
            }, limitScale, d1, a1, a2, a3, d4, d6, profile);
        }

        public static FakeRobotModel CreateWithLimits(
            double[][] limitsDeg,
            double limitScale,
            double d1,
            double a1,
            double a2,
            double a3,
            double d4,
            double d6,
            KinematicsProfile profile = default)
        {
            const double degToRad = Math.PI / 180d;
            var joints = new JointDescriptor[6];

            joints[0] = Joint(0, Double3.UnitZ, new Double3(0d, 0d, d1), limitsDeg[0], limitScale, degToRad);
            joints[1] = Joint(1, Double3.UnitY, new Double3(a1, 0d, 0d), limitsDeg[1], limitScale, degToRad);
            joints[2] = Joint(2, Double3.UnitY, new Double3(0d, 0d, a2), limitsDeg[2], limitScale, degToRad);
            joints[3] = Joint(3, Double3.UnitX, new Double3(0d, 0d, a3), limitsDeg[3], limitScale, degToRad);
            joints[4] = Joint(4, Double3.UnitY, new Double3(d4, 0d, 0d), limitsDeg[4], limitScale, degToRad);
            joints[5] = Joint(5, Double3.UnitX, new Double3(d6, 0d, 0d), limitsDeg[5], limitScale, degToRad);

            Pose flange = Pose.FromXYZRPY(Double3.Zero, new Double3(0d, Math.PI / 2d, 0d));
            return new FakeRobotModel(joints, flange,
                new ToolFrame("Flange", Pose.Identity, 0d, Double3.Zero), profile);
        }

        private static JointDescriptor Joint(
            int index, Double3 axis, Double3 origin, double[] limitsDeg, double scale, double degToRad)
        {
            return new JointDescriptor(
                index, $"J{index + 1}", axis, origin, QuaternionD.Identity,
                limitsDeg[0] * degToRad * scale,
                limitsDeg[1] * degToRad * scale,
                2d, 4d, 40d,
                (limitsDeg[1] - limitsDeg[0]) > 360d,
                null);
        }
    }
}
