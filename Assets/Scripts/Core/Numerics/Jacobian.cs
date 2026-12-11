using System;

namespace RoboSim.Core.Numerics
{
    /// <summary>One column of a geometric Jacobian: linear and angular velocity per unit joint rate.</summary>
    public readonly struct JacobianColumn
    {
        /// <summary>Linear velocity component (m/s per rad/s).</summary>
        public readonly Double3 Linear;
        /// <summary>Angular velocity component (rad/s per rad/s).</summary>
        public readonly Double3 Angular;

        /// <summary>Constructs a Jacobian column.</summary>
        public JacobianColumn(Double3 linear, Double3 angular)
        {
            Linear = linear;
            Angular = angular;
        }

        /// <summary>Gets a component by row (0..2 linear, 3..5 angular).</summary>
        public double this[int row]
        {
            get
            {
                switch (row)
                {
                    case 0: return Linear.X;
                    case 1: return Linear.Y;
                    case 2: return Linear.Z;
                    case 3: return Angular.X;
                    case 4: return Angular.Y;
                    case 5: return Angular.Z;
                    default: throw new ArgumentOutOfRangeException(nameof(row));
                }
            }
        }
    }

    /// <summary>
    /// Immutable 6x6 geometric Jacobian in the base frame, rows [vx,vy,vz,wx,wy,wz].
    /// Stored as six columns so joint-axis access stays allocation-free.
    /// </summary>
    public readonly struct Jacobian
    {
        /// <summary>Number of rows/columns.</summary>
        public const int Size = 6;

        private readonly JacobianColumn _c0;
        private readonly JacobianColumn _c1;
        private readonly JacobianColumn _c2;
        private readonly JacobianColumn _c3;
        private readonly JacobianColumn _c4;
        private readonly JacobianColumn _c5;

        /// <summary>Constructs a Jacobian from six columns.</summary>
        public Jacobian(JacobianColumn c0, JacobianColumn c1, JacobianColumn c2,
                        JacobianColumn c3, JacobianColumn c4, JacobianColumn c5)
        {
            _c0 = c0; _c1 = c1; _c2 = c2; _c3 = c3; _c4 = c4; _c5 = c5;
        }

        /// <summary>Zero Jacobian.</summary>
        public static Jacobian Zero => new Jacobian(
            new JacobianColumn(Double3.Zero, Double3.Zero),
            new JacobianColumn(Double3.Zero, Double3.Zero),
            new JacobianColumn(Double3.Zero, Double3.Zero),
            new JacobianColumn(Double3.Zero, Double3.Zero),
            new JacobianColumn(Double3.Zero, Double3.Zero),
            new JacobianColumn(Double3.Zero, Double3.Zero));

        /// <summary>Gets a column by 0-based joint index.</summary>
        public JacobianColumn Column(int index)
        {
            switch (index)
            {
                case 0: return _c0;
                case 1: return _c1;
                case 2: return _c2;
                case 3: return _c3;
                case 4: return _c4;
                case 5: return _c5;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        /// <summary>Gets a component by row and column.</summary>
        public double this[int row, int col] => Column(col)[row];

        /// <summary>Linear velocity for a joint-rate vector (m/s).</summary>
        public Double3 LinearVelocity(JointVector jointRates) =>
            _c0.Linear * jointRates.J1 + _c1.Linear * jointRates.J2 +
            _c2.Linear * jointRates.J3 + _c3.Linear * jointRates.J4 +
            _c4.Linear * jointRates.J5 + _c5.Linear * jointRates.J6;

        /// <summary>Angular velocity for a joint-rate vector (rad/s).</summary>
        public Double3 AngularVelocity(JointVector jointRates) =>
            _c0.Angular * jointRates.J1 + _c1.Angular * jointRates.J2 +
            _c2.Angular * jointRates.J3 + _c3.Angular * jointRates.J4 +
            _c4.Angular * jointRates.J5 + _c5.Angular * jointRates.J6;

        /// <summary>Copies the 36 row-major components into a caller buffer.</summary>
        public void CopyTo(double[] destination)
        {
            if (destination == null || destination.Length < Size * Size)
            {
                throw new ArgumentException("Destination buffer must hold 36 values.", nameof(destination));
            }
            for (int row = 0; row < Size; row++)
            {
                for (int col = 0; col < Size; col++)
                {
                    destination[row * Size + col] = this[row, col];
                }
            }
        }
    }
}
