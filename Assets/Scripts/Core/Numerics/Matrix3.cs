using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>Immutable 3x3 rotation matrix in double precision. Stored row-major.</summary>
    public readonly struct Matrix3 : IEquatable<Matrix3>
    {
        private readonly double _m00, _m01, _m02;
        private readonly double _m10, _m11, _m12;
        private readonly double _m20, _m21, _m22;

        /// <summary>Constructs a matrix from nine row-major components.</summary>
        public Matrix3(
            double m00, double m01, double m02,
            double m10, double m11, double m12,
            double m20, double m21, double m22)
        {
            _m00 = m00; _m01 = m01; _m02 = m02;
            _m10 = m10; _m11 = m11; _m12 = m12;
            _m20 = m20; _m21 = m21; _m22 = m22;
        }

        /// <summary>Identity matrix.</summary>
        public static Matrix3 Identity => new Matrix3(
            1d, 0d, 0d,
            0d, 1d, 0d,
            0d, 0d, 1d);

        /// <summary>Gets a component by row and column (0-based).</summary>
        public double this[int row, int col]
        {
            get
            {
                if (row == 0) return col == 0 ? _m00 : col == 1 ? _m01 : _m02;
                if (row == 1) return col == 0 ? _m10 : col == 1 ? _m11 : _m12;
                if (row == 2) return col == 0 ? _m20 : col == 1 ? _m21 : _m22;
                throw new ArgumentOutOfRangeException(nameof(row));
            }
        }

        /// <summary>Builds a matrix whose columns are the given basis vectors.</summary>
        public static Matrix3 FromColumns(Double3 x, Double3 y, Double3 z) => new Matrix3(
            x.X, y.X, z.X,
            x.Y, y.Y, z.Y,
            x.Z, y.Z, z.Z);

        /// <summary>Matrix-vector product.</summary>
        public static Double3 operator *(Matrix3 m, Double3 v) => new Double3(
            m._m00 * v.X + m._m01 * v.Y + m._m02 * v.Z,
            m._m10 * v.X + m._m11 * v.Y + m._m12 * v.Z,
            m._m20 * v.X + m._m21 * v.Y + m._m22 * v.Z);

        /// <summary>Matrix product.</summary>
        public static Matrix3 operator *(Matrix3 a, Matrix3 b) => new Matrix3(
            a._m00 * b._m00 + a._m01 * b._m10 + a._m02 * b._m20,
            a._m00 * b._m01 + a._m01 * b._m11 + a._m02 * b._m21,
            a._m00 * b._m02 + a._m01 * b._m12 + a._m02 * b._m22,
            a._m10 * b._m00 + a._m11 * b._m10 + a._m12 * b._m20,
            a._m10 * b._m01 + a._m11 * b._m11 + a._m12 * b._m21,
            a._m10 * b._m02 + a._m11 * b._m12 + a._m12 * b._m22,
            a._m20 * b._m00 + a._m21 * b._m10 + a._m22 * b._m20,
            a._m20 * b._m01 + a._m21 * b._m11 + a._m22 * b._m21,
            a._m20 * b._m02 + a._m21 * b._m12 + a._m22 * b._m22);

        /// <summary>Transpose.</summary>
        public Matrix3 Transpose => new Matrix3(
            _m00, _m10, _m20,
            _m01, _m11, _m21,
            _m02, _m12, _m22);

        /// <summary>Determinant.</summary>
        public double Determinant =>
            _m00 * (_m11 * _m22 - _m12 * _m21)
            - _m01 * (_m10 * _m22 - _m12 * _m20)
            + _m02 * (_m10 * _m21 - _m11 * _m20);

        /// <summary>Inverse; throws when singular.</summary>
        public Matrix3 Inverse
        {
            get
            {
                double det = Determinant;
                if (Math.Abs(det) <= Tolerances.DeterminantMinimum)
                {
                    throw new InvalidOperationException("Matrix3 is singular.");
                }
                double inv = 1d / det;
                return new Matrix3(
                    (_m11 * _m22 - _m12 * _m21) * inv,
                    (_m02 * _m21 - _m01 * _m22) * inv,
                    (_m01 * _m12 - _m02 * _m11) * inv,
                    (_m12 * _m20 - _m10 * _m22) * inv,
                    (_m00 * _m22 - _m02 * _m20) * inv,
                    (_m02 * _m10 - _m00 * _m12) * inv,
                    (_m10 * _m21 - _m11 * _m20) * inv,
                    (_m01 * _m20 - _m00 * _m21) * inv,
                    (_m00 * _m11 - _m01 * _m10) * inv);
            }
        }

        /// <inheritdoc/>
        public bool Equals(Matrix3 other) =>
            _m00.Equals(other._m00) && _m01.Equals(other._m01) && _m02.Equals(other._m02) &&
            _m10.Equals(other._m10) && _m11.Equals(other._m11) && _m12.Equals(other._m12) &&
            _m20.Equals(other._m20) && _m21.Equals(other._m21) && _m22.Equals(other._m22);
        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is Matrix3 other && Equals(other);
        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + _m00.GetHashCode(); h = h * 31 + _m01.GetHashCode(); h = h * 31 + _m02.GetHashCode();
                h = h * 31 + _m10.GetHashCode(); h = h * 31 + _m11.GetHashCode(); h = h * 31 + _m12.GetHashCode();
                h = h * 31 + _m20.GetHashCode(); h = h * 31 + _m21.GetHashCode(); h = h * 31 + _m22.GetHashCode();
                return h;
            }
        }
    }
}
