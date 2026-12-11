namespace RoboSim.Core
{
    /// <summary>Numerical tolerances. Single source of truth per architecture section 5.1.</summary>
    public static class Tolerances
    {
        /// <summary>FK position tolerance in meters.</summary>
        public const double Position = 1e-9;

        /// <summary>FK orientation tolerance in radians.</summary>
        public const double Orientation = 1e-9;

        /// <summary>Joint-angle recovery tolerance in radians.</summary>
        public const double JointAngle = 1e-6;

        /// <summary>Joint-limit boundary tolerance in radians; equality within this band is legal.</summary>
        public const double JointLimit = 1e-9;

        /// <summary>Upper bound for the Jacobian condition number before it is treated as infinite.</summary>
        public const double ConditionNumberMaximum = 1e12;

        /// <summary>Floor applied to eigenvalues before taking square roots or logs.</summary>
        public const double EigenvalueFloor = 1e-24;

        /// <summary>General-purpose cartesian comparison tolerance in meters.</summary>
        public const double Cartesian = 1e-6;

        /// <summary>Minimum absolute determinant before a 3x3 matrix is treated as singular.</summary>
        public const double DeterminantMinimum = 1e-12;

        /// <summary>Dynamics cross-validation tolerance in N·m.</summary>
        public const double Torque = 1e-8;
    }
}
