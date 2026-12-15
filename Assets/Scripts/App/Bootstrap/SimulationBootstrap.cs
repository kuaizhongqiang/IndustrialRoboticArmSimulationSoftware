using System;
using System.Collections;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Bridge;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation;
using RoboSim.Unity;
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
        private SimulationBridgeAdapter _bridgeAdapter;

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
                new SimulationCommandQueue(),
                log,
                ProvideCycleTiming);
            Host.InitializeStepHooks();

            _factory = new RobotInstanceFactory(new RobotModelLoader(log), collision, _events, log);
        }

        private void Start()
        {
            StartCoroutine(StartAsync());
        }

        /// <summary>
        /// P-03: load configuration text through the platform-agnostic async loader (StreamingAssets
        /// in WebGL, plain files elsewhere) and feed it to the existing validated LoadFromJson path.
        /// </summary>
        private IEnumerator StartAsync()
        {
            string modelJson = null;
            yield return AsyncTextLoader.LoadTextInto(_modelConfigPath, text => modelJson = text);

            if (string.IsNullOrEmpty(modelJson))
            {
                Debug.LogError("[RoboSim] Model configuration not found: " + _modelConfigPath);
                enabled = false;
                yield break;
            }

            string resourceRoot = AsyncTextLoader.Normalize(
                System.IO.Path.GetDirectoryName(_modelConfigPath) ?? string.Empty);
            Result<IRobotInstance> created =
                _factory.CreateFromJson(modelJson, resourceRoot, _robotId, null);
            if (!created.IsSuccess)
            {
                Debug.LogError("[" + created.ErrorCode + "] " + created.Message);
                enabled = false;
                yield break;
            }

            Robot = created.Value;
            _registry.Register(Robot);

            WireBridge();

            if (!string.IsNullOrEmpty(_scenarioId))
            {
                string scenarioJson = null;
                string scenarioPath = "Assets/Scenarios/" + _scenarioId + "/scenario.json";
                yield return AsyncTextLoader.LoadTextInto(scenarioPath, t => scenarioJson = t);
                if (!string.IsNullOrEmpty(scenarioJson))
                {
                    ApplyScenarioConfig(
                        new ScenarioConfigLoader().LoadFromJson(scenarioJson), _scenarioId);
                }
            }

            if (_bridgeAdapter != null)
            {
                _bridgeAdapter.PublishBootReady();
                _bridgeAdapter.PublishScenarioLoaded(string.Empty, _robotId);
            }

            if (_startRunning)
            {
                Host.Clock.Start();
            }
        }

        /// <summary>
        /// P-01: finds the scene Bridge GameObject and wires the simulation to it. Absence of a
        /// bridge is a normal headless state and is logged, not fatal.
        /// </summary>
        private void WireBridge()
        {
            GameObject bridgeObject = GameObject.Find(BridgeBehaviour.BridgeObjectName);
            BridgeBehaviour bridge = bridgeObject != null
                ? bridgeObject.GetComponent<BridgeBehaviour>()
                : null;
            if (bridge == null)
            {
                Debug.LogWarning("[RoboSim] No Bridge GameObject found; engine→page channel is inactive.");
                return;
            }

            bridge.SetRobotId(_robotId);
            _bridgeAdapter = new SimulationBridgeAdapter(
                Host, bridge.Hub, bridge.Emitter, Robot, id => LoadScenario(id));
            _bridgeAdapter.Wire();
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

            return ApplyScenarioConfig(loaded, scenarioId);
        }

        /// <summary>
        /// Applies a parsed scenario configuration, releasing the previous scenario first (P-07)
        /// and starting the new one (P-06). Shared by the sync and async/WebGL load paths.
        /// </summary>
        private IScenario ApplyScenarioConfig(Result<ScenarioConfig> loaded, string scenarioId)
        {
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

            // P-07: release the previous scenario before swapping so its output subscription
            // cannot keep reacting after a reload.
            Scenario?.Dispose();

            IScenario scenario = ScenarioFactory.Create(config);
            scenario.Initialize(context);
            Scenario = scenario;
            Host.SetScenario(scenario, config.RobotId);

            // P-06: Initialize only wires references; Start plays the program and marks Running.
            scenario.Start();
            _bridgeAdapter?.PublishScenarioLoaded(scenarioId, config.RobotId);
            return scenario;
        }

        /// <summary>
        /// P-09: supplies real cycle timing from the running scenario (cycle id = completed cycle
        /// count, cycle time = elapsed time since the last completed cycle). Returns zeros when
        /// no scenario is attached so no value is fabricated.
        /// </summary>
        private (double cycleTime, int cycleId) ProvideCycleTiming(int robotId)
        {
            IScenario scenario = Host?.Scheduler.Scenario;
            if (scenario == null || scenario.Status != ScenarioStatus.Running)
            {
                return (0d, 0);
            }

            ScenarioMetrics metrics = scenario.Metrics;
            return (metrics.LastCycleTime, metrics.CycleCount);
        }

        private void Update()
        {
            // P-19: the wall-clock interval must not be affected by Time.timeScale; the
            // simulation clock owns time scaling and sub-step clamping.
            Host?.Tick(Time.unscaledDeltaTime);
            _bridgeAdapter?.Pump();
        }

        private void OnDestroy()
        {
            Host?.Clock.Stop();
            _bridgeAdapter?.Dispose();
            Scenario?.Dispose();
            Scenario = null;
        }
    }
}
