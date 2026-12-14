using System;

namespace RoboSim.Cli.Infrastructure
{
    /// <summary>Build identity and protocol constants shared by every command.</summary>
    public static class CliInfo
    {
        /// <summary>Control-channel protocol tag written to port.json and returned by /health.</summary>
        public const string Protocol = "robo-control/1";

        /// <summary>Content type required for cursor based command / result / event pull (M12 §4.1).</summary>
        public const string NdJsonContentType = "application/x-ndjson";

        /// <summary>Default control-channel port (M12 §3).</summary>
        public const int DefaultPort = 8766;

        /// <summary>Port auto-scan upper bound, inclusive (M12 §3: 8766..8799).</summary>
        public const int MaxPort = 8799;

        /// <summary>Bounded ring capacity for commands, results and events (M12 §4.1).</summary>
        public const int RingCapacity = 2000;

        /// <summary>Command idempotency window in seconds (M12 §5).</summary>
        public const int IdempotencyWindowSeconds = 300;

        /// <summary>Engine command pull period used for liveness accounting (M12 §3: 500 ms).</summary>
        public const int EnginePullPeriodMs = 500;

        /// <summary>Instance is considered stale after this many seconds without a heartbeat.</summary>
        public const int InstanceStaleSeconds = 15;

        /// <summary>Assembly version, major.minor.patch.</summary>
        public static string Version =>
            typeof(CliInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
