using System.Collections.Generic;

namespace RoboSim.World.Simulation.Abstractions
{
    /// <summary>Minimal view of a robot instance visible to the simulation world.</summary>
    public interface IRobotInstance
    {
        /// <summary>Stable robot identifier.</summary>
        int RobotId { get; }
        /// <summary>Executes one fixed simulation step.</summary>
        /// <param name="deltaTime">Fixed step duration in seconds.</param>
        void Step(double deltaTime);
    }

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
