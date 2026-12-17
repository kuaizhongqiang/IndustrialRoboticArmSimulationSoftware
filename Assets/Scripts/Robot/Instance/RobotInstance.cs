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
        private readonly SafetyGuard _guard;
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
        private CorePose _tcpPose;
        private bool _poseCacheValid;
        private bool _singularityCacheValid;
        private bool _isColliding;
        private bool _isSelfColliding;
        private bool _isNearSingularity;
        private bool _isOverloaded;
        private bool _dynamicsFailureLogged;
        private string _lastCollisionObjectId = string.Empty;

        private bool _hasCollisionSnapshot;
        private JointVector _collisionSnapshotJoints;
        private long _collisionSnapshotRevision;
        private CollisionQueryResult _collisionScene;
        private CollisionQueryResult _collisionSelf;

        private bool _hasDynamicsSnapshot;
        private JointVector _dynamicsJoints;
        private JointVector _dynamicsVelocities;
        private JointVector _dynamicsAccelerations;
        private PayloadState _dynamicsPayload;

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

            TeachingOptions effectiveOptions = options ?? new TeachingOptions();
            _guard = new SafetyGuard(kinematics, collisionWorld, model, robotId, log, effectiveOptions);
            _programPlayer = new Teaching.ProgramPlayer(
                robotId, model, kinematics, planner ?? throw new ArgumentNullException(nameof(planner)),
                _guard, this, events, log, effectiveOptions);
            ProgramPlayer = _programPlayer;
            Jog = new JogController(robotId, model, kinematics, collisionWorld, this, effectiveOptions, log);

            CorePose flange = _kinematics.Forward(_joints, _linkPoses);
            _tcpPose = flange.Multiply(Model.Tool.FlangeToTcp);
            _poseCacheValid = true;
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
        public IReadOnlyList<CorePose> LinkPoses
        {
            get
            {
                EnsurePoseCache();
                return _linkPoses;
            }
        }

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
        public CorePose TcpPose
        {
            get
            {
                EnsurePoseCache();
                return _tcpPose;
            }
        }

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

            bool jointsChanged = !_joints.Equals(_previousJoints);
            if (jointsChanged || !_poseCacheValid)
            {
                EnsurePoseCache();
            }
            if (jointsChanged || !_singularityCacheValid)
            {
                // P-09: near-singular flag comes from the calibrated solver, never fabricated.
                _isNearSingularity = _kinematics.EvaluateSingularity(_joints).IsNearSingular;
                _singularityCacheValid = true;
            }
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

            EnsurePoseCache();
            long revision = _collisionWorld.Revision;
            CollisionQueryResult result;
            CollisionQueryResult self;
            if (_guard.TryGetCachedCollision(_joints, revision, out result, out self))
            {
                SaveCollisionSnapshot(revision, result, self);
            }
            else if (_hasCollisionSnapshot &&
                     _collisionSnapshotRevision == revision &&
                     _collisionSnapshotJoints.Equals(_joints))
            {
                result = _collisionScene;
                self = _collisionSelf;
            }
            else
            {
                // One combined query applies poses and syncs transforms once (P-15 / #110).
                _collisionWorld.QueryRobotAndSelf(RobotId, _linkPoses, out result, out self);
                SaveCollisionSnapshot(revision, result, self);
            }

            // P-11: self-collision is OR-ed into the public collision state and flagged separately.
            _isSelfColliding = self.HasCollision;
            _isColliding = result.HasCollision || self.HasCollision;
            _lastCollisionObjectId = result.HasCollision && result.Contacts.Count > 0
                ? result.Contacts[0].OtherObjectId
                : self.HasCollision ? "self" : string.Empty;
        }

        private void SaveCollisionSnapshot(long revision, CollisionQueryResult scene, CollisionQueryResult self)
        {
            _hasCollisionSnapshot = true;
            _collisionSnapshotJoints = _joints;
            _collisionSnapshotRevision = revision;
            _collisionScene = scene;
            _collisionSelf = self;
        }

        /// <inheritdoc/>
        public void ComputeDynamics()
        {
            if (_dynamics == null)
            {
                return;
            }

            if (_hasDynamicsSnapshot &&
                _dynamicsJoints.Equals(_joints) &&
                _dynamicsVelocities.Equals(_velocities) &&
                _dynamicsAccelerations.Equals(_accelerations) &&
                PayloadEquals(_dynamicsPayload, _payload))
            {
                return; // stationary robot: torque is unchanged (P-15 / #110)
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
                _hasDynamicsSnapshot = true;
                _dynamicsJoints = _joints;
                _dynamicsVelocities = _velocities;
                _dynamicsAccelerations = _accelerations;
                _dynamicsPayload = _payload;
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
            _poseCacheValid = false;
            _singularityCacheValid = false;
            _hasCollisionSnapshot = false;
            _hasDynamicsSnapshot = false;
            EnsurePoseCache();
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
            _poseCacheValid = false;
            _singularityCacheValid = false;
        }

        /// <inheritdoc/>
        public void SetJoints(JointVector joints)
        {
            _previousJoints = _joints;
            _joints = joints;
            _velocities = JointVector.Zero;
            _accelerations = JointVector.Zero;
            _poseCacheValid = false;
            _singularityCacheValid = false;
        }

        /// <inheritdoc/>
        public void SetPayload(PayloadState payload)
        {
            _payload = payload;
        }

        private void EnsurePoseCache()
        {
            if (_poseCacheValid)
            {
                return;
            }

            if (_guard.TryCopyCachedPose(_joints, _linkPoses, out CorePose flange))
            {
                _tcpPose = flange.Multiply(Model.Tool.FlangeToTcp);
            }
            else
            {
                CorePose computed = _kinematics.Forward(_joints, _linkPoses);
                _tcpPose = computed.Multiply(Model.Tool.FlangeToTcp);
            }
            _poseCacheValid = true;
        }

        private static bool PayloadEquals(PayloadState left, PayloadState right) =>
            left.IsAttached == right.IsAttached &&
            left.Mass.Equals(right.Mass) &&
            left.CenterOfMass.Equals(right.CenterOfMass);
    }
}
