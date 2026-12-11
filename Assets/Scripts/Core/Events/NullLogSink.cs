namespace RoboSim.Core.Events
{
    /// <summary>Log sink that discards every entry; useful in headless composition and tests.</summary>
    public sealed class NullLogSink : ILogSink
    {
        /// <summary>Shared stateless instance.</summary>
        public static readonly NullLogSink Instance = new NullLogSink();

        /// <inheritdoc/>
        public void Log(LogSeverity severity, string code, string message)
        {
        }
    }
}
