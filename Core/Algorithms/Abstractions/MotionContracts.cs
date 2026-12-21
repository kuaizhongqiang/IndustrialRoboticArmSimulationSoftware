using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;

namespace RoboSim.Robot.Motion.Abstractions
{
    /// <summary>Velocity profile used to time-parameterize a path.</summary>
    public enum VelocityProfileKind
    {
        /// <summary>Constant-acceleration trapezoid (jerk is not limited).</summary>
        Trapezoid = 0,
        /// <summary>Seven-segment jerk-limited S curve.</summary>
        SCurve = 1
    }

    /// <summary>
    /// Cartesian motion constraints. Linear/angular limits are SI: m/s, m/s^2, m/s^3
    /// and rad/s, rad/s^2, rad/s^3.
    /// </summary>
    public readonly struct MotionLimits
    {
        /// <summary>Maximum TCP tangential velocity (m/s).</summary>
        public readonly double MaxVelocity;
        /// <summary>Maximum TCP tangential acceleration (m/s^2).</summary>
        public readonly double MaxAcceleration;
        /// <summary>Maximum TCP tangential jerk (m/s^3).</summary>
        public readonly double MaxJerk;
        /// <summary>Maximum angular velocity (rad/s).</summary>
        public readonly double MaxAngularVelocity;
        /// <summary>Maximum angular acceleration (rad/s^2).</summary>
        public readonly double MaxAngularAcceleration;
        /// <summary>Maximum angular jerk (rad/s^3).</summary>
        public readonly double MaxAngularJerk;

        /// <summary>Constructs a set of Cartesian motion limits.</summary>
        public MotionLimits(
            double maxVelocity,
            double maxAcceleration,
            double maxJerk,
            double maxAngularVelocity,
            double maxAngularAcceleration,
            double maxAngularJerk)
        {
            MaxVelocity = maxVelocity;
            MaxAcceleration = maxAcceleration;
            MaxJerk = maxJerk;
            MaxAngularVelocity = maxAngularVelocity;
            MaxAngularAcceleration = maxAngularAcceleration;
            MaxAngularJerk = maxAngularJerk;
        }
    }

    /// <summary>
    /// One trajectory sample. All values are the exact values of the trajectory at the evaluated
    /// time (no interpolation is applied by the caller).
    /// </summary>
    public readonly struct MotionSample
    {
        /// <summary>Joint angles (rad).</summary>
        public readonly JointVector Joints;
        /// <summary>Joint velocities (rad/s).</summary>
        public readonly JointVector JointVelocities;
        /// <summary>Joint accelerations (rad/s^2).</summary>
        public readonly JointVector JointAccelerations;
        /// <summary>TCP pose (m, rad) consistent with <see cref="Joints"/>.</summary>
        public readonly Pose TcpPose;

        /// <summary>Constructs a motion sample.</summary>
        public MotionSample(
            JointVector joints,
            JointVector jointVelocities,
            JointVector jointAccelerations,
            Pose tcpPose)
        {
            Joints = joints;
            JointVelocities = jointVelocities;
            JointAccelerations = jointAccelerations;
            TcpPose = tcpPose;
        }
    }

    /// <summary>
    /// Time-parameterized trajectory. Evaluation is a pure function of time: it never reads a
    /// clock and repeated calls with the same time return bit-identical values.
    /// </summary>
    public interface ITrajectory
    {
        /// <summary>Motion duration in seconds; excludes waits between segments.</summary>
        double Duration { get; }

        /// <summary>True when <paramref name="time"/> is at or beyond <see cref="Duration"/>.</summary>
        bool IsFinished(double time);

        /// <summary>
        /// Evaluates the trajectory at <paramref name="time"/> (s). Times outside [0, Duration]
        /// are clamped; no exception is thrown and no heap allocation is performed.
        /// </summary>
        MotionSample Evaluate(double time);

