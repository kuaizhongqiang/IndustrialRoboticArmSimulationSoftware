using RoboSim.Core.Numerics;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>Explicit mutation channel for scene objects; collision queries never mutate.</summary>
    public interface ISceneObjectController
    {
        /// <summary>Sets the world pose of a registered object.</summary>
        void SetPose(string objectId, Pose worldPose);

        /// <summary>Enables or disables collision for a registered object.</summary>
        void SetCollisionEnabled(string objectId, bool enabled);

        /// <summary>Marks one robot/object pair as intentionally in contact (grasp, weld).</summary>
        void SetPairIgnored(int robotId, string objectId, bool ignored);
    }
}
