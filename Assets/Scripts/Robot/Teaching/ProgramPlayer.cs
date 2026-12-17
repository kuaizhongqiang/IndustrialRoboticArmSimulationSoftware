using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Robot.Teaching
{
    /// <summary>
    /// Program playback state machine (M06 §4.6/§4.7). Segments are planned synchronously at
    /// segment boundaries and leftover time is carried into the next segment so that multi-segment
    /// programs do not lose up to one fixed step per segment.
    /// </summary>
    public sealed class ProgramPlayer : IProgramPlayer
    {
        private const double TimeEpsilon = 1e-12d;

        private readonly int _robotId;
        private readonly IRobotModel _model;
        private readonly IKinematicsSolver _kinematics;
        private readonly IMotionPlanner _planner;
        private readonly ISafetyGuard _guard;
        private readonly IJointMotionSink _sink;
        private readonly ISimulationEventBus _events;
        private readonly ILogSink _log;
        private readonly TeachingOptions _options;

        private RobotProgram _program;
        private PlaybackState _state = PlaybackState.Idle;
        private int _index;
        private int _loopIndex;
        private double _elapsed;
        private double _waitRemaining;
        private ITrajectory _trajectory;
        private Instruction _currentInstruction;
        private bool _singleStep;
        private JointVector _initialJoints;

        /// <summary>Constructs a player for one robot instance.</summary>
        public ProgramPlayer(
            int robotId,
            IRobotModel model,
            IKinematicsSolver kinematics,
            IMotionPlanner planner,
            ISafetyGuard guard,
            IJointMotionSink sink,
            ISimulationEventBus events,
            ILogSink log = null,
            TeachingOptions options = null)
        {
            _robotId = robotId;
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _planner = planner ?? throw new ArgumentNullException(nameof(planner));
            _guard = guard ?? throw new ArgumentNullException(nameof(guard));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _events = events;
            _log = log;
            _options = options ?? new TeachingOptions();
        }

        /// <inheritdoc/>
        public PlaybackState State => _state;

        /// <inheritdoc/>
        public int CurrentInstructionIndex
        {
            get
            {
                if (_program == null || _program.Instructions.Count == 0)
                {
                    return -1;
                }
                return Math.Min(_index, _program.Instructions.Count - 1);
            }
        }

        /// <inheritdoc/>
        public event Action<PlaybackState> StateChanged;

        /// <inheritdoc/>
        public Result<bool> Load(RobotProgram program)
        {
            if (program == null)
            {
                return Result<bool>.Fail(ErrorCodes.M6InvalidProgram, "Program is null.");
            }
            if (_state == PlaybackState.Playing || _state == PlaybackState.Paused)
            {
                return Result<bool>.Fail(ErrorCodes.M6SafetyAbort, "Stop playback before loading another program.");
            }

            _program = program;
            _initialJoints = program.InitialJoints;
            _index = 0;
            _loopIndex = 0;
            _elapsed = 0d;
            _waitRemaining = 0d;
            _trajectory = null;
            _currentInstruction = null;
            _singleStep = false;
            _guard.ResetRates();
            SetState(PlaybackState.Ready);
            return Result<bool>.Ok(true);
        }

        /// <inheritdoc/>
        public Result<bool> Play()
        {
            if (_program == null || _program.Instructions.Count == 0)
            {
                return Result<bool>.Fail(ErrorCodes.M6EmptyProgram, "Cannot play an empty program.");
            }
            if (_state == PlaybackState.Faulted)
            {
                return Result<bool>.Fail(ErrorCodes.M6SafetyAbort, "Reset is required after a fault.");
            }
            if (_state == PlaybackState.Idle && _program != null)
            {
                _index = 0;
                _loopIndex = 0;
            }
            if (_state == PlaybackState.Paused)
            {
                _guard.ResetRates();
            }
            if (_state == PlaybackState.Ready || _state == PlaybackState.Paused || _state == PlaybackState.Idle)
            {
                SetState(PlaybackState.Playing);
            }
            return Result<bool>.Ok(_state == PlaybackState.Playing);
        }

        /// <inheritdoc/>
        public void Pause()
        {
            if (_state == PlaybackState.Playing)
            {
                StopMotionInPlace();
                SetState(PlaybackState.Paused);
            }
        }

        /// <inheritdoc/>
        public void Resume()
        {
            if (_state == PlaybackState.Paused)
            {
                _guard.ResetRates();
                SetState(PlaybackState.Playing);
            }
        }

        /// <inheritdoc/>
        public void Stop(bool keepPose = false)
        {
            _trajectory = null;
            _waitRemaining = 0d;
            _elapsed = 0d;
            _singleStep = false;
            _index = 0;
            _loopIndex = 0;
            if (!keepPose)
            {
                _sink.ApplyJointState(_initialJoints, JointVector.Zero, JointVector.Zero);
            }
            else
            {
                StopMotionInPlace();
            }
            _guard.ResetRates();
            SetState(PlaybackState.Idle);
        }

        /// <inheritdoc/>
        public Result<bool> StepInstruction()
        {
            if (_state != PlaybackState.Ready && _state != PlaybackState.Paused)
            {
                return Result<bool>.Fail(ErrorCodes.M6SafetyAbort,
                    "Instruction stepping is available only from Ready or Paused.");
            }
            _singleStep = true;
            _guard.ResetRates();
            SetState(PlaybackState.Playing);
            return Result<bool>.Ok(true);
        }

        /// <inheritdoc/>
        public void Reset()
        {
            Stop(false);
        }

        /// <summary>Advances playback by one fixed step; called by the owning robot instance.</summary>
        /// <param name="deltaTime">Fixed step duration in seconds.</param>
        public void Tick(double deltaTime)
        {
            if (_state != PlaybackState.Playing || deltaTime <= 0d || double.IsNaN(deltaTime))
            {
                return;
            }

            double remaining = deltaTime;
            int iterations = 0;
            while (remaining > TimeEpsilon && _state == PlaybackState.Playing)
            {
                if (++iterations > _options.MaxInstructionsPerStep)
                {
                    Fault(SafetyViolation.None, "Instruction chain exceeded the per-step budget.");
                    return;
                }

                if (_waitRemaining > TimeEpsilon)
                {
                    double used = Math.Min(remaining, _waitRemaining);
                    _waitRemaining -= used;
                    remaining -= used;
                    if (_waitRemaining > TimeEpsilon)
                    {
                        return;
                    }
                    _waitRemaining = 0d;
                    if (!CompleteInstruction())
                    {
                        return;
                    }
                    continue;
                }

                if (_trajectory == null)
                {
                    if (!StartNextInstruction())
                    {
                        return;
                    }
                    continue;
                }

                double duration = _trajectory.Duration;
                if (duration <= TimeEpsilon)
                {
                    if (!CompleteInstruction())
                    {
                        return;
                    }
                    continue;
                }

                double step = Math.Min(remaining, duration - _elapsed);
                if (step < 0d)
                {
                    step = 0d;
                }
                bool cartesian = IsCartesian(_currentInstruction.Type);
                double proposedElapsed = _elapsed + step;

                // P-20 / #115: evaluate joint state without a redundant FK and check analytic
                // rates against the actual step duration.
                _trajectory.EvaluateJoints(
                    proposedElapsed, out JointVector joints, out JointVector velocities, out JointVector accelerations);
                SafetyCheckResult check = _guard.Check(joints, velocities, accelerations, step, cartesian);
                if (!check.IsSafe)
                {
                    Fault(check.Violation, check.Message);
                    return;
                }

                double advance = step;
                if (check.SpeedScale < 1d && step > TimeEpsilon)
                {
                    // Singularity warning band: slow down proportionally while still validating the
                    // scaled pose/rates; the nominal fixed-step time is consumed either way.
                    advance = step * check.SpeedScale;
                    if (advance <= TimeEpsilon)
                    {
                        Fault(SafetyViolation.Singularity,
                            "Singularity slow-down left no progress in this fixed step.");
                        return;
                    }
                    double scaledElapsed = _elapsed + advance;
                    _trajectory.EvaluateJoints(
                        scaledElapsed, out joints, out velocities, out accelerations);
                    velocities = velocities.Scale(check.SpeedScale);
                    accelerations = accelerations.Scale(check.SpeedScale * check.SpeedScale);
                    SafetyCheckResult scaledCheck = _guard.Check(
                        joints, velocities, accelerations, advance, cartesian);
                    if (!scaledCheck.IsSafe)
                    {
                        Fault(scaledCheck.Violation, scaledCheck.Message);
                        return;
                    }
                    _elapsed = scaledElapsed;
                }
                else
                {
                    _elapsed = proposedElapsed;
                }
                remaining -= step;

                _sink.ApplyJointState(joints, velocities, accelerations);

                if (_elapsed >= duration - TimeEpsilon)
                {
                    if (!VerifyEndpoint(joints))
                    {
                        return;
                    }
                    _elapsed = 0d;
                    _trajectory = null;
                    if (!CompleteInstruction())
                    {
                        return;
                    }
                }
            }
        }

        private bool StartNextInstruction()
        {
            if (_program == null || _index >= _program.Instructions.Count)
            {
                return CompleteProgram();
            }

            Instruction instruction = _program.Instructions[_index];
            _currentInstruction = instruction;
            switch (instruction.Type)
            {
                case InstructionType.Wait:
                    _waitRemaining = instruction.Duration;
                    if (_waitRemaining <= TimeEpsilon)
                    {
                        _waitRemaining = 0d;
                        return CompleteInstruction();
                    }
                    return true;

                case InstructionType.SetOutput:
                    _events?.Publish(new OutputChangedEvent(_robotId, instruction.Channel, instruction.Value));
                    return CompleteInstruction();

                case InstructionType.Call:
                    _log?.Log(LogSeverity.Info, string.Empty, "Call instruction is reserved and was skipped.");
                    return CompleteInstruction();

                default:
                    return StartMotion(instruction);
            }
        }

        private bool StartMotion(Instruction instruction)
        {
            Waypoint waypoint = instruction.Waypoint;
            if (waypoint == null)
            {
                Fault(SafetyViolation.None, "Motion instruction has no waypoint.");
                return false;
            }

            double speedScale = _options.ClampSpeedScale(waypoint.SpeedScale);
            JointVector current = _sink.Joints;
            Result<ITrajectory> planned;

            switch (instruction.Type)
            {
                case InstructionType.MoveJ:
                {
                    JointVector maxVelocity = LimitVector(true, speedScale);
                    JointVector maxAcceleration = LimitVector(false, 1d);
                    JointVector maxJerk = JerkVector();
                    planned = _planner.PlanJoint(
                        _kinematics, current, waypoint.Joints, maxVelocity, maxAcceleration, maxJerk,
                        _options.VelocityProfile);
                    break;
                }
                case InstructionType.MoveL:
                {
                    CorePose to = waypoint.HasTcpPose ? waypoint.TcpPose : _kinematics.ForwardTcp(waypoint.Joints);
                    planned = _planner.PlanLinear(
                        _kinematics, current, _kinematics.ForwardTcp(current), to,
                        _options.CreateCartesianLimits(speedScale), _options.VelocityProfile);
                    break;
                }
                case InstructionType.MoveC:
                {
                    if (!waypoint.ViaPose.HasValue)
                    {
                        Fault(SafetyViolation.None, ErrorCodes.M6MissingVia + ": MoveC requires a via pose.");
                        return false;
                    }
                    CorePose to = waypoint.HasTcpPose ? waypoint.TcpPose : _kinematics.ForwardTcp(waypoint.Joints);
                    planned = _planner.PlanCircular(
                        _kinematics, current, _kinematics.ForwardTcp(current), waypoint.ViaPose.Value, to,
                        _options.CreateCartesianLimits(speedScale), _options.VelocityProfile);
                    break;
                }
                default:
                    Fault(SafetyViolation.None, "Unsupported motion instruction.");
                    return false;
            }

            if (!planned.IsSuccess)
            {
                Fault(SafetyViolation.None, $"{planned.ErrorCode}: {planned.Message}");
                return false;
            }

            _trajectory = planned.Value;
            _elapsed = 0d;
            return true;
        }

        private bool VerifyEndpoint(JointVector joints)
        {
            if (_currentInstruction == null || _currentInstruction.Type == InstructionType.MoveJ)
            {
                return true;
            }

            Waypoint waypoint = _currentInstruction.Waypoint;
            if (waypoint == null)
            {
                return true;
            }

            double difference = joints.MaxAbsDifference(waypoint.Joints);
            if (difference <= Tolerances.JointAngle)
            {
                return true;
            }

            Fault(SafetyViolation.None,
                $"{ErrorCodes.M2NoValidBranch}: endpoint differs from the taught pose by {difference:E3} rad.");
            return false;
        }

        private bool CompleteInstruction()
        {
            bool wasSingleStep = _singleStep;
            if (wasSingleStep)
            {
                _singleStep = false;
            }

            _index++;
            if (_index >= _program.Instructions.Count)
            {
                if (!CompleteProgram())
                {
                    return false;
                }
            }

            if (wasSingleStep && _state == PlaybackState.Playing)
            {
                SetState(PlaybackState.Paused);
                return false;
            }
            return true;
        }

        private bool CompleteProgram()
        {
            _events?.Publish(new ProgramLoopCompletedEvent(_robotId, _loopIndex));
            _loopIndex++;
            bool repeat = _program.LoopCount == 0 || _loopIndex < _program.LoopCount;
            if (!repeat)
            {
                _index = 0;
                _currentInstruction = null;
                _trajectory = null;
                _waitRemaining = 0d;
                SetState(PlaybackState.Idle);
                _events?.Publish(new ProgramFinishedEvent(_robotId, _program.ProgramId));
                return false;
            }

            _index = 0;
            _currentInstruction = null;
            _trajectory = null;
            _waitRemaining = 0d;
            _elapsed = 0d;
            return true;
        }

        private void Fault(SafetyViolation violation, string message)
        {
            _trajectory = null;
            _waitRemaining = 0d;
            _elapsed = 0d;
            StopMotionInPlace();
            _guard.ResetRates();
            _log?.Log(LogSeverity.Error, ErrorCodes.M6SafetyAbort, message ?? string.Empty);
            _events?.Publish(new SafetyViolationEvent(_robotId, violation, message));
            SetState(PlaybackState.Faulted);
        }

        /// <summary>
        /// Zeroes velocity and acceleration while keeping the current joints, so a paused or
        /// faulted sample never carries motion state from the last active sub-step (P-08).
        /// </summary>
        private void StopMotionInPlace()
        {
            _sink.ApplyJointState(_sink.Joints, JointVector.Zero, JointVector.Zero);
        }

        private void SetState(PlaybackState state)
        {
            if (_state == state)
            {
                return;
            }
            _state = state;
            _events?.Publish(new PlaybackStateChangedEvent(_robotId, state, CurrentInstructionIndex));
            StateChanged?.Invoke(state);
        }

        private JointVector LimitVector(bool velocity, double speedScale)
        {
            return new JointVector(
                Limit(0, velocity, speedScale),
                Limit(1, velocity, speedScale),
                Limit(2, velocity, speedScale),
                Limit(3, velocity, speedScale),
                Limit(4, velocity, speedScale),
                Limit(5, velocity, speedScale));
        }

        private double Limit(int joint, bool velocity, double speedScale)
        {
            JointDescriptor descriptor = _model.Joints[joint];
            return velocity ? descriptor.MaxVelocity * speedScale : descriptor.MaxAcceleration;
        }

        private JointVector JerkVector()
        {
            return new JointVector(
                _model.Joints[0].MaxJerk,
                _model.Joints[1].MaxJerk,
                _model.Joints[2].MaxJerk,
                _model.Joints[3].MaxJerk,
                _model.Joints[4].MaxJerk,
                _model.Joints[5].MaxJerk);
        }

        private static bool IsCartesian(InstructionType type) =>
            type == InstructionType.MoveL || type == InstructionType.MoveC;
    }
}