        /// <summary>
        /// Evaluates only joint-space state at <paramref name="time"/> (s) without computing the
        /// TCP pose (P-15 / #110): the caller owns a single per-step FK. No heap allocation.
        /// </summary>
        /// <param name="time">Trajectory time (s); clamped to [0, Duration].</param>
        /// <param name="joints">Joint angles (rad).</param>
        /// <param name="velocities">Joint velocities (rad/s).</param>
        /// <param name="accelerations">Joint accelerations (rad/s^2).</param>
        void EvaluateJoints(
            double time,
            out JointVector joints,
            out JointVector velocities,
            out JointVector accelerations);
    }

    /// <summary>
    /// Resumable planning job (P-13 / #108). <see cref="Step"/> performs at most the supplied
    /// number of work units (IK evaluations and refinement/acceptance edge checks) and returns
    /// true when the job has finished (successfully or with a failure in <see cref="Result"/>).
    /// </summary>
    public interface IPlanJob
    {
        /// <summary>True once the job finished (success or failure).</summary>
        bool IsComplete { get; }

        /// <summary>Final result; only valid when <see cref="IsComplete"/> is true.</summary>
        Result<ITrajectory> Result { get; }

        /// <summary>Advances the job by at most the given work-unit budget; returns true when complete.</summary>
        /// <param name="maxIkEvaluations">Maximum IK evaluations / refinement edge checks for this call.</param>
        bool Step(int maxIkEvaluations);

        /// <summary>Abandons an unfinished job and releases any internal workspace.</summary>
        void Cancel();
    }

    /// <summary>Plans joint-space and Cartesian trajectories.</summary>
    public interface IMotionPlanner
    {
        /// <summary>
        /// Plans a synchronized joint-space move. All moving joints start and finish together at
        /// their own velocity/acceleration/jerk limits.
        /// </summary>
        /// <param name="kinematics">Solver used to report the TCP pose for each sample.</param>
        /// <param name="from">Start joint angles (rad).</param>
        /// <param name="to">Target joint angles (rad).</param>
        /// <param name="maxVelocity">Per-joint maximum velocity (rad/s).</param>
        /// <param name="maxAcceleration">Per-joint maximum acceleration (rad/s^2).</param>
        /// <param name="maxJerk">Per-joint maximum jerk (rad/s^3).</param>
        /// <param name="kind">Velocity profile.</param>
        Result<ITrajectory> PlanJoint(
            IKinematicsSolver kinematics,
            JointVector from,
            JointVector to,
            JointVector maxVelocity,
            JointVector maxAcceleration,
            JointVector maxJerk,
            VelocityProfileKind kind);

        /// <summary>
        /// Plans a Cartesian straight-line move. Position follows the segment; orientation is
        /// interpolated with SLERP. <paramref name="startJoints"/> seeds the inverse solution and
        /// keeps the selected branch continuous along the path.
        /// </summary>
        Result<ITrajectory> PlanLinear(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind);

        /// <summary>
        /// Plans a Cartesian circular move through a via pose. Orientation is interpolated with
        /// piecewise SLERP so the via orientation is honored.
        /// </summary>
        Result<ITrajectory> PlanCircular(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose via,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind);

        /// <summary>Creates a resumable joint-space planning job (completes without IK work).</summary>
        IPlanJob BeginPlanJoint(
            IKinematicsSolver kinematics,
            JointVector from,
            JointVector to,
            JointVector maxVelocity,
            JointVector maxAcceleration,
            JointVector maxJerk,
            VelocityProfileKind kind);

        /// <summary>Creates a resumable Cartesian straight-line planning job.</summary>
        IPlanJob BeginPlanLinear(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind);

        /// <summary>Creates a resumable Cartesian circular planning job.</summary>
        IPlanJob BeginPlanCircular(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose via,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind);

        /// <summary>Releases a trajectory's planning workspace back to the planner pool (idempotent).</summary>
        void Release(ITrajectory trajectory);
    }
}
