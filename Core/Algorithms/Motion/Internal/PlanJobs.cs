using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Motion.Abstractions;

namespace RoboSim.Robot.Motion.Internal
{
    /// <summary>
    /// Resumable joint-path sampler job (P-13 / #108). One Step consumes at most the supplied
    /// budget of work units (one IK evaluation or one refinement/acceptance edge check), so a
    /// fixed simulation step can advance planning without ever running the full plan at once.
    /// The synchronous planner drives the same state machine with an unlimited budget, which
    /// guarantees bit-identical results.
    /// </summary>
    internal sealed class JointPathSamplerJob
    {
        private enum Stage
        {
            Seed,
            Initial,
            Refinement,
            Acceptance,
            Done
        }

        private readonly IKinematicsSolver _kinematics;
        private readonly ICartesianPath _path;
        private readonly JointVector _startJoints;
        private readonly int _initialCount;
        private readonly int _maxSamples;
        private readonly MotionPlannerOptions _options;
        private readonly ILogSink _log;
        private readonly JointPathWorkspace _workspace;

        private Stage _stage = Stage.Seed;
        private Result<JointPathSampler> _result;
        private bool _complete;

        private int _initialIndex;
        private JointVector _previous;

        private int _pass;
        private bool _passStarted;
        private int _edge;
        private int _nextCount;
        private int _added;
        private bool _inserted;
        private bool _edgeNodeAdded;
        private bool _edgeChecked;
        private bool _edgeNeedsInsert;

        private bool _acceptanceStarted;
        private int _acceptanceIndex;
        private double _worstPosition;
        private double _worstOrientation;

        internal JointPathSamplerJob(
            IKinematicsSolver kinematics,
            ICartesianPath path,
            JointVector startJoints,
            int initialSamples,
            MotionPlannerOptions options,
            ILogSink log,
            JointPathWorkspace workspace)
        {
            _kinematics = kinematics ?? throw new ArgumentNullException(nameof(kinematics));
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _startJoints = startJoints;
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _log = log;
            _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
            _initialCount = Math.Max(1, initialSamples);
            _maxSamples = Math.Max(_initialCount + 1, options.MaxPathSamples);
            _workspace.InUse = true;
            _workspace.Count = 0;
            _workspace.EnsureCapacity(
                Math.Min(_maxSamples, Math.Max(_initialCount + 1, 64)), _maxSamples);
        }

        internal JointPathWorkspace Workspace => _workspace;

        internal bool IsComplete => _complete;

        internal Result<JointPathSampler> Result => _result;

