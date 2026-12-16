using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Robot.Teaching
{
    /// <summary>
    /// Per-step safety validation (M06 §5). Checks joint limits, discrete joint speed and
    /// acceleration, scene collision, and the M02 singularity report (the sole threshold source).
    /// </summary>
    public sealed class SafetyGuard : ISafetyGuard
    {
        private const double RelativeRateTolerance = 1e-6d;
        private const double CollisionToleranceMeters = 0d;

        private readonly IKinematicsSolver _kinematics;
        private readonly ICollisionQuery _collisionWorld;
        private readonly IRobotModel _model;
        private readonly int _robotId;
        private readonly ILogSink _log;
        private readonly CorePose[] _poseBuffer = new CorePose[6];
        private JointVector _previousVelocity;
        private bool _hasPreviousVelocity;

        /// <summary>Constructs a guard for one robot instance.</summary>
        public SafetyGuard(
            IKinematicsSolver kinematics,
            ICollisionQuery collisionWorld,
            IRobotModel model,
            int robotId,
            ILogSink log)
        {
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _collisionWorld = collisionWorld;
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _robotId = robotId;
            _log = log;
        }

        /// <inheritdoc/>
        public SafetyCheckResult Check(JointVector target, JointVector current, double deltaTime) =>
            Check(target, current, deltaTime, false);

        /// <inheritdoc/>
        public SafetyCheckResult Check(
            JointVector target,
            JointVector current,
            double deltaTime,
            bool cartesianMotion)
        {
            if (!target.IsFinite)
            {
                return SafetyCheckResult.Fail(SafetyViolation.JointLimit, "Target joint state is not finite.");
            }
            if (deltaTime <= 0d || double.IsNaN(deltaTime))
            {
                return SafetyCheckResult.Fail(SafetyViolation.Overspeed, "Delta time must be positive.");
            }

            LimitReport limit = _kinematics.CheckLimits(target);
            if (!limit.IsWithinLimits)
            {
                return SafetyCheckResult.Fail(
                    SafetyViolation.JointLimit,
                    $"Joint J{limit.ViolatingJoint + 1} exceeds its limit by {limit.ViolationAmount:F6} rad.");
            }

            JointVector velocity = target.Subtract(current).Scale(1d / deltaTime);
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                double maxVelocity = _model.Joints[joint].MaxVelocity;
                if (Math.Abs(velocity[joint]) > maxVelocity * (1d + RelativeRateTolerance))
                {
                    return SafetyCheckResult.Fail(
                        SafetyViolation.Overspeed,
                        $"Joint J{joint + 1} velocity {velocity[joint]:F3} rad/s exceeds {maxVelocity:F3} rad/s.");
                }

                if (_hasPreviousVelocity)
                {
                    double acceleration = (velocity[joint] - _previousVelocity[joint]) / deltaTime;
                    double maxAcceleration = _model.Joints[joint].MaxAcceleration;
                    if (Math.Abs(acceleration) > maxAcceleration * (1d + RelativeRateTolerance))
                    {
                        return SafetyCheckResult.Fail(
                            SafetyViolation.Overspeed,
                            $"Joint J{joint + 1} acceleration {acceleration:F3} rad/s^2 exceeds {maxAcceleration:F3} rad/s^2.");
                    }
                }
            }

            _previousVelocity = velocity;
            _hasPreviousVelocity = true;

            if (_collisionWorld != null && _robotId > 0)
            {
                _kinematics.Forward(target, _poseBuffer);
                CollisionQueryResult collision = _collisionWorld.QueryRobot(_robotId, _poseBuffer);
                if (collision.HasCollision && collision.MaxPenetration > CollisionToleranceMeters)
                {
                    ContactInfo contact = collision.Contacts[0];
                    return SafetyCheckResult.Fail(
                        SafetyViolation.Collision,
                        $"Collision with {contact.OtherObjectId} at {collision.MaxPenetration * 1000d:F1} mm.");
                }
            }

            if (cartesianMotion)
            {
                SingularityReport singularity = _kinematics.EvaluateSingularity(target);
                if (singularity.IsSingular)
                {
                    _log?.Log(LogSeverity.Warning, ErrorCodes.M6Overspeed,
                        "Cartesian motion blocked at " + singularity.Kind + " singularity.");
                    return SafetyCheckResult.Fail(
                        SafetyViolation.Singularity,
                        $"Cartesian motion blocked at {singularity.Kind} singularity.");
                }
            }

            return SafetyCheckResult.Ok();
        }

        /// <inheritdoc/>
        public void ResetRates()
        {
            _previousVelocity = JointVector.Zero;
            _hasPreviousVelocity = false;
        }
    }
}
