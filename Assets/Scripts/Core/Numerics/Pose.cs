using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>Engine-independent rigid pose. Position in meters, rotation as a unit quaternion.</summary>
    public readonly struct Pose : IEquatable<Pose>
    {
        /// <summary>Position.</summary>
        public readonly Double3 Position;
        /// <summary>Rotation.</summary>
        public readonly QuaternionD Rotation;

        /// <summary>Constructs a pose.</summary>
        public Pose(Double3 position, QuaternionD rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        /// <summary>Identity pose at the origin.</summary>
        public static Pose Identity => new Pose(Double3.Zero, QuaternionD.Identity);

        /// <summary>True when position and rotation are finite.</summary>
        public bool IsFinite => Position.IsFinite && Rotation.IsFinite;

        /// <summary>Composes two poses: this * other.</summary>
        public Pose Multiply(Pose other) =>
            new Pose(Position + Rotation.Rotate(other.Position), Rotation * other.Rotation);

        /// <summary>Inverse rigid transform (rotation conjugate + negated rotated position).</summary>
        public Pose Inverse()
        {
            QuaternionD inverseRotation = Rotation.Conjugate;
            return new Pose(-inverseRotation.Rotate(Position), inverseRotation);
        }

        /// <summary>Transforms a point from the local frame to the parent frame.</summary>
        public Double3 TransformPoint(Double3 point) => Position + Rotation.Rotate(point);

        /// <summary>Builds a pose from translation and URDF-style Z-Y-X RPY angles (radians).</summary>
        public static Pose FromXYZRPY(Double3 xyz, Double3 rpy)
        {
            QuaternionD qx = QuaternionD.FromAxisAngle(Double3.UnitX, rpy.X);
            QuaternionD qy = QuaternionD.FromAxisAngle(Double3.UnitY, rpy.Y);
            QuaternionD qz = QuaternionD.FromAxisAngle(Double3.UnitZ, rpy.Z);
            return new Pose(xyz, (qz * qy * qx).Normalized());
        }

        /// <summary>Builds a pure rotation pose about an axis (angle in radians).</summary>
        public static Pose AxisAngle(Double3 axis, double angleRad) =>
            new Pose(Double3.Zero, QuaternionD.FromAxisAngle(axis, angleRad));

        /// <inheritdoc/>
        public bool Equals(Pose other) => Position.Equals(other.Position) && Rotation.Equals(other.Rotation);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Pose other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                return (Position.GetHashCode() * 397) ^ Rotation.GetHashCode();
            }
        }

        /// <inheritdoc/>
        public override string ToString() => $"{{pos={Position}, rot={Rotation}}}";
    }
}
