using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Motion.Abstractions;

namespace RoboSim.Robot.Teaching.Abstractions
{
    /// <summary>Jog mode. Joint mode moves one axis; Cartesian mode moves the TCP.</summary>
    public enum JogMode
    {
        /// <summary>Joint-space jog: axis 0..5 selects J1..J6.</summary>
        Joint = 0,
        /// <summary>Cartesian jog: axis 0..5 selects X, Y, Z, RX, RY, RZ.</summary>
        Cartesian = 1
    }

    /// <summary>Reference frame for Cartesian jog.</summary>
    public enum JogFrame
    {
        /// <summary>World/base frame.</summary>
        World = 0,
        /// <summary>Tool frame at the TCP.</summary>
        Tool = 1
    }

    /// <summary>Handling policy when Cartesian motion approaches a kinematic singularity.</summary>
    public enum SingularityMode
    {
        /// <summary>Abort playback immediately when the target is singular.</summary>
        Fault = 0,
        /// <summary>Slow down proportionally inside the warning band; only fault when no progress is possible.</summary>
        SlowDown = 1
    }

    /// <summary>Program playback state (M06 §4.6).</summary>
    public enum PlaybackState
    {
        /// <summary>No program loaded or playback stopped.</summary>
        Idle = 0,
        /// <summary>Program loaded and ready to play.</summary>
        Ready = 1,
        /// <summary>Playback advancing.</summary>
        Playing = 2,
        /// <summary>Playback paused; trajectory is retained.</summary>
        Paused = 3,
        /// <summary>Playback aborted by a safety violation or planning failure.</summary>
        Faulted = 4
    }

    /// <summary>Reason a safety check failed.</summary>
    public enum SafetyViolation
    {
        /// <summary>No violation.</summary>
        None = 0,
        /// <summary>Target exceeds a joint limit.</summary>
        JointLimit = 1,
        /// <summary>Target implies a joint velocity or acceleration above the model limit.</summary>
        Overspeed = 2,
        /// <summary>Target pose collides with a scene object.</summary>
        Collision = 3,
        /// <summary>Cartesian motion crosses a kinematic singularity.</summary>
        Singularity = 4
    }

    /// <summary>Program instruction type.</summary>
    public enum InstructionType
    {
        /// <summary>Joint-space point-to-point move.</summary>
        MoveJ = 0,
        /// <summary>Cartesian straight-line move.</summary>
        MoveL = 1,
        /// <summary>Cartesian circular move through a via pose.</summary>
        MoveC = 2,
        /// <summary>Wait for a fixed duration.</summary>
        Wait = 3,
        /// <summary>Set a digital output channel.</summary>
        SetOutput = 4,
        /// <summary>Reserved sub-program call.</summary>
        Call = 5
    }

    /// <summary>Result of a safety guard check.</summary>
    public readonly struct SafetyCheckResult
    {
        /// <summary>True when the target may be applied.</summary>
        public readonly bool IsSafe;
        /// <summary>Violation kind; <see cref="SafetyViolation.None"/> when safe.</summary>
        public readonly SafetyViolation Violation;
        /// <summary>Developer-facing detail.</summary>
        public readonly string Message;
        /// <summary>Recommended speed scale in (0, 1]; below 1 in a singularity warning band.</summary>
        public readonly double SpeedScale;

        private SafetyCheckResult(bool isSafe, SafetyViolation violation, string message, double speedScale)
        {
            IsSafe = isSafe;
            Violation = violation;
            Message = message ?? string.Empty;
            SpeedScale = speedScale;
        }

        /// <summary>Creates a safe result at full speed.</summary>
        public static SafetyCheckResult Ok() => Ok(1d);

        /// <summary>Creates a safe result with a recommended speed scale in (0, 1].</summary>
        public static SafetyCheckResult Ok(double speedScale) =>
            new SafetyCheckResult(true, SafetyViolation.None, string.Empty, speedScale);

        /// <summary>Creates a failing result.</summary>
        public static SafetyCheckResult Fail(SafetyViolation violation, string message) =>
            new SafetyCheckResult(false, violation, message, 1d);
    }

