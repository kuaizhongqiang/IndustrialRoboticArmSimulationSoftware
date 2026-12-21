using System;
using System.Collections.Generic;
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
    /// Program playback state machine (M06 §4.6/§4.7). Cartesian planning is sliced across fixed
    /// steps (P-13 / #108): the next motion instruction is pre-planned while the current segment
    /// runs, planning waits are counted explicitly, and results are cached by deterministic key.
    /// Leftover time is carried into the next segment.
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

        private readonly Dictionary<PlanCacheKey, ITrajectory> _planCache;
        private readonly Queue<PlanCacheKey> _planCacheOrder;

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

        private IPlanJob _activeJob;
        private PlanCacheKey _activePlanKey;
        private IPlanJob _prefetchJob;
        private PlanCacheKey _prefetchKey;
        private int _prefetchInstructionIndex = -1;
        private ITrajectory _prefetchedTrajectory;
        private JointVector _currentEndpointJoints;

        private long _planningWaitSteps;
        private double _planningWaitSeconds;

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
            int cacheCapacity = Math.Max(1, _options.PlanCacheCapacity);
            _planCache = new Dictionary<PlanCacheKey, ITrajectory>(cacheCapacity);
            _planCacheOrder = new Queue<PlanCacheKey>(cacheCapacity);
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
        public long PlanningWaitSteps => _planningWaitSteps;

        /// <inheritdoc/>
        public double PlanningWaitSeconds => _planningWaitSeconds;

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

            CancelPlanning();
            ClearPlanCache();
            _program = program;
            _initialJoints = program.InitialJoints;
            _index = 0;
            _loopIndex = 0;
            _elapsed = 0d;
            _waitRemaining = 0d;
            _trajectory = null;
            _currentInstruction = null;
            _singleStep = false;
            _planningWaitSteps = 0L;
            _planningWaitSeconds = 0d;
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
            CancelPlanning();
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

            bool prefetchStepped = AdvancePrefetchJob();
            // One shared planning slice per fixed step (P-13 / #108): prefetch and the active
            // job must never both spend the budget in the same step.
            int planningBudget = prefetchStepped ? 0 : _options.PlanIkBudgetPerStep;
            EnsurePrefetchStarted();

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
                    if (_activeJob != null)
                    {
                        bool completed = _activeJob.IsComplete ||
                                         _activeJob.Step(planningBudget);
                        if (!completed)
                        {
                            _planningWaitSteps++;
                            _planningWaitSeconds += deltaTime;
                            return;
                        }
                        planningBudget = 0;

                        Result<ITrajectory> planned = _activeJob.Result;
                        _activeJob = null;
                        if (!planned.IsSuccess)
                        {
                            Fault(SafetyViolation.None,
                                planned.ErrorCode + ": " + planned.Message);
                            return;
                        }
                        _trajectory = planned.Value;
                        _elapsed = 0d;
                        StoreTrajectory(_activePlanKey, _trajectory);
                        CacheEndpoint(_trajectory);
                        EnsurePrefetchStarted();
                        continue;
                    }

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
            if (instruction.Type == InstructionType.MoveC && !waypoint.ViaPose.HasValue)
            {
                Fault(SafetyViolation.None, ErrorCodes.M6MissingVia + ": MoveC requires a via pose.");
                return false;
            }

            double speedScale = _options.ClampSpeedScale(waypoint.SpeedScale);

            // Adopt an already-finished prefetch for this exact instruction.
            if (_prefetchedTrajectory != null && _prefetchInstructionIndex == _index)
            {
                _trajectory = _prefetchedTrajectory;
                _prefetchedTrajectory = null;
                _prefetchInstructionIndex = -1;
                _elapsed = 0d;
                CacheEndpoint(_trajectory);
                EnsurePrefetchStarted();
                return true;
            }
            if (_prefetchJob != null && _prefetchInstructionIndex == _index)
            {
                _activeJob = _prefetchJob;
                _activePlanKey = _prefetchKey;
                _prefetchJob = null;
                _prefetchInstructionIndex = -1;
                return true;
            }

            JointVector current = _sink.Joints;
            PlanCacheKey key = CreateCacheKey(instruction, current, speedScale);
            if (_planCache.TryGetValue(key, out ITrajectory cached))
            {
                _trajectory = cached;
                _elapsed = 0d;
                CacheEndpoint(cached);
                EnsurePrefetchStarted();
                return true;
            }

            IPlanJob job = CreatePlanJob(instruction, current, speedScale, out key);
            if (job == null)
            {
                Fault(SafetyViolation.None, "Unsupported motion instruction.");
                return false;
            }

            if (job.IsComplete)
            {
                Result<ITrajectory> planned = job.Result;
                if (!planned.IsSuccess)
                {
                    Fault(SafetyViolation.None, planned.ErrorCode + ": " + planned.Message);
                    return false;
                }
                _trajectory = planned.Value;
                _elapsed = 0d;
                StoreTrajectory(key, _trajectory);
                CacheEndpoint(_trajectory);
                EnsurePrefetchStarted();
                return true;
            }

            _activeJob = job;
            _activePlanKey = key;
            return true;
        }

        private IPlanJob CreatePlanJob(
            Instruction instruction,
            JointVector startJoints,
            double speedScale,
            out PlanCacheKey key)
        {
            Waypoint waypoint = instruction.Waypoint;
            key = default;
            if (waypoint == null)
            {
                return null;
            }

            switch (instruction.Type)
            {
                case InstructionType.MoveJ:
                {
                    key = CreateCacheKey(instruction, startJoints, speedScale);
                    return _planner.BeginPlanJoint(
                        _kinematics, startJoints, waypoint.Joints,
                        LimitVector(true, speedScale), LimitVector(false, 1d), JerkVector(),
                        _options.VelocityProfile);
                }
                case InstructionType.MoveL:
                {
                    CorePose to = waypoint.HasTcpPose
                        ? waypoint.TcpPose
                        : _kinematics.ForwardTcp(waypoint.Joints);
                    key = CreateCacheKey(instruction, startJoints, speedScale);
                    return _planner.BeginPlanLinear(
                        _kinematics, startJoints, _kinematics.ForwardTcp(startJoints), to,
                        _options.CreateCartesianLimits(speedScale), _options.VelocityProfile);
                }
                case InstructionType.MoveC:
                {
                    if (!waypoint.ViaPose.HasValue)
                    {
                        return null;
                    }
                    CorePose to = waypoint.HasTcpPose
                        ? waypoint.TcpPose
                        : _kinematics.ForwardTcp(waypoint.Joints);
                    key = CreateCacheKey(instruction, startJoints, speedScale);
                    return _planner.BeginPlanCircular(
                        _kinematics, startJoints, _kinematics.ForwardTcp(startJoints),
                        waypoint.ViaPose.Value, to,
                        _options.CreateCartesianLimits(speedScale), _options.VelocityProfile);
                }
                default:
                    return null;
            }
        }

        private PlanCacheKey CreateCacheKey(
            Instruction instruction,
            JointVector startJoints,
            double speedScale)
        {
            Waypoint waypoint = instruction.Waypoint;
            CorePose target = default;
            bool hasVia = false;
            CorePose via = default;
            JointVector targetJoints = default;
            if (waypoint != null)
            {
                targetJoints = waypoint.Joints;
                if (instruction.Type == InstructionType.MoveJ)
                {
                    target = default;
                }
                else
                {
                    target = waypoint.HasTcpPose ? waypoint.TcpPose : default;
                    hasVia = waypoint.ViaPose.HasValue;
                    via = waypoint.ViaPose ?? default;
                }
            }

            return new PlanCacheKey(
                instruction.Type, startJoints, targetJoints, target, hasVia, via,
                speedScale, _options.VelocityProfile);
        }

        private bool AdvancePrefetchJob()
        {
            if (_prefetchJob == null)
            {
                return false;
            }

            if (!_prefetchJob.IsComplete && !_prefetchJob.Step(_options.PlanIkBudgetPerStep))
            {
                return true;
            }

            Result<ITrajectory> result = _prefetchJob.Result;
            _prefetchJob = null;
            if (!result.IsSuccess)
            {
                return true; // The instruction will be planned again (and faulted) when reached.
            }

            _prefetchedTrajectory = result.Value;
            StoreTrajectory(_prefetchKey, result.Value);
            return true;
        }

        private void EnsurePrefetchStarted()
        {
            if (_program == null || _trajectory == null || _prefetchJob != null ||
                _prefetchedTrajectory != null || _currentInstruction == null ||
                !IsMotion(_currentInstruction.Type))
            {
                return;
            }

            int nextIndex = FindNextMotionIndex(_index + 1);
            if (nextIndex < 0)
            {
                return;
            }

            Instruction next = _program.Instructions[nextIndex];
            if (next.Waypoint == null ||
                (next.Type == InstructionType.MoveC && !next.Waypoint.ViaPose.HasValue))
            {
                return;
            }

            double speedScale = _options.ClampSpeedScale(next.Waypoint.SpeedScale);
            PlanCacheKey key = CreateCacheKey(next, _currentEndpointJoints, speedScale);
            if (_planCache.TryGetValue(key, out ITrajectory cached))
            {
                _prefetchedTrajectory = cached;
                _prefetchKey = key;
                _prefetchInstructionIndex = nextIndex;
                return;
            }

            IPlanJob job = CreatePlanJob(next, _currentEndpointJoints, speedScale, out key);
            if (job == null)
            {
                return;
            }

            if (job.IsComplete)
            {
                Result<ITrajectory> result = job.Result;
                if (result.IsSuccess)
                {
                    _prefetchedTrajectory = result.Value;
                    _prefetchKey = key;
                    _prefetchInstructionIndex = nextIndex;
                    StoreTrajectory(key, result.Value);
                }
                return;
            }

            _prefetchJob = job;
            _prefetchKey = key;
            _prefetchInstructionIndex = nextIndex;
        }

        private int FindNextMotionIndex(int fromIndex)
        {
            if (_program == null)
            {
                return -1;
            }
            for (int index = fromIndex; index < _program.Instructions.Count; index++)
            {
                if (IsMotion(_program.Instructions[index].Type))
                {
                    return index;
                }
            }
            return -1;
        }

        private void CacheEndpoint(ITrajectory trajectory)
        {
            trajectory.EvaluateJoints(
                trajectory.Duration, out _currentEndpointJoints, out _, out _);
        }

        private void StoreTrajectory(PlanCacheKey key, ITrajectory trajectory)
        {
            if (_planCache.ContainsKey(key))
            {
                return;
            }

            int capacity = Math.Max(1, _options.PlanCacheCapacity);
            while (_planCache.Count >= capacity && _planCacheOrder.Count > 0)
            {
                PlanCacheKey evictedKey = _planCacheOrder.Dequeue();
                if (_planCache.TryGetValue(evictedKey, out ITrajectory evicted))
                {
                    _planCache.Remove(evictedKey);
                    _planner.Release(evicted);
                }
            }

            _planCache[key] = trajectory;
            _planCacheOrder.Enqueue(key);
        }

        private void ClearPlanCache()
        {
            foreach (KeyValuePair<PlanCacheKey, ITrajectory> entry in _planCache)
            {
                _planner.Release(entry.Value);
            }
            _planCache.Clear();
            _planCacheOrder.Clear();
        }

        private void CancelPlanning()
        {
            if (_activeJob != null)
            {
                _activeJob.Cancel();
                _activeJob = null;
            }
            if (_prefetchJob != null)
            {
                _prefetchJob.Cancel();
                _prefetchJob = null;
            }
            _prefetchedTrajectory = null;
            _prefetchInstructionIndex = -1;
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
                CancelPlanning();
                _index = 0;
                _currentInstruction = null;
                _trajectory = null;
                _waitRemaining = 0d;
                SetState(PlaybackState.Idle);
                _events?.Publish(new ProgramFinishedEvent(_robotId, _program.ProgramId));
                return false;
            }

            CancelPlanning();
            _index = 0;
            _currentInstruction = null;
            _trajectory = null;
            _waitRemaining = 0d;
            _elapsed = 0d;
            return true;
        }

        private void Fault(SafetyViolation violation, string message)
        {
            CancelPlanning();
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

        private static bool IsMotion(InstructionType type) =>
            type == InstructionType.MoveJ || type == InstructionType.MoveL || type == InstructionType.MoveC;

        private static bool IsCartesian(InstructionType type) =>
            type == InstructionType.MoveL || type == InstructionType.MoveC;

        private readonly struct PlanCacheKey : IEquatable<PlanCacheKey>
        {
            private readonly InstructionType _type;
            private readonly JointVector _start;
            private readonly JointVector _targetJoints;
            private readonly CorePose _targetPose;
            private readonly bool _hasVia;
            private readonly CorePose _viaPose;
            private readonly double _speedScale;
            private readonly VelocityProfileKind _profile;

            internal PlanCacheKey(
                InstructionType type,
                JointVector start,
                JointVector targetJoints,
                CorePose targetPose,
                bool hasVia,
                CorePose viaPose,
                double speedScale,
                VelocityProfileKind profile)
            {
                _type = type;
                _start = start;
                _targetJoints = targetJoints;
                _targetPose = targetPose;
                _hasVia = hasVia;
                _viaPose = viaPose;
                _speedScale = speedScale;
                _profile = profile;
            }

            public bool Equals(PlanCacheKey other) =>
                _type == other._type &&
                _start.Equals(other._start) &&
                _targetJoints.Equals(other._targetJoints) &&
                _targetPose.Equals(other._targetPose) &&
                _hasVia == other._hasVia &&
                _viaPose.Equals(other._viaPose) &&
                _speedScale.Equals(other._speedScale) &&
                _profile == other._profile;

            public override bool Equals(object obj) => obj is PlanCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 31 + (int)_type;
                    hash = hash * 31 + _start.GetHashCode();
                    hash = hash * 31 + _targetJoints.GetHashCode();
                    hash = hash * 31 + _targetPose.GetHashCode();
                    hash = hash * 31 + (_hasVia ? 1 : 0);
                    hash = hash * 31 + _viaPose.GetHashCode();
                    hash = hash * 31 + BitConverter.DoubleToInt64Bits(_speedScale).GetHashCode();
                    hash = hash * 31 + (int)_profile;
                    return hash;
                }
            }
        }
    }
}
