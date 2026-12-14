using RoboSim.Core.Events;
using UnityEngine;

namespace RoboSim.App.Bootstrap
{
    /// <summary>Routes engine log entries to the Unity console with a stable module prefix.</summary>
    public sealed class UnityLogSink : ILogSink
    {
        /// <inheritdoc/>
        public void Log(LogSeverity severity, string code, string message)
        {
            string line = "[" + code + "] " + message;
            switch (severity)
            {
                case LogSeverity.Error:
                case LogSeverity.Fatal:
                    Debug.LogError(line);
                    break;
                case LogSeverity.Warning:
                    Debug.LogWarning(line);
                    break;
                default:
                    Debug.Log(line);
                    break;
            }
        }
    }
}
