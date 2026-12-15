using RoboSim.Core;
using RoboSim.Core.Numerics;

namespace RoboSim.Robot.Dynamics.Abstractions
{
    /// <summary>Payload attached at the TCP. Mass is in kilograms, center of mass in the TCP frame.</summary>
    public readonly struct PayloadState
    {
        /// <summary>Payload mass (kg). Must be non-negative.</summary>
        public readonly double Mass;
        /// <summary>Payload center of mass in the TCP frame (m).</summary>
        public readonly Double3 CenterOfMass;
        /// <summary>True when the payload is attached and contributes to the dynamics.</summary>
        public readonly bool IsAttached;

        /// <summary>Constructs a payload state.</summary>
        public PayloadState(double mass, Double3 centerOfMass, bool isAttached)
        {
            Mass = mass;
            CenterOfMass = centerOfMass;
            IsAttached = isAttached;
        }

        /// <summary>No payload.</summary>
        public static PayloadState None => new PayloadState(0d, Double3.Zero, false);
    }

    /// <summary>
    /// Optional joint friction. <see cref="Viscous"/> is in N·m·s/rad and <see cref="Coulomb"/>
    /// in N·m; both arrays hold six values in J1..J6 order.
    /// </summary>
    public readonly struct FrictionParameters
    {
        /// <summary>Viscous coefficients (N·m·s/rad), six entries.</summary>
        public readonly double[] Viscous;
        /// <summary>Coulomb torque magnitudes (N·m), six entries.</summary>
        public readonly double[] Coulomb;

        /// <summary>Constructs friction parameters.</summary>
        public FrictionParameters(double[] viscous, double[] coulomb)
        {
            Viscous = viscous;
            Coulomb = coulomb;
        }

        /// <summary>Zero friction.</summary>
        public static FrictionParameters None => new FrictionParameters(new double[6], new double[6]);
    }

    /// <summary>Dynamics configuration exposed by <see cref="IInverseDynamics"/>.</summary>
    public interface IDynamicsOptions
    {
        /// <summary>Gravity vector in the base frame (m/s^2); default (0, 0, -9.81).</summary>
        Double3 Gravity { get; }

        /// <summary>True when joint friction is added to the computed torque.</summary>
        bool FrictionEnabled { get; }

        /// <summary>Friction coefficients; used only when <see cref="FrictionEnabled"/> is true.</summary>
        FrictionParameters Friction { get; }
    }

    /// <summary>
    /// Inverse dynamics for a six-axis serial robot. All methods are pure functions of their
    /// arguments; the returned torque is the link-side joint-output torque (no gear ratio or
    /// rotor inertia).
    /// </summary>
    public interface IInverseDynamics
    {
        /// <summary>
        /// Computes joint torques (N·m) for the given state. Fails only for illegal inputs
        /// (payload mass, non-finite results); normal states always succeed.
        /// </summary>
        Result<JointVector> Compute(
            JointVector joints,
            JointVector velocities,
            JointVector accelerations,
            PayloadState payload);

        /// <summary>Gravity-only torque (N·m) at zero velocity and acceleration.</summary>
        JointVector GravityTorque(JointVector joints, PayloadState payload);

        /// <summary>Mass matrix M(q) in kg·m^2 (6x6, row-major [row, column]).</summary>
        double[,] MassMatrix(JointVector joints, PayloadState payload);

        /// <summary>Active dynamics configuration.</summary>
        IDynamicsOptions Options { get; }
    }

    /// <summary>Result of the payload overload check (FR-M4-05).</summary>
    public readonly struct OverloadStatus
    {
        /// <summary>True when the attached payload exceeds the rated payload plus tolerance.</summary>
        public readonly bool IsOverloaded;
        /// <summary>Attached payload mass (kg); zero when detached.</summary>
        public readonly double PayloadMass;
        /// <summary>Rated payload of the robot model (kg).</summary>
        public readonly double RatedPayload;
        /// <summary>Payload mass divided by rated payload; zero when detached.</summary>
        public readonly double Ratio;
        /// <summary>Distance of the payload center of mass from the flange (m).</summary>
        public readonly double CenterOfMassDistanceM;
        /// <summary>True when the payload center of mass is farther than the configured limit.</summary>
        public readonly bool IsCenterOfMassOutOfRange;

        /// <summary>Constructs an overload status.</summary>
        public OverloadStatus(
            bool isOverloaded,
            double payloadMass,
            double ratedPayload,
            double ratio,
            double centerOfMassDistanceM,
            bool isCenterOfMassOutOfRange)
        {
            IsOverloaded = isOverloaded;
            PayloadMass = payloadMass;
            RatedPayload = ratedPayload;
            Ratio = ratio;
            CenterOfMassDistanceM = centerOfMassDistanceM;
            IsCenterOfMassOutOfRange = isCenterOfMassOutOfRange;
        }
    }
}
