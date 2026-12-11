using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Motion.Support;

namespace RoboSim.Tests.EditMode.Motion
{
    /// <summary>M03 U-01..U-07: velocity profiles exercised through joint plans.</summary>
    public sealed class VelocityProfileTests
    {
        private static JointVector One(double value) => new JointVector(value, value, value, value, value, value);

        [Test]
        public void PlanJoint_Trapezoid_MatchesReferenceTiming()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            Result<ITrajectory> result = planner.PlanJoint(
                solver,
                JointVector.Zero,
                new JointVector(1d, 0d, 0d, 0d, 0d, 0d),
                One(1d), One(2d), One(10d),
                VelocityProfileKind.Trapezoid);

            ITrajectory trajectory = MotionTestSupport.Require(result);
            Assert.That(trajectory.Duration, Is.EqualTo(1.5).Within(1e-12));

            MotionSample atPeak = trajectory.Evaluate(0.5);
            Assert.That(atPeak.Joints.J1, Is.EqualTo(0.25).Within(1e-12));
            Assert.That(atPeak.JointVelocities.J1, Is.EqualTo(1d).Within(1e-12));

            MotionSample atFlatEnd = trajectory.Evaluate(1.0);
            Assert.That(atFlatEnd.Joints.J1, Is.EqualTo(0.75).Within(1e-12));
            Assert.That(atFlatEnd.JointVelocities.J1, Is.EqualTo(1d).Within(1e-12));

            Assert.That(trajectory.Evaluate(2d).Joints.J1, Is.EqualTo(1d).Within(1e-12));
        }