        internal bool Step(int maxWorkUnits)
        {
            if (_complete)
            {
                return true;
            }

            int remaining = maxWorkUnits <= 0 ? 0 : maxWorkUnits;
            while (!_complete)
            {
                switch (_stage)
                {
                    case Stage.Seed:
                    {
                        if (remaining <= 0)
                        {
                            return false;
                        }
                        Result<InverseSolutionSet> seedResult =
                            _kinematics.Inverse(_path.PoseAt(0d), _startJoints);
                        remaining--;
                        if (!seedResult.IsSuccess)
                        {
                            Fail(seedResult.ErrorCode, seedResult.Message);
                            return true;
                        }

                        JointVector seed = seedResult.Value.Selected;
                        if (seed.MaxAbsDifference(_startJoints) > _options.BranchJumpRadians)
                        {
                            _log?.Log(LogSeverity.Warning, ErrorCodes.M2NoValidBranch,
                                "Start joints do not match the requested start pose; using the nearest IK branch.");
                        }

                        _workspace.U[0] = 0d;
                        _workspace.Q[0] = seed;
                        _workspace.Count = 1;
                        _previous = seed;
                        _initialIndex = 1;
                        _stage = Stage.Initial;
                        break;
                    }
                    case Stage.Initial:
                    {
                        if (_initialIndex > _initialCount)
                        {
                            _pass = 0;
                            _passStarted = false;
                            _stage = Stage.Refinement;
                            break;
                        }
                        if (remaining <= 0)
                        {
                            return false;
                        }

                        double u = (double)_initialIndex / _initialCount;
                        Result<JointVector> sample =
                            JointPathSampler.SampleAt(_kinematics, _path, u, _previous, _options);
                        remaining--;
                        if (!sample.IsSuccess)
                        {
                            Fail(sample.ErrorCode, sample.Message);
                            return true;
                        }

                        _workspace.EnsureCapacity(_workspace.Count + 1, _maxSamples);
                        _workspace.U[_workspace.Count] = u;
                        _workspace.Q[_workspace.Count] = sample.Value;
                        _workspace.Count++;
                        _previous = sample.Value;
                        _initialIndex++;
                        break;
                    }
                    case Stage.Refinement:
                    {
                        if (_pass >= _options.MaxRefinementPasses || _workspace.Count >= _maxSamples)
                        {
                            BeginAcceptance();
                            break;
                        }
                        if (!_passStarted)
                        {
                            _workspace.EnsureCapacity(
                                Math.Min(_maxSamples, Math.Max(_workspace.Count * 2, _initialCount + 1)),
                                _maxSamples);
                            JointPathSampler.ComputeNodeDerivatives(
                                _workspace.U, _workspace.Q, _workspace.Count, _workspace.Derivatives);
                            _passStarted = true;
                            _edge = 0;
                            _nextCount = 0;
                            _added = 0;
                            _inserted = false;
                            _edgeNodeAdded = false;
                            _edgeChecked = false;
                            _edgeNeedsInsert = false;
                        }

                        while (_edge < _workspace.Count - 1)
                        {
                            if (!_edgeNodeAdded)
                            {
                                _workspace.NextU[_nextCount] = _workspace.U[_edge];
                                _workspace.NextQ[_nextCount] = _workspace.Q[_edge];
                                _nextCount++;
                                _edgeNodeAdded = true;
                            }

                            if (_workspace.Count + _added < _maxSamples)
                            {
                                double midU = 0.5d * (_workspace.U[_edge] + _workspace.U[_edge + 1]);
                                if (!_edgeChecked)
                                {
                                    if (remaining <= 0)
                                    {
                                        return false;
                                    }
                                    _edgeNeedsInsert = JointPathSampler.NeedsRefinement(
                                        _kinematics, _path, _options,
                                        _workspace.U[_edge], _workspace.Q[_edge], _workspace.Derivatives[_edge],
                                        _workspace.U[_edge + 1], _workspace.Q[_edge + 1], _workspace.Derivatives[_edge + 1]);
                                    remaining--;
                                    _edgeChecked = true;
                                }

                                if (_edgeNeedsInsert)
                                {
                                    if (remaining <= 0)
                                    {
                                        return false;
                                    }
                                    Result<JointVector> midpoint = JointPathSampler.SampleAt(
                                        _kinematics, _path, midU, _workspace.Q[_edge], _options);
                                    remaining--;
                                    if (!midpoint.IsSuccess)
                                    {
                                        Fail(midpoint.ErrorCode, midpoint.Message);
                                        return true;
                                    }
                                    _workspace.NextU[_nextCount] = midU;
                                    _workspace.NextQ[_nextCount] = midpoint.Value;
                                    _nextCount++;
                                    _added++;
                                    _inserted = true;
                                }
                            }

                            _edge++;
                            _edgeNodeAdded = false;
                            _edgeChecked = false;
                            _edgeNeedsInsert = false;
                        }

                        // Append the last node, then swap the double buffers.
                        _workspace.NextU[_nextCount] = _workspace.U[_workspace.Count - 1];
                        _workspace.NextQ[_nextCount] = _workspace.Q[_workspace.Count - 1];
                        _nextCount++;

                        double[] swapU = _workspace.U;
                        _workspace.U = _workspace.NextU;
                        _workspace.NextU = swapU;
                        JointVector[] swapQ = _workspace.Q;
                        _workspace.Q = _workspace.NextQ;
                        _workspace.NextQ = swapQ;
                        _workspace.Count = _nextCount;
                        _pass++;

                        if (!_inserted)
                        {
                            BeginAcceptance();
                        }
                        else
                        {
                            _passStarted = false;
                        }
                        break;
                    }
                    case Stage.Acceptance:
                    {
                        if (!_acceptanceStarted)
                        {
                            _workspace.EnsureCapacity(_workspace.Count, _maxSamples);
                            JointPathSampler.ComputeNodeDerivatives(
                                _workspace.U, _workspace.Q, _workspace.Count, _workspace.Derivatives);
                            _acceptanceStarted = true;
                            _acceptanceIndex = 0;
                            _worstPosition = 0d;
                            _worstOrientation = 0d;
                        }

                        while (_acceptanceIndex < _workspace.Count - 1)
                        {
                            if (remaining <= 0)
                            {
                                return false;
                            }
                            int index = _acceptanceIndex;
                            JointPathSampler.AcceptanceError(
                                _kinematics, _path,
                                _workspace.U[index], _workspace.Q[index], _workspace.Derivatives[index],
                                _workspace.U[index + 1], _workspace.Q[index + 1], _workspace.Derivatives[index + 1],
                                out double positionError, out double orientationError);
                            remaining--;
                            if (double.IsNaN(positionError) || double.IsNaN(orientationError))
                            {
                                Fail(ErrorCodes.M2Numerical, "Path refinement produced NaN.");
                                return true;
                            }
                            if (positionError > _worstPosition)
                            {
                                _worstPosition = positionError;
                            }
                            if (orientationError > _worstOrientation)
                            {
                                _worstOrientation = orientationError;
                            }
                            _acceptanceIndex++;
                        }

                        if (_worstPosition > _options.AcceptancePathTolerance ||
                            _worstOrientation > _options.AcceptanceOrientationTolerance)
                        {
                            Fail(ErrorCodes.M3Infeasible,
                                "The Cartesian path cannot be reproduced within the deviation tolerance.");
                            return true;
                        }

                        JointPathSampler.ComputeMaxima(
                            _workspace.U, _workspace.Q, _workspace.Derivatives, _workspace.Count,
                            _workspace.MaxFirst, _workspace.MaxSecond);
                        _result = Result<JointPathSampler>.Ok(
                            new JointPathSampler(_workspace, _workspace.Count));
                        _complete = true;
                        _stage = Stage.Done;
                        return true;
                    }
                }
            }
            return true;
        }

        private void BeginAcceptance()
        {
            _stage = Stage.Acceptance;
            _acceptanceStarted = false;
            _acceptanceIndex = 0;
            _worstPosition = 0d;
            _worstOrientation = 0d;
        }

        private void Fail(string errorCode, string message)
        {
            _result = Result<JointPathSampler>.Fail(errorCode, message);
            _complete = true;
            _stage = Stage.Done;
        }
    }

    /// <summary>Plan job that completes immediately (joint-space moves have no IK work).</summary>
    internal sealed class CompletedPlanJob : IPlanJob
    {
        private readonly Result<ITrajectory> _result;

        internal CompletedPlanJob(Result<ITrajectory> result)
        {
            _result = result;
        }

        public bool IsComplete => true;

        public Result<ITrajectory> Result => _result;

        public bool Step(int maxIkEvaluations) => true;

        public void Cancel() { }
    }
}
