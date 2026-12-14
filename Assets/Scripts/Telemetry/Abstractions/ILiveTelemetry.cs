namespace RoboSim.Telemetry.Abstractions
{
    /// <summary>Live telemetry channel updated every sub-step, independent of recording.</summary>
    public interface ILiveTelemetry
    {
        /// <summary>Reads the most recent sample for a robot without allocating.</summary>
        /// <param name="robotId">Robot identifier.</param>
        /// <param name="sample">Most recent sample when one is available.</param>
        /// <returns>True when a sample exists for the requested robot.</returns>
        bool TryGetLatest(int robotId, out TelemetrySample sample);
    }
}
