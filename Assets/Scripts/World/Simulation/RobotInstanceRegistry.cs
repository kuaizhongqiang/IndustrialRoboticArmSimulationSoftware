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
        // Cached ordered array rebuilt only on register/unregister so SnapshotOrdered allocates
        // nothing on the fixed-step path (P-14 / #109).
        private IRobotInstance[] _ordered = Array.Empty<IRobotInstance>();

        /// <inheritdoc/>
        public void Register(IRobotInstance instance)
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            int index = _instances.BinarySearch(instance, InstanceIdComparer.Instance);
            if (index >= 0)
            {
                throw new InvalidOperationException($"Robot {instance.RobotId} is already registered.");
            }
            int insertAt = ~index;
            if (insertAt < 0) insertAt = 0;
            if (insertAt > _instances.Count) insertAt = _instances.Count;
            _instances.Insert(insertAt, instance);
            RebuildOrdered();
        }

        /// <inheritdoc/>
        public bool Unregister(int robotId)
        {
            int index = IndexOf(robotId);
            if (index < 0) return false;
            _instances.RemoveAt(index);
            RebuildOrdered();
            return true;
        }

        /// <inheritdoc/>
        public IRobotInstance Get(int robotId)
        {
            int index = IndexOf(robotId);
            return index < 0 ? null : _instances[index];
        }

        /// <inheritdoc/>
        public IReadOnlyList<IRobotInstance> SnapshotOrdered() => _ordered;

        private int IndexOf(int robotId)
        {
            for (int index = 0; index < _instances.Count; index++)
            {
                if (_instances[index].RobotId == robotId)
                {
                    return index;
                }
            }
            return -1;
        }

        private void RebuildOrdered()
        {
            _ordered = _instances.ToArray();
        }

        private sealed class InstanceIdComparer : IComparer<IRobotInstance>
        {
            public static readonly InstanceIdComparer Instance = new InstanceIdComparer();
            public int Compare(IRobotInstance x, IRobotInstance y) => x.RobotId.CompareTo(y.RobotId);
        }
    }
}
