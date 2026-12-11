using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core.Events;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Scenarios
{
    /// <summary>Default scenario service bundle.</summary>
    public sealed class ScenarioContext : IScenarioContext
    {
        /// <summary>Constructs a context.</summary>
        public ScenarioContext(
            IRobotInstanceRegistry registry,
            ICollisionWorld collisionWorld,
            ISceneObjectController sceneObjects,
            ITelemetryRecorder telemetry,
            ISimulationEventBus events)
        {
            Registry = registry;
            CollisionWorld = collisionWorld;
            SceneObjects = sceneObjects;
            Telemetry = telemetry;
            Events = events;
        }

        /// <inheritdoc/>
        public IRobotInstanceRegistry Registry { get; }

        /// <inheritdoc/>
        public ICollisionWorld CollisionWorld { get; }

        /// <inheritdoc/>
        public ISceneObjectController SceneObjects { get; }

        /// <inheritdoc/>
        public ITelemetryRecorder Telemetry { get; }

        /// <inheritdoc/>
        public ISimulationEventBus Events { get; }

        /// <inheritdoc/>
        public IProgramPlayer GetProgramPlayer(int robotId) => Registry?.Get(robotId)?.ProgramPlayer;
    }
}
