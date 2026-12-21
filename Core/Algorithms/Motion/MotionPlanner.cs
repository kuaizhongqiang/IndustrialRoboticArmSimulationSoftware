using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Motion.Internal;

namespace RoboSim.Robot.Motion
{
    /// <summary>
    /// Plans joint, straight-line and circular trajectories (M03). A planner instance is bound to
    /// one robot model so Cartesian feasibility checks can use that model's joint limits.
    /// </summary>
    public sealed class MotionPlanner : IMotionPlanner
    {
        private readonly IRobotModel _model;
        private readonly ILogSink _log;
        private readonly MotionPlannerOptions _options;
        private readonly Stack<JointPathWorkspace> _workspacePool = new Stack<JointPathWorkspace>();

        /// <summary>Constructs a planner for <paramref name="model"/>.</summary>
        public MotionPlanner(IRobotModel model, ILogSink log = null)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _log = log;
            _options = new MotionPlannerOptions();
        }

        /// <inheritdoc/>
        public Result<ITrajectory> PlanJoint(
            IKinematicsSolver kinematics,
            JointVector from,
            JointVector to,
            JointVector maxVelocity,
            JointVector maxAcceleration,
            JointVector maxJerk,
            VelocityProfileKind kind)
        {
            if (kinematics == null)
            {
                throw new ArgumentNullException(nameof(kinematics));
            }

            if (kind != VelocityProfileKind.Trapezoid && kind != VelocityProfileKind.SCurve)
            {
                return Fail(ErrorCodes.M3InvalidParameters, "Unknown velocity profile kind.");
            }

            JointVector delta = to.Subtract(from);
            double maxDelta = MaxAbsComponent(delta);
            if (maxDelta <= Tolerances.MotionDistance)
            {
                return Result<ITrajectory>.Ok(
                    new JointTrajectory(kinematics, from, JointVector.Zero, null));
            }

            double pathVelocity = double.PositiveInfinity;
            double pathAcceleration = double.PositiveInfinity;
            double pathJerk = double.PositiveInfinity;
            bool jerkFallback = false;

            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                double travel = Math.Abs(delta[joint]);
                if (travel <= Tolerances.MotionAngle)
                {
                    continue;
                }

                double velocityLimit = maxVelocity[joint];
                double accelerationLimit = maxAcceleration[joint];
                if (!IsPositiveFinite(velocityLimit) || !IsPositiveFinite(accelerationLimit))
                {
                    return Fail(ErrorCodes.M3InvalidParameters,
                        $"Joint {joint + 1} velocity/acceleration limit must be finite and positive.");
                }

                pathVelocity = Math.Min(pathVelocity, velocityLimit / travel);
                pathAcceleration = Math.Min(pathAcceleration, accelerationLimit / travel);

                if (kind == VelocityProfileKind.SCurve)
                {
                    double jerkLimit = maxJerk[joint];
                    if (IsPositiveFinite(jerkLimit))
                    {
                        pathJerk = Math.Min(pathJerk, jerkLimit / travel);
                    }
                    else
                    {
                        jerkFallback = true;
                    }
                }
            }

            if (!IsPositiveFinite(pathVelocity) || !IsPositiveFinite(pathAcceleration))
            {
                return Fail(ErrorCodes.M3InvalidParameters,
                    "Joint move has moving axes without valid limits.");
            }

            VelocityProfileKind effectiveKind = kind;
            if (effectiveKind == VelocityProfileKind.SCurve && jerkFallback)
            {
                effectiveKind = VelocityProfileKind.Trapezoid;
                _log?.Log(LogSeverity.Warning, ErrorCodes.M3InvalidParameters,
                    "Joint jerk limit is not positive; falling back to a trapezoid profile.");
            }

            VelocityProfile profile = VelocityProfile.Create(
                1d, pathVelocity, pathAcceleration, pathJerk, effectiveKind,
                out bool profileFallback, out bool jointShortDistance);
            if (profileFallback)
            {
                _log?.Log(LogSeverity.Warning, ErrorCodes.M3InvalidParameters,
                    "Joint jerk limit is not positive; falling back to a trapezoid profile.");
            }
            if (jointShortDistance)
            {
                _log?.Log(LogSeverity.Warning, string.Empty,
                    "[M03] Joint motion distance is very short; peak velocity is limited by travel.");
            }

