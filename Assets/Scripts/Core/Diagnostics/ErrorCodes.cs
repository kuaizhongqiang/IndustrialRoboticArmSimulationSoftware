namespace RoboSim.Core.Diagnostics
{
    /// <summary>Stable string error codes. ERR-&lt;module&gt;-&lt;three digits&gt;.</summary>
    public static class ErrorCodes
    {
        /// <summary>Configuration rejected: invalid or missing field (V-01).</summary>
        public const string M1ConfigInvalid = "ERR-M1-001";
        /// <summary>Unsupported schema version (V-02).</summary>
        public const string M1UnsupportedSchema = "ERR-M1-002";
        /// <summary>Joint count or index mismatch (V-03/V-04).</summary>
        public const string M1JointCount = "ERR-M1-003";
        /// <summary>Invalid joint limit or velocity/acceleration (V-05/V-06/V-12).</summary>
        public const string M1InvalidJointLimit = "ERR-M1-004";
        /// <summary>Invalid link inertia or payload (V-07/V-08/V-11).</summary>
        public const string M1InvalidInertia = "ERR-M1-005";
        /// <summary>Mesh resource missing (V-09).</summary>
        public const string M1MeshMissing = "ERR-M1-006";
        /// <summary>Prefab joint/link count mismatch (V-09).</summary>
        public const string M1PrefabMismatch = "ERR-M1-007";
        /// <summary>Mass check exceeds tolerance (V-10, warning).</summary>
        public const string M1MassCheck = "ERR-M1-008";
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
