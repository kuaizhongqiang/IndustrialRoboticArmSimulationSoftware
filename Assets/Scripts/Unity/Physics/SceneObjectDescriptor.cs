using CorePose = RoboSim.Core.Numerics.Pose;
using UnityEngine;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>
    /// Unity adapter descriptor of one non-robot collision object. Kept in the Unity assembly
    /// (alongside <see cref="ICollisionWorld"/>) because it carries the Unity <see cref="Collider"/>
    /// used by physics queries; pure types stay in RoboSim.World.Abstractions.
    /// </summary>
    public readonly struct SceneObjectDescriptor
    {
        /// <summary>Globally unique id, e.g. <c>table_01</c>.</summary>
        public readonly string ObjectId;
        /// <summary>Display name.</summary>
        public readonly string DisplayName;
        /// <summary>Category.</summary>
        public readonly SceneObjectCategory Category;
        /// <summary>Unity collider used by physics queries.</summary>
        public readonly Collider Collider;
        /// <summary>Unity layer (0..31).</summary>
        public readonly int Layer;
        /// <summary>World pose in simulation coordinates (m, rad).</summary>
        public readonly CorePose Pose;
        /// <summary>True when the object never moves.</summary>
        public readonly bool IsStatic;
        /// <summary>Mass in kg.</summary>
        public readonly double Mass;

        /// <summary>Constructs a scene object descriptor.</summary>
        public SceneObjectDescriptor(
            string objectId,
            string displayName,
            SceneObjectCategory category,
            Collider collider,
            int layer,
            CorePose pose,
            bool isStatic,
            double mass)
        {
            ObjectId = objectId;
            DisplayName = displayName;
            Category = category;
            Collider = collider;
            Layer = layer;
            Pose = pose;
            IsStatic = isStatic;
            Mass = mass;
        }
    }
}
