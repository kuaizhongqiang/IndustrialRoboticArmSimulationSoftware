using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;

namespace RoboSim.Robot.Motion.Internal
{
    /// <summary>
    /// Joint-space samples of a Cartesian path, connected with cubic Hermite interpolation in the
    /// normalized path parameter. Sampling and refinement happen once at plan time; evaluation is
    /// allocation-free and deterministic (M03 §4.2).
    /// </summary>
    internal sealed class JointPathSampler
    {
        private const double MinimumInterval = 1e-12;

        private readonly double[] _u;
        private readonly JointVector[] _joints;
        private readonly JointVector[] _derivatives;
        private readonly double[] _maxDerivative;
        private readonly double[] _maxSecondDerivative;

        private JointPathSampler(
            double[] u,
            JointVector[] joints,
            JointVector[] derivatives,
            double[] maxDerivative,
            double[] maxSecondDerivative)
        {
            _u = u;
            _joints = joints;
            _derivatives = derivatives;
            _maxDerivative = maxDerivative;
            _maxSecondDerivative = maxSecondDerivative;
        }

        /// <summary>Number of samples.</summary>
        internal int Count => _u.Length;

        /// <summary>Largest |dq/du| for one joint over the whole path (rad per unit u).</summary>
        internal double MaxAbsDerivative(int joint) => _maxDerivative[joint];

        /// <summary>Largest |d2q/du2| for one joint over the whole path (rad per unit u^2).</summary>
        internal double MaxAbsSecondDerivative(int joint) => _maxSecondDerivative[joint];

        /// <summary>
        /// Samples the path with inverse kinematics, then subdivides until the joint-space
        /// interpolation reproduces the Cartesian path within the refinement tolerance.
        /// </summary>
        internal static Result<JointPathSampler> Build(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            JointVector startJoints,
            int initialSamples,
            MotionPlannerOptions options,
            ILogSink log)
        {
            if (kinematics == null)
            {
                throw new ArgumentNullException(nameof(kinematics));
            }
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            Result<InverseSolutionSet> seedResult = kinematics.Inverse(path.PoseAt(0d), startJoints);
            if (!seedResult.IsSuccess)
            {
                return Result<JointPathSampler>.Fail(seedResult.ErrorCode, seedResult.Message);
            }

            JointVector seed = seedResult.Value.Selected;
            if (seed.MaxAbsDifference(startJoints) > options.BranchJumpRadians)
            {
                log?.Log(LogSeverity.Warning, ErrorCodes.M2NoValidBranch,
                    "Start joints do not match the requested start pose; using the nearest IK branch.");
            }

            int initialCount = Math.Max(1, initialSamples);
            var uList = new List<double>(initialCount + 1);
            var qList = new List<JointVector>(initialCount + 1);
            uList.Add(0d);
            qList.Add(seed);

            JointVector previous = seed;
            for (int i = 1; i <= initialCount; i++)
            {
                double u = (double)i / initialCount;
                Result<JointVector> sample = SampleAt(kinematics, path, u, previous, options);
                if (!sample.IsSuccess)
                {
                    return Result<JointPathSampler>.Fail(sample.ErrorCode, sample.Message);
                }
                uList.Add(u);
                qList.Add(sample.Value);
                previous = sample.Value;
            }

            int maxSamples = Math.Max(initialCount + 1, options.MaxPathSamples);
            for (int pass = 0; pass < options.MaxRefinementPasses && uList.Count < maxSamples; pass++)
            {
                JointVector[] derivatives = ComputeNodeDerivatives(uList, qList);
                bool inserted = false;
                int added = 0;

                var nextU = new List<double>(uList.Count * 2);
                var nextQ = new List<JointVector>(qList.Count * 2);
                for (int i = 0; i < uList.Count - 1; i++)
                {
                    nextU.Add(uList[i]);
                    nextQ.Add(qList[i]);

                    if (uList.Count + added >= maxSamples)
                    {
                        continue;
                    }

                    double midU = 0.5 * (uList[i] + uList[i + 1]);
                    bool needsInsert = NeedsRefinement(
                        kinematics, path, options, uList[i], qList[i], derivatives[i],
                        uList[i + 1], qList[i + 1], derivatives[i + 1]);

                    if (needsInsert)
                    {
                        Result<JointVector> midpoint = SampleAt(kinematics, path, midU, qList[i], options);
                        if (!midpoint.IsSuccess)
                        {
                            return Result<JointPathSampler>.Fail(midpoint.ErrorCode, midpoint.Message);
                        }
                        nextU.Add(midU);
                        nextQ.Add(midpoint.Value);
                        inserted = true;
                        added++;
                    }
                }

                nextU.Add(uList[uList.Count - 1]);
                nextQ.Add(qList[qList.Count - 1]);

                if (!inserted)
                {
                    break;
                }

                uList = nextU;
                qList = nextQ;
            }

            Result<bool> acceptance = CheckAcceptance(kinematics, path, options, uList, qList);
            if (!acceptance.IsSuccess)
            {
                return Result<JointPathSampler>.Fail(acceptance.ErrorCode, acceptance.Message);
            }
            if (!acceptance.Value)
            {
                return Result<JointPathSampler>.Fail(ErrorCodes.M3Infeasible,
                    "The Cartesian path cannot be reproduced within the deviation tolerance.");
            }

            JointVector[] finalDerivatives = ComputeNodeDerivatives(uList, qList);
            ComputeMaxima(uList, qList, finalDerivatives, out double[] maxFirst, out double[] maxSecond);

            return Result<JointPathSampler>.Ok(new JointPathSampler(
                uList.ToArray(), qList.ToArray(), finalDerivatives, maxFirst, maxSecond));
        }

