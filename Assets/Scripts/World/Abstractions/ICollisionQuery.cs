using System.Collections.Generic;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>
    /// Engine-independent collision query contract (M05, stage-R W3). Robot/World algorithms
    /// depend only on this pure interface; the Unity Physics backed world lives in the
    /// <c>RoboSim.Unity</c> adapter assembly and implements it via <c>ICollisionWorld</c>.
    /// </summary>
    public interface ICollisionQuery
    {
        /// <summary>Robot-vs-scene (and robot-vs-other-robot) query at the supplied link poses.</summary>
        CollisionQueryResult QueryRobot(int robotId, IReadOnlyList<CorePose> linkPoses);

        /// <summary>Self-collision query; adjacent links are exempt.</summary>
        CollisionQueryResult QuerySelfCollision(int robotId, IReadOnlyList<CorePose> linkPoses);
    }
}
