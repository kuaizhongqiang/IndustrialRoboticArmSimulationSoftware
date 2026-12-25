using System.Collections;
using RoboSim.App.Bootstrap;
using RoboSim.App.Controllers;
using RoboSim.App.Framework;
using RoboSim.App.Gateway;
using RoboSim.App.Managers.Assets;
using RoboSim.App.Managers.Camera;
using RoboSim.App.Managers.Data;
using RoboSim.App.Presentation;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Bridge;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Telemetry.Implementation;
using RoboSim.Unity;
using RoboSim.World.Collision;
using RoboSim.World.Simulation;
using UnityEngine;

namespace RoboSim.App.Managers.Simulation
{
    /// <summary>
    /// W7 global simulation manager: replaces the old <c>SimulationBootstrap</c> MonoBehaviour.
    /// It is a persistent manager of <c>Resources/Manager.prefab</c> (created explicitly, never
    /// lazily), composes the <see cref="SimulationHost"/> with the same fixed-step clock and
    /// phase order as before, drives the single per-frame entry
    /// <c>SimulationHost.Tick(Time.unscaledDeltaTime)</c> from its own Update (AR-01/02/03
    /// unchanged), and delegates startup / scenario switching to pure C# controllers in
    /// <c>App/Controllers</c> with explicit constructor injection. All cross-service references
    /// (data, assets, camera, bridge) are serialized on the Manager prefab; there is no
    /// <c>GameObject.Find("Bridge")</c>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Managers/Global Simulation Manager")]
    public sealed class GlobalSimulationMgr : GlobalManagerBase
    {
        /// <summary>Error code: BootConfig missing.</summary>
        public const string BootConfigMissingCode = "ERR-R7-301";

        /// <summary>Error code: required dependency not injected.</summary>
        public const string MissingDependencyCode = "ERR-R7-302";

        /// <summary>Error code: startup routine produced no outcome.</summary>
        public const string StartupIncompleteCode = "ERR-R7-303";

        [SerializeField]
        private BootConfig _bootConfig;

        [SerializeField]
        private GlobalDataMgr _data;

        [SerializeField]
        private GlobalAssetsMgr _assets;

        [SerializeField]
        private GlobalCameraMgr _camera;

        [SerializeField]
        private BridgeBehaviour _bridge;

        private UnityLogSink _log;
        private RobotInstanceRegistry _registry;
        private SimulationEventBus _events;
        private CollisionWorld _collisionWorld;
        private RobotInstanceFactory _factory;
        private RobotPresentation _presentation;
        private ScenarioController _scenarios;
        private SimulationStartupController _startup;
        private SimulationGateway _gateway;
        private ManagerRoot _root;
        private bool _clockStarted;
        private bool _bootPublished;

        /// <summary>Composition root; null before initialization.</summary>
        public SimulationHost Host { get; private set; }

        /// <summary>Robot instance created during startup; null on failure.</summary>
        public IRobotInstance Robot { get; private set; }

        /// <summary>Currently attached scenario, or null when the clock runs alone.</summary>
        public IScenario Scenario => _scenarios != null ? _scenarios.Current : null;

        /// <summary>Scenario controller used for asynchronous scenario switching.</summary>
        public ScenarioController Scenarios => _scenarios;

        /// <summary>Gateway between the bridge and the simulation; null until wired.</summary>
        public SimulationGateway Gateway => _gateway;

        /// <summary>True when the visual robot prefab was instantiated and bound by the presentation layer.</summary>
        public bool IsPresentationReady { get; private set; }

        /// <summary>True once boot.ready and the initial scenario.loaded were published.</summary>
        public bool IsBootPublished => _bootPublished;

        /// <summary>True once the first frame ticked the clock.</summary>
        public bool IsTicking => _tickCount > 0;

        /// <summary>Number of times <see cref="SimulationHost.Tick"/> was invoked by this manager.</summary>
        public int TickCount => _tickCount;

        private int _tickCount;

        /// <summary>Stable failure code when initialization failed; empty otherwise.</summary>
        public string FailureCode { get; private set; } = string.Empty;

