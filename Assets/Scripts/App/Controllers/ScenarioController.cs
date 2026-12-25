using System;
using System.Collections;
using RoboSim.App.Bootstrap;
using RoboSim.App.Managers.Data;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Controllers
{
    /// <summary>Outcome of a scenario switch request (W7).</summary>
    public readonly struct ScenarioLoadOutcome
    {
        /// <summary>True when the scenario was applied and started.</summary>
        public readonly bool IsSuccess;

        /// <summary>Scenario id requested.</summary>
        public readonly string ScenarioId;

        /// <summary>Robot id the scenario drives.</summary>
        public readonly int RobotId;

        /// <summary>Stable error code; empty on success.</summary>
        public readonly string ErrorCode;

        /// <summary>Developer-facing detail; empty on success.</summary>
        public readonly string Message;

        private ScenarioLoadOutcome(bool isSuccess, string scenarioId, int robotId, string errorCode, string message)
        {
            IsSuccess = isSuccess;
            ScenarioId = scenarioId ?? string.Empty;
            RobotId = robotId;
            ErrorCode = errorCode ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>Creates a successful outcome.</summary>
        /// <param name="scenarioId">Loaded scenario id.</param>
        /// <param name="robotId">Scenario robot id.</param>
        /// <returns>Success outcome.</returns>
        public static ScenarioLoadOutcome Ok(string scenarioId, int robotId) =>
            new ScenarioLoadOutcome(true, scenarioId, robotId, string.Empty, string.Empty);

        /// <summary>Creates a failure outcome.</summary>
        /// <param name="scenarioId">Requested scenario id.</param>
        /// <param name="errorCode">Stable error code.</param>
        /// <param name="message">Developer-facing detail.</param>
        /// <returns>Failure outcome.</returns>
        public static ScenarioLoadOutcome Fail(string scenarioId, string errorCode, string message) =>
            new ScenarioLoadOutcome(false, scenarioId, 0, errorCode, message);
    }

    /// <summary>
    /// W7 pure C# scenario controller: loads <c>Scenarios/&lt;id&gt;/scenario.json</c> through the
    /// async data service, parses and applies it with the existing validated loaders, releases the
    /// previous scenario first (P-07), attaches the new one to the scheduler (P-06) and publishes
    /// instance events for the gateway. Explicit constructor injection only.
    /// </summary>
    public sealed class ScenarioController
    {
        /// <summary>Error code: a scenario switch is already in flight.</summary>
        public const string BusyCode = "ERR-R7-101";

        /// <summary>Error code: empty scenario id.</summary>
        public const string EmptyIdCode = "ERR-R7-102";

        private readonly ITextDataService _data;
        private readonly SimulationHost _host;
        private readonly IRobotInstanceRegistry _registry;
        private readonly ISimulationEventBus _events;
        private readonly ILogSink _log;
        private readonly string _projectScenariosRoot;
        private readonly string _streamingScenariosRoot;
        private readonly ScenarioSceneObjectRegistrar _sceneObjects;

        /// <summary>Currently applied scenario, or null when none is attached.</summary>
        public IScenario Current { get; private set; }

        /// <summary>Id of the currently applied scenario; empty when none.</summary>
        public string CurrentScenarioId { get; private set; } = string.Empty;

        /// <summary>Robot id of the currently applied scenario; 0 when none.</summary>
        public int CurrentRobotId { get; private set; }

        /// <summary>True while an async switch is in flight.</summary>
        public bool IsLoading { get; private set; }

        /// <summary>Raised after a scenario was applied and started; args: (scenarioId, robotId).</summary>
        public event Action<string, int> ScenarioLoaded;

        /// <summary>Raised when a scenario load failed; args: (requested id, errorCode + message).</summary>
        public event Action<string, string> ScenarioLoadFailed;

        /// <summary>Constructs the controller with explicit dependencies.</summary>
        /// <param name="data">Async StreamingAssets text service.</param>
        /// <param name="host">Simulation host the scenario is attached to.</param>
        /// <param name="registry">Robot instance registry.</param>
        /// <param name="events">Strongly typed simulation event bus.</param>
        /// <param name="log">Log sink.</param>
        /// <param name="projectScenariosRoot">Editor/standalone directory root holding scenario programs (<c>Assets/Scenarios</c>); empty on WebGL.</param>
        /// <param name="streamingScenariosRoot">Directory of <c>StreamingAssets/Scenarios</c> used to resolve relative paths.</param>
        public ScenarioController(
            ITextDataService data,
            SimulationHost host,
            IRobotInstanceRegistry registry,
            ISimulationEventBus events,
            ILogSink log,
            string projectScenariosRoot,
            string streamingScenariosRoot)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _events = events ?? throw new ArgumentNullException(nameof(events));
            _log = log;
            _projectScenariosRoot = projectScenariosRoot ?? string.Empty;
            _streamingScenariosRoot = streamingScenariosRoot ?? string.Empty;
            _sceneObjects = new ScenarioSceneObjectRegistrar(host.CollisionWorld);
        }

        /// <summary>
        /// Loads and applies a scenario by id asynchronously. While another switch is in flight the
        /// request is rejected with <see cref="BusyCode"/>.
        /// </summary>
        /// <param name="scenarioId">Scenario id (PickAndPlace / Welding / Palletizing).</param>
        /// <param name="onCompleted">Receives the outcome.</param>
        /// <returns>Coroutine driven by the simulation manager.</returns>
        public IEnumerator LoadRoutine(string scenarioId, Action<ScenarioLoadOutcome> onCompleted)
        {
            string id = (scenarioId ?? string.Empty).Trim();
            if (IsLoading)
            {
                ScenarioLoadFailed?.Invoke(id, BusyCode + ": a scenario switch is already in flight.");
                onCompleted?.Invoke(ScenarioLoadOutcome.Fail(id, BusyCode, "A scenario switch is already in flight."));
                yield break;
            }

            if (id.Length == 0)
            {
                ScenarioLoadFailed?.Invoke(id, EmptyIdCode + ": scenario id is empty.");
                onCompleted?.Invoke(ScenarioLoadOutcome.Fail(id, EmptyIdCode, "Scenario id is empty."));
                yield break;
            }

            IsLoading = true;
            string key = "Scenarios/" + id + "/scenario.json";
            DataLoadResult data = default;
            yield return _data.ReadText(key, result => data = result);
            if (!data.IsSuccess)
            {
                IsLoading = false;
                string detail = data.ErrorCode + ": " + data.Message;
                _log?.Log(LogSeverity.Error, data.ErrorCode, "Scenario configuration not found: " + key + " (" + data.Message + ")");
                ScenarioLoadFailed?.Invoke(id, detail);
                onCompleted?.Invoke(ScenarioLoadOutcome.Fail(id, data.ErrorCode, data.Message));
                yield break;
            }

            string baseDirectory = ResolveBaseDirectory(id);
            Result<ScenarioConfig> parsed = new ScenarioConfigLoader().LoadFromJson(data.Text, baseDirectory);
            if (!parsed.IsSuccess)
            {
                IsLoading = false;
                _log?.Log(LogSeverity.Error, parsed.ErrorCode, parsed.Message);
                ScenarioLoadFailed?.Invoke(id, parsed.ErrorCode + ": " + parsed.Message);
                onCompleted?.Invoke(ScenarioLoadOutcome.Fail(id, parsed.ErrorCode, parsed.Message));
                yield break;
            }

            ScenarioLoadOutcome outcome = ApplyConfig(parsed.Value, id);
            IsLoading = false;
            onCompleted?.Invoke(outcome);
        }

        /// <summary>
        /// Applies an already parsed configuration: wires the context, disposes the previous
        /// scenario (P-07), creates/initializes/starts the new one (P-06) and attaches it to the
        /// scheduler, publishing <see cref="ScenarioLoaded"/>.
        /// </summary>
        /// <param name="config">Parsed scenario configuration.</param>
        /// <param name="scenarioId">Scenario id used for the loaded fact.</param>
        /// <returns>Outcome.</returns>
        public ScenarioLoadOutcome ApplyConfig(ScenarioConfig config, string scenarioId)
        {
            if (config == null)
            {
                return ScenarioLoadOutcome.Fail(scenarioId, "ERR-R7-103", "Scenario configuration is null.");
            }

            var context = new ScenarioContext(
                _registry,
                _host.CollisionWorld,
                _host.CollisionWorld as ISceneObjectController,
                _host.Recorder,
                _events);

            Current?.Dispose();
            _sceneObjects.ReleaseAll();
            _sceneObjects.Register(config);

            IScenario scenario = ScenarioFactory.Create(config);
            scenario.Initialize(context);
            Current = scenario;
            CurrentScenarioId = scenarioId ?? config.ScenarioId ?? string.Empty;
            CurrentRobotId = config.RobotId;
            _host.SetScenario(scenario, config.RobotId);
            scenario.Start();
            ScenarioLoaded?.Invoke(CurrentScenarioId, config.RobotId);
            return ScenarioLoadOutcome.Ok(CurrentScenarioId, config.RobotId);
        }

        /// <summary>Disposes the current scenario and detaches it from the scheduler.</summary>
        public void Clear()
        {
            Current?.Dispose();
            _sceneObjects.ReleaseAll();
            Current = null;
            CurrentScenarioId = string.Empty;
            CurrentRobotId = 0;
            _host.SetScenario(null, 0);
        }

        private string ResolveBaseDirectory(string scenarioId)
        {
            // In the editor / standalone the playable programs live under Assets/Scenarios/<id>;
            // the StreamingAssets copies only carry the JSON (WebGL synchronous program read is the
            // known #142 gap and is intentionally not changed here).
            if (!string.IsNullOrEmpty(_projectScenariosRoot))
            {
                string projectDirectory = System.IO.Path.Combine(_projectScenariosRoot, scenarioId);
                if (System.IO.Directory.Exists(projectDirectory))
                {
                    return projectDirectory;
                }
            }

            if (!string.IsNullOrEmpty(_streamingScenariosRoot))
            {
                return System.IO.Path.Combine(_streamingScenariosRoot, scenarioId);
            }

            return string.Empty;
        }
    }
}
