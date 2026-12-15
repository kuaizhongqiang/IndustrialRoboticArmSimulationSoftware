using System;
using Newtonsoft.Json.Linq;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.Robot.Instance
{
    /// <summary>Builds headless robot instances from model configuration.</summary>
    public sealed class RobotInstanceFactory : IRobotInstanceFactory
    {
        private readonly IRobotModelLoader _loader;
        private readonly ICollisionWorld _collisionWorld;
        private readonly ISimulationEventBus _events;
        private readonly ILogSink _log;

        /// <summary>Constructs the factory.</summary>
        public RobotInstanceFactory(
            IRobotModelLoader loader,
            ICollisionWorld collisionWorld = null,
            ISimulationEventBus events = null,
            ILogSink log = null)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _collisionWorld = collisionWorld;
            _events = events;
            _log = log;
        }

        /// <inheritdoc/>
        public Result<IRobotInstance> Create(string modelConfigPath, int robotId, string displayName)
        {
            if (robotId <= 0)
            {
                return Result<IRobotInstance>.Fail(ErrorCodes.M9InvalidRobotId, "Robot id must be positive.");
            }

            Result<IRobotModel> loaded = _loader.Load(modelConfigPath);
            if (!loaded.IsSuccess)
            {
                return Result<IRobotInstance>.Fail(loaded.ErrorCode, loaded.Message);
            }

            return BuildFromModel(loaded.Value, modelConfigPath, robotId, displayName);
        }

        /// <summary>
        /// P-03: creates an instance from already-loaded JSON (WebGL path). The JSON is fed to the
        /// same validated loader; no file system access occurs here.
        /// </summary>
        /// <param name="json">Robot model configuration JSON.</param>
        /// <param name="resourceRoot">Root used to resolve mesh resources.</param>
        /// <param name="robotId">Stable robot id.</param>
        /// <param name="displayName">Optional display name.</param>
        /// <returns>The created instance or a failure result.</returns>
        public Result<IRobotInstance> CreateFromJson(
            string json, string resourceRoot, int robotId, string displayName)
        {
            if (robotId <= 0)
            {
                return Result<IRobotInstance>.Fail(ErrorCodes.M9InvalidRobotId, "Robot id must be positive.");
            }

            Result<IRobotModel> loaded = _loader.LoadFromJson(json, resourceRoot);
            if (!loaded.IsSuccess)
            {
                return Result<IRobotInstance>.Fail(loaded.ErrorCode, loaded.Message);
            }

            return BuildFromModel(loaded.Value, null, robotId, displayName);
        }

        private Result<IRobotInstance> BuildFromModel(
            IRobotModel model, string modelConfigPath, int robotId, string displayName)
        {
            Result<IKinematicsSolver> kinematics = KinematicsFactory.Create(model, null, null, _log);
            if (!kinematics.IsSuccess)
            {
                return Result<IRobotInstance>.Fail(kinematics.ErrorCode, kinematics.Message);
            }

            var planner = new MotionPlanner(model, _log);
            // P-10: use the configured dynamics options; defaults apply only when no config is supplied.
            DynamicsOptions dynamicsOptions = LoadDynamicsOptions(modelConfigPath);
            var dynamics = new InverseDynamicsSolver(model, dynamicsOptions, _log);
            var instance = new RobotInstance(
                robotId, model, kinematics.Value, planner, dynamics, _collisionWorld, _events, _log);
            _ = displayName;
            return Result<IRobotInstance>.Ok(instance);
        }

        /// <summary>
        /// P-10: reads <c>simulation.json</c> (the dynamics block) next to the model configuration.
        /// Only declared fields are honoured; friction coefficients are left at zero when absent
        /// (AR-10: never fabricate physical parameters) and the effective switch is still read.
        /// A missing/invalid config falls back to <see cref="DynamicsOptions.Default"/> silently so
        /// headless callers that only pass a model path keep working.
        /// </summary>
        /// <param name="modelConfigPath">Model JSON path used to locate simulation.json.</param>
        /// <returns>Effective dynamics options.</returns>
        private static DynamicsOptions LoadDynamicsOptions(string modelConfigPath)
        {
            DynamicsOptions fallback = DynamicsOptions.Default;
            if (string.IsNullOrEmpty(modelConfigPath))
            {
                return fallback;
            }

            try
            {
                string directory = System.IO.Path.GetDirectoryName(modelConfigPath) ?? string.Empty;
                string configPath = System.IO.Path.Combine(directory, "simulation.json");
                if (!System.IO.File.Exists(configPath))
                {
                    return fallback;
                }

                JObject root = JObject.Parse(System.IO.File.ReadAllText(configPath));
                JObject dynamics = root["dynamics"] as JObject;
                if (dynamics == null)
                {
                    return fallback;
                }

                Double3 gravity = ReadGravity(root["gravity"] as JArray, fallback.Gravity);
                bool enabled = ReadBool(dynamics, "enabled", fallback.Enabled);
                bool frictionEnabled = ReadBool(dynamics, "friction_enabled", fallback.FrictionEnabled);
                double overloadTolerance = ReadDouble(
                    dynamics, "overload_tolerance", fallback.OverloadTolerance);
                bool overloadBlocking = ReadBool(
                    dynamics, "overload_blocking", fallback.OverloadBlocking);
                bool preserve = ReadBool(
                    dynamics, "preserve_last_valid_on_error", fallback.PreserveLastValidOnError);

                return new DynamicsOptions(
                    gravity,
                    frictionEnabled,
                    FrictionParameters.None,
                    enabled,
                    overloadTolerance,
                    overloadBlocking,
                    preserve);
            }
            catch (Exception)
            {
                // A bad optional config must not prevent instance creation; defaults are explicit.
                return fallback;
            }
        }

        private static Double3 ReadGravity(JArray gravity, Double3 fallback)
        {
            if (gravity == null || gravity.Count < 3)
            {
                return fallback;
            }

            double x = ReadTokenDouble(gravity[0], fallback.X);
            double y = ReadTokenDouble(gravity[1], fallback.Y);
            double z = ReadTokenDouble(gravity[2], fallback.Z);
            return new Double3(x, y, z);
        }

        private static bool ReadBool(JObject root, string name, bool fallback) =>
            root[name] is JValue value && value.Type == JTokenType.Boolean
                ? value.Value<bool>()
                : fallback;

        private static double ReadDouble(JObject root, string name, double fallback) =>
            ReadTokenDouble(root[name], fallback);

        private static double ReadTokenDouble(JToken token, double fallback)
        {
            if (token is JValue value &&
                (value.Type == JTokenType.Float || value.Type == JTokenType.Integer))
            {
                double parsed = value.Value<double>();
                return double.IsNaN(parsed) || double.IsInfinity(parsed) ? fallback : parsed;
            }

            return fallback;
        }
    }
}
