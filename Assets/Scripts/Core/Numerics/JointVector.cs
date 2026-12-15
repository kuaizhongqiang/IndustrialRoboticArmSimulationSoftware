using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>Six-joint angle vector in radians. Immutable and allocation-free.</summary>
    public readonly struct JointVector : IEquatable<JointVector>
    {
        /// <summary>Fixed joint count for the six-axis robot family.</summary>
        public const int Count = 6;

        /// <summary>Joint 1 angle (rad).</summary>
        public readonly double J1;
        /// <summary>Joint 2 angle (rad).</summary>
        public readonly double J2;
        /// <summary>Joint 3 angle (rad).</summary>
        public readonly double J3;
        /// <summary>Joint 4 angle (rad).</summary>
        public readonly double J4;
        /// <summary>Joint 5 angle (rad).</summary>
        public readonly double J5;
        /// <summary>Joint 6 angle (rad).</summary>
        public readonly double J6;

        /// <summary>Constructs a joint vector.</summary>
        public JointVector(double j1, double j2, double j3, double j4, double j5, double j6)
        {
            J1 = j1; J2 = j2; J3 = j3; J4 = j4; J5 = j5; J6 = j6;
        }

        /// <summary>All joints at zero.</summary>
        public static JointVector Zero => new JointVector(0d, 0d, 0d, 0d, 0d, 0d);

        /// <summary>True when every component is finite.</summary>
        public bool IsFinite =>
            !double.IsNaN(J1) && !double.IsInfinity(J1) &&
            !double.IsNaN(J2) && !double.IsInfinity(J2) &&
            !double.IsNaN(J3) && !double.IsInfinity(J3) &&
            !double.IsNaN(J4) && !double.IsInfinity(J4) &&
            !double.IsNaN(J5) && !double.IsInfinity(J5) &&
            !double.IsNaN(J6) && !double.IsInfinity(J6);

        /// <summary>Gets a joint angle by 0-based index.</summary>
        public double this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return J1;
                    case 1: return J2;
                    case 2: return J3;
                    case 3: return J4;
                    case 4: return J5;
                    case 5: return J6;
                    default: throw new ArgumentOutOfRangeException(nameof(index));
                }
            }
        }

        /// <summary>Builds a joint vector from an array of at least six values.</summary>
        public static JointVector FromArray(double[] values)
        {
            if (values == null || values.Length < Count)
            {
                throw new ArgumentException("Joint array must contain at least six values.", nameof(values));
            }
            return new JointVector(values[0], values[1], values[2], values[3], values[4], values[5]);
        }

        /// <summary>Copies the six angles into a caller-provided buffer.</summary>
        public void CopyTo(double[] destination, int offset = 0)
        {
            if (destination == null || destination.Length < offset + Count)
            {
                throw new ArgumentException("Destination buffer is too small.", nameof(destination));
            }
            destination[offset] = J1;
            destination[offset + 1] = J2;
            destination[offset + 2] = J3;
            destination[offset + 3] = J4;
            destination[offset + 4] = J5;
            destination[offset + 5] = J6;
        }

        /// <summary>
        /// Component-wise linear interpolation in joint space (P-02). No pose interpolation.
        /// </summary>
        /// <param name="from">Joint vector at alpha=0.</param>
        /// <param name="to">Joint vector at alpha=1.</param>
        /// <param name="alpha">Interpolation factor in [0,1].</param>
        public static JointVector Lerp(JointVector from, JointVector to, double alpha) => new JointVector(
            from.J1 + (to.J1 - from.J1) * alpha,
            from.J2 + (to.J2 - from.J2) * alpha,
            from.J3 + (to.J3 - from.J3) * alpha,
            from.J4 + (to.J4 - from.J4) * alpha,
            from.J5 + (to.J5 - from.J5) * alpha,
            from.J6 + (to.J6 - from.J6) * alpha);

        /// <summary>Component-wise addition.</summary>
        public JointVector Add(JointVector other) => new JointVector(
            J1 + other.J1, J2 + other.J2, J3 + other.J3,
            J4 + other.J4, J5 + other.J5, J6 + other.J6);

        /// <summary>Component-wise subtraction.</summary>
        public JointVector Subtract(JointVector other) => new JointVector(
            J1 - other.J1, J2 - other.J2, J3 - other.J3,
            J4 - other.J4, J5 - other.J5, J6 - other.J6);

        /// <summary>Scalar multiplication.</summary>
        public JointVector Scale(double factor) => new JointVector(
            J1 * factor, J2 * factor, J3 * factor,
            J4 * factor, J5 * factor, J6 * factor);

        /// <summary>Returns a copy with one joint angle replaced.</summary>
        /// <param name="index">Joint index 0..5 (J1..J6).</param>
        /// <param name="value">New angle in radians.</param>
        public JointVector WithComponent(int index, double value)
        {
            switch (index)
            {
                case 0: return new JointVector(value, J2, J3, J4, J5, J6);
                case 1: return new JointVector(J1, value, J3, J4, J5, J6);
                case 2: return new JointVector(J1, J2, value, J4, J5, J6);
                case 3: return new JointVector(J1, J2, J3, value, J5, J6);
                case 4: return new JointVector(J1, J2, J3, J4, value, J6);
                case 5: return new JointVector(J1, J2, J3, J4, J5, value);
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>Maximum absolute component difference between two joint vectors.</summary>
        public double MaxAbsDifference(JointVector other) => Math.Max(
            Math.Max(Math.Abs(J1 - other.J1), Math.Abs(J2 - other.J2)),
            Math.Max(
                Math.Max(Math.Abs(J3 - other.J3), Math.Abs(J4 - other.J4)),
                Math.Max(Math.Abs(J5 - other.J5), Math.Abs(J6 - other.J6))));

        /// <inheritdoc/>
        public bool Equals(JointVector other) =>
            J1.Equals(other.J1) && J2.Equals(other.J2) && J3.Equals(other.J3) &&
            J4.Equals(other.J4) && J5.Equals(other.J5) && J6.Equals(other.J6);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is JointVector other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = J1.GetHashCode();
                hash = (hash * 397) ^ J2.GetHashCode();
                hash = (hash * 397) ^ J3.GetHashCode();
                hash = (hash * 397) ^ J4.GetHashCode();
                hash = (hash * 397) ^ J5.GetHashCode();
                hash = (hash * 397) ^ J6.GetHashCode();
                return hash;
            }
        }

        /// <inheritdoc/>
        public override string ToString() => $"({J1}, {J2}, {J3}, {J4}, {J5}, {J6})";
    }
}
