using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Robot.Instance
{
    /// <summary>
    /// Per-robot runtime state (M09 §4.1): joint state, motion executor, payload, link poses,
    /// collision state and dynamics. Engine-agnostic; rendering reads it through interfaces.
    /// </summary>
    public sealed class RobotInstance : IRobotInstance
    {
        private readonly IKinematicsSolver _kinematics;
        private readonly IInverseDynamics _dynamics;
        private readonly Teaching.ProgramPlayer _programPlayer;
        private readonly ICollisionQuery _collisionWorld;
        private readonly ILogSink _log;
        private readonly CorePose[] _linkPoses = new CorePose[6];
        private readonly JointVector _initialJoints;
        private readonly PayloadState _defaultPayload;

        private JointVector _joints;
        private JointVector _previousJoints;
        private JointVector _velocities;
        private JointVector _accelerations;
        private JointVector _torques;
        private PayloadState _payload;
        private bool _isColliding;
        private bool _isSelfColliding;
        private bool _isNearSingularity;
        private bool _isOverloaded;
        private bool _dynamicsFailureLogged;
        private string _lastCollisionObjectId = string.Empty;

        /// <summary>Constructs a robot instance and its teaching controllers.</summary>
        public RobotInstance(
            int robotId,
            IRobotModel model,
            IKinematicsSolver kinematics,
            IMotionPlanner planner,
            IInverseDynamics dynamics,
            ICollisionQuery collisionWorld,
            ISimulationEventBus events,
            ILogSink log = null,
            TeachingOptions options = null,
            JointVector? initialJoints = null)
        {
            if (robotId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(robotId), "Robot id must be positive.");
            }

            RobotId = robotId;
            Model = model ?? throw new ArgumentNullException(nameof(model));
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _dynamics = dynamics;
            _collisionWorld = collisionWorld;
            _log = log;

            _joints = initialJoints ?? JointVector.Zero;
            _initialJoints = _joints;
            _previousJoints = _joints;
            _defaultPayload = model.Tool.PayloadMass > 0d
                ? new PayloadState(model.Tool.PayloadMass, model.Tool.PayloadCenterOfMass, true)
                : PayloadState.None;
            _payload = _defaultPayload;

            var guard = new SafetyGuard(kinematics, collisionWorld, model, robotId, log);
            _programPlayer = new Teaching.ProgramPlayer(
                robotId, model, kinematics, planner ?? throw new ArgumentNullException(nameof(planner)),
                guard, this, events, log, options);
            ProgramPlayer = _programPlayer;
            Jog = new JogController(robotId, model, kinematics, collisionWorld, this, options, log);

            _kinematics.Forward(_joints, _linkPoses);
        }

        /// <inheritdoc/>
        public int RobotId { get; }

        /// <inheritdoc/>
        public IRobotModel Model { get; }

        /// <inheritdoc/>
        public JointVector Joints => _joints;

        /// <inheritdoc/>
        public JointVector PreviousJoints => _previousJoints;

        /// <inheritdoc/>
        public IReadOnlyList<CorePose> LinkPoses => _linkPoses;

        /// <inheritdoc/>
        public IProgramPlayer ProgramPlayer { get; }

        /// <inheritdoc/>
        public IJogController Jog { get; }

        /// <inheritdoc/>
        public JointVector JointVelocities => _velocities;

        /// <inheritdoc/>
        public JointVector JointAccelerations => _accelerations;

        /// <inheritdoc/>
        public JointVector JointTorques => _torques;

        /// <inheritdoc/>
        public CorePose TcpPose => _kinematics.ForwardTcp(_joints);

        /// <inheritdoc/>
        public PayloadState Payload => _payload;

        /// <inheritdoc/>
        public bool IsColliding => _isColliding;

        /// <inheritdoc/>
        public string LastCollisionObjectId => _lastCollisionObjectId;

        /// <summary>True when the last query found a robot self-collision (P-11).</summary>
        public bool IsSelfColliding => _isSelfColliding;

        /// <inheritdoc/>
        public bool IsNearSingularity => _isNearSingularity;

        /// <inheritdoc/>
        public bool IsOverloaded => _isOverloaded;

        /// <inheritdoc/>
        public bool IsAborted => _programPlayer.State == PlaybackState.Faulted;

        /// <inheritdoc/>
        public void AdvanceMotion(double fixedDeltaTime)
        {
            _previousJoints = _joints;

            if (_programPlayer.State == PlaybackState.Playing)
            {
                _programPlayer.Tick(fixedDeltaTime);
            }
            else if (Jog.IsActive)
            {
                Jog.Update(fixedDeltaTime);
            }

            _kinematics.Forward(_joints, _linkPoses);
            // P-09: near-singular flag comes from the calibrated solver, never fabricated.
            _isNearSingularity = _kinematics.EvaluateSingularity(_joints).IsNearSingular;
        }

        /// <inheritdoc/>
        public void DetectCollision()
        {
            if (_collisionWorld == null)
            {
                _isColliding = false;
                _lastCollisionObjectId = string.Empty;
                return;
            }

            CollisionQueryResult result = _collisionWorld.QueryRobot(RobotId, _linkPoses);
            // P-11: self-collision has a real call site; it is OR-ed into the public collision
            // state and flagged separately for telemetry (M5 requirement).
            CollisionQueryResult self = _collisionWorld.QuerySelfCollision(RobotId, _linkPoses);
            _isSelfColliding = self.HasCollision;
            _isColliding = result.HasCollision || self.HasCollision;
            _lastCollisionObjectId = result.HasCollision && result.Contacts.Count > 0
                ? result.Contacts[0].OtherObjectId
                : self.HasCollision ? "self" : string.Empty;
        }

        /// <inheritdoc/>
        public void ComputeDynamics()
        {
            if (_dynamics == null)
            {
                return;
            }

            // P-09: payload overload is evaluated from the real configured rating/tolerance.
            if (_dynamics is InverseDynamicsSolver solver)
            {
                _isOverloaded = solver.EvaluateOverload(_payload).IsOverloaded;
            }

            Result<JointVector> torque = _dynamics.Compute(_joints, _velocities, _accelerations, _payload);
            if (torque.IsSuccess)
            {
                _torques = torque.Value;
                _dynamicsFailureLogged = false;
            }
            else if (!_dynamicsFailureLogged)
            {
                // Rate-limit a sustained failure to one warning until dynamics succeeds again (P-18).
                _dynamicsFailureLogged = true;
                _log?.Log(LogSeverity.Warning, torque.ErrorCode, torque.Message);
            }
        }

        /// <inheritdoc/>
        public void ResetToInitial()
        {
            _joints = _initialJoints;
            _previousJoints = _initialJoints;
            _velocities = JointVector.Zero;
            _accelerations = JointVector.Zero;
            _torques = JointVector.Zero;
            _payload = _defaultPayload;
            _isColliding = false;
            _isSelfColliding = false;
            _isNearSingularity = false;
            _isOverloaded = false;
            _lastCollisionObjectId = string.Empty;
            _kinematics.Forward(_joints, _linkPoses);
            if (ProgramPlayer.State != PlaybackState.Idle)
            {
                ProgramPlayer.Reset();
            }
        }

        /// <inheritdoc/>
        public void ApplyJointState(JointVector joints, JointVector velocities, JointVector accelerations)
        {
            _joints = joints;
            _velocities = velocities;
            _accelerations = accelerations;
        }

        /// <inheritdoc/>
        public void SetJoints(JointVector joints)
        {
            _previousJoints = _joints;
            _joints = joints;
            _velocities = JointVector.Zero;
            _accelerations = JointVector.Zero;
            _kinematics.Forward(_joints, _linkPoses);
        }

        /// <inheritdoc/>
        public void SetPayload(PayloadState payload)
        {
            _payload = payload;
        }
    }
}
