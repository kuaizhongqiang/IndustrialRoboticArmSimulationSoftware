using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Kinematics.Abstractions
{
    /// <summary>
    /// Calibrated manipulability profile for one robot model. When <see cref="IsCalibrated"/>
    /// is false, warning/fault thresholds are not applied.
    /// </summary>
    public readonly struct KinematicsProfile
    {
        /// <summary>Characteristic length used to normalize translational Jacobian rows (m).</summary>
        public readonly double CharacteristicLengthM;
        /// <summary>Manipulability below this value is near-singular.</summary>
        public readonly double ManipulabilityWarning;
        /// <summary>Manipulability below this value is singular.</summary>
        public readonly double ManipulabilityFault;
        /// <summary>True when the thresholds were calibrated for this model.</summary>
        public readonly bool IsCalibrated;
        /// <summary>Sampling method, point count, date, and VERIFY.md reference.</summary>
        public readonly string CalibrationSource;

        /// <summary>Constructs a profile.</summary>
        public KinematicsProfile(
            double characteristicLengthM,
            double manipulabilityWarning,
            double manipulabilityFault,
            bool isCalibrated,
            string calibrationSource)
        {
            CharacteristicLengthM = characteristicLengthM;
            ManipulabilityWarning = manipulabilityWarning;
            ManipulabilityFault = manipulabilityFault;
            IsCalibrated = isCalibrated;
            CalibrationSource = calibrationSource;
        }

        /// <summary>Uncalibrated profile; thresholds are disabled.</summary>
        public static KinematicsProfile Uncalibrated => new KinematicsProfile(0d, 0d, 0d, false, null);
    }

    /// <summary>Singularity thresholds. Defaults mirror the data dictionary (simulation.json ik.*).</summary>
    public readonly struct KinematicsOptions
    {
        /// <summary>Wrist singularity threshold on |sin q5| (rad, approximately 1 degree).</summary>
        public readonly double WristSingularityEpsilonRad;
        /// <summary>Shoulder singularity threshold on wrist-center radial distance (m).</summary>
        public readonly double ShoulderSingularityEpsilonM;
        /// <summary>Elbow singularity threshold on the geometric elbow angle (rad).</summary>
        public readonly double ElbowSingularityEpsilonRad;

        /// <summary>Constructs options.</summary>
        public KinematicsOptions(
            double wristSingularityEpsilonRad,
            double shoulderSingularityEpsilonM,
            double elbowSingularityEpsilonRad)
        {
            WristSingularityEpsilonRad = wristSingularityEpsilonRad;
            ShoulderSingularityEpsilonM = shoulderSingularityEpsilonM;
            ElbowSingularityEpsilonRad = elbowSingularityEpsilonRad;
        }

        /// <summary>Default thresholds from the data dictionary.</summary>
        public static KinematicsOptions Default => new KinematicsOptions(0.0175d, 0.01d, 0.0175d);
    }

    /// <summary>All analytic inverse solutions plus the selected index.</summary>
    public readonly struct InverseSolutionSet
    {
        private readonly IReadOnlyList<JointVector> _solutions;

        /// <summary>Constructs a solution set.</summary>
        public InverseSolutionSet(IReadOnlyList<JointVector> solutions, int selectedIndex)
        {
            _solutions = solutions;
            SelectedIndex = selectedIndex;
        }

        /// <summary>All geometric solutions, sorted lexicographically J1..J6; empty on failure.</summary>
        public IReadOnlyList<JointVector> Solutions => _solutions;

        /// <summary>Index of the selected limit-valid solution, or -1 when none.</summary>
        public int SelectedIndex { get; }

        /// <summary>Selected solution, or default when <see cref="SelectedIndex"/> is -1.</summary>
        public JointVector Selected =>
            SelectedIndex >= 0 && _solutions != null ? _solutions[SelectedIndex] : default;
    }

    /// <summary>Kind of kinematic singularity.</summary>
    public enum SingularityKind
    {
        /// <summary>Not singular.</summary>
        None,
        /// <summary>Wrist singularity (q5 near zero).</summary>
        Wrist,
        /// <summary>Shoulder singularity (wrist center near J1 axis).</summary>
        Shoulder,
        /// <summary>Elbow singularity (arm straight or folded).</summary>
        Elbow
    }

    /// <summary>Singularity evaluation. This is the only threshold source for M6/M10.</summary>
    public readonly struct SingularityReport
    {
        /// <summary>True when near a singularity (warning: slow down).</summary>
        public readonly bool IsNearSingular;
        /// <summary>True when at a singularity (Cartesian motion blocked).</summary>
        public readonly bool IsSingular;
        /// <summary>Most severe singularity kind.</summary>
        public readonly SingularityKind Kind;
        /// <summary>Jacobian condition number sigma_max / sigma_min.</summary>
        public readonly double ConditionNumber;
        /// <summary>Normalized manipulability w = sqrt(det(J'J'^T)).</summary>
        public readonly double Manipulability;
        /// <summary>Minimum normalized margin across criteria; below 1 means warning zone.</summary>
        public readonly double Margin;

        /// <summary>Constructs a report.</summary>
        public SingularityReport(
            bool isNearSingular,
            bool isSingular,
            SingularityKind kind,
            double conditionNumber,
            double manipulability,
            double margin)
        {
            IsNearSingular = isNearSingular;
            IsSingular = isSingular;
            Kind = kind;
            ConditionNumber = conditionNumber;
            Manipulability = manipulability;
            Margin = margin;
        }

        /// <summary>Non-singular report with unit margin.</summary>
        public static SingularityReport None => new SingularityReport(
            false, false, SingularityKind.None, 1d, double.PositiveInfinity, double.PositiveInfinity);
    }

    /// <summary>Joint-limit evaluation.</summary>
    public readonly struct LimitReport
    {
        /// <summary>True when all joints are within limits (boundary included).</summary>
        public readonly bool IsWithinLimits;
        /// <summary>Violating joint index, or -1.</summary>
        public readonly int ViolatingJoint;
        /// <summary>Signed violation in radians; positive means above the upper limit.</summary>
        public readonly double ViolationAmount;

        /// <summary>Constructs a report.</summary>
        public LimitReport(bool isWithinLimits, int violatingJoint, double violationAmount)
        {
            IsWithinLimits = isWithinLimits;
            ViolatingJoint = violatingJoint;
            ViolationAmount = violationAmount;
        }

        /// <summary>Within-limits report.</summary>
        public static LimitReport Within => new LimitReport(true, -1, 0d);

        /// <summary>Builds a violation report.</summary>
        public static LimitReport Violation(int joint, double amount) => new LimitReport(false, joint, amount);
    }

    /// <summary>Pure six-axis kinematics solver. Implementations must be stateless and allocation-free on hot paths.</summary>
    public interface IKinematicsSolver
    {
        /// <summary>Forward kinematics: joints to flange pose; writes six link poses (non-hot path).</summary>
        Pose Forward(JointVector joints, out Pose[] linkPoses);

        /// <summary>Forward kinematics hot path; the caller supplies a buffer of at least six poses.</summary>
        Pose Forward(JointVector joints, Pose[] linkPosesBuffer);

        /// <summary>Forward kinematics to TCP (flange * Tool.FlangeToTcp).</summary>
        Pose ForwardTcp(JointVector joints);

        /// <summary>Inverse kinematics from a TCP pose; returns 0-8 analytic branches.</summary>
        Result<InverseSolutionSet> Inverse(Pose tcpPose, JointVector currentJoints);

        /// <summary>Geometric Jacobian in the base frame at the TCP.</summary>
        Jacobian ComputeJacobian(JointVector joints);

        /// <summary>Normalized manipulability at the TCP.</summary>
        double Manipulability(JointVector joints);

        /// <summary>Singularity evaluation; sole threshold source for M6/M10.</summary>
        SingularityReport EvaluateSingularity(JointVector joints);

        /// <summary>Joint-limit evaluation with a 1e-9 rad boundary tolerance.</summary>
        LimitReport CheckLimits(JointVector joints);
    }

    /// <summary>Selects one solution from the analytic set.</summary>
    public interface IInverseSolutionSelector
    {
        /// <summary>Returns the selected index, or -1 when no solution is within limits.</summary>
        int Select(IReadOnlyList<JointVector> solutions, JointVector current, IRobotModel model);
    }
}
