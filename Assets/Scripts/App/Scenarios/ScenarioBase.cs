using System;
using System.Collections.Generic;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;

namespace RoboSim.App.Scenarios
{
    /// <summary>Shared lifecycle, program loading, cycle timing and metric aggregation for M07 scenarios.</summary>
    public abstract class ScenarioBase : IScenario
    {
        private readonly List<double> _cycleTimes = new List<double>();
        private readonly IProgramSerializer _serializer;
        private double _totalTime;
        private double _cycleStartTime;
        private bool _programStarted;
        private string _message = string.Empty;
        private System.IDisposable _outputSubscription;
        private bool _disposed;

        /// <summary>Constructs a scenario from configuration.</summary>
        protected ScenarioBase(ScenarioConfig config, IProgramSerializer serializer = null)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            _serializer = serializer ?? new ProgramSerializer();
        }

        /// <summary>Scenario configuration.</summary>
        protected ScenarioConfig Config { get; }

        /// <summary>Injected services; null before <see cref="Initialize"/>.</summary>
        protected IScenarioContext Context { get; private set; }

        /// <summary>Robot instance driven by this scenario; null before initialization.</summary>
        protected IRobotInstance Instance { get; private set; }

        /// <summary>Program player of <see cref="Instance"/>.</summary>
        protected IProgramPlayer Player => Instance?.ProgramPlayer;

        /// <summary>Loaded program.</summary>
        protected RobotProgram Program { get; private set; }

        /// <summary>Robot id used by the scenario.</summary>
        protected int RobotId => Config.RobotId;

        /// <summary>True when <see cref="Start"/> has played the program at least once.</summary>
        protected bool ProgramStarted => _programStarted;

        /// <summary>Accumulated scenario time in seconds.</summary>
        protected double TotalTime => _totalTime;

        /// <inheritdoc/>
        public string ScenarioId => Config.ScenarioId;

        /// <inheritdoc/>
        public string DisplayName => Config.DisplayName;

        /// <inheritdoc/>
        public ScenarioStatus Status { get; protected set; } = ScenarioStatus.Uninitialized;

        /// <summary>Last fault or validation message.</summary>
        public string Message => _message;

        /// <summary>Maximum measured path deviation (m).</summary>
        protected double PathDeviationMax { get; set; }

        /// <summary>Peak absolute J2/J3 torque (N*m).</summary>
        protected double TorquePeak { get; set; }

        /// <summary>Torque ratio at or above which a warning is raised (M07 §5.5: 80% of rated).</summary>
        public const double TorqueWarningRatio = 0.8d;

        /// <summary>Highest |torque| / <see cref="JointDescriptor.RatedTorque"/> over the six axes.</summary>
        protected double TorqueRatio { get; set; }

        /// <summary>True when some axis reached 80% of its rated torque.</summary>
        public bool TorqueWarning => TorqueRatio >= TorqueWarningRatio;

        /// <summary>True when some axis exceeded its rated torque (near limit / over limit).</summary>
        public bool TorqueOverload => TorqueRatio > 1d;

        /// <inheritdoc/>
        public ScenarioMetrics Metrics
        {
            get
            {
                double sum = 0d;
                double min = double.PositiveInfinity;
                double max = 0d;
                for (int index = 0; index < _cycleTimes.Count; index++)
                {
                    double cycle = _cycleTimes[index];
                    sum += cycle;
                    if (cycle < min) min = cycle;
                    if (cycle > max) max = cycle;
                }
                int count = _cycleTimes.Count;
                return new ScenarioMetrics(
                    count == 0 ? 0d : _cycleTimes[count - 1],
                    count == 0 ? 0d : sum / count,
                    count == 0 ? 0d : min,
                    max,
                    count,
                    PathDeviationMax,
                    TorquePeak);
            }
        }

        /// <inheritdoc/>
        public virtual void Initialize(IScenarioContext context)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            Instance = context.Registry.Get(RobotId);
            if (Instance == null)
            {
                _message = $"Robot instance {RobotId} is not registered.";
                Status = ScenarioStatus.Uninitialized;
                return;
            }

