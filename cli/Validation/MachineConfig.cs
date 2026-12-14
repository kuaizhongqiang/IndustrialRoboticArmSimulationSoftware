using System.Collections.Generic;

namespace RoboSim.Cli.Validation
{
    /// <summary>One joint as read from the machine configuration (units as stored: m, deg, deg/s, deg/s^2).</summary>
    public sealed class JointSpec
    {
        /// <summary>Declared <c>index</c> field (0..5).</summary>
        public int Index { get; set; }

        /// <summary>Joint name, e.g. J1.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Joint axis (unit vector expected, parent frame).</summary>
        public double[] Axis { get; set; } = new double[3];

        /// <summary>Joint origin translation relative to the parent link, metres.</summary>
        public double[] OriginXyzM { get; set; } = new double[3];

        /// <summary>Joint origin rotation as URDF rpy, degrees.</summary>
        public double[] OriginRpyDeg { get; set; } = new double[3];

        /// <summary>Lower limit, degrees.</summary>
        public double MinDeg { get; set; }

        /// <summary>Upper limit, degrees.</summary>
        public double MaxDeg { get; set; }

        /// <summary>Maximum velocity, degrees per second.</summary>
        public double MaxVelocityDegPerSec { get; set; }

        /// <summary>Maximum acceleration, degrees per second squared.</summary>
        public double MaxAccelerationDegPerSec2 { get; set; }

        /// <summary>Maximum jerk, degrees per second cubed (may be estimated as 10 x a_max).</summary>
        public double MaxJerkDegPerSec3 { get; set; }

        /// <summary>Rated torque, N·m; null when the vendor does not publish it (Q-12).</summary>
        public double? RatedTorqueNm { get; set; }

        /// <summary>Periodicity flag; null means auto-derived from the travel range.</summary>
        public bool? IsPeriodic { get; set; }

        /// <summary>Travel range, degrees.</summary>
        public double TravelDeg => MaxDeg - MinDeg;
    }

    /// <summary>One link inertia block as read from the machine configuration.</summary>
    public sealed class LinkSpec
    {
        /// <summary>Declared <c>index</c> field.</summary>
        public int Index { get; set; }

        /// <summary>Link name, e.g. link2.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Mass, kg.</summary>
        public double MassKg { get; set; }

        /// <summary>Centre of mass in the link frame, metres.</summary>
        public double[] ComM { get; set; } = new double[3];

        /// <summary>Ixx, Iyy, Izz diagonal terms, kg·m².</summary>
        public double Ixx { get; set; }

        /// <summary>Iyy diagonal term.</summary>
        public double Iyy { get; set; }

        /// <summary>Izz diagonal term.</summary>
        public double Izz { get; set; }

        /// <summary>Ixy product of inertia.</summary>
        public double Ixy { get; set; }

        /// <summary>Ixz product of inertia.</summary>
        public double Ixz { get; set; }

        /// <summary>Iyz product of inertia.</summary>
        public double Iyz { get; set; }

        /// <summary>Determinant of the 3x3 tensor; must be positive (positive definite).</summary>
        public double Determinant =>
            (Ixx * ((Iyy * Izz) - (Iyz * Iyz)))
            - (Ixy * ((Ixy * Izz) - (Iyz * Ixz)))
            + (Ixz * ((Ixy * Iyz) - (Iyy * Ixz)));
    }

    /// <summary>A rigid transform stored as translation + URDF rpy (degrees).</summary>
    public sealed class PoseSpec
    {
        /// <summary>Translation, metres.</summary>
        public double[] XyzM { get; set; } = new double[3];

        /// <summary>Rotation as rpy, degrees (R = Rz(yaw)·Ry(pitch)·Rx(roll)).</summary>
        public double[] RpyDeg { get; set; } = new double[3];
    }

    /// <summary>
    /// Machine configuration as data (M01 schema / data dictionary §2). Every number stays in the
    /// unit written in the file; conversion to SI happens elsewhere.
    /// </summary>
    public sealed class MachineConfig
    {
        /// <summary>Absolute path the config was read from.</summary>
        public string SourcePath { get; set; } = string.Empty;

        /// <summary>Config schema tag; only "1.0" is accepted.</summary>
        public string? SchemaVersion { get; set; }

        /// <summary>Globally unique model id matching ^[A-Za-z0-9_]+$.</summary>
        public string? ModelId { get; set; }

        /// <summary>Display name shown in the UI.</summary>
        public string? DisplayName { get; set; }

        /// <summary>Manufacturer name.</summary>
        public string? Manufacturer { get; set; }

        /// <summary>Variant description (payload / reach).</summary>
        public string? Variant { get; set; }

        /// <summary>Rated payload, kg.</summary>
        public double? RatedPayloadKg { get; set; }

        /// <summary>Whole-arm mass, kg.</summary>
        public double? TotalMassKg { get; set; }

        /// <summary>Static base mass, kg (default 0, used only for the mass check).</summary>
        public double? BaseMassKg { get; set; }

        /// <summary>Repeatability, mm.</summary>
        public double? RepeatabilityMm { get; set; }

        /// <summary>Joints, in index order.</summary>
        public List<JointSpec> Joints { get; } = new List<JointSpec>();

        /// <summary>Links, in index order (may include the static base at index 0).</summary>
        public List<LinkSpec> Links { get; } = new List<LinkSpec>();

        /// <summary>J6 to flange transform; null when the block is missing.</summary>
        public PoseSpec? Flange { get; set; }

        /// <summary>Flange to TCP transform; null when the tool block is missing.</summary>
        public PoseSpec? FlangeToTcp { get; set; }

        /// <summary>Tool name.</summary>
        public string? ToolName { get; set; }

        /// <summary>Payload mass attached at the TCP, kg.</summary>
        public double? ToolPayloadMassKg { get; set; }

        /// <summary>Characteristic length used for manipulability normalisation, m.</summary>
        public double? CharacteristicLengthM { get; set; }

        /// <summary>Manipulability warning threshold.</summary>
        public double? ManipulabilityWarning { get; set; }

        /// <summary>Manipulability fault threshold.</summary>
        public double? ManipulabilityFault { get; set; }

        /// <summary>Calibration provenance string.</summary>
        public string? CalibrationSource { get; set; }

        /// <summary>Mesh root relative to the config file.</summary>
        public string? MeshRoot { get; set; }

        /// <summary>Default material path.</summary>
        public string? Material { get; set; }

        /// <summary>Sum of all link masses present in the file, kg.</summary>
        public double SumLinkMassKg
        {
            get
            {
                double sum = 0d;
                foreach (LinkSpec link in Links)
                {
                    sum += link.MassKg;
                }

                return sum;
            }
        }

        /// <summary>True when Links already contains the static base link at index 0.</summary>
        public bool LinksIncludeBase => Links.Count == 7;
    }

    /// <summary>Outcome of loading and validating one machine configuration.</summary>
    public sealed class MachineConfigResult
    {
        /// <summary>Parsed configuration; may be partially filled when validation failed.</summary>
        public MachineConfig Config { get; set; } = new MachineConfig();

        /// <summary>
        /// Engine model produced by <c>RobotModelLoader</c>; null when the file was rejected.
        /// Shared with <c>sim run</c> so a file is parsed exactly once.
        /// </summary>
        public RoboSim.Robot.Model.Abstractions.IRobotModel? Model { get; set; }

        /// <summary>Findings collected while reading and validating.</summary>
        public ValidationReport Report { get; } = new ValidationReport();

        /// <summary>True when no error severity finding was recorded.</summary>
        public bool Ok => !Report.HasErrors;
    }
}
