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
    /// Reusable buffers for one Cartesian path plan (P-13 / #108): all intermediate arrays are
    /// allocated once per workspace and reused across plans instead of per refinement pass.
    /// </summary>
    internal sealed class JointPathWorkspace
    {
        internal double[] U;
        internal JointVector[] Q;
        internal double[] NextU;
        internal JointVector[] NextQ;
        internal JointVector[] Derivatives;
        internal readonly double[] MaxFirst = new double[6];
        internal readonly double[] MaxSecond = new double[6];
        internal int Count;
        internal bool InUse;

        internal JointPathWorkspace(int capacity)
        {
            capacity = Math.Max(2, capacity);
            U = new double[capacity];
            Q = new JointVector[capacity];
            NextU = new double[capacity];
            NextQ = new JointVector[capacity];
            Derivatives = new JointVector[capacity];
        }

        internal int Capacity => U.Length;

        internal void EnsureCapacity(int required, int maximum)
        {
            if (required <= U.Length)
            {
                return;
            }

            int capacity = U.Length;
            while (capacity < required)
            {
                capacity *= 2;
            }
            if (maximum > 0 && capacity > maximum)
            {
                capacity = maximum;
            }
            if (capacity < required)
            {
                capacity = required;
            }

            Array.Resize(ref U, capacity);
            Array.Resize(ref Q, capacity);
            Array.Resize(ref NextU, capacity);
            Array.Resize(ref NextQ, capacity);
            Array.Resize(ref Derivatives, capacity);
        }
    }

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
        private readonly int _count;
        private readonly JointPathWorkspace _workspace;

        internal JointPathSampler(JointPathWorkspace workspace, int count)
        {
            _workspace = workspace;
            _u = workspace.U;
            _joints = workspace.Q;
            _derivatives = workspace.Derivatives;
            _maxDerivative = workspace.MaxFirst;
            _maxSecondDerivative = workspace.MaxSecond;
            _count = count;
        }

        /// <summary>Number of samples.</summary>
        internal int Count => _count;

        /// <summary>Largest |dq/du| for one joint over the whole path (rad per unit u).</summary>
        internal double MaxAbsDerivative(int joint) => _maxDerivative[joint];

        /// <summary>Largest |d2q/du2| for one joint over the whole path (rad per unit u^2).</summary>
        internal double MaxAbsSecondDerivative(int joint) => _maxSecondDerivative[joint];

        /// <summary>Returns this sampler's workspace to the planner pool (idempotent).</summary>
        internal void ReleaseWorkspace(Stack<JointPathWorkspace> pool)
        {
            if (_workspace == null || !_workspace.InUse)
            {
                return;
            }

            _workspace.InUse = false;
            _workspace.Count = 0;
            pool?.Push(_workspace);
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
            int last = _count - 1;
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

        internal static Result<JointVector> SampleAt(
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

        internal static bool NeedsRefinement(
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

        internal static void AcceptanceError(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            double u0,
            JointVector q0,
            JointVector d0,
            double u1,
            JointVector q1,
            JointVector d1,
            out double positionError,
            out double orientationError)
        {
            double interval = u1 - u0;
            if (interval <= MinimumInterval)
            {
                positionError = 0d;
                orientationError = 0d;
                return;
            }

            const double alpha = 0.5d;
            JointVector interpolated = Hermite(q0, d0, q1, d1, interval, alpha);
            Pose predicted = kinematics.ForwardTcp(interpolated);
            Pose exact = path.PoseAt(u0 + interval * alpha);

            positionError = (predicted.Position - exact.Position).Length;
            orientationError = RotationMath.AngleBetween(predicted.Rotation, exact.Rotation);
        }

        internal static void ComputeNodeDerivatives(
            double[] u,
            JointVector[] q,
            int count,
            JointVector[] derivatives)
        {
            if (count <= 0)
            {
                return;
            }
            if (count == 1)
            {
                derivatives[0] = JointVector.Zero;
                return;
            }

            derivatives[0] = q[1].Subtract(q[0]).Scale(1d / (u[1] - u[0]));
            derivatives[count - 1] = q[count - 1].Subtract(q[count - 2])
                .Scale(1d / (u[count - 1] - u[count - 2]));

            for (int i = 1; i < count - 1; i++)
            {
                derivatives[i] = q[i + 1].Subtract(q[i - 1]).Scale(1d / (u[i + 1] - u[i - 1]));
            }
        }

        internal static void ComputeMaxima(
            double[] u,
            JointVector[] q,
            JointVector[] derivatives,
            int count,
            double[] maxFirst,
            double[] maxSecond)
        {
            for (int joint = 0; joint < 6; joint++)
            {
                maxFirst[joint] = 0d;
                maxSecond[joint] = 0d;
            }

            for (int i = 0; i < count; i++)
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
            for (int i = 0; i < count - 1; i++)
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
