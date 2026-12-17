using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Teaching.Support;

namespace RoboSim.Tests.EditMode.Teaching
{
    /// <summary>
    /// O-10.4 / #130 and P-20 / #115: fixed-seed property tests for limit-hugging Cartesian
    /// paths. SafetyGuard must not produce false overspeed faults on steady or transition steps.
    /// </summary>
    public sealed class SafetyGuardPropertyTests
    {
        private IRobotModel _model;
        private IKinematicsSolver _kinematics;
        private MotionPlanner _planner;

        [SetUp]
        public void SetUp()
        {
            _model = FakeRobotModel.CreateAbb();
            _kinematics = KinematicsTestSupport.CreateSolver(_model);
            _planner = new MotionPlanner(_model);
        }

        [Test]
        public void LimitHuggingLinearPaths_Replay_NoFalseOverspeed()
        {
            var guard = new SafetyGuard(
                _kinematics, null, _model, 1, NullLogSink.Instance,
                new TeachingOptions { SingularityMode = SingularityMode.Fault });
            var random = new Random(20261216);
            var limits = new TeachingOptions().CreateCartesianLimits(1.0d);
            int verified = 0;

            for (int attempt = 0; attempt < 120 && verified < 12; attempt++)
            {
                JointVector start = AroundHome(random, 0.25d);
                JointVector target = start.Add(RandomDelta(random, 0.05d));
                if (_kinematics.EvaluateSingularity(start).IsSingular ||
                    _kinematics.EvaluateSingularity(target).IsSingular)
                {
                    continue;
                }

                Pose from = _kinematics.ForwardTcp(start);
                Pose to = _kinematics.ForwardTcp(target);
                Result<ITrajectory> planned = _planner.PlanLinear(
                    _kinematics, start, from, to, limits, VelocityProfileKind.SCurve);
                if (!planned.IsSuccess)
                {
                    continue;
                }

                ReplaySingleSegment(guard, planned.Value, start, "linear#" + verified);
                verified++;
            }

            Assert.That(verified, Is.GreaterThanOrEqualTo(6),
                "fixed seed must produce enough feasible limit-hugging paths");
        }

        [Test]
        public void TwoSegmentReplay_TransitionSteps_NoFalseOverspeed()
        {
            var guard = new SafetyGuard(
                _kinematics, null, _model, 1, NullLogSink.Instance,
                new TeachingOptions { SingularityMode = SingularityMode.Fault });
            var random = new Random(20261217);
            var limits = new TeachingOptions().CreateCartesianLimits(1.0d);
            int verified = 0;

            for (int attempt = 0; attempt < 120 && verified < 8; attempt++)
            {
                JointVector start = AroundHome(random, 0.25d);
                JointVector mid = start.Add(RandomDelta(random, 0.04d));
                JointVector end = mid.Add(RandomDelta(random, 0.04d));
                if (_kinematics.EvaluateSingularity(start).IsSingular ||
                    _kinematics.EvaluateSingularity(mid).IsSingular ||
                    _kinematics.EvaluateSingularity(end).IsSingular)
                {
                    continue;
                }

                Result<ITrajectory> first = _planner.PlanLinear(
                    _kinematics, start, _kinematics.ForwardTcp(start), _kinematics.ForwardTcp(mid),
                    limits, VelocityProfileKind.SCurve);
                Result<ITrajectory> second = _planner.PlanLinear(
                    _kinematics, mid, _kinematics.ForwardTcp(mid), _kinematics.ForwardTcp(end),
                    limits, VelocityProfileKind.SCurve);
                if (!first.IsSuccess || !second.IsSuccess)
                {
                    continue;
                }

                ReplayTwoSegments(guard, first.Value, second.Value, "transition#" + verified);
                verified++;
            }

            Assert.That(verified, Is.GreaterThanOrEqualTo(4),
                "fixed seed must produce enough feasible two-segment paths");
        }

        [Test]
        public void AnalyticCheck_Overspeed_IsStillFlagged()
        {
            var guard = new SafetyGuard(_kinematics, null, _model, 1, NullLogSink.Instance);
            JointVector target = TeachingTestSupport.Home;
            JointVector overspeed = new JointVector(
                _model.Joints[0].MaxVelocity * 2d, 0d, 0d, 0d, 0d, 0d);

            SafetyCheckResult result = guard.Check(
                target, overspeed, JointVector.Zero, SimConstants.DeltaTime, false);

            Assert.That(result.IsSafe, Is.False);
            Assert.That(result.Violation, Is.EqualTo(SafetyViolation.Overspeed));
        }