        /// <summary>Failure detail when initialization failed; empty otherwise.</summary>
        public string FailureMessage { get; private set; } = string.Empty;

        /// <summary>Explicitly wires the manager dependencies (prefab builder / tests).</summary>
        /// <param name="bootConfig">Boot configuration.</param>
        /// <param name="data">Async StreamingAssets text service.</param>
        /// <param name="assets">Addressables facade.</param>
        /// <param name="bridge">Persistent bridge behaviour (sibling under the Manager root).</param>
        /// <param name="camera">Camera service receiving camera.set orbit intents.</param>
        public void Configure(BootConfig bootConfig, GlobalDataMgr data, GlobalAssetsMgr assets,
            BridgeBehaviour bridge, GlobalCameraMgr camera = null)
        {
            _bootConfig = bootConfig;
            _data = data;
            _assets = assets;
            _bridge = bridge;
            _camera = camera;
        }

        /// <inheritdoc/>
        protected override IEnumerator OnInitRoutine()
        {
            _log = new UnityLogSink();
            _registry = new RobotInstanceRegistry();
            _events = new SimulationEventBus();
            _collisionWorld = new CollisionWorld(log: _log);
            _root = GetComponentInParent<ManagerRoot>();

            Host = new SimulationHost(
                new SimulationClock(_log),
                _registry,
                _collisionWorld,
                new TelemetryRecorder(_log),
                new LiveTelemetry(),
                _events,
                new SimulationCommandQueue(),
                _log,
                ProvideCycleTiming);
            Host.InitializeStepHooks();
            _factory = new RobotInstanceFactory(new RobotModelLoader(_log), _collisionWorld, _events, _log);

            if (_bootConfig == null)
            {
                _bootConfig = Resources.Load<BootConfig>("BootConfig");
            }

            if (_bootConfig == null)
            {
                Fail(BootConfigMissingCode, "BootConfig is missing; GlobalSimulationMgr cannot start.");
                yield break;
            }

            if (_data == null || _assets == null)
            {
                Fail(MissingDependencyCode, "GlobalSimulationMgr requires GlobalDataMgr and GlobalAssetsMgr references on the Manager prefab.");
                yield break;
            }

            string modelKey = _bootConfig.ModelConfigKey;
            var robots = new RobotStartupController(
                _data,
                _factory,
                _registry,
                Host.Recorder,
                _bootConfig.RobotId,
                ResolveMeshResourceRoot(modelKey),
                _log);
            _scenarios = new ScenarioController(
                _data,
                Host,
                _registry,
                _events,
                _log,
                ResolveProjectScenariosRoot(),
                ResolveStreamingScenariosRoot());
            _scenarios.ScenarioLoaded += OnScenarioLoaded;
            _presentation = new RobotPresentation(_collisionWorld, _log);
            _startup = new SimulationStartupController(Host, robots, _scenarios, _assets, _presentation, _log);

            SimulationStartupOutcome outcome = default;
            bool completed = false;
            yield return _startup.RunRoutine(modelKey, _bootConfig.InitialScenarioId, result =>
            {
                outcome = result;
                completed = true;
            });

            if (!completed || !outcome.IsSuccess)
            {
                Fail(
                    string.IsNullOrEmpty(outcome.ErrorCode) ? StartupIncompleteCode : outcome.ErrorCode,
                    string.IsNullOrEmpty(outcome.Message) ? "Simulation startup did not complete." : outcome.Message);
                yield break;
            }

            Robot = outcome.Robot;
            IsPresentationReady = outcome.PresentationReady;

            if (_bridge == null)
            {
                _log.Log(LogSeverity.Warning, "ERR-R7-304",
                    "No BridgeBehaviour injected on the Manager prefab; engine→page channel is inactive.");
            }
            else
            {
                _gateway = new SimulationGateway(
                    _bridge, Host, Robot, _camera, RequestScenarioLoad);
                _gateway.Wire();
                _gateway.PublishBootReady();
                _gateway.PublishScenarioLoaded(outcome.ScenarioId ?? string.Empty, Robot.RobotId);
                _bootPublished = true;
            }
        }

        private void OnScenarioLoaded(string scenarioId, int robotId)
        {
            _gateway?.PublishScenarioLoaded(scenarioId, robotId);
        }

