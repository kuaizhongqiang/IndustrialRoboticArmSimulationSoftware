using System;
using RoboSim.Core.Events;
using RoboSim.Telemetry.Abstractions;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Bootstrap
{
    /// <summary>Composition root. Wires implementations without containing business logic.</summary>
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

        private readonly TelemetryStepSink _stepSink;

        /// <summary>Telemetry sub-step sink wired to the clock callback.</summary>
        public TelemetryStepSink StepSink => _stepSink;

        /// <summary>Constructs the host by dependency injection.</summary>
        public SimulationHost(
            ISimulationClock clock,
            IRobotInstanceRegistry registry,
            ICollisionWorld collisionWorld,
            ITelemetryRecorder recorder,
            ILiveTelemetry liveTelemetry,
            ISimulationEventBus eventBus,
            ISimulationCommandQueue commandQueue)
        {
            Clock = clock ?? throw new ArgumentNullException(nameof(clock));
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            CollisionWorld = collisionWorld ?? throw new ArgumentNullException(nameof(collisionWorld));
            Recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
            LiveTelemetry = liveTelemetry ?? throw new ArgumentNullException(nameof(liveTelemetry));
            EventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
            CommandQueue = commandQueue ?? throw new ArgumentNullException(nameof(commandQueue));
            _stepSink = new TelemetryStepSink(clock, registry, recorder, liveTelemetry);
        }

        /// <summary>Installs the telemetry callback on the clock. Call once after construction.</summary>
        public void InitializeStepHooks() => _stepSink.Initialize();
    }
}
