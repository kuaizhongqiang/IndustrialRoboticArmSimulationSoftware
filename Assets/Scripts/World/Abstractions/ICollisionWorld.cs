using System.Collections.Generic;
using RoboSim.Core;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>
    /// Engine-independent collision world contract (M05, stage D / #128). Both the Unity
    /// Physics backed world (<c>RoboSim.Unity</c>) and the pure math CPU world
    /// (<c>RoboSim.World</c>) implement this interface and consume the same
    /// <see cref="CollisionShape"/> descriptors, so headless callers (CLI) and the engine share
    /// one contract and one geometry source. Queries are read-only; robot proxy pose updates are
    /// an internal implementation detail.
    /// </summary>
    public interface ICollisionWorld : ICollisionQuery
    {
        /// <summary>Registers a scene object; duplicate or invalid objects are rejected with a warning.</summary>
        void RegisterSceneObject(SceneObjectDescriptor descriptor);

        /// <summary>Unregisters a scene object by id.</summary>
        void UnregisterSceneObject(string objectId);

        /// <summary>Registered scene objects in registration order.</summary>
        IReadOnlyList<SceneObjectDescriptor> SceneObjects { get; }

        /// <summary>
        /// Registers one robot from pure link shape descriptors and allocates a collision layer
        /// slot. Returns <c>ERR-M5-003</c> when all four slots are in use.
        /// </summary>
        Result<bool> RegisterRobot(int robotId, IReadOnlyList<RobotColliderDescriptor> linkColliders);

        /// <summary>Unregisters a robot and releases its layer slot.</summary>
        void UnregisterRobot(int robotId);

        /// <summary>Replaces the layer detection matrix.</summary>
        void SetLayerMatrix(CollisionLayerMatrix matrix);
    }
}