    /// <summary>
    /// Teaching tuning values. These are motion limits for the teaching layer, not machine
    /// parameters; machine limits always come from <c>IRobotModel</c>.
    /// </summary>
    public sealed class TeachingOptions
    {
        /// <summary>Default jog speed scale (M06 §4.3).</summary>
        public double DefaultSpeedScale { get; set; } = 0.10d;

        /// <summary>Minimum accepted speed scale.</summary>
        public double MinimumSpeedScale { get; set; } = 0.01d;

        /// <summary>Maximum accepted speed scale.</summary>
        public double MaximumSpeedScale { get; set; } = 1.0d;

        /// <summary>Cartesian jog translation speed at 100% (m/s); M06 §4.2.</summary>
        public double JogLinearVelocity { get; set; } = 0.05d;

        /// <summary>Cartesian jog rotation speed at 100% (rad/s); M06 §4.2 (30 deg/s).</summary>
        public double JogAngularVelocity { get; set; } = Math.PI / 6d;

        /// <summary>Maximum Cartesian program velocity at 100% speed scale (m/s).</summary>
        public double CartesianMaxVelocity { get; set; } = 0.25d;

        /// <summary>Maximum Cartesian program acceleration (m/s^2).</summary>
        public double CartesianMaxAcceleration { get; set; } = 1.0d;

        /// <summary>Maximum Cartesian program jerk (m/s^3).</summary>
        public double CartesianMaxJerk { get; set; } = 10.0d;

        /// <summary>Maximum Cartesian angular velocity at 100% speed scale (rad/s).</summary>
        public double CartesianMaxAngularVelocity { get; set; } = 1.0d;

        /// <summary>Maximum Cartesian angular acceleration (rad/s^2).</summary>
        public double CartesianMaxAngularAcceleration { get; set; } = 2.0d;

        /// <summary>Maximum Cartesian angular jerk (rad/s^3).</summary>
        public double CartesianMaxAngularJerk { get; set; } = 20.0d;

        /// <summary>Velocity profile used for program playback.</summary>
        public VelocityProfileKind VelocityProfile { get; set; } = VelocityProfileKind.SCurve;

        /// <summary>Upper bound on instructions consumed in one fixed step (protects against zero-length chain).</summary>
        public int MaxInstructionsPerStep { get; set; } = 64;

        /// <summary>Singularity handling policy for Cartesian motion (P-20 / #115).</summary>
        public SingularityMode SingularityMode { get; set; } = SingularityMode.SlowDown;

        /// <summary>Lowest speed scale applied in the singularity slow-down band (positive).</summary>
        public double SingularityMinimumSpeedScale { get; set; } = 0.05d;

        /// <summary>Planning work budget per fixed step (IK evaluations / refinement edges, P-13 / #108).</summary>
        public int PlanIkBudgetPerStep { get; set; } = 8;

        /// <summary>Maximum number of cached planned trajectories per player (FIFO eviction).</summary>
        public int PlanCacheCapacity { get; set; } = 32;

        /// <summary>
        /// Jog watchdog lease in fixed steps (P-12). 240 steps = 1 s at 1/240 s. Safety policy
        /// default, not a physical robot parameter (AR-10); not configurable from robot JSON.
        /// </summary>
        public int JogWatchdogSteps { get; set; } = SimConstants.StepsPerSecond;

        /// <summary>Returns the speed scale clamped to the configured range.</summary>
        public double ClampSpeedScale(double speedScale)
        {
            if (double.IsNaN(speedScale) || double.IsInfinity(speedScale))
            {
                return DefaultSpeedScale;
            }
            if (speedScale < MinimumSpeedScale) return MinimumSpeedScale;
            if (speedScale > MaximumSpeedScale) return MaximumSpeedScale;
            return speedScale;
        }

