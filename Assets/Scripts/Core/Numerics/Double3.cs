using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>Immutable three-component vector in double precision.</summary>
    public readonly struct Double3 : IEquatable<Double3>
    {
        /// <summary>X component.</summary>
        public readonly double X;
        /// <summary>Y component.</summary>
        public readonly double Y;
        /// <summary>Z component.</summary>
        public readonly double Z;

        /// <summary>Constructs a vector.</summary>
        public Double3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>Gets a component by 0-based index (x, y, z).</summary>
        public double this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return X;
                    case 1: return Y;
                    case 2: return Z;
                    default: throw new ArgumentOutOfRangeException(nameof(index));
                }
            }
        }

        /// <summary>True when all components are finite (not NaN or infinity).</summary>
        public bool IsFinite =>
            !double.IsNaN(X) && !double.IsInfinity(X) &&
            !double.IsNaN(Y) && !double.IsInfinity(Y) &&
            !double.IsNaN(Z) && !double.IsInfinity(Z);

        /// <summary>Zero vector.</summary>
        public static Double3 Zero => new Double3(0d, 0d, 0d);
        /// <summary>Unit vector along X.</summary>
        public static Double3 UnitX => new Double3(1d, 0d, 0d);
        /// <summary>Unit vector along Y.</summary>
        public static Double3 UnitY => new Double3(0d, 1d, 0d);
        /// <summary>Unit vector along Z.</summary>
        public static Double3 UnitZ => new Double3(0d, 0d, 1d);

        /// <summary>Squared Euclidean length.</summary>
        public double LengthSquared => X * X + Y * Y + Z * Z;
        /// <summary>Euclidean length.</summary>
        public double Length => Math.Sqrt(LengthSquared);

        /// <summary>Component-wise addition.</summary>
        public static Double3 operator +(Double3 a, Double3 b) => new Double3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        /// <summary>Component-wise subtraction.</summary>
        public static Double3 operator -(Double3 a, Double3 b) => new Double3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        /// <summary>Negation.</summary>
        public static Double3 operator -(Double3 a) => new Double3(-a.X, -a.Y, -a.Z);
        /// <summary>Scalar multiplication.</summary>
        public static Double3 operator *(Double3 a, double s) => new Double3(a.X * s, a.Y * s, a.Z * s);
        /// <summary>Scalar multiplication.</summary>
        public static Double3 operator *(double s, Double3 a) => a * s;
        /// <summary>Scalar division.</summary>
        public static Double3 operator /(Double3 a, double s) => new Double3(a.X / s, a.Y / s, a.Z / s);

        /// <summary>Dot product.</summary>
        public static double Dot(Double3 a, Double3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        /// <summary>Cross product.</summary>
        public static Double3 Cross(Double3 a, Double3 b) => new Double3(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        /// <summary>Returns a unit-length copy; throws on zero vector.</summary>
        public Double3 Normalized()
        {
            double len = Length;
            if (len <= 0d)
            {
                throw new InvalidOperationException("Cannot normalize a zero-length vector.");
            }
            return this / len;
        }

        /// <summary>Distance to another vector.</summary>
        public double DistanceTo(Double3 other) => (this - other).Length;

        /// <inheritdoc/>
        public bool Equals(Double3 other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Double3 other && Equals(other);
        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = X.GetHashCode();
                hash = (hash * 397) ^ Y.GetHashCode();
                hash = (hash * 397) ^ Z.GetHashCode();
                return hash;
            }
        }

        /// <summary>Component-wise equality string.</summary>
        public override string ToString() => $"({X}, {Y}, {Z})";
    }
}
