namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>Stateless collision query interface (M5). Callback-based; no static events.</summary>
    public interface ICollisionWorld
    {
        /// <summary>Registers a robot's collision proxies.</summary>
        /// <param name="robotId">Robot identifier.</param>
        /// <param name="colliders">Opaque proxy handles.</param>
        void RegisterRobot(int robotId, object[] colliders);

        /// <summary>Sets whether a robot/object pair is ignored for intended contact.</summary>
        void SetPairIgnored(int robotId, string objectId, bool ignored);
    }
}
