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
    /// Per-step safety validation (M06 §5). Checks joint limits, joint speed and acceleration
    /// (analytic values from the trajectory when available; finite-difference fallback for jog),
    /// scene collision, and the M02 singularity report (the sole threshold source).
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
        private readonly TeachingOptions _options;
        private readonly CorePose[] _poseBuffer = new CorePose[6];
        private JointVector _previousVelocity;
        private bool _hasPreviousVelocity;

        // Pose/collision cache shared with RobotInstance (P-15 / #110): the candidate pose checked
        // here becomes the committed pose, so the instance can reuse it without a second FK/query.
        private JointVector _cachedPoseJoints;
        private CorePose _cachedFlangePose;
        private bool _hasPoseCache;
        private JointVector _cachedCollisionJoints;
        private long _cachedCollisionRevision;
        private CollisionQueryResult _cachedSceneCollision;
        private CollisionQueryResult _cachedSelfCollision;
        private bool _hasCollisionCache;

        /// <summary>Constructs a guard for one robot instance.</summary>
        public SafetyGuard(
            IKinematicsSolver kinematics,
            ICollisionQuery collisionWorld,
            IRobotModel model,
            int robotId,
            ILogSink log,
            TeachingOptions options = null)
        {
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _collisionWorld = collisionWorld;
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _robotId = robotId;
            _log = log;
            _options = options ?? new TeachingOptions();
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
            if (deltaTime <= 0d || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
            {
                return SafetyCheckResult.Fail(SafetyViolation.Overspeed, "Delta time must be positive.");
            }

            JointVector velocity = target.Subtract(current).Scale(1d / deltaTime);
            JointVector acceleration = _hasPreviousVelocity
                ? velocity.Subtract(_previousVelocity).Scale(1d / deltaTime)
                : JointVector.Zero;

            SafetyCheckResult result = Validate(
                target, velocity, acceleration, deltaTime, cartesianMotion, legacyFiniteDifference: true);
            if (result.IsSafe)
            {
                _previousVelocity = velocity;
                _hasPreviousVelocity = true;
            }
            return result;
        }

        /// <summary>
        /// Analytic check used by program playback (P-20 / #115): uses the trajectory's exact
        /// joint velocities/accelerations and the actual advance duration of this step instead of
        /// finite differences, so transition steps are not underestimated and limit-hugging paths
        /// do not produce false overspeed faults.
        /// </summary>
        /// <param name="target">Candidate joint angles (rad).</param>
        /// <param name="velocity">Analytic joint velocities (rad/s).</param>
        /// <param name="acceleration">Analytic joint accelerations (rad/s^2).</param>
        /// <param name="actualStepTime">Actual time advanced in this fixed step (s).</param>
        /// <param name="cartesianMotion">True for MoveL/MoveC/Cartesian jog semantics.</param>
        /// <returns>Safety result; <see cref="SafetyCheckResult.SpeedScale"/> may be below 1 in a singularity warning band.</returns>
        public SafetyCheckResult Check(
            JointVector target,
            JointVector velocity,
            JointVector acceleration,
            double actualStepTime,
            bool cartesianMotion)
        {
            if (actualStepTime <= 0d || double.IsNaN(actualStepTime) || double.IsInfinity(actualStepTime))
            {
                return SafetyCheckResult.Fail(SafetyViolation.Overspeed, "Delta time must be positive.");
            }

            return Validate(
                target, velocity, acceleration, actualStepTime, cartesianMotion, legacyFiniteDifference: false);
        }

        private SafetyCheckResult Validate(
            JointVector target,
            JointVector velocity,
            JointVector acceleration,
            double stepTime,
            bool cartesianMotion,
            bool legacyFiniteDifference)
        {
            if (!target.IsFinite || !velocity.IsFinite || !acceleration.IsFinite)
            {
                return SafetyCheckResult.Fail(SafetyViolation.JointLimit, "Target joint state is not finite.");
            }

            LimitReport limit = _kinematics.CheckLimits(target);
            if (!limit.IsWithinLimits)
            {
                return SafetyCheckResult.Fail(
                    SafetyViolation.JointLimit,
                    $"Joint J{limit.ViolatingJoint + 1} exceeds its limit by {limit.ViolationAmount:F6} rad.");
            }

            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                double maxVelocity = _model.Joints[joint].MaxVelocity;
                if (Math.Abs(velocity[joint]) > maxVelocity * (1d + RelativeRateTolerance))
                {
                    return SafetyCheckResult.Fail(
                        SafetyViolation.Overspeed,
                        $"Joint J{joint + 1} velocity {velocity[joint]:F3} rad/s exceeds {maxVelocity:F3} rad/s.");
                }

                double maxAcceleration = _model.Joints[joint].MaxAcceleration;
                // Finite-difference acceleration has O(jerk * dt) truncation error; scale the
                // tolerance by dt for the legacy overload. Analytic checks use the tight bound.
                double accelerationTolerance = maxAcceleration * (1d + RelativeRateTolerance);
                if (legacyFiniteDifference)
                {
                    accelerationTolerance += Math.Abs(_model.Joints[joint].MaxJerk) * stepTime;
                }
                if (Math.Abs(acceleration[joint]) > accelerationTolerance)
                {
                    return SafetyCheckResult.Fail(
                        SafetyViolation.Overspeed,
                        $"Joint J{joint + 1} acceleration {acceleration[joint]:F3} rad/s^2 exceeds {maxAcceleration:F3} rad/s^2.");
                }
            }

            if (_collisionWorld != null && _robotId > 0)
            {
                CorePose flangePose = _kinematics.Forward(target, _poseBuffer);
                _cachedPoseJoints = target;
                _cachedFlangePose = flangePose;
                _hasPoseCache = true;

                _collisionWorld.QueryRobotAndSelf(
                    _robotId, _poseBuffer, out CollisionQueryResult scene, out CollisionQueryResult self);
                _cachedCollisionJoints = target;
                _cachedCollisionRevision = _collisionWorld.Revision;
                _cachedSceneCollision = scene;
                _cachedSelfCollision = self;
                _hasCollisionCache = true;

                if (scene.HasCollision && scene.MaxPenetration > CollisionToleranceMeters)
                {
                    ContactInfo contact = scene.Contacts[0];
                    return SafetyCheckResult.Fail(
                        SafetyViolation.Collision,
                        $"Collision with {contact.OtherObjectId} at {scene.MaxPenetration * 1000d:F1} mm.");
                }
            }

            double speedScale = 1d;
            if (cartesianMotion)
            {
                SingularityReport singularity = _kinematics.EvaluateSingularity(target);
                if (_options.SingularityMode == SingularityMode.Fault)
                {
                    if (singularity.IsSingular)
                    {
                        _log?.Log(LogSeverity.Warning, ErrorCodes.M6Overspeed,
                            "Cartesian motion blocked at " + singularity.Kind + " singularity.");
                        return SafetyCheckResult.Fail(
                            SafetyViolation.Singularity,
                            $"Cartesian motion blocked at {singularity.Kind} singularity.");
                    }
                }
                else if (singularity.IsSingular || singularity.IsNearSingular)
                {
                    double margin = singularity.Margin;
                    if (!(margin > 0d) || double.IsNaN(margin) || double.IsInfinity(margin))
                    {
                        _log?.Log(LogSeverity.Warning, ErrorCodes.M6Overspeed,
                            "Cartesian motion stopped at " + singularity.Kind + " singularity.");
                        return SafetyCheckResult.Fail(
                            SafetyViolation.Singularity,
                            $"Cartesian motion stopped at {singularity.Kind} singularity.");
                    }

                    double minimumScale = _options.SingularityMinimumSpeedScale;
                    if (!(minimumScale > 0d) || minimumScale > 1d)
                    {
                        minimumScale = 0.05d;
                    }
                    speedScale = Math.Max(minimumScale, Math.Min(1d, margin));
                }
            }

            return SafetyCheckResult.Ok(speedScale);
        }

        /// <summary>Copies the cached link poses for <paramref name="joints"/> when they match.</summary>
        /// <param name="joints">Joints to match.</param>
        /// <param name="destination">Destination array of six poses.</param>
        /// <param name="flangePose">Cached flange pose.</param>
        /// <returns>True when a matching pose cache existed and was copied.</returns>
        public bool TryCopyCachedPose(JointVector joints, CorePose[] destination, out CorePose flangePose)
        {
            if (!_hasPoseCache || destination == null || destination.Length < 6 || !_cachedPoseJoints.Equals(joints))
            {
                flangePose = default;
                return false;
            }

            for (int index = 0; index < 6; index++)
            {
                destination[index] = _poseBuffer[index];
            }
            flangePose = _cachedFlangePose;
            return true;
        }

        /// <summary>Returns the cached collision results when joints and scene revision still match.</summary>
        /// <param name="joints">Current joints.</param>
        /// <param name="revision">Current collision world revision.</param>
        /// <param name="scene">Cached scene collision result.</param>
        /// <param name="self">Cached self collision result.</param>
        /// <returns>True when the cache matched.</returns>
        public bool TryGetCachedCollision(
            JointVector joints,
            long revision,
            out CollisionQueryResult scene,
            out CollisionQueryResult self)
        {
            if (!_hasCollisionCache ||
                _cachedCollisionRevision != revision ||
                !_cachedCollisionJoints.Equals(joints))
            {
                scene = default;
                self = default;
                return false;
            }

            scene = _cachedSceneCollision;
            self = _cachedSelfCollision;
            return true;
        }

        /// <inheritdoc/>
        public void ResetRates()
        {
            _previousVelocity = JointVector.Zero;
            _hasPreviousVelocity = false;
        }
    }
}
