using System.Collections.Generic;
using RoboSim.Core;
using CorePose = RoboSim.Core.Numerics.Pose;
using UnityEngine;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>
    /// Unity Physics backed collision world contract (M05, adapter layer). Queries never mutate
    /// scene objects or robot state; robot proxy pose updates are an internal implementation
    /// detail. The pure query surface is <see cref="ICollisionQuery"/> so engine-independent
    /// assemblies (Robot, World) never depend on UnityEngine.
    /// </summary>
    public interface ICollisionWorld : ICollisionQuery
    {
        /// <summary>Registers a scene object; duplicate or null-collider objects are rejected with a warning.</summary>
        void RegisterSceneObject(SceneObjectDescriptor descriptor);

        /// <summary>Unregisters a scene object by id.</summary>
        void UnregisterSceneObject(string objectId);

        /// <summary>Registered scene objects in registration order.</summary>
        IReadOnlyList<SceneObjectDescriptor> SceneObjects { get; }

        /// <summary>
        /// Registers the colliders of one robot and allocates a collision layer slot.
        /// Returns <c>ERR-M5-003</c> when all four slots are in use.
        /// </summary>
        Result<bool> RegisterRobot(int robotId, IReadOnlyList<Collider> linkColliders);

        /// <summary>Unregisters a robot and releases its layer slot.</summary>
        void UnregisterRobot(int robotId);

        /// <summary>Replaces the layer detection matrix.</summary>
        void SetLayerMatrix(CollisionLayerMatrix matrix);
    }
}
