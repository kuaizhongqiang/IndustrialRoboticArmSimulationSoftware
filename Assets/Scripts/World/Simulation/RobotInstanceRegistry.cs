using System;
using System.Collections.Generic;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.World.Simulation
{
    /// <summary>Deterministic robot instance registry; always ordered by ascending robotId.</summary>
    public sealed class RobotInstanceRegistry : IRobotInstanceRegistry
    {
        private readonly List<IRobotInstance> _instances = new List<IRobotInstance>();

        /// <inheritdoc/>
        public void Register(IRobotInstance instance)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            int index = _instances.BinarySearch(instance, InstanceIdComparer.Instance);
            if (index >= 0)
            {
                throw new InvalidOperationException($"Robot {instance.RobotId} is already registered.");
            }
            _instances.Add(instance);
            _instances.Sort(InstanceIdComparer.Instance);
        }

        /// <inheritdoc/>
        public bool Unregister(int robotId)
        {
            int index = _instances.FindIndex(i => i.RobotId == robotId);
            if (index < 0) return false;
            _instances.RemoveAt(index);
            return true;
        }

        /// <inheritdoc/>
        public IRobotInstance Get(int robotId)
        {
            int index = _instances.FindIndex(i => i.RobotId == robotId);
            return index < 0 ? null : _instances[index];
        }

        /// <inheritdoc/>
        public IReadOnlyList<IRobotInstance> SnapshotOrdered() => _instances.ToArray();

        private sealed class InstanceIdComparer : IComparer<IRobotInstance>
        {
            public static readonly InstanceIdComparer Instance = new InstanceIdComparer();
            public int Compare(IRobotInstance x, IRobotInstance y) => x.RobotId.CompareTo(y.RobotId);
        }
    }
}