            if (Context.Events != null)
            {
                _outputSubscription = Context.Events.Subscribe<OutputChangedEvent>(OnOutputChanged);
            }
            OnInitialize();
            Status = ScenarioStatus.Ready;
        }

        /// <inheritdoc/>
        public virtual void Start()
        {
            if (Status == ScenarioStatus.Running)
            {
                return;
            }
            if (Instance == null)
            {
                Status = ScenarioStatus.Uninitialized;
                return;
            }

            if (!EnsureProgram())
            {
                Status = ScenarioStatus.Faulted;
                return;
            }

            Instance.SetJoints(Program.InitialJoints);
            Result<bool> loaded = Player.Load(Program);
            if (!loaded.IsSuccess)
            {
                Fault(loaded.Message);
                return;
            }

            OnStart();
            _totalTime = 0d;
            _cycleStartTime = 0d;
            _programStarted = false;
            Result<bool> played = Player.Play();
            if (!played.IsSuccess)
            {
                Fault(played.Message);
                return;
            }

            _programStarted = true;
            Status = ScenarioStatus.Running;
        }

        /// <inheritdoc/>
        public virtual void Stop()
        {
            if (Instance == null)
            {
                return;
            }
            Player?.Stop(true);
            if (Status == ScenarioStatus.Running)
            {
                Status = ScenarioStatus.Paused;
            }
            OnStop();
        }

        /// <inheritdoc/>
        public virtual void Advance(double deltaTime)
        {
            if (Status != ScenarioStatus.Running || Instance == null || deltaTime <= 0d)
            {
                return;
            }

            _totalTime += deltaTime;
            // P-06: robot motion is advanced once by SimulationScheduler; the scenario only
            // supervises (cycle timing, IO reactions, completion).
            OnAfterAdvance(deltaTime);

            if (Player.State == PlaybackState.Faulted)
            {
                Fault("Playback faulted.");
                return;
            }

            if (_programStarted && Player.State == PlaybackState.Idle)
            {
                CompleteScenario();
            }
        }

        /// <inheritdoc/>
        public virtual void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _outputSubscription?.Dispose();
            _outputSubscription = null;
            Player?.Stop(true);
            OnDispose();
            _disposed = true;
        }

        /// <summary>Called once when the scenario is disposed; subclasses release scene objects here.</summary>
        protected virtual void OnDispose() { }

        /// <inheritdoc/>
        public bool RunToCompletion(double deltaTime = 0d, int maxSteps = 5000000)
        {
            double step = deltaTime > 0d ? deltaTime : SimConstants.DeltaTime;
            for (int index = 0; index < maxSteps && Status == ScenarioStatus.Running; index++)
            {
                // P-06: this headless path bypasses SimulationScheduler, so it must advance the
                // owned robot itself. In the runtime path the scheduler owns motion (once/step).
                Instance?.AdvanceMotion(step);
                Advance(step);
            }
            return Status == ScenarioStatus.Completed;
        }

        /// <summary>Loads the configured program when present; subclasses may override for generated programs.</summary>
        protected virtual bool EnsureProgram()
        {
            if (Program != null)
            {
                return true;
            }
            if (string.IsNullOrEmpty(Config.ProgramPath))
            {
                Fault("Scenario has no program path.");
                return false;
            }

            Result<RobotProgram> loaded = _serializer.Load(Config.ProgramPath);
            if (!loaded.IsSuccess)
            {
                Fault($"{loaded.ErrorCode}: {loaded.Message}");
                return false;
            }
            Program = loaded.Value;
            return true;
        }

        /// <summary>Sets the loaded program when it is generated in code.</summary>
        protected void SetProgram(RobotProgram program)
        {
            Program = program ?? throw new ArgumentNullException(nameof(program));
        }

        /// <summary>Records one completed cycle measured from the previous cycle boundary.</summary>
        protected void CompleteCycle()
        {
            double cycle = _totalTime - _cycleStartTime;
            if (cycle < 0d) cycle = 0d;
            _cycleTimes.Add(cycle);
            _cycleStartTime = _totalTime;
            OnCycleCompleted(_cycleTimes.Count - 1, cycle);
        }

        /// <summary>Records one cycle with an externally measured duration.</summary>
        protected void RecordCycle(double duration)
        {
            _cycleTimes.Add(duration < 0d ? 0d : duration);
            _cycleStartTime = _totalTime;
            OnCycleCompleted(_cycleTimes.Count - 1, duration);
        }

        /// <summary>Marks the scenario faulted and stops the player in place.</summary>
        protected void Fault(string message)
        {
            _message = message ?? string.Empty;
            Player?.Stop(true);
            Status = ScenarioStatus.Faulted;
            OnFault(_message);
        }

        private void CompleteScenario()
        {
            Status = ScenarioStatus.Completed;
            OnCompleted();
        }

        /// <summary>Called during initialization after services are injected.</summary>
        protected virtual void OnInitialize() { }

        /// <summary>Called when <see cref="Start"/> begins a run.</summary>
        protected virtual void OnStart() { }

        /// <summary>Called when <see cref="Stop"/> is requested.</summary>
        protected virtual void OnStop() { }

        /// <summary>Called after each simulated step.</summary>
        protected virtual void OnAfterAdvance(double deltaTime) { }

        /// <summary>Called for every digital-output event on the bus.</summary>
        protected virtual void OnOutputChanged(OutputChangedEvent output) { }

        /// <summary>Called when one cycle finishes.</summary>
        protected virtual void OnCycleCompleted(int cycleIndex, double duration) { }

        /// <summary>Called when the scenario completes normally.</summary>
        protected virtual void OnCompleted() { }

        /// <summary>Called when the scenario faults.</summary>
        protected virtual void OnFault(string message) { }

        /// <summary>
        /// Updates the peak J2/J3 torque and the rated-torque ratio using the instance's last dynamics
        /// result. Axes without <c>rated_torque_nm</c> (AR-10: never guessed) are skipped, so the
        /// criterion stays off for them.
        /// </summary>
        protected void TrackTorque()
        {
            if (Instance == null)
            {
                return;
            }
            JointVector torques = Instance.JointTorques;
            double peak = Math.Max(Math.Abs(torques.J2), Math.Abs(torques.J3));
            if (peak > TorquePeak) TorquePeak = peak;

            IReadOnlyList<JointDescriptor> joints = Instance.Model.Joints;
            for (int index = 0; index < joints.Count && index < JointVector.Count; index++)
            {
                double? rated = joints[index].RatedTorque;
                if (!rated.HasValue || rated.Value <= 0d)
                {
                    continue;
                }
                double ratio = Math.Abs(torques[index]) / rated.Value;
                if (ratio > TorqueRatio) TorqueRatio = ratio;
            }
        }

        /// <summary>Sets a fault message without changing state; used by validation helpers.</summary>
        protected void SetMessage(string message) => _message = message ?? string.Empty;

        /// <summary>Error code used when a scenario has no object of the required kind.</summary>
        protected static string MissingObjectCode => ErrorCodes.M1ConfigInvalid;
    }
}
