namespace RoboSim.Core.Diagnostics
{
    /// <summary>Stable string error codes. ERR-&lt;module&gt;-&lt;three digits&gt;.</summary>
    public static class ErrorCodes
    {
        /// <summary>Configuration rejected: invalid or missing field.</summary>
        public const string M1ConfigInvalid = "ERR-M1-001";
        /// <summary>IK failed: target unreachable.</summary>
        public const string M2Unreachable = "ERR-M2-001";
        /// <summary>IK failed: solution inconsistent with taught configuration.</summary>
        public const string M2BranchMismatch = "ERR-M2-003";
        /// <summary>Telemetry buffer full; recording stopped.</summary>
        public const string M8BufferFull = "ERR-M8-002";
        /// <summary>Simulation step or frame exceeded budget.</summary>
        public const string M9Performance = "ERR-M9-003";
        /// <summary>Collision layer slots exhausted.</summary>
        public const string M5LayerExhausted = "ERR-M5-003";
        /// <summary>Joint velocity or acceleration limit exceeded during motion.</summary>
        public const string M6Overspeed = "ERR-M6-004";

        /// <summary>Bridge message malformed or unknown.</summary>
        public const string M11MalformedMessage = "ERR-M11-001";
        /// <summary>Bridge missing at startup; fatal.</summary>
        public const string M11BridgeMissing = "ERR-M11-002";
    }
}
