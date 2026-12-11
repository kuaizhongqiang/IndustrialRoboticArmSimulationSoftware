using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.World.Collision
{
    /// <summary>
    /// Reachability = IK solution exists, respects joint limits, and the target pose is collision
    /// free (M05 §4.4). The collision query is reused from the step's robot query.
    /// </summary>
    public sealed class ReachabilityChecker : IReachabilityChecker
    {
        private readonly ICollisionWorld _collisionWorld;
        private readonly IKinematicsSolver _kinematics;
        private readonly int _robotId;
        private readonly Pose[] _linkPoses = new Pose[6];

        /// <summary>Constructs a checker for one registered robot.</summary>
        public ReachabilityChecker(ICollisionWorld collisionWorld, IKinematicsSolver kinematics, int robotId)
        {
            _collisionWorld = collisionWorld ?? throw new ArgumentNullException(nameof(collisionWorld));
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _robotId = robotId;
        }

        /// <inheritdoc/>
        public ReachabilityResult Check(Pose tcpPose, JointVector currentJoints)
        {
            Result<InverseSolutionSet> inverse = _kinematics.Inverse(tcpPose, currentJoints);
            if (!inverse.IsSuccess)
            {
                ReachabilityFailure failure = inverse.ErrorCode == ErrorCodes.M2Unreachable
                    ? ReachabilityFailure.NoSolution
                    : ReachabilityFailure.OutOfLimits;
                return ReachabilityResult.Unreachable(failure, inverse.ErrorCode + ": " + inverse.Message);
            }

            JointVector joints = inverse.Value.Selected;
            LimitReport limits = _kinematics.CheckLimits(joints);
            if (!limits.IsWithinLimits)
            {
                return ReachabilityResult.Unreachable(ReachabilityFailure.OutOfLimits,
                    $"Joint {limits.ViolatingJoint + 1} exceeds its limit by {limits.ViolationAmount:E3} rad.");
            }

            _kinematics.Forward(joints, _linkPoses);
            CollisionQueryResult collision = _collisionWorld.QueryRobot(_robotId, _linkPoses);
            if (collision.HasCollision)
            {
                ContactInfo first = collision.Contacts[0];
                return ReachabilityResult.Unreachable(ReachabilityFailure.Collision,
                    $"{first.LinkName} collides with {first.OtherObjectId} by {first.Penetration:E3} m.");
            }

            return ReachabilityResult.Reachable;
        }
    }
}