            return Result<ITrajectory>.Ok(
                new JointTrajectory(kinematics, from, delta, profile));
        }

        /// <inheritdoc/>
        public Result<ITrajectory> PlanLinear(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind)
        {
            IPlanJob job = BeginPlanLinear(kinematics, startJoints, from, to, limits, kind);
            while (!job.Step(int.MaxValue))
            {
            }
            return job.Result;
        }

        /// <inheritdoc/>
        public Result<ITrajectory> PlanCircular(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose via,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind)
        {
            IPlanJob job = BeginPlanCircular(kinematics, startJoints, from, via, to, limits, kind);
            while (!job.Step(int.MaxValue))
            {
            }
            return job.Result;
        }

        /// <inheritdoc/>
        public IPlanJob BeginPlanJoint(
            IKinematicsSolver kinematics,
            JointVector from,
            JointVector to,
            JointVector maxVelocity,
            JointVector maxAcceleration,
            JointVector maxJerk,
            VelocityProfileKind kind)
        {
            return new CompletedPlanJob(PlanJoint(
                kinematics, from, to, maxVelocity, maxAcceleration, maxJerk, kind));
        }

        /// <inheritdoc/>
        public IPlanJob BeginPlanLinear(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind)
        {
            if (kinematics == null)
            {
                throw new ArgumentNullException(nameof(kinematics));
            }
            if (kind != VelocityProfileKind.Trapezoid && kind != VelocityProfileKind.SCurve)
            {
                return new CompletedPlanJob(Fail(ErrorCodes.M3InvalidParameters, "Unknown velocity profile kind."));
            }
            if (!from.IsFinite || !to.IsFinite)
            {
                return new CompletedPlanJob(
                    Fail(ErrorCodes.M3InvalidParameters, "Linear motion poses must be finite."));
            }

            var path = new LinearPath(from, to);
            if (path.LinearRatePerUnit <= Tolerances.MotionDistance &&
                path.AngularRatePerUnit <= Tolerances.MotionAngle)
            {
                return new CompletedPlanJob(
                    Fail(ErrorCodes.M3Coincident, "Linear motion start and target poses coincide."));
            }

            JointPathWorkspace workspace = AcquireWorkspace(_options.LinearInitialSamples);
            var samplerJob = new JointPathSamplerJob(
                kinematics, path, startJoints, _options.LinearInitialSamples, _options, _log, workspace);
            return new CartesianPlanJob(
                this, kinematics, path, samplerJob, workspace, limits, kind);
        }

        /// <inheritdoc/>
        public IPlanJob BeginPlanCircular(
            IKinematicsSolver kinematics,
            JointVector startJoints,
            Pose from,
            Pose via,
            Pose to,
            MotionLimits limits,
            VelocityProfileKind kind)
        {
            if (kinematics == null)
            {
                throw new ArgumentNullException(nameof(kinematics));
            }
            if (kind != VelocityProfileKind.Trapezoid && kind != VelocityProfileKind.SCurve)
            {
                return new CompletedPlanJob(Fail(ErrorCodes.M3InvalidParameters, "Unknown velocity profile kind."));
            }

            Result<CircularPath> pathResult = CircularPath.Create(from, via, to);
            if (!pathResult.IsSuccess)
            {
                return new CompletedPlanJob(Fail(pathResult.ErrorCode, pathResult.Message));
            }

            JointPathWorkspace workspace = AcquireWorkspace(_options.CircularInitialSamples);
            var samplerJob = new JointPathSamplerJob(
                kinematics, pathResult.Value, startJoints, _options.CircularInitialSamples, _options, _log, workspace);
            return new CartesianPlanJob(
                this, kinematics, pathResult.Value, samplerJob, workspace, limits, kind);
        }

        /// <inheritdoc/>
        public void Release(ITrajectory trajectory)
        {
            if (trajectory is CartesianTrajectory cartesian)
            {
                cartesian.ReleaseWorkspace(_workspacePool);
            }
        }

        private JointPathWorkspace AcquireWorkspace(int initialSamples)
        {
            int initialCount = Math.Max(1, initialSamples);
            int maxSamples = Math.Max(initialCount + 1, _options.MaxPathSamples);
            JointPathWorkspace workspace;
            if (_workspacePool.Count > 0)
            {
                workspace = _workspacePool.Pop();
                workspace.InUse = true;
                workspace.Count = 0;
                workspace.EnsureCapacity(
                    Math.Min(maxSamples, Math.Max(initialCount + 1, 64)), maxSamples);
            }
            else
            {
                workspace = new JointPathWorkspace(
                    Math.Min(maxSamples, Math.Max(initialCount + 1, 64)));
            }
            return workspace;
        }

        private void ReleaseWorkspace(JointPathWorkspace workspace)
        {
            if (workspace == null || !workspace.InUse)
            {
                return;
            }
            workspace.InUse = false;
            workspace.Count = 0;
            _workspacePool.Push(workspace);
        }

        private sealed class CartesianPlanJob : IPlanJob
        {
            private readonly MotionPlanner _owner;
            private readonly IKinematicsSolver _kinematics;
            private readonly ICartesianPath _path;
            private readonly JointPathSamplerJob _sampler;
            private readonly JointPathWorkspace _workspace;
            private readonly MotionLimits _limits;
            private readonly VelocityProfileKind _kind;
            private Result<ITrajectory> _result;
            private bool _complete;

            internal CartesianPlanJob(
                MotionPlanner owner,
                IKinematicsSolver kinematics,
                ICartesianPath path,
                JointPathSamplerJob sampler,
                JointPathWorkspace workspace,
                MotionLimits limits,
                VelocityProfileKind kind)
            {
                _owner = owner;
                _kinematics = kinematics;
                _path = path;
                _sampler = sampler;
                _workspace = workspace;
                _limits = limits;
                _kind = kind;
            }

            public bool IsComplete => _complete;

            public Result<ITrajectory> Result => _result;

            public bool Step(int maxIkEvaluations)
            {
                if (_complete)
                {
                    return true;
                }
                if (!_sampler.Step(maxIkEvaluations))
                {
                    return false;
                }

                Result<JointPathSampler> sampled = _sampler.Result;
                if (!sampled.IsSuccess)
                {
                    _result = Fail(sampled.ErrorCode, sampled.Message);
                    _owner.ReleaseWorkspace(_workspace);
                    _complete = true;
                    return true;
                }

                Result<ITrajectory> built = _owner.BuildCartesianTrajectory(
                    _kinematics, _path, sampled.Value, _limits, _kind);
                if (!built.IsSuccess)
                {
                    _owner.ReleaseWorkspace(_workspace);
                }
                _result = built;
                _complete = true;
                return true;
            }

            public void Cancel()
            {
                if (_complete)
                {
                    return;
                }
                _complete = true;
                _result = Fail(ErrorCodes.M3Infeasible, "Planning job was cancelled.");
                _owner.ReleaseWorkspace(_workspace);
            }
        }

        private Result<ITrajectory> BuildCartesianTrajectory(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            JointPathSampler sampled,
            MotionLimits limits,
            VelocityProfileKind kind)
        {
            double linearRate = path.LinearRatePerUnit;
            double angularRate = path.AngularRatePerUnit;
            bool usesLinear = linearRate > Tolerances.MotionDistance;
            bool usesAngular = angularRate > Tolerances.MotionAngle;

            if (!usesLinear && !usesAngular)
            {
                return Fail(ErrorCodes.M3Coincident, "Cartesian path has no usable motion.");
            }

            double velocityLimit = double.PositiveInfinity;
            double accelerationLimit = double.PositiveInfinity;
            double jerkLimit = double.PositiveInfinity;

            if (usesLinear)
            {
                if (!IsPositiveFinite(limits.MaxVelocity) || !IsPositiveFinite(limits.MaxAcceleration))
                {
                    return Fail(ErrorCodes.M3InvalidParameters,
                        "Linear velocity/acceleration limits must be finite and positive.");
                }
                velocityLimit = limits.MaxVelocity / linearRate;
                accelerationLimit = limits.MaxAcceleration / linearRate;
                jerkLimit = limits.MaxJerk / linearRate;
            }

            if (usesAngular)
            {
                if (!IsPositiveFinite(limits.MaxAngularVelocity) ||
                    !IsPositiveFinite(limits.MaxAngularAcceleration))
                {
                    return Fail(ErrorCodes.M3InvalidParameters,
                        "Angular velocity/acceleration limits must be finite and positive.");
                }
                velocityLimit = Math.Min(velocityLimit, limits.MaxAngularVelocity / angularRate);
                accelerationLimit = Math.Min(accelerationLimit, limits.MaxAngularAcceleration / angularRate);
                jerkLimit = Math.Min(jerkLimit, limits.MaxAngularJerk / angularRate);
            }

            VelocityProfileKind effectiveKind = kind;
            if (effectiveKind == VelocityProfileKind.SCurve && !IsPositiveFinite(jerkLimit))
            {
                effectiveKind = VelocityProfileKind.Trapezoid;
                _log?.Log(LogSeverity.Warning, ErrorCodes.M3InvalidParameters,
                    "Cartesian jerk limit is not positive; falling back to a trapezoid profile.");
            }

            double pathVelocity = velocityLimit;
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                double rate = sampled.MaxAbsDerivative(joint);
                if (rate <= Tolerances.MotionAngle)
                {
                    continue;
                }

                double jointLimit = _model.Joints[joint].MaxVelocity;
                if (!IsPositiveFinite(jointLimit))
                {
                    return Fail(ErrorCodes.M3InvalidParameters,
                        $"Joint {joint + 1} velocity limit must be finite and positive.");
                }
                pathVelocity = Math.Min(pathVelocity, jointLimit / rate);
            }

            if (!IsPositiveFinite(pathVelocity))
            {
                return Fail(ErrorCodes.M3Infeasible,
                    "No positive path velocity satisfies the joint velocity limits.");
            }

            double pathAcceleration = accelerationLimit;
            bool reduced = false;
            for (int pass = 0; pass < _options.MaxLimitReductionPasses; pass++)
            {
                pathAcceleration = accelerationLimit;
                reduced = false;

                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double rate = sampled.MaxAbsDerivative(joint);
                    if (rate <= Tolerances.MotionAngle)
                    {
                        continue;
                    }

                    double jointLimit = _model.Joints[joint].MaxAcceleration;
                    if (!IsPositiveFinite(jointLimit))
                    {
                        return Fail(ErrorCodes.M3InvalidParameters,
                            $"Joint {joint + 1} acceleration limit must be finite and positive.");
                    }

                    double curvature = sampled.MaxAbsSecondDerivative(joint);
                    double bound = (jointLimit - curvature * pathVelocity * pathVelocity) / rate;
                    if (!(bound > 0d))
                    {
                        pathVelocity *= 0.7;
                        reduced = true;
                        break;
                    }
                    pathAcceleration = Math.Min(pathAcceleration, bound);
                }

                if (!reduced)
                {
                    break;
                }
            }

            if (reduced)
            {
                return Fail(ErrorCodes.M3Infeasible,
                    "Joint acceleration limits cannot be met along the path.");
            }

            if (!IsPositiveFinite(pathAcceleration))
            {
                return Fail(ErrorCodes.M3Infeasible,
                    "No positive path acceleration satisfies the joint acceleration limits.");
            }

            if (usesLinear && pathVelocity * linearRate < Tolerances.MotionMinimumCartesianSpeed)
            {
                return Fail(ErrorCodes.M3Infeasible,
                    "Feasible Cartesian speed is below the minimum threshold.");
            }

            double pathJerk = effectiveKind == VelocityProfileKind.SCurve ? jerkLimit : 0d;
            bool shortDistanceLogged = false;

            for (int pass = 0; pass <= _options.MaxLimitReductionPasses; pass++)
            {
                VelocityProfile profile = VelocityProfile.Create(
                    1d, pathVelocity, pathAcceleration, pathJerk, effectiveKind,
                    out bool fallback, out bool shortDistance);
                if (fallback)
                {
                    effectiveKind = VelocityProfileKind.Trapezoid;
                    pathJerk = 0d;
                    continue;
                }

                if (shortDistance && !shortDistanceLogged)
                {
                    shortDistanceLogged = true;
                    _log?.Log(LogSeverity.Warning, string.Empty,
                        "[M03] Cartesian motion distance is very short; peak velocity is limited by travel.");
                }

                if (!ViolatesJointLimits(profile, sampled, out double ratio))
                {
                    return Result<ITrajectory>.Ok(
                        new CartesianTrajectory(kinematics, sampled, profile));
                }

                if (pass == _options.MaxLimitReductionPasses)
                {
                    break;
                }

                double factor = Math.Min(0.95, 0.9 / ratio);
                pathVelocity *= factor;
                pathAcceleration *= factor;
                if (effectiveKind == VelocityProfileKind.SCurve)
                {
                    pathJerk *= factor;
                }

                if (!IsPositiveFinite(pathVelocity) || !IsPositiveFinite(pathAcceleration) ||
                    (effectiveKind == VelocityProfileKind.SCurve && !IsPositiveFinite(pathJerk)))
                {
                    break;
                }

                if (usesLinear && pathVelocity * linearRate < Tolerances.MotionMinimumCartesianSpeed)
                {
                    break;
                }
            }

            return Fail(ErrorCodes.M3Infeasible,
                "The velocity profile violates joint limits along the path.");
        }

        private bool ViolatesJointLimits(
            VelocityProfile profile,
            JointPathSampler sampled,
            out double worstRatio)
        {
            worstRatio = 0d;
            int samples = Math.Max(1, _options.LimitCheckSamples);
            double duration = profile.Duration;
            if (duration <= 0d)
            {
                return false;
            }

            for (int step = 0; step <= samples; step++)
            {
                double time = duration * step / samples;
                profile.Evaluate(time, out double u, out double uVelocity, out double uAcceleration);
                sampled.Evaluate(u, out _, out JointVector derivatives, out JointVector secondDerivatives);

                JointVector velocities = derivatives.Scale(uVelocity);
                JointVector accelerations = derivatives.Scale(uAcceleration)
                    .Add(secondDerivatives.Scale(uVelocity * uVelocity));

                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double velocityLimit = _model.Joints[joint].MaxVelocity;
                    if (velocityLimit > 0d)
                    {
                        double velocityRatio = Math.Abs(velocities[joint]) / velocityLimit;
                        if (velocityRatio > worstRatio)
                        {
                            worstRatio = velocityRatio;
                        }
                    }

                    double accelerationLimit = _model.Joints[joint].MaxAcceleration;
                    if (accelerationLimit > 0d)
                    {
                        double accelerationRatio = Math.Abs(accelerations[joint]) / accelerationLimit;
                        if (accelerationRatio > worstRatio)
                        {
                            worstRatio = accelerationRatio;
                        }
                    }
                }
            }

            return worstRatio > 1d + 1e-9;
        }

        private static double MaxAbsComponent(JointVector value)
        {
            double maximum = 0d;
            for (int joint = 0; joint < JointVector.Count; joint++)
            {
                double absolute = Math.Abs(value[joint]);
                if (absolute > maximum)
                {
                    maximum = absolute;
                }
            }
            return maximum;
        }

        private static bool IsPositiveFinite(double value) =>
            value > 0d && !double.IsNaN(value) && !double.IsInfinity(value);

        private static Result<ITrajectory> Fail(string code, string message) =>
            Result<ITrajectory>.Fail(code, message);
    }
}
