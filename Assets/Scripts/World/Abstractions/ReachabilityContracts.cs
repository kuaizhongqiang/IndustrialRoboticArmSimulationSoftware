using RoboSim.Core.Numerics;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>Reason a target pose is not reachable.</summary>
    public enum ReachabilityFailure
    {
        /// <summary>Reachable.</summary>
        None,
        /// <summary>An inverse solution exists but violates joint limits.</summary>
        OutOfLimits,
        /// <summary>No inverse solution exists.</summary>
        NoSolution,
        /// <summary>The target pose collides with the scene or another robot.</summary>
        Collision
    }

    /// <summary>Reachability query result.</summary>
    public readonly struct ReachabilityResult
    {
        /// <summary>True when the pose is reachable.</summary>
        public readonly bool IsReachable;
        /// <summary>Failure reason when not reachable.</summary>
        public readonly ReachabilityFailure Failure;
        /// <summary>Human-readable detail for diagnostics.</summary>
        public readonly string Detail;

        /// <summary>Constructs a reachability result.</summary>
        public ReachabilityResult(bool isReachable, ReachabilityFailure failure, string detail)
        {
            IsReachable = isReachable;
            Failure = failure;
            Detail = detail;
        }

        /// <summary>Reachable result.</summary>
        public static ReachabilityResult Reachable => new ReachabilityResult(true, ReachabilityFailure.None, string.Empty);

        /// <summary>Builds a failure result.</summary>
        public static ReachabilityResult Unreachable(ReachabilityFailure failure, string detail) =>
            new ReachabilityResult(false, failure, detail ?? string.Empty);
    }

    /// <summary>Checks whether a TCP pose can be reached without collision (M05 §4.4).</summary>
    public interface IReachabilityChecker
    {
        /// <summary>
        /// Checks IK existence, joint limits and collision for <paramref name="tcpPose"/> seeded
        /// by <paramref name="currentJoints"/>. Does not check the path.
        /// </summary>
        ReachabilityResult Check(Pose tcpPose, JointVector currentJoints);
    }
}
