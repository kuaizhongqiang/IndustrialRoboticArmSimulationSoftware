using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>Immutable double-precision quaternion (x, y, z, w).</summary>
    public readonly struct QuaternionD : IEquatable<QuaternionD>
    {
        /// <summary>X component.</summary>
        public readonly double X;
        /// <summary>Y component.</summary>
        public readonly double Y;
        /// <summary>Z component.</summary>
        public readonly double Z;
        /// <summary>W component.</summary>
        public readonly double W;

        /// <summary>Constructs a quaternion.</summary>
        public QuaternionD(double x, double y, double z, double w)
        {
            X = x; Y = y; Z = z; W = w;
        }

        /// <summary>Identity quaternion.</summary>
        public static QuaternionD Identity => new QuaternionD(0d, 0d, 0d, 1d);

        /// <summary>Squared norm.</summary>
        public double NormSquared => X * X + Y * Y + Z * Z + W * W;
        /// <summary>Norm.</summary>
        public double Norm => Math.Sqrt(NormSquared);

        /// <summary>Builds a quaternion from axis-angle (angle in rad).</summary>
        public static QuaternionD FromAxisAngle(Double3 axis, double angleRad)
        {
            Double3 unit = axis.Normalized();
            double half = angleRad * 0.5;
            double s = Math.Sin(half);
            return new QuaternionD(unit.X * s, unit.Y * s, unit.Z * s, Math.Cos(half));
        }

        /// <summary>Quaternion product (this * other).</summary>
        public static QuaternionD operator *(QuaternionD a, QuaternionD b) => new QuaternionD(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>Conjugate.</summary>
        public QuaternionD Conjugate => new QuaternionD(-X, -Y, -Z, W);

        /// <summary>Rotates a vector by this quaternion.</summary>
        public Double3 Rotate(Double3 v)
        {
            QuaternionD result = this * new QuaternionD(v.X, v.Y, v.Z, 0d) * Conjugate;
            return new Double3(result.X, result.Y, result.Z);
        }

        /// <summary>Converts to a rotation matrix.</summary>
        public Matrix3 ToMatrix3()
        {
            double x2 = X + X, y2 = Y + Y, z2 = Z + Z;
            double xx = X * x2, xy = X * y2, xz = X * z2;
            double yy = Y * y2, yz = Y * z2, zz = Z * z2;
            double wx = W * x2, wy = W * y2, wz = W * z2;
            return new Matrix3(
                1d - (yy + zz), xy - wz, xz + wy,
                xy + wz, 1d - (xx + zz), yz - wx,
                xz - wy, yz + wx, 1d - (xx + yy));
        }

        /// <summary>Returns a unit-length copy; throws on zero norm.</summary>
        public QuaternionD Normalized()
        {
            double n = Norm;
            if (n <= 0d)
            {
                throw new InvalidOperationException("Cannot normalize a zero-norm quaternion.");
            }
            return new QuaternionD(X / n, Y / n, Z / n, W / n);
        }

        /// <summary>Spherical linear interpolation; supports short-path selection.</summary>
        public static QuaternionD Slerp(QuaternionD a, QuaternionD b, double t)
        {
            double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            QuaternionD end = b;
            if (dot < 0d)
            {
                end = new QuaternionD(-b.X, -b.Y, -b.Z, -b.W);
                dot = -dot;
            }
            if (dot > 1d - 1e-12)
            {
                return new QuaternionD(
                    a.X + (end.X - a.X) * t,
                    a.Y + (end.Y - a.Y) * t,
                    a.Z + (end.Z - a.Z) * t,
                    a.W + (end.W - a.W) * t).Normalized();
            }
            double theta = Math.Acos(dot);
            double sinTheta = Math.Sin(theta);
            double wa = Math.Sin((1d - t) * theta) / sinTheta;
            double wb = Math.Sin(t * theta) / sinTheta;
            return new QuaternionD(
                a.X * wa + end.X * wb,
                a.Y * wa + end.Y * wb,
                a.Z * wa + end.Z * wb,
                a.W * wa + end.W * wb);
        }

        /// <inheritdoc/>
        public bool Equals(QuaternionD other) =>
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);
        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is QuaternionD other && Equals(other);
        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int h = X.GetHashCode();
                h = (h * 397) ^ Y.GetHashCode();
                h = (h * 397) ^ Z.GetHashCode();
                h = (h * 397) ^ W.GetHashCode();
                return h;
            }
        }
    }
}