        /// <summary>Builds the Cartesian limits used by program playback.</summary>
        public MotionLimits CreateCartesianLimits(double speedScale)
        {
            double scale = ClampSpeedScale(speedScale);
            return new MotionLimits(
                CartesianMaxVelocity * scale,
                CartesianMaxAcceleration,
                CartesianMaxJerk,
                CartesianMaxAngularVelocity * scale,
                CartesianMaxAngularAcceleration,
                CartesianMaxAngularJerk);
        }
    }

    /// <summary>One taught pose. Joint angles are the primary data; TCP pose is redundant.</summary>
    public sealed class Waypoint
    {
        /// <summary>Constructs a waypoint.</summary>
        /// <param name="id">Stable unique id.</param>
        /// <param name="name">Display name.</param>
        /// <param name="joints">Joint angles in radians.</param>
        /// <param name="tcpPose">Recorded TCP pose.</param>
        /// <param name="hasTcpPose">True when <paramref name="tcpPose"/> is valid.</param>
        public Waypoint(string id, string name, JointVector joints, Pose tcpPose, bool hasTcpPose)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Name = name ?? string.Empty;
            Joints = joints;
            TcpPose = tcpPose;
            HasTcpPose = hasTcpPose;
        }

        /// <summary>Stable unique id.</summary>
        public string Id { get; }

        /// <summary>Display name; may be duplicated across waypoints.</summary>
        public string Name { get; set; }

        /// <summary>Joint angles at the taught pose (rad).</summary>
        public JointVector Joints { get; }

        /// <summary>Redundant TCP pose (m, rad).</summary>
        public Pose TcpPose { get; }

        /// <summary>True when <see cref="TcpPose"/> was recorded.</summary>
        public bool HasTcpPose { get; }

        /// <summary>Optional arc via pose used by <see cref="InstructionType.MoveC"/>.</summary>
        public Pose? ViaPose { get; set; }

        /// <summary>Motion speed scale in (0, 1].</summary>
        public double SpeedScale { get; set; } = 1.0d;

