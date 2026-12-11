namespace RoboSim.Core.Events
{
    /// <summary>Severity levels for logs and errors.</summary>
    public enum LogSeverity
    {
        /// <summary>State change.</summary>
        Info,
        /// <summary>Recoverable warning.</summary>
        Warning,
        /// <summary>Current command failed.</summary>
        Error,
        /// <summary>Instance unusable.</summary>
        Fatal
    }

    /// <summary>Log sink injected into engine-independent code.</summary>
    public interface ILogSink
    {
        /// <summary>Writes a log entry.</summary>
        /// <param name="severity">Severity.</param>
        /// <param name="code">Stable error code.</param>
        /// <param name="message">Developer-facing message.</param>
        void Log(LogSeverity severity, string code, string message);
    }
}
