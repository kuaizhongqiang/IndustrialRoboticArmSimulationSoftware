using RoboSim.Core;

namespace RoboSim.Robot.Motion.Internal
{
    /// <summary>
    /// Planner tuning values. Sampling counts follow M03 §4.2/§4.3 and §8.3; tolerances live in
    /// <see cref="Tolerances"/>.
    /// </summary>
    internal sealed class MotionPlannerOptions
    {
        /// <summary>Initial IK samples along a straight line (M03 §4.2).</summary>
        internal int LinearInitialSamples = 50;

        /// <summary>Initial IK samples along an arc (M03 §4.3).</summary>
        internal int CircularInitialSamples = 100;

        /// <summary>Upper bound on adaptive path nodes.</summary>
        internal int MaxPathSamples = 2048;

        /// <summary>Maximum adaptive refinement passes.</summary>
        internal int MaxRefinementPasses = 64;

        /// <summary>Target Cartesian deviation used while inserting nodes (m).</summary>
        internal double RefinementPathTolerance = Tolerances.MotionPathDeviation;

        /// <summary>Target orientation deviation used while inserting nodes (rad).</summary>
        internal double RefinementOrientationTolerance = Tolerances.MotionOrientationDeviation;

        /// <summary>Gate for the final Cartesian deviation check (m).</summary>
        internal double AcceptancePathTolerance = Tolerances.MotionPathDeviationAcceptance;

        /// <summary>Gate for the final orientation deviation check (rad).</summary>
        internal double AcceptanceOrientationTolerance = Tolerances.MotionOrientationDeviationAcceptance;

        /// <summary>Joint jump between adjacent samples that indicates a branch change (rad).</summary>
        internal double BranchJumpRadians = Tolerances.MotionBranchJump;

        /// <summary>Time samples used to verify joint velocity/acceleration limits after planning.</summary>
        internal int LimitCheckSamples = 128;

        /// <summary>Maximum retries when the profile must be slowed to satisfy joint limits.</summary>
        internal int MaxLimitReductionPasses = 12;
    }
}