        /// <summary>
        /// Evaluates joints, dq/du and d2q/du2 at normalized arc length <paramref name="u"/>.
        /// The inputs are clamped to [0, 1].
        /// </summary>
        internal void Evaluate(
            double u,
            out JointVector joints,
            out JointVector derivatives,
            out JointVector secondDerivatives)
        {
            int last = _u.Length - 1;
            if (u <= _u[0] || last == 0)
            {
                joints = _joints[0];
                derivatives = _derivatives[0];
                secondDerivatives = JointVector.Zero;
                return;
            }
            if (u >= _u[last])
            {
                joints = _joints[last];
                derivatives = _derivatives[last];
                secondDerivatives = JointVector.Zero;
                return;
            }

            int low = 0;
            int high = last;
            while (high - low > 1)
            {
                int middle = (low + high) >> 1;
                if (_u[middle] <= u)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            double interval = _u[high] - _u[low];
            if (interval <= MinimumInterval)
            {
                joints = _joints[low];
                derivatives = _derivatives[low];
                secondDerivatives = JointVector.Zero;
                return;
            }

            double alpha = (u - _u[low]) / interval;
            joints = Hermite(_joints[low], _derivatives[low], _joints[high], _derivatives[high], interval, alpha);
            derivatives = HermiteFirstDerivative(
                _joints[low], _derivatives[low], _joints[high], _derivatives[high], interval, alpha);
            secondDerivatives = HermiteSecondDerivative(
                _joints[low], _derivatives[low], _joints[high], _derivatives[high], interval, alpha);
        }

        private static Result<JointVector> SampleAt(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            double u,
            JointVector seed,
            MotionPlannerOptions options)
        {
            Result<InverseSolutionSet> inverse = kinematics.Inverse(path.PoseAt(u), seed);
            if (!inverse.IsSuccess)
            {
                return Result<JointVector>.Fail(inverse.ErrorCode, inverse.Message);
            }

            JointVector joints = inverse.Value.Selected;
            LimitReport limits = kinematics.CheckLimits(joints);
            if (!limits.IsWithinLimits)
            {
                return Result<JointVector>.Fail(ErrorCodes.M2JointLimit,
                    $"Joint {limits.ViolatingJoint + 1} exceeds its limit by {limits.ViolationAmount:E3} rad.");
            }

            if (joints.MaxAbsDifference(seed) > options.BranchJumpRadians)
            {
                return Result<JointVector>.Fail(ErrorCodes.M2NoValidBranch,
                    "The inverse solution jumps between branches along the path.");
            }

            return Result<JointVector>.Ok(joints);
        }

        private static bool NeedsRefinement(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            MotionPlannerOptions options,
            double u0,
            JointVector q0,
            JointVector d0,
            double u1,
            JointVector q1,
            JointVector d1)
        {
            double interval = u1 - u0;
            if (interval <= MinimumInterval)
            {
                return false;
            }

            double[] fractions = { 0.25, 0.5, 0.75 };
            foreach (double fraction in fractions)
            {
                double alpha = fraction;
                JointVector interpolated = Hermite(q0, d0, q1, d1, interval, alpha);
                Pose predicted = kinematics.ForwardTcp(interpolated);
                Pose exact = path.PoseAt(u0 + interval * alpha);

                double positionError = (predicted.Position - exact.Position).Length;
                if (positionError > options.RefinementPathTolerance)
                {
                    return true;
                }

                double orientationError = RotationMath.AngleBetween(predicted.Rotation, exact.Rotation);
                if (orientationError > options.RefinementOrientationTolerance)
                {
                    return true;
                }
            }

            return false;
        }

        private static Result<bool> CheckAcceptance(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            MotionPlannerOptions options,
            List<double> u,
            List<JointVector> q)
        {
            JointVector[] derivatives = ComputeNodeDerivatives(u, q);
            double worstPosition = 0d;
            double worstOrientation = 0d;

            for (int i = 0; i < u.Count - 1; i++)
            {
                double interval = u[i + 1] - u[i];
                if (interval <= MinimumInterval)
                {
                    continue;
                }

                double alpha = 0.5;
                JointVector interpolated = Hermite(q[i], derivatives[i], q[i + 1], derivatives[i + 1], interval, alpha);
                Pose predicted = kinematics.ForwardTcp(interpolated);
                Pose exact = path.PoseAt(u[i] + interval * alpha);

                double positionError = (predicted.Position - exact.Position).Length;
                if (positionError > worstPosition)
                {
                    worstPosition = positionError;
                }

                double orientationError = RotationMath.AngleBetween(predicted.Rotation, exact.Rotation);
                if (orientationError > worstOrientation)
                {
                    worstOrientation = orientationError;
                }
            }

            if (double.IsNaN(worstPosition) || double.IsNaN(worstOrientation))
            {
                return Result<bool>.Fail(ErrorCodes.M2Numerical, "Path refinement produced NaN.");
            }

            return Result<bool>.Ok(
                worstPosition <= options.AcceptancePathTolerance &&
                worstOrientation <= options.AcceptanceOrientationTolerance);
        }

        private static JointVector[] ComputeNodeDerivatives(List<double> u, List<JointVector> q)
        {
            int count = u.Count;
            var derivatives = new JointVector[count];
            if (count == 1)
            {
                derivatives[0] = JointVector.Zero;
                return derivatives;
            }

            derivatives[0] = q[1].Subtract(q[0]).Scale(1d / (u[1] - u[0]));
            derivatives[count - 1] = q[count - 1].Subtract(q[count - 2])
                .Scale(1d / (u[count - 1] - u[count - 2]));

            for (int i = 1; i < count - 1; i++)
            {
                derivatives[i] = q[i + 1].Subtract(q[i - 1]).Scale(1d / (u[i + 1] - u[i - 1]));
            }

            return derivatives;
        }

        private static void ComputeMaxima(
            List<double> u,
            List<JointVector> q,
            JointVector[] derivatives,
            out double[] maxFirst,
            out double[] maxSecond)
        {
            maxFirst = new double[6];
            maxSecond = new double[6];

            for (int i = 0; i < derivatives.Length; i++)
            {
                for (int joint = 0; joint < 6; joint++)
                {
                    double value = Math.Abs(derivatives[i][joint]);
                    if (value > maxFirst[joint])
                    {
                        maxFirst[joint] = value;
                    }
                }
            }

            double[] fractions = { 0d, 0.25, 0.5, 0.75, 1d };
            for (int i = 0; i < u.Count - 1; i++)
            {
                double interval = u[i + 1] - u[i];
                if (interval <= MinimumInterval)
                {
                    continue;
                }

                foreach (double alpha in fractions)
                {
                    JointVector first = HermiteFirstDerivative(
                        q[i], derivatives[i], q[i + 1], derivatives[i + 1], interval, alpha);
                    JointVector second = HermiteSecondDerivative(
                        q[i], derivatives[i], q[i + 1], derivatives[i + 1], interval, alpha);

                    for (int joint = 0; joint < 6; joint++)
                    {
                        double firstValue = Math.Abs(first[joint]);
                        if (firstValue > maxFirst[joint])
                        {
                            maxFirst[joint] = firstValue;
                        }

                        double secondValue = Math.Abs(second[joint]);
                        if (secondValue > maxSecond[joint])
                        {
                            maxSecond[joint] = secondValue;
                        }
                    }
                }
            }
        }

        private static JointVector Hermite(
            JointVector q0,
            JointVector d0,
            JointVector q1,
            JointVector d1,
            double interval,
            double alpha)
        {
            double a2 = alpha * alpha;
            double a3 = a2 * alpha;

            double h00 = 2d * a3 - 3d * a2 + 1d;
            double h10 = a3 - 2d * a2 + alpha;
            double h01 = -2d * a3 + 3d * a2;
            double h11 = a3 - a2;

            return q0.Scale(h00)
                .Add(d0.Scale(h10 * interval))
                .Add(q1.Scale(h01))
                .Add(d1.Scale(h11 * interval));
        }

        private static JointVector HermiteFirstDerivative(
            JointVector q0,
            JointVector d0,
            JointVector q1,
            JointVector d1,
            double interval,
            double alpha)
        {
            double a2 = alpha * alpha;

            double h00 = 6d * a2 - 6d * alpha;
            double h10 = 3d * a2 - 4d * alpha + 1d;
            double h01 = -6d * a2 + 6d * alpha;
            double h11 = 3d * a2 - 2d * alpha;

            JointVector numerator = q0.Scale(h00)
                .Add(d0.Scale(h10 * interval))
                .Add(q1.Scale(h01))
                .Add(d1.Scale(h11 * interval));

            return numerator.Scale(1d / interval);
        }

        private static JointVector HermiteSecondDerivative(
            JointVector q0,
            JointVector d0,
            JointVector q1,
            JointVector d1,
            double interval,
            double alpha)
        {
            double h00 = 12d * alpha - 6d;
            double h10 = 6d * alpha - 4d;
            double h01 = -12d * alpha + 6d;
            double h11 = 6d * alpha - 2d;

            JointVector numerator = q0.Scale(h00)
                .Add(d0.Scale(h10 * interval))
                .Add(q1.Scale(h01))
                .Add(d1.Scale(h11 * interval));

            return numerator.Scale(1d / (interval * interval));
        }
    }
}