        /// <summary>
        /// Requests an asynchronous scenario switch (used by the bridge <c>scenario.load</c>
        /// command). The command reply is immediate; <c>scenario.loaded</c> is emitted once the
        /// JSON has been read and the scenario started. The WebGL synchronous program-file read is
        /// the known #142 gap and is not changed here.
        /// </summary>
        /// <param name="scenarioId">Scenario id to load.</param>
        public void RequestScenarioLoad(string scenarioId)
        {
            if (_scenarios == null || !IsInitialized)
            {
                return;
            }

            StartCoroutine(LoadScenarioRoutine(scenarioId));
        }

        private IEnumerator LoadScenarioRoutine(string scenarioId)
        {
            ScenarioLoadOutcome outcome = default;
            yield return _scenarios.LoadRoutine(scenarioId, result => outcome = result);
            if (!outcome.IsSuccess)
            {
                _log?.Log(LogSeverity.Error, outcome.ErrorCode,
                    "Scenario '" + scenarioId + "' could not be loaded: " + outcome.Message);
            }
        }

        private void Update()
        {
            if (Host == null)
            {
                return;
            }

            // BootConfig.StartClockOnReady: start the clock on the first frame after AppState
            // became Ready. Time.unscaledDeltaTime is only the render-frame interval handed to
            // the fixed-step clock (AR-01/02/03).
            if (!_clockStarted && _bootConfig != null && _bootConfig.StartClockOnReady && IsAppReady())
            {
                Host.Clock.Start();
                _clockStarted = true;
            }

            _tickCount++;
            Host.Tick(Time.unscaledDeltaTime);
            _gateway?.Pump();
        }

        private bool IsAppReady()
        {
            return _root == null || _root.State == null || _root.State.IsReady;
        }

        private (double cycleTime, int cycleId) ProvideCycleTiming(int robotId)
        {
            IScenario scenario = Host?.Scheduler.Scenario;
            if (scenario == null)
            {
                return (0d, 0);
            }

            // Metrics stay observable after completion so the final sample carries cycle time/id.
            ScenarioMetrics metrics = scenario.Metrics;
            return (metrics.LastCycleTime, metrics.CycleCount);
        }

        private void Fail(string code, string message)
        {
            FailureCode = code;
            FailureMessage = message;
            Debug.LogError("[GlobalSimulationMgr] " + code + ": " + message);
        }

        /// <summary>
        /// Resolves the mesh probe root for the V-09 existence check. On WebGL the probe is
        /// skipped (empty); on editor/standalone the StreamingAssets copy has no meshes, so the
        /// project <c>Assets/&lt;model directory&gt;</c> is used when present.
        /// </summary>
        private static string ResolveMeshResourceRoot(string modelConfigKey)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return string.Empty;
#else
            string directory = System.IO.Path.GetDirectoryName(modelConfigKey ?? string.Empty) ?? string.Empty;
            if (directory.Length == 0)
            {
                return string.Empty;
            }

            string streamingDirectory = System.IO.Path.Combine(Application.streamingAssetsPath, directory);
            if (System.IO.Directory.Exists(System.IO.Path.Combine(streamingDirectory, "Meshes")))
            {
                return streamingDirectory;
            }

            string projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath) ?? string.Empty;
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(projectRoot, "Assets", directory));
#endif
        }

        private static string ResolveProjectScenariosRoot()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return string.Empty;
#else
            return System.IO.Path.Combine(Application.dataPath, "Scenarios");
#endif
        }

        private static string ResolveStreamingScenariosRoot()
        {
            return System.IO.Path.Combine(Application.streamingAssetsPath, "Scenarios");
        }

        /// <inheritdoc/>
        protected override void OnShutdown()
        {
            if (_scenarios != null)
            {
                _scenarios.ScenarioLoaded -= OnScenarioLoaded;
            }

            Host?.Clock.Stop();
            _gateway?.Dispose();
            _gateway = null;
            _scenarios?.Clear();
            _presentation?.Clear();
            StopAllCoroutines();
            _clockStarted = false;
            _bootPublished = false;
        }
    }
}