        [Test]
        public void PlanJoint_TrapezoidShortDistance_DegeneratesToTriangle()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver,
                JointVector.Zero,
                new JointVector(0.2, 0d, 0d, 0d, 0d, 0d),
                One(1d), One(2d), One(10d),
                VelocityProfileKind.Trapezoid));

            double peakVelocity = Math.Sqrt(0.4);
            double expectedDuration = 2d * peakVelocity / 2d;
            Assert.That(trajectory.Duration, Is.EqualTo(expectedDuration).Within(1e-9));

            MotionSample middle = trajectory.Evaluate(trajectory.Duration / 2d);
            Assert.That(middle.Joints.J1, Is.EqualTo(0.1).Within(1e-12));
            Assert.That(middle.JointVelocities.J1, Is.EqualTo(peakVelocity).Within(1e-9));
        }

        [Test]
        public void PlanJoint_SCurve_RespectsVelocityAccelerationAndJerkLimits()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver,
                JointVector.Zero,
                new JointVector(1d, 0d, 0d, 0d, 0d, 0d),
                One(1d), One(2d), One(10d),
                VelocityProfileKind.SCurve));

            const int samples = 4000;
            double dt = trajectory.Duration / samples;
            MotionSample previous = trajectory.Evaluate(0d);
            MotionSample current = trajectory.Evaluate(dt);

            for (int i = 1; i < samples; i++)
            {
                MotionSample next = trajectory.Evaluate((i + 1) * dt);
                double velocity = Math.Abs(current.JointVelocities.J1);
                double acceleration = Math.Abs(current.JointAccelerations.J1);
                double jerk = Math.Abs((next.JointVelocities.J1 - previous.JointVelocities.J1) / (2d * dt));

                Assert.That(velocity, Is.LessThanOrEqualTo(1d + 1e-9), $"velocity at sample {i}");
                Assert.That(acceleration, Is.LessThanOrEqualTo(2d + 1e-9), $"acceleration at sample {i}");
                Assert.That(jerk, Is.LessThanOrEqualTo(10d + 1e-3), $"jerk at sample {i}");

                previous = current;
                current = next;
            }

            Assert.That(trajectory.Evaluate(trajectory.Duration).Joints.J1, Is.EqualTo(1d).Within(1e-12));
            Assert.That(trajectory.Evaluate(trajectory.Duration).JointVelocities.J1, Is.EqualTo(0d).Within(1e-9));
        }

        [Test]
        public void PlanJoint_SCurveWithoutFlatSegment_ReachesDistance()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver,
                JointVector.Zero,
                new JointVector(0.5, 0d, 0d, 0d, 0d, 0d),
                One(1d), One(2d), One(10d),
                VelocityProfileKind.SCurve));

            double peak = 0d;
            const int samples = 2000;
            for (int i = 0; i <= samples; i++)
            {
                MotionSample sample = trajectory.Evaluate(trajectory.Duration * i / samples);
                peak = Math.Max(peak, Math.Abs(sample.JointVelocities.J1));
            }

            Assert.That(peak, Is.LessThan(1d), "The short move must not reach the configured top speed.");
            Assert.That(trajectory.Evaluate(trajectory.Duration).Joints.J1, Is.EqualTo(0.5).Within(1e-12));
        }

        [Test]
        public void PlanJoint_Derivatives_AreConsistentWithFiniteDifferences()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver,
                new JointVector(0.1, 0.2, 0.3, 0.4, 0.5, 0.6),
                new JointVector(0.7, -0.2, 0.5, 0.1, 0.9, 0.2),
                One(1.5), One(3d), One(20d),
                VelocityProfileKind.SCurve));

            double dt = trajectory.Duration * 1e-4;
            double start = trajectory.Duration * 0.15;
            double end = trajectory.Duration * 0.85;
            for (double time = start; time <= end; time += (end - start) / 50d)
            {
                MotionSample before = trajectory.Evaluate(time - dt);
                MotionSample at = trajectory.Evaluate(time);
                MotionSample after = trajectory.Evaluate(time + dt);

                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double velocity = (after.Joints[joint] - before.Joints[joint]) / (2d * dt);
                    double acceleration = (after.JointVelocities[joint] - before.JointVelocities[joint]) / (2d * dt);
                    Assert.That(at.JointVelocities[joint], Is.EqualTo(velocity).Within(1e-4),
                        $"velocity joint {joint + 1} at t={time:F4}");
                    Assert.That(at.JointAccelerations[joint], Is.EqualTo(acceleration).Within(1e-3),
                        $"acceleration joint {joint + 1} at t={time:F4}");
                }
            }
        }

        [Test]
        public void PlanJoint_SixAxes_ArriveSynchronously()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            var from = new JointVector(0.1, 0.2, -0.1, 0.3, 0.6, 0.4);
            var to = new JointVector(0.9, -0.3, 0.5, 0.1, 1.0, -0.2);
            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver, from, to, One(2d), One(4d), One(40d),
                VelocityProfileKind.Trapezoid));

            MotionSample end = trajectory.Evaluate(trajectory.Duration);
            Assert.That(end.Joints.MaxAbsDifference(to), Is.LessThanOrEqualTo(1e-12));

            MotionSample beforeEnd = trajectory.Evaluate(Math.Max(0d, trajectory.Duration - 1e-6));
            Assert.That(beforeEnd.Joints.MaxAbsDifference(to), Is.GreaterThan(1e-12));
        }

        [Test]
        public void PlanJoint_PerAxisVelocities_StayWithinLimits()
        {
            IRobotModel model = FakeRobotModel.CreateAbb();
            IKinematicsSolver solver = MotionTestSupport.CreateSolver(model);
            MotionPlanner planner = MotionTestSupport.CreatePlanner(model);

            var from = new JointVector(0.1, 0.2, -0.1, 0.3, 0.6, 0.4);
            var velocities = new JointVector(1.9, 1.5, 2.0, 1.2, 1.8, 2.0);
            var accelerations = new JointVector(3.5, 3.0, 4.0, 2.5, 3.8, 4.0);
            var jerks = new JointVector(35d, 30d, 40d, 25d, 38d, 40d);
            var to = new JointVector(0.8, -0.4, 0.3, 0.0, 0.9, -0.1);

            ITrajectory trajectory = MotionTestSupport.Require(planner.PlanJoint(
                solver, from, to, velocities, accelerations, jerks,
                VelocityProfileKind.SCurve));

            const int samples = 2000;
            for (int i = 0; i <= samples; i++)
            {
                MotionSample sample = trajectory.Evaluate(trajectory.Duration * i / samples);
                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    Assert.That(Math.Abs(sample.JointVelocities[joint]),
                        Is.LessThanOrEqualTo(velocities[joint] + 1e-9),
                        $"joint {joint + 1} velocity at sample {i}");
                    Assert.That(Math.Abs(sample.JointAccelerations[joint]),
                        Is.LessThanOrEqualTo(accelerations[joint] + 1e-9),
                        $"joint {joint + 1} acceleration at sample {i}");
                }
            }
        }
    }
}
