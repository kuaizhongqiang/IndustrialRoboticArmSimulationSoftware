using System.Collections.Generic;
using RoboSim.Robot.Instance.Abstractions;

namespace RoboSim.World.Simulation.Abstractions
{
    /// <summary>Registry of live robot instances, ordered by robotId.</summary>
    public interface IRobotInstanceRegistry
    {
        /// <summary>Registers an instance.</summary>
        void Register(IRobotInstance instance);

        /// <summary>Unregisters an instance by id.</summary>
        bool Unregister(int robotId);

        /// <summary>Gets an instance by id.</summary>
        IRobotInstance Get(int robotId);

        /// <summary>Returns instances ordered by ascending robotId.</summary>
        IReadOnlyList<IRobotInstance> SnapshotOrdered();
    }
}
