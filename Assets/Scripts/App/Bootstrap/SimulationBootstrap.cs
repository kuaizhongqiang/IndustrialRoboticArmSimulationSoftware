using System;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation;
using UnityEngine;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Scene entry point of the runtime (M09 §6.2): assembles <see cref="SimulationHost"/>, creates
    /// the configured robot instance, optionally loads a scenario, and drives the host from
    /// <see cref="Update"/>. The real delta time is only the render-frame interval; the clock
    /// converts it into whole 1/240 s steps, so AR-01/AR-02 still hold.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Simulation Bootstrap")]
    public sealed class SimulationBootstrap : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Model configuration path relative to the project root.")]
        private string _modelConfigPath = "Assets/Robots/IRB1200/irb1200_5_90.json";

        [SerializeField]
        [Tooltip("Robot instance id; must be positive (ERR-M9-001).")]
        private int _robotId = 1;

        [SerializeField]
        [Tooltip("Scenario id (PickAndPlace / Welding / Palletizing); empty runs the clock only.")]
        private string _scenarioId = string.Empty;

        [SerializeField]
        [Tooltip("Starts the clock on scene start.")]
        private bool _startRunning = true;

        private RobotInstanceRegistry _registry;
        private ISimulationEventBus _events;
        private RobotInstanceFactory _factory;

        /// <summary>Composition root built in Awake; null before that.</summary>
        public SimulationHost Host { get; private set; }

        /// <summary>Scenario attached to the scheduler, or null when the clock runs alone.</summary>
        public IScenario Scenario { get; private set; }

        /// <summary>Robot instance created on start, or null when loading failed.</summary>
        public IRobotInstance Robot { get; private set; }

        private void Awake()
        {
            var log = new UnityLogSink();
            _registry = new RobotInstanceRegistry();
            _events = new SimulationEventBus();
            var collision = new CollisionWorld(log: log);

            Host = new SimulationHost(
                new SimulationClock(log),
                _registry,
                collision,
                new TelemetryRecorder(log),
                new LiveTelemetry(),
                _events,
                new SimulationCommandQueue());
            Host.InitializeStepHooks();

            _factory = new RobotInstanceFactory(new RobotModelLoader(log), collision, _events, log);
        }

        private void Start()
        {
            Result<IRobotInstance> created = _factory.Create(_modelConfigPath, _robotId, null);
            if (!created.IsSuccess)
            {
                Debug.LogError("[" + created.ErrorCode + "] " + created.Message);
                enabled = false;
                return;
            }

            Robot = created.Value;
            _registry.Register(Robot);

            if (!string.IsNullOrEmpty(_scenarioId))
            {
                LoadScenario(_scenarioId);
            }

            if (_startRunning)
            {
                Host.Clock.Start();
            }
        }

        /// <summary>
        /// Loads and attaches a scenario by id. Exposed so the bridge layer can serve
        /// <c>scenario.load</c> without knowing the App composition.
        /// </summary>
        /// <param name="scenarioId">Scenario id (PickAndPlace / Welding / Palletizing).</param>
        /// <returns>The scenario, or null when loading failed.</returns>
        public IScenario LoadScenario(string scenarioId)
        {
            string path = "Assets/Scenarios/" + scenarioId + "/scenario.json";
            Result<ScenarioConfig> loaded = new ScenarioConfigLoader().Load(path);
            if (!loaded.IsSuccess)
            {
                Debug.LogError("[" + loaded.ErrorCode + "] " + loaded.Message);
                return null;
            }

            ScenarioConfig config = loaded.Value;
            var context = new ScenarioContext(
                _registry,
                Host.CollisionWorld,
                Host.CollisionWorld as ISceneObjectController,
                Host.Recorder,
                _events);

            IScenario scenario = ScenarioFactory.Create(config);
            scenario.Initialize(context);
            Scenario = scenario;
            Host.SetScenario(scenario, config.RobotId);
            return scenario;
        }

        private void Update()
        {
            Host?.Tick(Time.deltaTime);
        }

        private void OnDestroy()
        {
            Host?.Clock.Stop();
        }
    }
}
