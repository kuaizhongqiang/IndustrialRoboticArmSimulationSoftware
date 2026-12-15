using System;
using System.Collections;
using RoboSim.App.Bootstrap;
using RoboSim.App.Managers.Assets;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.World.Simulation.Abstractions;
using UnityEngine;

namespace RoboSim.App.Controllers
{
    /// <summary>Presentation seam used by the startup controller (implemented by <c>RobotPresentation</c>).</summary>
    public interface IRobotPresenter
    {
        /// <summary>Instantiates the robot visual under the presentation layer and binds it to the clock.</summary>
        /// <param name="robot">Robot instance to present.</param>
        /// <param name="prefab">Visual robot prefab loaded through the asset service.</param>
        /// <param name="clock">Clock used for render interpolation.</param>
        /// <param name="error">Failure detail on failure.</param>
        /// <returns>True when presented.</returns>
        bool Present(IRobotInstance robot, GameObject prefab, ISimulationClock clock, out string error);

        /// <summary>Destroys the presented robot and unregisters its colliders.</summary>
        void Clear();
    }

    /// <summary>Outcome of the startup orchestration (W7).</summary>
    public readonly struct SimulationStartupOutcome
    {
        /// <summary>True when robot and gateway prerequisites are ready.</summary>
        public readonly bool IsSuccess;

        /// <summary>Created robot instance; null on failure.</summary>
        public readonly IRobotInstance Robot;

        /// <summary>Id of the initially loaded scenario; empty when none.</summary>
        public readonly string ScenarioId;

        /// <summary>Robot id.</summary>
        public readonly int RobotId;

        /// <summary>True when the visual presentation was spawned.</summary>
        public readonly bool PresentationReady;

        /// <summary>Stable error code; empty on success.</summary>
        public readonly string ErrorCode;

        /// <summary>Developer-facing detail; empty on success.</summary>
        public readonly string Message;

        private SimulationStartupOutcome(bool isSuccess, IRobotInstance robot, string scenarioId, int robotId,
            bool presentationReady, string errorCode, string message)
        {
            IsSuccess = isSuccess;
            Robot = robot;
            ScenarioId = scenarioId ?? string.Empty;
            RobotId = robotId;
            PresentationReady = presentationReady;
            ErrorCode = errorCode ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>Creates a successful outcome.</summary>
        /// <param name="robot">Robot instance.</param>
        /// <param name="scenarioId">Loaded scenario id or empty.</param>
        /// <param name="presentationReady">Whether the visual robot was spawned.</param>
        /// <returns>Success outcome.</returns>
        public static SimulationStartupOutcome Ok(IRobotInstance robot, string scenarioId, bool presentationReady) =>
            new SimulationStartupOutcome(true, robot, scenarioId, robot == null ? 0 : robot.RobotId, presentationReady, string.Empty, string.Empty);

        /// <summary>Creates a failure outcome.</summary>
        /// <param name="errorCode">Stable error code.</param>
        /// <param name="message">Developer-facing detail.</param>
        /// <returns>Failure outcome.</returns>
        public static SimulationStartupOutcome Fail(string errorCode, string message) =>
            new SimulationStartupOutcome(false, null, string.Empty, 0, false, errorCode, message);
    }

    /// <summary>Maps a BootConfig model key (<c>Robots/&lt;Model&gt;/...json</c>) to its Addressables address.</summary>
    public static class RobotAddressResolver
    {
        /// <summary>Resolves the Addressables key of the visual robot prefab for a model config key.</summary>
        /// <param name="modelConfigKey">StreamingAssets-relative model JSON key.</param>
        /// <param name="address">Addressables key such as <c>robots/irb1200</c>.</param>
        /// <returns>True when the key follows the <c>Robots/&lt;Model&gt;/...</c> layout.</returns>
        public static bool TryGetAddress(string modelConfigKey, out string address)
        {
            address = string.Empty;
            if (string.IsNullOrWhiteSpace(modelConfigKey))
            {
                return false;
            }

            string normalized = modelConfigKey.Replace('\\', '/');
            string[] parts = normalized.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !string.Equals(parts[0], "Robots", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            address = "robots/" + parts[1].ToLowerInvariant();
            return true;
        }
    }

    /// <summary>
    /// W7 pure C# startup orchestration controller: loads the robot asynchronously, resolves the
    /// visual robot prefab through the asset service (Addressables key derived from the model
    /// key), spawns the presentation and optionally applies the initial scenario. Plain
    /// constructor-injected class: no reflection, no singleton/lazy instance.
    /// </summary>
    public sealed class SimulationStartupController
    {
        private readonly SimulationHost _host;
        private readonly RobotStartupController _robots;
        private readonly ScenarioController _scenarios;
        private readonly IAssetService _assets;
        private readonly IRobotPresenter _presenter;
        private readonly ILogSink _log;

        /// <summary>Constructs the controller with explicit dependencies.</summary>
        /// <param name="host">Simulation host whose clock drives the presentation.</param>
        /// <param name="robots">Robot startup controller.</param>
        /// <param name="scenarios">Scenario controller.</param>
        /// <param name="assets">Asset service (Addressables facade).</param>
        /// <param name="presenter">Presentation binder.</param>
        /// <param name="log">Log sink.</param>
        public SimulationStartupController(
            SimulationHost host,
            RobotStartupController robots,
            ScenarioController scenarios,
            IAssetService assets,
            IRobotPresenter presenter,
            ILogSink log)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _robots = robots ?? throw new ArgumentNullException(nameof(robots));
            _scenarios = scenarios ?? throw new ArgumentNullException(nameof(scenarios));
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
            _log = log;
        }

        /// <summary>Runs the full startup sequence.</summary>
        /// <param name="modelConfigKey">StreamingAssets-relative model JSON key.</param>
        /// <param name="initialScenarioId">Optional initial scenario id (empty runs the clock only).</param>
        /// <param name="onCompleted">Receives the outcome.</param>
        /// <returns>Coroutine driven by the simulation manager.</returns>
        public IEnumerator RunRoutine(string modelConfigKey, string initialScenarioId, Action<SimulationStartupOutcome> onCompleted)
        {
            RobotLoadOutcome robotOutcome = default;
            bool robotDone = false;
            yield return _robots.LoadRoutine(modelConfigKey, outcome =>
            {
                robotOutcome = outcome;
                robotDone = true;
            });
            if (!robotDone || !robotOutcome.IsSuccess)
            {
                string code = string.IsNullOrEmpty(robotOutcome.ErrorCode) ? "ERR-R7-201" : robotOutcome.ErrorCode;
                string message = string.IsNullOrEmpty(robotOutcome.Message) ? "Robot startup failed: " + modelConfigKey : robotOutcome.Message;
                _log?.Log(LogSeverity.Error, code, message);
                onCompleted?.Invoke(SimulationStartupOutcome.Fail(code, message));
                yield break;
            }

            IRobotInstance robot = robotOutcome.Robot;
            GameObject prefab = null;
            if (RobotAddressResolver.TryGetAddress(modelConfigKey, out string address))
            {
                AssetLoadResult<GameObject> asset = default;
                yield return _assets.LoadAsset<GameObject>(address, result => asset = result);
                if (asset.IsSuccess)
                {
                    prefab = asset.Asset;
                }
                else
                {
                    _log?.Log(LogSeverity.Warning, asset.ErrorCode,
                        "Visual robot prefab '" + address + "' could not be loaded: " + asset.Message);
                }
            }
            else
            {
                _log?.Log(LogSeverity.Warning, "ERR-R7-202",
                    "Model key does not map to a robots/<id> Addressables address: " + modelConfigKey);
            }

            bool presentationReady = false;
            if (prefab == null)
            {
                _log?.Log(LogSeverity.Warning, "ERR-R7-203",
                    "No visual robot prefab assigned; rendering and collision registration skipped (P-02).");
            }
            else if (_presenter.Present(robot, prefab, _host.Clock, out string presentError))
            {
                presentationReady = true;
            }
            else
            {
                _log?.Log(LogSeverity.Error, "ERR-R7-204", presentError);
            }

            string loadedScenarioId = string.Empty;
            if (!string.IsNullOrEmpty(initialScenarioId))
            {
                ScenarioLoadOutcome scenarioOutcome = default;
                bool scenarioDone = false;
                yield return _scenarios.LoadRoutine(initialScenarioId, outcome =>
                {
                    scenarioOutcome = outcome;
                    scenarioDone = true;
                });
                if (scenarioDone && scenarioOutcome.IsSuccess)
                {
                    loadedScenarioId = scenarioOutcome.ScenarioId;
                }
                else
                {
                    _log?.Log(LogSeverity.Error,
                        string.IsNullOrEmpty(scenarioOutcome.ErrorCode) ? "ERR-R7-205" : scenarioOutcome.ErrorCode,
                        "Initial scenario '" + initialScenarioId + "' could not be loaded: " + scenarioOutcome.Message);
                }
            }

            onCompleted?.Invoke(SimulationStartupOutcome.Ok(robot, loadedScenarioId, presentationReady));
        }
    }
}
