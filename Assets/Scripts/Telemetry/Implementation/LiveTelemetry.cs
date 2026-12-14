using System.Collections.Generic;
using RoboSim.Telemetry.Abstractions;

namespace RoboSim.Telemetry.Implementation
{
    /// <summary>
    /// Live telemetry channel that keeps only the most recent sample per robot.
    /// Reads and updates are allocation-free once a robot id has been seen once.
    /// </summary>
    public sealed class LiveTelemetry : ILiveTelemetry
    {
        private readonly Dictionary<int, TelemetrySample> _latest =
            new Dictionary<int, TelemetrySample>();

        /// <summary>
        /// Stores a new latest sample for a robot, overwriting any previous value.
        /// Only the first write for a robot id allocates a dictionary entry.
        /// </summary>
        /// <param name="robotId">Robot identifier used as the channel key.</param>
        /// <param name="sample">Sample to store.</param>
        public void Update(int robotId, in TelemetrySample sample)
        {
            _latest[robotId] = sample;
        }

        /// <summary>
        /// Reads the most recent sample recorded for a robot.
        /// </summary>
        /// <param name="robotId">Robot identifier used as the channel key.</param>
        /// <param name="sample">Most recent sample when one exists.</param>
        /// <returns>True when at least one sample has been stored for the robot.</returns>
        public bool TryGetLatest(int robotId, out TelemetrySample sample)
        {
            return _latest.TryGetValue(robotId, out sample);
        }
    }
}
