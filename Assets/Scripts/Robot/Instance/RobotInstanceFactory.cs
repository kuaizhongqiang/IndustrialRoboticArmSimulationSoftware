using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Robot.Dynamics;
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

            IRobotModel model = loaded.Value;
            Result<IKinematicsSolver> kinematics = KinematicsFactory.Create(model, null, null, _log);
            if (!kinematics.IsSuccess)
            {
                return Result<IRobotInstance>.Fail(kinematics.ErrorCode, kinematics.Message);
            }

            var planner = new MotionPlanner(model, _log);
            var dynamics = new InverseDynamicsSolver(model, null, _log);
            var instance = new RobotInstance(
                robotId, model, kinematics.Value, planner, dynamics, _collisionWorld, _events, _log);
            _ = displayName;
            return Result<IRobotInstance>.Ok(instance);
        }
    }
}
