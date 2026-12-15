using System;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.World.Collision
{
    /// <summary>
    /// Deterministic robotId to collision-slot map. Slots are 0..3; the lowest free slot is
    /// allocated and released slots are recycled. robotId->slot is never derived arithmetically.
    /// </summary>
    public sealed class RobotLayerAllocator
    {
        private readonly int[] _robotIds = new int[CollisionLayers.RobotSlotCount];

        /// <summary>Creates an allocator with all four slots free.</summary>
        public RobotLayerAllocator()
        {
            for (int slot = 0; slot < _robotIds.Length; slot++)
            {
                _robotIds[slot] = -1;
            }
        }

        /// <summary>Allocates the lowest free slot to <paramref name="robotId"/>.</summary>
        public bool TryAllocate(int robotId, out int slot)
        {
            if (robotId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(robotId), "Robot ids are positive.");
            }

            for (int index = 0; index < _robotIds.Length; index++)
            {
                if (_robotIds[index] == -1)
                {
                    _robotIds[index] = robotId;
                    slot = index;
                    return true;
                }
            }

            slot = -1;
            return false;
        }

        /// <summary>Releases the slot owned by <paramref name="robotId"/>.</summary>
        public void Release(int robotId)
        {
            for (int index = 0; index < _robotIds.Length; index++)
            {
                if (_robotIds[index] == robotId)
                {
                    _robotIds[index] = -1;
                    return;
                }
            }
        }

        /// <summary>Looks up the slot currently owned by <paramref name="robotId"/>.</summary>
        public bool TryGetSlot(int robotId, out int slot)
        {
            for (int index = 0; index < _robotIds.Length; index++)
            {
                if (_robotIds[index] == robotId)
                {
                    slot = index;
                    return true;
                }
            }
            slot = -1;
            return false;
        }
    }
}
