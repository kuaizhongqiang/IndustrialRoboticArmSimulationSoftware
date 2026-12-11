using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Kinematics
{
    /// <summary>
    /// Geometry extracted from the URDF-style joint chain for the supported ABB six-axis
    /// spherical-wrist family. All lengths are meters; angles are radians.
    /// </summary>
    public readonly struct KinematicsGeometry
    {
        /// <summary>Base height (J1 origin z).</summary>
        public readonly double D1;
        /// <summary>Shoulder horizontal offset (J2 origin x).</summary>
        public readonly double A1;
        /// <summary>Upper-arm length (J3 origin z).</summary>
        public readonly double A2;
        /// <summary>Elbow offset (J4 origin z).</summary>
        public readonly double A3;
        /// <summary>Forearm length (J5 origin x).</summary>
        public readonly double D4;
        /// <summary>Wrist-center to flange distance (J6 origin x).</summary>
        public readonly double D6;
        /// <summary>Equivalent forearm length sqrt(A3^2 + D4^2).</summary>
        public readonly double L3;
        /// <summary>Zero-pose forearm angle atan2(D4, A3).</summary>
        public readonly double Theta0;

        private KinematicsGeometry(double d1, double a1, double a2, double a3, double d4, double d6)
        {
            D1 = d1;
            A1 = a1;
            A2 = a2;
            A3 = a3;
            D4 = d4;
            D6 = d6;
            L3 = Math.Sqrt(a3 * a3 + d4 * d4);
            Theta0 = Math.Atan2(d4, a3);
        }

        /// <summary>
        /// Extracts geometry from a model, rejecting chains whose axis pattern or
        /// origin components do not match the supported ABB layout.
        /// </summary>
        public static Result<KinematicsGeometry> FromModel(IRobotModel model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (model.Joints == null || model.Joints.Count != 6)
            {
                return Result<KinematicsGeometry>.Fail(ErrorCodes.M1ConfigInvalid,
                    "Kinematics requires exactly six joints.");
            }

            const double tolerance = 1e-6;
            if (!AxisMatches(model.Joints[0], 0d, 0d, 1d, tolerance))
                return Unsupported("J1 axis must be +Z.");
            if (!AxisMatches(model.Joints[1], 0d, 1d, 0d, tolerance))
                return Unsupported("J2 axis must be +Y.");
            if (!AxisMatches(model.Joints[2], 0d, 1d, 0d, tolerance))
                return Unsupported("J3 axis must be +Y.");
            if (!AxisMatches(model.Joints[3], 1d, 0d, 0d, tolerance))
                return Unsupported("J4 axis must be +X.");
            if (!AxisMatches(model.Joints[4], 0d, 1d, 0d, tolerance))
                return Unsupported("J5 axis must be +Y.");
            if (!AxisMatches(model.Joints[5], 1d, 0d, 0d, tolerance))
                return Unsupported("J6 axis must be +X.");

            for (int i = 0; i < 6; i++)
            {
                if (!IsIdentityRotation(model.Joints[i].OriginRotation, tolerance))
                {
                    return Unsupported($"J{i + 1} origin rotation must be identity for the analytic solver.");
                }
            }

            Double3 o0 = model.Joints[0].Origin;
            Double3 o1 = model.Joints[1].Origin;
            Double3 o2 = model.Joints[2].Origin;
            Double3 o3 = model.Joints[3].Origin;
            Double3 o4 = model.Joints[4].Origin;
            Double3 o5 = model.Joints[5].Origin;

            if (Math.Abs(o0.X) > tolerance || Math.Abs(o0.Y) > tolerance)
                return Unsupported("J1 origin must lie on the base Z axis.");
            if (Math.Abs(o1.Y) > tolerance || Math.Abs(o1.Z) > tolerance)
                return Unsupported("J2 origin must have only an X component (shoulder offset).");
            if (Math.Abs(o2.X) > tolerance || Math.Abs(o2.Y) > tolerance)
                return Unsupported("J3 origin must have only a Z component (upper arm).");
            if (Math.Abs(o3.X) > tolerance || Math.Abs(o3.Y) > tolerance)
                return Unsupported("J4 origin must have only a Z component (elbow offset).");
            if (Math.Abs(o4.Y) > tolerance || Math.Abs(o4.Z) > tolerance)
                return Unsupported("J5 origin must have only an X component (forearm).");
            if (Math.Abs(o5.Y) > tolerance || Math.Abs(o5.Z) > tolerance)
                return Unsupported("J6 origin must have only an X component (wrist offset).");
            if (o2.Z <= 0d || o4.X <= 0d || o5.X < 0d)
                return Unsupported("Link lengths must be positive (a2 > 0, d4 > 0, d6 >= 0).");

            return Result<KinematicsGeometry>.Ok(
                new KinematicsGeometry(o0.Z, o1.X, o2.Z, o3.Z, o4.X, o5.X));
        }

        /// <summary>Default characteristic length for manipulability normalization (maximum reach).</summary>
        public double CharacteristicLength => A1 + A2 + L3 + D6;

        private static bool AxisMatches(JointDescriptor joint, double x, double y, double z, double tolerance) =>
            Math.Abs(joint.Axis.X - x) <= tolerance &&
            Math.Abs(joint.Axis.Y - y) <= tolerance &&
            Math.Abs(joint.Axis.Z - z) <= tolerance;

        private static bool IsIdentityRotation(QuaternionD q, double tolerance) =>
            Math.Abs(Math.Abs(q.W) - 1d) <= tolerance &&
            Math.Abs(q.X) <= tolerance && Math.Abs(q.Y) <= tolerance && Math.Abs(q.Z) <= tolerance;

        private static Result<KinematicsGeometry> Unsupported(string message) =>
            Result<KinematicsGeometry>.Fail(ErrorCodes.M1ConfigInvalid, "Unsupported kinematics geometry: " + message);
    }
}
