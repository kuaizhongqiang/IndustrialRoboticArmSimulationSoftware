using System;
using RoboSim.App.Controllers;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Unity;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation.Abstractions;
using RoboSim.Unity;
using UnityEngine;

namespace RoboSim.App.Presentation
{
    /// <summary>
    /// W7 presentation binder: instantiates the visual robot prefab, registers its collision
    /// proxies in the collision world and binds a <see cref="RobotView"/> (one FK per rendered
    /// frame in LateUpdate). All UnityEngine work of the old <c>SpawnVisualRobot</c> lives here.
    /// </summary>
    public sealed class RobotPresentation : IRobotPresenter
    {
        private readonly ICollisionWorld _collisionWorld;
        private readonly ILogSink _log;
        private GameObject _root;
        private int _robotId = -1;
        private bool _collisionRegistered;

        /// <summary>Spawned robot hierarchy root; null when not presented.</summary>
        public GameObject Root => _root;

        /// <summary>True while the spawned robot colliders are registered in the collision world.</summary>
        public bool CollisionRegistered => _collisionRegistered;

        /// <summary>Constructs the binder with its explicit dependencies.</summary>
        /// <param name="collisionWorld">Collision world receiving the robot colliders.</param>
        /// <param name="log">Log sink.</param>
        public RobotPresentation(ICollisionWorld collisionWorld, ILogSink log)
        {
            _collisionWorld = collisionWorld ?? throw new ArgumentNullException(nameof(collisionWorld));
            _log = log;
        }

        /// <inheritdoc/>
        public bool Present(IRobotInstance robot, GameObject prefab, ISimulationClock clock, out string error)
        {
            error = string.Empty;
            if (robot == null)
            {
                error = "Robot instance is null.";
                return false;
            }

            if (prefab == null)
            {
                error = "No visual robot prefab supplied; rendering and collision registration skipped (P-02).";
                return false;
            }

            Result<RobotSpawn> spawn = new RobotFactory().Create(
                robot.Model, prefab, null, Vector3.zero, Quaternion.identity);
            if (!spawn.IsSuccess)
            {
                error = "[" + spawn.ErrorCode + "] " + spawn.Message;
                return false;
            }

            RobotSpawn value = spawn.Value;
            // Startup runs while 0_Setup is still the active scene; the boot scene is unloaded
            // after 1_MainContent activates, so the runtime robot root must persist across it
            // (issue #141 / #165).
            if (Application.isPlaying)
            {
                UnityEngine.Object.DontDestroyOnLoad(value.Root);
            }
            _root = value.Root;
            _robotId = robot.RobotId;

            // Stage D / #128: both collision backends consume the same pure descriptor geometry
            // extracted from the authored prefab colliders (exported offline to JSON for CLI).
            System.Collections.Generic.List<RobotColliderDescriptor> descriptors =
                ColliderGeometryExtractor.Extract(value.LinkColliders, out string geometryError);
            if (descriptors == null)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M5NullReference, geometryError);
            }
            else
            {
                Result<bool> registered = _collisionWorld.RegisterRobot(robot.RobotId, descriptors);
                if (!registered.IsSuccess)
                {
                    _log?.Log(LogSeverity.Warning, registered.ErrorCode, registered.Message);
                }
                else
                {
                    _collisionRegistered = registered.Value;
                }
            }

            Result<IKinematicsSolver> kinematics = KinematicsFactory.Create(robot.Model, null, null, _log);
            if (!kinematics.IsSuccess)
            {
                error = "[" + kinematics.ErrorCode + "] " + kinematics.Message;
                return false;
            }

            var links = new Transform[value.JointTransforms.Count];
            for (int index = 0; index < links.Length; index++)
            {
                links[index] = value.JointTransforms[index];
            }

            RobotView view = value.Root.AddComponent<RobotView>();
            view.SetLinks(links);
            view.Bind(robot, kinematics.Value, clock);
            return true;
        }

        /// <inheritdoc/>
        public void Clear()
        {
            if (_collisionRegistered && _robotId >= 0)
            {
                _collisionWorld.UnregisterRobot(_robotId);
                _collisionRegistered = false;
            }

            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null;
            }

            _robotId = -1;
        }
    }
}
