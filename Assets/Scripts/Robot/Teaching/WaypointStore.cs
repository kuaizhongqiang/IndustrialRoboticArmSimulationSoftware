using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;

namespace RoboSim.Robot.Teaching
{
    /// <summary>Ordered waypoint list with record/update/remove/reorder operations (M06 §4.4/§4.5).</summary>
    public sealed class WaypointStore : IWaypointStore
    {
        private readonly int _robotId;
        private readonly IJointMotionSink _sink;
        private readonly IKinematicsSolver _kinematics;
        private readonly ISimulationEventBus _events;
        private readonly List<Waypoint> _waypoints = new List<Waypoint>();

        /// <summary>Constructs a waypoint store for one robot instance.</summary>
        public WaypointStore(
            int robotId,
            IJointMotionSink sink,
            IKinematicsSolver kinematics,
            ISimulationEventBus events = null)
        {
            _robotId = robotId;
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _events = events;
        }

        /// <inheritdoc/>
        public IReadOnlyList<Waypoint> Waypoints => _waypoints;

        /// <inheritdoc/>
        public Result<Waypoint> Record(string name)
        {
            JointVector joints = _sink.Joints;
            var waypoint = new Waypoint(
                "wp_" + Guid.NewGuid().ToString("N"),
                string.IsNullOrEmpty(name) ? $"P{_waypoints.Count + 1}" : name,
                joints,
                _kinematics.ForwardTcp(joints),
                true);
            _waypoints.Add(waypoint);
            _events?.Publish(new WaypointRecordedEvent(_robotId, waypoint.Id, waypoint.Name));
            return Result<Waypoint>.Ok(waypoint);
        }

        /// <inheritdoc/>
        public Result<bool> Update(Waypoint waypoint)
        {
            if (waypoint == null)
            {
                return Result<bool>.Fail(ErrorCodes.M6InvalidProgram, "Waypoint is null.");
            }

            int index = IndexOf(waypoint.Id);
            if (index < 0)
            {
                return Result<bool>.Fail(ErrorCodes.M6IndexOutOfRange,
                    $"Waypoint '{waypoint.Id}' does not exist.");
            }

            Waypoint existing = _waypoints[index];
            existing.Name = waypoint.Name;
            existing.SpeedScale = waypoint.SpeedScale;
            existing.BlendRadius = waypoint.BlendRadius;
            existing.ViaPose = waypoint.ViaPose;
            return Result<bool>.Ok(true);
        }

        /// <inheritdoc/>
        public Result<bool> Remove(string waypointId)
        {
            int index = IndexOf(waypointId);
            if (index < 0)
            {
                return Result<bool>.Fail(ErrorCodes.M6IndexOutOfRange,
                    $"Waypoint '{waypointId}' does not exist.");
            }
            _waypoints.RemoveAt(index);
            return Result<bool>.Ok(true);
        }

        /// <inheritdoc/>
        public Result<bool> Move(string waypointId, int newIndex)
        {
            int index = IndexOf(waypointId);
            if (index < 0)
            {
                return Result<bool>.Fail(ErrorCodes.M6IndexOutOfRange,
                    $"Waypoint '{waypointId}' does not exist.");
            }
            if (newIndex < 0 || newIndex >= _waypoints.Count)
            {
                return Result<bool>.Fail(ErrorCodes.M6IndexOutOfRange,
                    $"New index {newIndex} is outside 0..{_waypoints.Count - 1}.");
            }

            Waypoint waypoint = _waypoints[index];
            _waypoints.RemoveAt(index);
            _waypoints.Insert(newIndex, waypoint);
            return Result<bool>.Ok(true);
        }

        private int IndexOf(string waypointId)
        {
            if (string.IsNullOrEmpty(waypointId))
            {
                return -1;
            }
            for (int index = 0; index < _waypoints.Count; index++)
            {
                if (string.Equals(_waypoints[index].Id, waypointId, StringComparison.Ordinal))
                {
                    return index;
                }
            }
            return -1;
        }
    }
}
