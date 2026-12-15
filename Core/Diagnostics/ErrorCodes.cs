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
        /// <summary>IK failed: target pose is outside the workspace.</summary>
        public const string M2Unreachable = "ERR-M2-001";
        /// <summary>FK input joints exceed limits; diagnostics only, FK still computes.</summary>
        public const string M2JointLimit = "ERR-M2-002";
        /// <summary>IK failed: geometric branches exist but none is legal (all out of limits or singular).</summary>
        public const string M2NoValidBranch = "ERR-M2-003";
        /// <summary>Input quaternion was not unit length; normalized and logged as a warning.</summary>
        public const string M2QuaternionNotUnit = "ERR-M2-004";
        /// <summary>Kinematics produced NaN or infinity.</summary>
        public const string M2Numerical = "ERR-M2-005";
        /// <summary>Motion target coincides with the start point.</summary>
        public const string M3Coincident = "ERR-M3-001";
        /// <summary>Circular motion: the three points are collinear.</summary>
        public const string M3Collinear = "ERR-M3-002";
        /// <summary>Motion planning parameters are non-positive or non-finite.</summary>
        public const string M3InvalidParameters = "ERR-M3-003";
        /// <summary>No feasible velocity profile: path cannot satisfy joint limits.</summary>
        public const string M3Infeasible = "ERR-M3-004";
        /// <summary>Dynamics parameters are not ready (missing links or joints).</summary>
        public const string M4ParamsNotReady = "ERR-M4-001";
        /// <summary>Payload mass is negative or non-finite.</summary>
        public const string M4InvalidPayload = "ERR-M4-002";
        /// <summary>Dynamics produced NaN or infinity.</summary>
        public const string M4Numerical = "ERR-M4-003";
        /// <summary>CSV export failed: the target path is not writable.</summary>
        public const string M8ExportFailed = "ERR-M8-001";
        /// <summary>Telemetry buffer full; recording stopped.</summary>
        public const string M8BufferFull = "ERR-M8-002";
        /// <summary>Robot id is invalid or already registered.</summary>
        public const string M9InvalidRobotId = "ERR-M9-001";
        /// <summary>Simulation step or frame exceeded budget.</summary>
        public const string M9Performance = "ERR-M9-003";
        /// <summary>Collision world not initialized or robot not registered.</summary>
        public const string M5NotInitialized = "ERR-M5-001";
        /// <summary>Scene object or robot collider reference is null/invalid.</summary>
        public const string M5NullReference = "ERR-M5-002";
        /// <summary>Collision layer slots exhausted.</summary>
        public const string M5LayerExhausted = "ERR-M5-003";
        /// <summary>Playback rejected because the program is empty.</summary>
        public const string M6EmptyProgram = "ERR-M6-001";
        /// <summary>Waypoint index is out of range.</summary>
        public const string M6IndexOutOfRange = "ERR-M6-002";
        /// <summary>Playback was aborted by a safety violation.</summary>
        public const string M6SafetyAbort = "ERR-M6-003";
        /// <summary>Joint velocity or acceleration limit exceeded during motion.</summary>
        public const string M6Overspeed = "ERR-M6-004";
        /// <summary>Program file is malformed or has an unsupported schema version.</summary>
        public const string M6InvalidProgram = "ERR-M6-005";
        /// <summary>Program file is missing or unreadable.</summary>
        public const string M6FileNotFound = "ERR-M6-006";
        /// <summary>MoveC instruction is missing its via pose.</summary>
        public const string M6MissingVia = "ERR-M6-007";

        /// <summary>Bridge message malformed or unknown.</summary>
        public const string M11MalformedMessage = "ERR-M11-001";
        /// <summary>Bridge missing at startup; fatal.</summary>
        public const string M11BridgeMissing = "ERR-M11-002";
    }
}
