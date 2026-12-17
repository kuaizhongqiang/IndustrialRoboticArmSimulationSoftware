using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// App-layer adapter that bridges the clock's per-sub-step callback to the telemetry channels.
    /// It contains no business logic and never alters the AR-09 phase order: the callback is
    /// registered once and runs at the end of each fixed step.
    /// </summary>
    public sealed class TelemetryStepSink
    {
        private readonly ISimulationClock _clock;
        private readonly IRobotInstanceRegistry _registry;
        private readonly ITelemetryRecorder _recorder;
        private readonly LiveTelemetry _live;
        private readonly ILogSink _log;
        private readonly Func<int, (double cycleTime, int cycleId)> _cycleTimingProvider;
        private readonly int _sampleEveryNSteps;

        // Bridge state.snapshot is published at 20 Hz; the live channel follows the same cadence
        // instead of copying a sample every 1/240 s step (P-15 / #110). The first step always
        // publishes so single-step/initial snapshots stay observable.
        private const int LiveUpdateEveryNSteps = SimConstants.StepsPerSecond / 20;

        private long _stepCounter;
        private bool _wasRecording;
        private bool _initialized;
        private bool _hasLiveSample;

        /// <summary>
        /// Constructs the sink. The clock callback is not installed until <see cref="Initialize"/> is called.
        /// </summary>
        /// <param name="clock">Fixed-step clock that owns the step callback.</param>
        /// <param name="registry">Source of instances ordered by ascending robotId.</param>
        /// <param name="recorder">Recording channel; only used when it is currently recording.</param>
        /// <param name="liveTelemetry">Live channel; must be a <see cref="LiveTelemetry"/> so it can be updated.</param>
        /// <param name="log">Optional sink used to report that cycle timing is not wired yet.</param>
        /// <param name="options">Sampling options; defaults to <see cref="TelemetryOptions"/> defaults.</param>
        /// <param name="cycleTimingProvider">
        /// Optional M7 ScenarioMetrics hook supplying (cycleTime, cycleId) per robot.
        /// When omitted, CycleTime/CycleId are zero and no value is fabricated.
        /// </param>
        public TelemetryStepSink(
            ISimulationClock clock,
            IRobotInstanceRegistry registry,
            ITelemetryRecorder recorder,
            ILiveTelemetry liveTelemetry,
            ILogSink log = null,
            TelemetryOptions options = null,
            Func<int, (double cycleTime, int cycleId)> cycleTimingProvider = null)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
            _live = liveTelemetry as LiveTelemetry
                ?? throw new ArgumentException(
                    "TelemetryStepSink requires a LiveTelemetry instance that exposes Update(int, in TelemetrySample).",
                    nameof(liveTelemetry));
            _log = log;
            _cycleTimingProvider = cycleTimingProvider;

            TelemetryOptions effective = options ?? new TelemetryOptions();
            if (effective.SampleEveryNSteps <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options), "SampleEveryNSteps must be positive.");
            }
            _sampleEveryNSteps = effective.SampleEveryNSteps;
        }

        /// <summary>
        /// Appends the telemetry callback to the clock's step listeners. The scheduler registers
        /// first so samples observe the state produced by motion, collision and dynamics (AR-09).
        /// </summary>
        public void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            _clock.AddStepListener(OnStep);
            if (_cycleTimingProvider == null)
            {
                _log?.Log(
                    LogSeverity.Info,
                    "M8",
                    "Telemetry cycle timing provider not supplied; CycleTime/CycleId remain zero until the M7 hook is wired.");
            }
        }

        /// <summary>
        /// Invoked once per fixed step by the clock. Iterates instances in ascending robotId order,
        /// updates the live channel at the 20 Hz bridge cadence (plus the first step), and offers a
        /// sample to the recorder every N steps while a session is active. The counter restarts
        /// whenever recording begins.
        /// </summary>
        /// <param name="fixedDeltaTime">Fixed step duration supplied by the clock (unused; time comes from the clock).</param>
        private void OnStep(double fixedDeltaTime)
        {
            bool recording = _recorder.IsRecording;
            if (recording && !_wasRecording)
            {
                _stepCounter = 0L;
            }
            _wasRecording = recording;

            // P-09: use the divisor of the active recording session so the CSV header and the
            // actual sampling can never disagree.
            int divisor = recording ? _recorder.SampleEveryNSteps : _sampleEveryNSteps;
            if (divisor <= 0)
            {
                divisor = _sampleEveryNSteps;
            }
            bool sampleThisStep = recording && (++_stepCounter % divisor) == 0;
            bool liveThisStep = !_hasLiveSample || (_clock.FrameIndex % LiveUpdateEveryNSteps) == 0;
            if (!liveThisStep && !sampleThisStep)
            {
                return;
            }

            IReadOnlyList<IRobotInstance> instances = _registry.SnapshotOrdered();
            for (int i = 0; i < instances.Count; i++)
            {
                IRobotInstance instance = instances[i];
                int robotId = instance.RobotId;
                TelemetrySample sample = Capture(instance, robotId);
                if (liveThisStep || sampleThisStep)
                {
                    _live.Update(robotId, in sample);
                }
                if (sampleThisStep)
                {
                    _recorder.Record(in sample);
                }
            }
            if (liveThisStep)
            {
                _hasLiveSample = true;
            }
        }

        private TelemetrySample Capture(IRobotInstance instance, int robotId)
        {
            (double cycleTime, int cycleId) = _cycleTimingProvider != null
                ? _cycleTimingProvider(robotId)
                : (0d, 0);

            // P-09: status flags come from real instance state, never fabricated constants.
            SampleFlags flags = SampleFlags.TorqueValid;
            if (instance.IsColliding || instance.IsSelfColliding)
            {
                flags |= SampleFlags.CollisionActive;
            }
            if (instance.IsNearSingularity)
            {
                flags |= SampleFlags.NearSingularity;
            }
            if (instance.IsOverloaded)
            {
                flags |= SampleFlags.Overload;
            }
            if (instance.IsAborted)
            {
                flags |= SampleFlags.Aborted;
            }

            return new TelemetrySample(
                _clock.SimulationTime,
                _clock.FrameIndex,
                robotId,
                ((ISimulatedBody)instance).Joints,
                instance.JointVelocities,
                instance.JointTorques,
                instance.TcpPose,
                cycleTime,
                cycleId,
                flags);
        }
    }
}
