using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using CorePose = RoboSim.Core.Numerics.Pose;
using UnityEngine;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>
    /// Read-only collision world (M05). Queries never mutate scene objects or robot state;
    /// robot proxy pose updates are an internal implementation detail.
    /// </summary>
    public interface ICollisionWorld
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

        /// <summary>Robot-vs-scene (and robot-vs-other-robot) query at the supplied link poses.</summary>
        CollisionQueryResult QueryRobot(int robotId, IReadOnlyList<CorePose> linkPoses);

        /// <summary>Self-collision query; adjacent links are exempt.</summary>
        CollisionQueryResult QuerySelfCollision(int robotId, IReadOnlyList<CorePose> linkPoses);

        /// <summary>Replaces the layer detection matrix.</summary>
        void SetLayerMatrix(CollisionLayerMatrix matrix);
    }
}
