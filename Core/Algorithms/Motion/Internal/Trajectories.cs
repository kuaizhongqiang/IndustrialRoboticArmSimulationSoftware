using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Motion.Abstractions;

namespace RoboSim.Robot.Motion.Internal
{
    /// <summary>Immutable time-parameterized joint-space trajectory.</summary>
    internal sealed class JointTrajectory : ITrajectory
    {
        private readonly IKinematicsSolver _kinematics;
        private readonly JointVector _from;
        private readonly JointVector _delta;
        private readonly VelocityProfile _profile;

        internal JointTrajectory(
            IKinematicsSolver kinematics,
            JointVector from,
            JointVector delta,
            VelocityProfile profile)
        {
            _kinematics = kinematics;
            _from = from;
            _delta = delta;
            _profile = profile;
        }

        /// <inheritdoc/>
        public double Duration => _profile == null ? 0d : _profile.Duration;

        /// <inheritdoc/>
        public bool IsFinished(double time) => _profile == null || time >= Duration;

        /// <inheritdoc/>
        public MotionSample Evaluate(double time)
        {
            EvaluateJoints(time, out JointVector joints, out JointVector velocities, out JointVector accelerations);
            return new MotionSample(joints, velocities, accelerations, _kinematics.ForwardTcp(joints));
        }

        /// <inheritdoc/>
        public void EvaluateJoints(
            double time,
            out JointVector joints,
            out JointVector velocities,
            out JointVector accelerations)
        {
            if (_profile == null)
            {
                joints = _from;
                velocities = JointVector.Zero;
                accelerations = JointVector.Zero;
                return;
            }

            _profile.Evaluate(time, out double u, out double uVelocity, out double uAcceleration);
            joints = _from.Add(_delta.Scale(u));
            velocities = _delta.Scale(uVelocity);
            accelerations = _delta.Scale(uAcceleration);
        }
    }

    /// <summary>
    /// Immutable Cartesian trajectory backed by sampled joint values. Joint values follow the
    /// Cartesian path within the plan-time deviation gate; the TCP pose is the forward
    /// kinematics of those joints, so pose and joints are always consistent.
    /// </summary>
    internal sealed class CartesianTrajectory : ITrajectory
    {
        private readonly IKinematicsSolver _kinematics;
        private readonly JointPathSampler _path;
        private readonly VelocityProfile _profile;

        internal CartesianTrajectory(
            IKinematicsSolver kinematics,
            JointPathSampler path,
            VelocityProfile profile)
        {
            _kinematics = kinematics;
            _path = path;
            _profile = profile;
        }

        /// <inheritdoc/>
        public double Duration => _profile.Duration;

        /// <inheritdoc/>
        public bool IsFinished(double time) => time >= Duration;

        internal void ReleaseWorkspace(System.Collections.Generic.Stack<JointPathWorkspace> pool) =>
            _path.ReleaseWorkspace(pool);

        /// <inheritdoc/>
        public MotionSample Evaluate(double time)
        {
            EvaluateJoints(time, out JointVector joints, out JointVector velocities, out JointVector accelerations);
            return new MotionSample(joints, velocities, accelerations, _kinematics.ForwardTcp(joints));
        }

        /// <inheritdoc/>
        public void EvaluateJoints(
            double time,
            out JointVector joints,
            out JointVector velocities,
            out JointVector accelerations)
        {
            _profile.Evaluate(time, out double u, out double uVelocity, out double uAcceleration);
            _path.Evaluate(u, out joints, out JointVector derivatives, out JointVector secondDerivatives);

            velocities = derivatives.Scale(uVelocity);
            accelerations = derivatives.Scale(uAcceleration)
                .Add(secondDerivatives.Scale(uVelocity * uVelocity));
        }
    }
}
