using System;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core.Events;
using RoboSim.Telemetry.Abstractions;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Composition root of the runtime. It owns no business logic: it wires the clock, the
    /// scheduler, telemetry and the instance registry, exposes <see cref="Tick"/> for the scene
    /// driver, and forwards the running state to the clock.
    /// </summary>
    public sealed class SimulationHost
    {
        /// <summary>Simulation clock.</summary>
        public ISimulationClock Clock { get; }
        /// <summary>Robot instance registry.</summary>
        public IRobotInstanceRegistry Registry { get; }
        /// <summary>Collision world.</summary>
        public ICollisionWorld CollisionWorld { get; }
        /// <summary>Telemetry recorder.</summary>
        public ITelemetryRecorder Recorder { get; }
        /// <summary>Live telemetry channel.</summary>
        public ILiveTelemetry LiveTelemetry { get; }
        /// <summary>Simulation event bus.</summary>
        public ISimulationEventBus EventBus { get; }
        /// <summary>Command queue.</summary>
        public ISimulationCommandQueue CommandQueue { get; }
        /// <summary>Per-step scheduler (motion → collision → dynamics).</summary>
        public SimulationScheduler Scheduler { get; }
        /// <summary>Step and frame timing monitor (M09 §8).</summary>
        public FrameProfiler Profiler { get; }

        private readonly TelemetryStepSink _stepSink;

        /// <summary>Telemetry sub-step sink wired to the clock callback.</summary>
        public TelemetryStepSink StepSink => _stepSink;

        /// <summary>Constructs the host by dependency injection.</summary>
        /// <param name="clock">Authoritative fixed-step clock.</param>
        /// <param name="registry">Instance registry.</param>
        /// <param name="collisionWorld">Collision world shared with the instances.</param>
        /// <param name="recorder">Telemetry recording channel.</param>
        /// <param name="liveTelemetry">Live telemetry channel.</param>
        /// <param name="eventBus">Strongly typed event bus.</param>
        /// <param name="commandQueue">Deferred command queue.</param>
        /// <param name="log">Optional log sink used by the profiler's overload warnings.</param>
        /// <param name="cycleTimingProvider">Optional scenario hook supplying (cycleTime, cycleId) (P-09).</param>
        public SimulationHost(
            ISimulationClock clock,
            IRobotInstanceRegistry registry,
            ICollisionWorld collisionWorld,
            ITelemetryRecorder recorder,
            ILiveTelemetry liveTelemetry,
            ISimulationEventBus eventBus,
            ISimulationCommandQueue commandQueue,
            ILogSink log = null,
            System.Func<int, (double cycleTime, int cycleId)> cycleTimingProvider = null)
        {
            Clock = clock ?? throw new ArgumentNullException(nameof(clock));
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            CollisionWorld = collisionWorld ?? throw new ArgumentNullException(nameof(collisionWorld));
            Recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
            LiveTelemetry = liveTelemetry ?? throw new ArgumentNullException(nameof(liveTelemetry));
            EventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
            CommandQueue = commandQueue ?? throw new ArgumentNullException(nameof(commandQueue));

            Profiler = new FrameProfiler(log);
            Scheduler = new SimulationScheduler(Registry, Profiler, clock, log);
            _stepSink = new TelemetryStepSink(
                clock, registry, recorder, liveTelemetry, log, null, cycleTimingProvider);

            // The scheduler must be the first listener so samples observe the post-dynamics state.
            Clock.AddStepListener(Scheduler.OnStep);
        }

        /// <summary>Installs the telemetry callback on the clock. Call once after construction.</summary>
        public void InitializeStepHooks() => _stepSink.Initialize();

        /// <summary>Attaches the scenario advanced by the scheduler.</summary>
        /// <param name="scenario">Scenario to advance; null detaches.</param>
        /// <param name="robotId">Robot id owned by the scenario.</param>
        public void SetScenario(IScenario scenario, int robotId) => Scheduler.SetScenario(scenario, robotId);

        /// <summary>
        /// Advances the simulation by real elapsed time; the clock converts it into whole fixed
        /// steps (AR-01/AR-03). The scene driver calls this from its Update.
        /// </summary>
        /// <param name="realDeltaTime">Real seconds elapsed since the previous frame.</param>
        public void Tick(double realDeltaTime)
        {
            long startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            Clock.Tick(realDeltaTime);
            // Paused/Stopped frames produce no step, so the step-boundary hook would never drain
            // the command queue; drain it here so sim.resume / sim.step / telemetry.export work.
            if (Clock.State != SimulationState.Running)
            {
                Scheduler.ProcessPendingCommands();
            }
            Profiler.RecordFrame(
                (System.Diagnostics.Stopwatch.GetTimestamp() - startTimestamp)
                * 1000d / System.Diagnostics.Stopwatch.Frequency);
        }
    }
}
