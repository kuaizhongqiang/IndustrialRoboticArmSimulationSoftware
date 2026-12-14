using System;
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
            if (kinematics == null)
            {
                throw new ArgumentNullException(nameof(kinematics));
            }
            if (kind != VelocityProfileKind.Trapezoid && kind != VelocityProfileKind.SCurve)
            {
                return Fail(ErrorCodes.M3InvalidParameters, "Unknown velocity profile kind.");
            }
            if (!from.IsFinite || !to.IsFinite)
            {
                return Fail(ErrorCodes.M3InvalidParameters, "Linear motion poses must be finite.");
            }

            var path = new LinearPath(from, to);
            if (path.LinearRatePerUnit <= Tolerances.MotionDistance &&
                path.AngularRatePerUnit <= Tolerances.MotionAngle)
            {
                return Fail(ErrorCodes.M3Coincident,
                    "Linear motion start and target poses coincide.");
            }

            Result<JointPathSampler> sampled = JointPathSampler.Build(
                kinematics, path, startJoints, _options.LinearInitialSamples, _options, _log);
            if (!sampled.IsSuccess)
            {
                return Fail(sampled.ErrorCode, sampled.Message);
            }

            return BuildCartesianTrajectory(kinematics, path, sampled.Value, limits, kind);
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
            if (kinematics == null)
            {
                throw new ArgumentNullException(nameof(kinematics));
            }
            if (kind != VelocityProfileKind.Trapezoid && kind != VelocityProfileKind.SCurve)
            {
                return Fail(ErrorCodes.M3InvalidParameters, "Unknown velocity profile kind.");
            }

            Result<CircularPath> pathResult = CircularPath.Create(from, via, to);
            if (!pathResult.IsSuccess)
            {
                return Fail(pathResult.ErrorCode, pathResult.Message);
            }

            Result<JointPathSampler> sampled = JointPathSampler.Build(
                kinematics, pathResult.Value, startJoints, _options.CircularInitialSamples, _options, _log);
            if (!sampled.IsSuccess)
            {
                return Fail(sampled.ErrorCode, sampled.Message);
            }

            return BuildCartesianTrajectory(kinematics, pathResult.Value, sampled.Value, limits, kind);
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
