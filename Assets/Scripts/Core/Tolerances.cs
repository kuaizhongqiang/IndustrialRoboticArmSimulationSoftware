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

        /// <summary>Distance below which a motion is treated as zero-length (m or rad); M03 §4.4.4.</summary>
        public const double MotionDistance = 1e-9;

        /// <summary>Angle below which a path direction is treated as having no rotation (rad).</summary>
        public const double MotionAngle = 1e-7;

        /// <summary>Three-point cross-product area below which the arc is collinear (m^2); M03 §4.3.</summary>
        public const double MotionCollinearArea = 1e-12;

        /// <summary>Joint jump between adjacent inverse samples treated as a branch change (rad); M03 §4.2.</summary>
        public const double MotionBranchJump = 0.5;

        /// <summary>Minimum feasible Cartesian speed before a plan is rejected (m/s); M03 §4.2.</summary>
        public const double MotionMinimumCartesianSpeed = 0.01;

        /// <summary>Internal Cartesian path refinement target (m); one tenth of the 0.05 mm gate.</summary>
        public const double MotionPathDeviation = 5e-6;

        /// <summary>Accepted Cartesian path deviation at plan time (m); MS3 gate is 0.05 mm.</summary>
        public const double MotionPathDeviationAcceptance = 5e-5;

        /// <summary>Internal orientation refinement target (rad).</summary>
        public const double MotionOrientationDeviation = 1e-5;

        /// <summary>Accepted orientation deviation at plan time (rad).</summary>
        public const double MotionOrientationDeviationAcceptance = 1e-4;

        /// <summary>Velocity smoothing scale for Coulomb friction (rad/s); M04 §3.5.</summary>
        public const double DynamicsFrictionVelocity = 1e-3;

        /// <summary>Payload center-of-mass distance from the flange above which a warning is raised (m).</summary>
        public const double DynamicsPayloadComLimit = 0.5d;

        /// <summary>
        /// Contact penetration at or below this value counts as no collision (m); M05 §7.
        /// P-22: raised from 1e-6 to 1e-4 m. Unity/PhysX queries operate in float (ULP near
        /// 1 m is ~1.2e-7 m); a 1 µm threshold was below reproducible float precision. 1e-4 m
        /// (0.1 mm) is well above float noise yet far below the 0.5 mm path gate. AR-04 geometry
        /// is still double; only the stateless Unity query (AR-05) is float-backed.
        /// </summary>
        public const double CollisionPenetration = 1e-4;
    }
}
