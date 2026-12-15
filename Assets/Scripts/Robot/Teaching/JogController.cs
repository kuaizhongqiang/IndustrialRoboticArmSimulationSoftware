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
    /// Joint and Cartesian jog controller (M06 §4.1–4.3). Velocity is ramped with the model
    /// acceleration limit, limits are clamped (not rejected), and motion is checked for collision
    /// before it is applied. When already in contact, only moves that do not increase penetration
    /// are allowed so the operator can escape.
    /// </summary>
    public sealed class JogController : IJogController
    {
        private const double PenetrationEpsilon = 1e-9d;

        private readonly IRobotModel _model;
        private readonly IKinematicsSolver _kinematics;
        private readonly ICollisionQuery _collisionWorld;
        private readonly IJointMotionSink _sink;
        private readonly TeachingOptions _options;
        private readonly ILogSink _log;
        private readonly int _robotId;
        private readonly CorePose[] _poseBuffer = new CorePose[6];

        private JogMode _mode;
        private int _axis;
        private int _direction;
        private bool _active;
        private bool _stopping;
        private double _rampVelocity;
        private double _lastPenetration;
        private bool _wasColliding;
        private JointVector _previousVelocity;
        private int _watchdogSteps;

        /// <summary>Constructs a jog controller for one robot instance.</summary>
        public JogController(
            int robotId,
            IRobotModel model,
            IKinematicsSolver kinematics,
            ICollisionQuery collisionWorld,
            IJointMotionSink sink,
            TeachingOptions options = null,
            ILogSink log = null)
        {
            _robotId = robotId;
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _collisionWorld = collisionWorld;
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _options = options ?? new TeachingOptions();
            _log = log;
            SpeedScale = _options.DefaultSpeedScale;
            ReferenceFrame = JogFrame.World;
        }

        /// <inheritdoc/>
        public bool IsActive => _active;

        /// <inheritdoc/>
        public double SpeedScale
        {
            get => _speedScale;
            set => _speedScale = _options.ClampSpeedScale(value);
        }

        private double _speedScale;

        /// <inheritdoc/>
        public JogFrame ReferenceFrame { get; set; }

        /// <inheritdoc/>
        public void Begin(JogMode mode, int axis, int direction, double speedScale)
        {
            if (axis < 0 || axis >= JointVector.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(axis), "Axis must be in 0..5.");
            }
            if (direction == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(direction), "Direction must be +1 or -1.");
            }

            _mode = mode;
            _axis = axis;
            _direction = direction > 0 ? 1 : -1;
            SpeedScale = speedScale;
            _active = true;
            _stopping = false;
            _rampVelocity = 0d;
            _previousVelocity = JointVector.Zero;
            _watchdogSteps = 0;
            RefreshContactState(_sink.Joints);
        }

        /// <inheritdoc/>
        public void End()
        {
            if (!_active)
            {
                return;
            }
            _stopping = true;
        }

        /// <inheritdoc/>
        public void Update(double deltaTime)
        {
            if (!_active || deltaTime <= 0d || double.IsNaN(deltaTime))
            {
                return;
            }

            // P-12: engine-side dead-man watchdog. A lost jog.stop must never let the arm jog
            // until it hits a limit; the lease expires after a fixed number of sub-steps.
            _watchdogSteps++;
            int limit = _options.JogWatchdogSteps > 0
                ? _options.JogWatchdogSteps
                : SimConstants.StepsPerSecond;
            if (_watchdogSteps >= limit)
            {
                _log?.Log(
                    LogSeverity.Warning,
                    ErrorCodes.M6SafetyAbort,
                    "Jog watchdog expired; motion stopped (P-12).");
                End();
            }

            if (_mode == JogMode.Joint)
            {
                UpdateJoint(deltaTime);
            }
            else
            {
                UpdateCartesian(deltaTime);
            }
        }

        private void UpdateJoint(double deltaTime)
        {
            JointDescriptor joint = _model.Joints[_axis];
            double desired = _stopping
                ? 0d
                : _direction * joint.MaxVelocity * _speedScale;
            double acceleration = joint.MaxAcceleration;
            JointVector current = _sink.Joints;

            Ramp(desired, acceleration, deltaTime);
            if (TryFinishStop())
            {
                return;
            }

            double targetAngle = current[_axis] + _rampVelocity * deltaTime;
            targetAngle = Clamp(targetAngle, joint.MinAngle, joint.MaxAngle, out bool clamped);
            if (clamped)
            {
                _rampVelocity = 0d;
            }

            JointVector target = current.WithComponent(_axis, targetAngle);
            if (!TryApply(target, current, deltaTime, cartesianMotion: false))
            {
                _rampVelocity = 0d;
                return;
            }

            JointVector velocity = JointVector.Zero.WithComponent(_axis, _rampVelocity);
            JointVector accel = JointVector.Zero.WithComponent(
                _axis, Math.Sign(_rampVelocity - _previousVelocity[_axis]) * acceleration);
            _previousVelocity = velocity;
            _sink.ApplyJointState(target, velocity, accel);
        }

        private void UpdateCartesian(double deltaTime)
        {
            bool rotational = _axis >= 3;
            double maxRate = rotational ? _options.JogAngularVelocity : _options.JogLinearVelocity;
            double maxAcceleration = rotational
                ? _options.CartesianMaxAngularAcceleration
                : _options.CartesianMaxAcceleration;
            double desired = _stopping ? 0d : _direction * maxRate * _speedScale;

            Ramp(desired, maxAcceleration, deltaTime);
            if (TryFinishStop())
            {
                return;
            }

            JointVector current = _sink.Joints;
            CorePose currentPose = _kinematics.ForwardTcp(current);
            CorePose targetPose = BuildCartesianTarget(currentPose, _rampVelocity * deltaTime, rotational);

            Result<InverseSolutionSet> inverse = _kinematics.Inverse(targetPose, current);
            if (!inverse.IsSuccess || inverse.Value.SelectedIndex < 0)
            {
                _rampVelocity = 0d;
                _log?.Log(
                    LogSeverity.Warning,
                    inverse.IsSuccess ? "ERR-M2-003" : inverse.ErrorCode,
                    "Cartesian jog target is unreachable or on a different branch.");
                return;
            }

            JointVector target = inverse.Value.Selected;
            if (!TryApply(target, current, deltaTime, cartesianMotion: true))
            {
                _rampVelocity = 0d;
                return;
            }

            JointVector velocity = target.Subtract(current).Scale(1d / deltaTime);
            JointVector acceleration = velocity.Subtract(_previousVelocity).Scale(1d / deltaTime);
            _previousVelocity = velocity;
            _sink.ApplyJointState(target, velocity, acceleration);
        }

        private CorePose BuildCartesianTarget(CorePose currentPose, double step, bool rotational)
        {
            Double3 axis = CartesianAxis(_axis - (rotational ? 3 : 0));
            if (ReferenceFrame == JogFrame.Tool)
            {
                axis = currentPose.Rotation.Rotate(axis);
            }

            if (!rotational)
            {
                return new CorePose(currentPose.Position + axis * step, currentPose.Rotation);
            }

            QuaternionD delta = QuaternionD.FromAxisAngle(axis, step);
            QuaternionD rotation = ReferenceFrame == JogFrame.World
                ? delta * currentPose.Rotation
                : currentPose.Rotation * delta;
            return new CorePose(currentPose.Position, rotation.Normalized());
        }

        private static Double3 CartesianAxis(int axis)
        {
            switch (axis)
            {
                case 0: return Double3.UnitX;
                case 1: return Double3.UnitY;
                case 2: return Double3.UnitZ;
                case 3: return Double3.UnitX;
                case 4: return Double3.UnitY;
                default: return Double3.UnitZ;
            }
        }

        private void Ramp(double desired, double acceleration, double deltaTime)
        {
            double maxDelta = acceleration * deltaTime;
            if (_rampVelocity < desired)
            {
                _rampVelocity = Math.Min(desired, _rampVelocity + maxDelta);
            }
            else if (_rampVelocity > desired)
            {
                _rampVelocity = Math.Max(desired, _rampVelocity - maxDelta);
            }
        }

        private bool TryFinishStop()
        {
            if (_stopping && Math.Abs(_rampVelocity) <= double.Epsilon)
            {
                _rampVelocity = 0d;
                _active = false;
                return true;
            }
            return false;
        }

        private bool TryApply(
            JointVector target,
            JointVector current,
            double deltaTime,
            bool cartesianMotion)
        {
            LimitReport limit = _kinematics.CheckLimits(target);
            if (!limit.IsWithinLimits)
            {
                return false;
            }

            JointVector velocity = target.Subtract(current).Scale(1d / deltaTime);
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                if (Math.Abs(velocity[joint]) > _model.Joints[joint].MaxVelocity + 1e-6d)
                {
                    return false;
                }
            }

            if (!CollisionAllows(target))
            {
                return false;
            }

            if (cartesianMotion)
            {
                SingularityReport singularity = _kinematics.EvaluateSingularity(target);
                if (singularity.IsSingular)
                {
                    return false;
                }
            }

            return true;
        }

        private bool CollisionAllows(JointVector target)
        {
            if (_collisionWorld == null || _robotId <= 0)
            {
                return true;
            }

            _kinematics.Forward(target, _poseBuffer);
            CollisionQueryResult result = _collisionWorld.QueryRobot(_robotId, _poseBuffer);
            if (!result.HasCollision)
            {
                _wasColliding = false;
                _lastPenetration = 0d;
                return true;
            }

            if (_wasColliding && result.MaxPenetration <= _lastPenetration + PenetrationEpsilon)
            {
                _lastPenetration = result.MaxPenetration;
                return true;
            }

            // Reject the move and keep the last accepted penetration; updating it here would
            // progressively allow deeper penetration on each retry.
            return false;
        }

        private void RefreshContactState(JointVector joints)
        {
            if (_collisionWorld == null || _robotId <= 0)
            {
                return;
            }
            _kinematics.Forward(joints, _poseBuffer);
            CollisionQueryResult result = _collisionWorld.QueryRobot(_robotId, _poseBuffer);
            _wasColliding = result.HasCollision;
            _lastPenetration = result.MaxPenetration;
        }

        private static double Clamp(double value, double min, double max, out bool clamped)
        {
            if (value < min)
            {
                clamped = true;
                return min;
            }
            if (value > max)
            {
                clamped = true;
                return max;
            }
            clamped = false;
            return value;
        }
    }
}
