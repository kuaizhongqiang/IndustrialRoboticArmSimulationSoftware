using System;
using System.Collections;
using RoboSim.App.Managers.Data;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Controllers
{
    /// <summary>Outcome of the asynchronous robot startup step (W7).</summary>
    public readonly struct RobotLoadOutcome
    {
        /// <summary>True when the robot instance was created and registered.</summary>
        public readonly bool IsSuccess;

        /// <summary>Created robot instance; null on failure.</summary>
        public readonly IRobotInstance Robot;

        /// <summary>Stable error code; empty on success.</summary>
        public readonly string ErrorCode;

        /// <summary>Developer-facing detail; empty on success.</summary>
        public readonly string Message;

        private RobotLoadOutcome(bool isSuccess, IRobotInstance robot, string errorCode, string message)
        {
            IsSuccess = isSuccess;
            Robot = robot;
            ErrorCode = errorCode ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>Creates a successful outcome.</summary>
        /// <param name="robot">Registered robot instance.</param>
        /// <returns>Success outcome.</returns>
        public static RobotLoadOutcome Ok(IRobotInstance robot) => new RobotLoadOutcome(true, robot, string.Empty, string.Empty);

        /// <summary>Creates a failure outcome.</summary>
        /// <param name="errorCode">Stable error code.</param>
        /// <param name="message">Developer-facing detail.</param>
        /// <returns>Failure outcome.</returns>
        public static RobotLoadOutcome Fail(string errorCode, string message) =>
            new RobotLoadOutcome(false, null, errorCode, message);
    }

    /// <summary>
    /// W7 pure C# controller for the robot startup step: reads the model JSON through the async
    /// data service (no synchronous File IO on the new path), creates the robot instance through
    /// <see cref="RobotInstanceFactory.CreateFromJson"/>, registers it and starts telemetry.
    /// Dependencies are injected explicitly through the constructor.
    /// </summary>
    public sealed class RobotStartupController
    {
        /// <summary>Error code: empty model configuration key.</summary>
        public const string EmptyKeyCode = "ERR-R7-001";

        private readonly ITextDataService _data;
        private readonly RobotInstanceFactory _factory;
        private readonly IRobotInstanceRegistry _registry;
        private readonly ITelemetryRecorder _recorder;
        private readonly int _robotId;
        private readonly string _resourceRoot;
        private readonly ILogSink _log;

        /// <summary>Constructs the controller with explicit dependencies.</summary>
        /// <param name="data">Async StreamingAssets text service.</param>
        /// <param name="factory">Robot instance factory.</param>
        /// <param name="registry">Robot instance registry.</param>
        /// <param name="recorder">Telemetry recorder to start.</param>
        /// <param name="robotId">Stable robot id (positive).</param>
        /// <param name="resourceRoot">Mesh probe root for V-09; empty on WebGL.</param>
        /// <param name="log">Log sink.</param>
        public RobotStartupController(
            ITextDataService data,
            RobotInstanceFactory factory,
            IRobotInstanceRegistry registry,
            ITelemetryRecorder recorder,
            int robotId,
            string resourceRoot,
            ILogSink log)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
            _robotId = robotId;
            _resourceRoot = resourceRoot ?? string.Empty;
            _log = log;
        }

        /// <summary>Loads the model configuration asynchronously and builds the robot instance.</summary>
        /// <param name="modelConfigKey">StreamingAssets-relative model JSON key.</param>
        /// <param name="onCompleted">Receives the outcome.</param>
        /// <returns>Coroutine driven by the simulation manager.</returns>
        public IEnumerator LoadRoutine(string modelConfigKey, Action<RobotLoadOutcome> onCompleted)
        {
            if (string.IsNullOrEmpty(modelConfigKey))
            {
                onCompleted?.Invoke(RobotLoadOutcome.Fail(EmptyKeyCode, "Model configuration key is empty."));
                yield break;
            }

            DataLoadResult loaded = default;
            yield return _data.ReadText(modelConfigKey, result => loaded = result);
            if (!loaded.IsSuccess)
            {
                _log?.Log(LogSeverity.Error, loaded.ErrorCode, "Model configuration could not be read: " + modelConfigKey + " (" + loaded.Message + ")");
                onCompleted?.Invoke(RobotLoadOutcome.Fail(loaded.ErrorCode, loaded.Message));
                yield break;
            }

            Result<IRobotInstance> created = _factory.CreateFromJson(loaded.Text, _resourceRoot, _robotId, null);
            if (!created.IsSuccess)
            {
                _log?.Log(LogSeverity.Error, created.ErrorCode, created.Message);
                onCompleted?.Invoke(RobotLoadOutcome.Fail(created.ErrorCode, created.Message));
                yield break;
            }

            _registry.Register(created.Value);
            _recorder.Start(_robotId, new TelemetryOptions());
            onCompleted?.Invoke(RobotLoadOutcome.Ok(created.Value));
        }
    }
}