        /// <summary>Blend radius in meters; reserved for a future blend implementation.</summary>
        public double BlendRadius { get; set; }
    }

    /// <summary>One program instruction.</summary>
    public sealed class Instruction
    {
        private Instruction(InstructionType type)
        {
            Type = type;
        }

        /// <summary>Instruction type.</summary>
        public InstructionType Type { get; }

        /// <summary>Target waypoint for MoveJ/MoveL/MoveC.</summary>
        public Waypoint Waypoint { get; private set; }

        /// <summary>Wait duration in seconds.</summary>
        public double Duration { get; private set; }

        /// <summary>Digital output channel.</summary>
        public int Channel { get; private set; }

        /// <summary>Digital output value.</summary>
        public bool Value { get; private set; }

        /// <summary>Optional comment.</summary>
        public string Comment { get; set; }

        /// <summary>Creates a MoveJ instruction.</summary>
        public static Instruction MoveJ(Waypoint waypoint) =>
            new Instruction(InstructionType.MoveJ) { Waypoint = Require(waypoint) };

        /// <summary>Creates a MoveL instruction.</summary>
        public static Instruction MoveL(Waypoint waypoint) =>
            new Instruction(InstructionType.MoveL) { Waypoint = Require(waypoint) };

        /// <summary>Creates a MoveC instruction.</summary>
        public static Instruction MoveC(Waypoint waypoint) =>
            new Instruction(InstructionType.MoveC) { Waypoint = Require(waypoint) };

        /// <summary>Creates a Wait instruction.</summary>
        public static Instruction Wait(double durationSeconds)
        {
            if (durationSeconds < 0d || double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            }
            return new Instruction(InstructionType.Wait) { Duration = durationSeconds };
        }

        /// <summary>Creates a SetOutput instruction.</summary>
        public static Instruction SetOutput(int channel, bool value) =>
            new Instruction(InstructionType.SetOutput) { Channel = channel, Value = value };

        /// <summary>Creates a reserved Call instruction.</summary>
        public static Instruction Call(string comment) =>
            new Instruction(InstructionType.Call) { Comment = comment };

        /// <summary>True when the instruction runs a trajectory.</summary>
        public bool IsMotion => Type == InstructionType.MoveJ || Type == InstructionType.MoveL ||
                                Type == InstructionType.MoveC;

        private static Waypoint Require(Waypoint waypoint) =>
            waypoint ?? throw new ArgumentNullException(nameof(waypoint));
    }

    /// <summary>Ordered program with metadata (M06 §4.8).</summary>
    public sealed class RobotProgram
    {
        private readonly List<Instruction> _instructions;

        /// <summary>Constructs a program.</summary>
        public RobotProgram(
            string programId,
            string name,
            string modelId,
            JointVector initialJoints,
            int loopCount,
            IEnumerable<Instruction> instructions = null)
        {
            ProgramId = programId ?? string.Empty;
            Name = name ?? string.Empty;
            ModelId = modelId ?? string.Empty;
            InitialJoints = initialJoints;
            LoopCount = loopCount < 0 ? 0 : loopCount;
            _instructions = instructions == null ? new List<Instruction>() : new List<Instruction>(instructions);
            CreatedAt = DateTimeOffset.UtcNow;
        }

        /// <summary>Schema version written by the serializer.</summary>
        public string SchemaVersion => "1.0";

        /// <summary>Stable program id.</summary>
        public string ProgramId { get; set; }

        /// <summary>Display name.</summary>
        public string Name { get; set; }

        /// <summary>Bound robot model id.</summary>
        public string ModelId { get; set; }

        /// <summary>Creation timestamp.</summary>
        public DateTimeOffset CreatedAt { get; set; }

        /// <summary>Repeat count; 0 means infinite.</summary>
        public int LoopCount { get; set; }

        /// <summary>Initial joint angles used by Stop/Reset (rad).</summary>
        public JointVector InitialJoints { get; set; }

        /// <summary>Ordered instructions.</summary>
        public IReadOnlyList<Instruction> Instructions => _instructions;

        /// <summary>Appends an instruction.</summary>
        public void Add(Instruction instruction) =>
            _instructions.Add(instruction ?? throw new ArgumentNullException(nameof(instruction)));

        /// <summary>Inserts an instruction at an index.</summary>
        public void Insert(int index, Instruction instruction) =>
            _instructions.Insert(index, instruction ?? throw new ArgumentNullException(nameof(instruction)));

        /// <summary>Removes an instruction at an index.</summary>
        public bool RemoveAt(int index)
        {
            if (index < 0 || index >= _instructions.Count) return false;
            _instructions.RemoveAt(index);
            return true;
        }
    }

    /// <summary>Joint-state sink used by jog and playback; implemented by the robot instance.</summary>
    public interface IJointMotionSink
    {
        /// <summary>Current joint angles (rad).</summary>
        JointVector Joints { get; }

        /// <summary>Applies a joint state to the instance.</summary>
        /// <param name="joints">Joint angles (rad).</param>
        /// <param name="velocities">Joint velocities (rad/s).</param>
        /// <param name="accelerations">Joint accelerations (rad/s^2).</param>
        void ApplyJointState(JointVector joints, JointVector velocities, JointVector accelerations);
    }

    /// <summary>Joint/Cartesian jog controller (FR-M6-01..03).</summary>
    public interface IJogController
    {
        /// <summary>Begins jogging.</summary>
        /// <param name="mode">Joint or Cartesian.</param>
        /// <param name="axis">Joint mode 0..5; Cartesian 0..5 = X,Y,Z,RX,RY,RZ.</param>
        /// <param name="direction">+1 or -1.</param>
        /// <param name="speedScale">Speed scale in (0, 1].</param>
        void Begin(JogMode mode, int axis, int direction, double speedScale);

        /// <summary>Advances jog by one fixed step.</summary>
        void Update(double deltaTime);

        /// <summary>Releases the jog key; the controller ramps down before becoming inactive.</summary>
        void End();

        /// <summary>True while jogging or ramping down.</summary>
        bool IsActive { get; }

        /// <summary>Speed scale in (0, 1].</summary>
        double SpeedScale { get; set; }

        /// <summary>Reference frame for Cartesian jog.</summary>
        JogFrame ReferenceFrame { get; set; }
    }

    /// <summary>Program playback controller (FR-M6-06/07).</summary>
    public interface IProgramPlayer
    {
        /// <summary>Loads a program and enters <see cref="PlaybackState.Ready"/>.</summary>
        Result<bool> Load(RobotProgram program);

        /// <summary>Starts or resumes playback.</summary>
        Result<bool> Play();

        /// <summary>Pauses playback; the current trajectory is retained.</summary>
        void Pause();

        /// <summary>Resumes playback from the paused point.</summary>
        void Resume();

        /// <summary>Stops playback.</summary>
        /// <param name="keepPose">True keeps the current pose; false restores the program initial pose.</param>
        void Stop(bool keepPose = false);

        /// <summary>Plays the current instruction, then pauses (instruction-level single step).</summary>
        Result<bool> StepInstruction();

        /// <summary>Clears state and restores the initial pose.</summary>
        void Reset();

        /// <summary>Current state.</summary>
        PlaybackState State { get; }

        /// <summary>Index of the instruction being executed, or the next one when between instructions.</summary>
        int CurrentInstructionIndex { get; }

        /// <summary>Number of fixed steps spent waiting for a sliced planning job (P-13 / #108).</summary>
        long PlanningWaitSteps { get; }

        /// <summary>Simulation seconds spent waiting for a sliced planning job (P-13 / #108).</summary>
        double PlanningWaitSeconds { get; }

        /// <summary>Raised whenever <see cref="State"/> changes.</summary>
        event Action<PlaybackState> StateChanged;
    }

    /// <summary>Per-step safety validation (FR-M6-09).</summary>
    public interface ISafetyGuard
    {
        /// <summary>Checks a candidate joint state.</summary>
        /// <param name="target">Candidate joint angles (rad).</param>
        /// <param name="current">Current joint angles (rad).</param>
        /// <param name="deltaTime">Fixed step duration (s).</param>
        SafetyCheckResult Check(JointVector target, JointVector current, double deltaTime);

        /// <summary>Checks a candidate joint state with an optional Cartesian singularity gate.</summary>
        /// <param name="target">Candidate joint angles (rad).</param>
        /// <param name="current">Current joint angles (rad).</param>
        /// <param name="deltaTime">Fixed step duration (s).</param>
        /// <param name="cartesianMotion">True when the motion is Cartesian (MoveL/MoveC/Cartesian jog).</param>
        SafetyCheckResult Check(JointVector target, JointVector current, double deltaTime, bool cartesianMotion);

        /// <summary>
        /// Analytic check using the trajectory's exact joint rates and the actual advance
        /// duration of the step (P-20 / #115).
        /// </summary>
        /// <param name="target">Candidate joint angles (rad).</param>
        /// <param name="velocity">Analytic joint velocities (rad/s).</param>
        /// <param name="acceleration">Analytic joint accelerations (rad/s^2).</param>
        /// <param name="actualStepTime">Actual time advanced in this fixed step (s).</param>
        /// <param name="cartesianMotion">True when the motion is Cartesian (MoveL/MoveC).</param>
        SafetyCheckResult Check(
            JointVector target,
            JointVector velocity,
            JointVector acceleration,
            double actualStepTime,
            bool cartesianMotion);

        /// <summary>Clears the previous velocity used by the acceleration check.</summary>
        void ResetRates();
    }

    /// <summary>Waypoint list editing operations (FR-M6-04/05).</summary>
    public interface IWaypointStore
    {
        /// <summary>Current waypoints in program order.</summary>
        IReadOnlyList<Waypoint> Waypoints { get; }

        /// <summary>Records the current pose as a new waypoint.</summary>
        Result<Waypoint> Record(string name);

        /// <summary>Updates the editable metadata of a waypoint.</summary>
        Result<bool> Update(Waypoint waypoint);

        /// <summary>Removes a waypoint by id.</summary>
        Result<bool> Remove(string waypointId);

        /// <summary>Moves a waypoint to a new index.</summary>
        Result<bool> Move(string waypointId, int newIndex);
    }

    /// <summary>Program file persistence (FR-M6-08).</summary>
    public interface IProgramSerializer
    {
        /// <summary>Loads a .roboprogram file.</summary>
        Result<RobotProgram> Load(string path);

        /// <summary>Saves a .roboprogram file.</summary>
        Result<bool> Save(RobotProgram program, string path);
    }

    /// <summary>Published when a SetOutput instruction executes.</summary>
    public readonly struct OutputChangedEvent
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>Digital output channel.</summary>
        public readonly int Channel;
        /// <summary>New value.</summary>
        public readonly bool Value;

        /// <summary>Constructs the event.</summary>
        public OutputChangedEvent(int robotId, int channel, bool value)
        {
            RobotId = robotId;
            Channel = channel;
            Value = value;
        }
    }

    /// <summary>Published when a waypoint is recorded.</summary>
    public readonly struct WaypointRecordedEvent
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>Waypoint id.</summary>
        public readonly string WaypointId;
        /// <summary>Display name.</summary>
        public readonly string Name;

        /// <summary>Constructs the event.</summary>
        public WaypointRecordedEvent(int robotId, string waypointId, string name)
        {
            RobotId = robotId;
            WaypointId = waypointId;
            Name = name;
        }
    }

    /// <summary>Published when a safety check aborts playback.</summary>
    public readonly struct SafetyViolationEvent
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>Violation kind.</summary>
        public readonly SafetyViolation Violation;
        /// <summary>Detail message.</summary>
        public readonly string Message;

        /// <summary>Constructs the event.</summary>
        public SafetyViolationEvent(int robotId, SafetyViolation violation, string message)
        {
            RobotId = robotId;
            Violation = violation;
            Message = message ?? string.Empty;
        }
    }

    /// <summary>Published when playback state changes.</summary>
    public readonly struct PlaybackStateChangedEvent
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>New state.</summary>
        public readonly PlaybackState State;
        /// <summary>Current instruction index.</summary>
        public readonly int InstructionIndex;

        /// <summary>Constructs the event.</summary>
        public PlaybackStateChangedEvent(int robotId, PlaybackState state, int instructionIndex)
        {
            RobotId = robotId;
            State = state;
            InstructionIndex = instructionIndex;
        }
    }

    /// <summary>Published when a program finishes all configured loops.</summary>
    public readonly struct ProgramFinishedEvent
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>Program id.</summary>
        public readonly string ProgramId;

        /// <summary>Constructs the event.</summary>
        public ProgramFinishedEvent(int robotId, string programId)
        {
            RobotId = robotId;
            ProgramId = programId ?? string.Empty;
        }
    }

    /// <summary>Published when one program loop completes.</summary>
    public readonly struct ProgramLoopCompletedEvent
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>Zero-based completed loop index.</summary>
        public readonly int LoopIndex;

        /// <summary>Constructs the event.</summary>
        public ProgramLoopCompletedEvent(int robotId, int loopIndex)
        {
            RobotId = robotId;
            LoopIndex = loopIndex;
        }
    }
}