        [Test]
        public void SingularityMode_SlowDownAndFault_AreConfigurable()
        {
            JointVector nearWrist = TeachingTestSupport.Home.WithComponent(4, 0.01d);
            SingularityReport report = _kinematics.EvaluateSingularity(nearWrist);
            Assert.That(report.IsSingular || report.IsNearSingular, Is.True,
                "test pose must lie inside the singularity warning band");
            Assert.That(report.Margin, Is.GreaterThan(0d));

            var slowGuard = new SafetyGuard(
                _kinematics, null, _model, 1, NullLogSink.Instance,
                new TeachingOptions { SingularityMode = SingularityMode.SlowDown });
            SafetyCheckResult slow = slowGuard.Check(
                nearWrist, JointVector.Zero, JointVector.Zero, SimConstants.DeltaTime, true);
            Assert.That(slow.IsSafe, Is.True);
            Assert.That(slow.SpeedScale, Is.GreaterThan(0d).And.LessThan(1d));

            var faultGuard = new SafetyGuard(
                _kinematics, null, _model, 1, NullLogSink.Instance,
                new TeachingOptions { SingularityMode = SingularityMode.Fault });
            SafetyCheckResult fault = faultGuard.Check(
                nearWrist, JointVector.Zero, JointVector.Zero, SimConstants.DeltaTime, true);
            Assert.That(fault.IsSafe, Is.False);
            Assert.That(fault.Violation, Is.EqualTo(SafetyViolation.Singularity));
        }

        private void ReplaySingleSegment(SafetyGuard guard, ITrajectory trajectory, JointVector start, string label)
        {
            guard.ResetRates();
            double duration = trajectory.Duration;
            double elapsed = 0d;
            while (elapsed < duration - 1e-12d)
            {
                double step = Math.Min(SimConstants.DeltaTime, duration - elapsed);
                double next = elapsed + step;
                trajectory.EvaluateJoints(next, out JointVector joints, out JointVector v, out JointVector a);
                SafetyCheckResult check = guard.Check(joints, v, a, step, true);
                Assert.That(check.IsSafe, Is.True,
                    label + " t=" + next.ToString("F6") + " " + check.Violation + ": " + check.Message);
                elapsed = next;
            }
        }

        private void ReplayTwoSegments(
            SafetyGuard guard, ITrajectory first, ITrajectory second, string label)
        {
            guard.ResetRates();
            ITrajectory current = first;
            double elapsed = 0d;
            double remaining = SimConstants.DeltaTime;
            int segment = 0;
            int guardLoop = 0;
            while (segment < 2 && guardLoop++ < 200000)
            {
                if (current == null)
                {
                    segment++;
                    if (segment >= 2)
                    {
                        break;
                    }
                    current = second;
                    elapsed = 0d;
                    continue;
                }

                double duration = current.Duration;
                double step = Math.Min(remaining, duration - elapsed);
                if (step <= 1e-12d)
                {
                    current = null;
                    continue;
                }

                double next = elapsed + step;
                current.EvaluateJoints(next, out JointVector joints, out JointVector v, out JointVector a);
                SafetyCheckResult check = guard.Check(joints, v, a, step, true);
                Assert.That(check.IsSafe, Is.True,
                    label + " segment=" + segment + " t=" + next.ToString("F6") + " "
                    + check.Violation + ": " + check.Message);
                remaining -= step;
                elapsed = next;
                if (elapsed >= duration - 1e-12d)
                {
                    current = null;
                    elapsed = 0d;
                }
                if (remaining <= 1e-12d)
                {
                    remaining = SimConstants.DeltaTime;
                }
            }

            Assert.That(segment, Is.GreaterThanOrEqualTo(2), "both segments must complete");
        }

        private static JointVector AroundHome(Random random, double amplitude)
        {
            JointVector home = TeachingTestSupport.Home;
            var values = new double[JointVector.Count];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = home[index] + (random.NextDouble() * 2d - 1d) * amplitude;
            }
            return new JointVector(values[0], values[1], values[2], values[3], values[4], values[5]);
        }

        private static JointVector RandomDelta(Random random, double amplitude)
        {
            var values = new double[JointVector.Count];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = (random.NextDouble() * 2d - 1d) * amplitude;
            }
            return new JointVector(values[0], values[1], values[2], values[3], values[4], values[5]);
        }
    }
}
