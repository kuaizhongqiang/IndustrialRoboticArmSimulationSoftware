using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Tests.EditMode.Dynamics.Support;

namespace RoboSim.Tests.EditMode.Dynamics
{
    /// <summary>M04 U-01, U-04..U-07, U-10: RNEA against the closed-form two-link arm.</summary>
    public sealed class InverseDynamicsTests
    {
        private const double Gravity = 9.81;

        private static DynamicsOptions Options(double gravity = Gravity) =>
            new DynamicsOptions(new Double3(0d, -gravity, 0d));

        private static JointVector State(Random random, out JointVector velocity, out JointVector acceleration)
        {
            double q1 = (random.NextDouble() * 2d - 1d) * Math.PI;
            double q2 = (random.NextDouble() * 2d - 1d) * Math.PI;
            var joints = new JointVector(q1, q2, 0d, 0d, 0d, 0d);
            velocity = new JointVector(
                random.NextDouble() * 4d - 2d, random.NextDouble() * 4d - 2d, 0d, 0d, 0d, 0d);
            acceleration = new JointVector(
                random.NextDouble() * 4d - 2d, random.NextDouble() * 4d - 2d, 0d, 0d, 0d, 0d);
            return joints;
        }

        [Test]
        public void Compute_TwoLinkRandomStates_MatchesClosedForm()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, Options());
            var random = new Random(20261212);

            for (int sample = 0; sample < 1000; sample++)
            {
                JointVector joints = State(random, out JointVector velocities, out JointVector accelerations);
                Result<JointVector> result = solver.Compute(joints, velocities, accelerations, PayloadState.None);
                Assert.That(result.IsSuccess, Is.True, result.Message);

                JointVector expected = TwoLinkReference.Compute(model, joints, velocities, accelerations, Gravity);
                Assert.That(result.Value.J1, Is.EqualTo(expected.J1).Within(1e-9),
                    $"tau1 at sample {sample}");
                Assert.That(result.Value.J2, Is.EqualTo(expected.J2).Within(1e-9),
                    $"tau2 at sample {sample}");
                Assert.That(result.Value.J3, Is.EqualTo(0d).Within(1e-12));
                Assert.That(result.Value.J6, Is.EqualTo(0d).Within(1e-12));
            }
        }

        [Test]
        public void GravityTorque_HorizontalPose_MatchesStaticEquilibrium()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, Options());
            var joints = JointVector.Zero;

            JointVector torque = solver.GravityTorque(joints, PayloadState.None);
            JointVector expected = TwoLinkReference.Compute(
                model, joints, JointVector.Zero, JointVector.Zero, Gravity);

            Assert.That(torque.J1, Is.EqualTo(expected.J1).Within(1e-12));
            Assert.That(torque.J2, Is.EqualTo(expected.J2).Within(1e-12));
        }

        [Test]
        public void GravityTorque_VerticalHanging_IsZero()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, Options());
            var joints = new JointVector(-Math.PI / 2d, 0d, 0d, 0d, 0d, 0d);

            JointVector torque = solver.GravityTorque(joints, PayloadState.None);
            Assert.That(Math.Abs(torque.J1), Is.LessThanOrEqualTo(1e-9));
            Assert.That(Math.Abs(torque.J2), Is.LessThanOrEqualTo(1e-9));
        }

        [Test]
        public void Compute_ZeroVelocityAndAcceleration_EqualsGravityTorque()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, Options());
            var random = new Random(7);

            for (int sample = 0; sample < 50; sample++)
            {
                JointVector joints = State(random, out _, out _);
                JointVector gravity = solver.GravityTorque(joints, PayloadState.None);
                JointVector computed = solver.Compute(
                    joints, JointVector.Zero, JointVector.Zero, PayloadState.None).Value;

                Assert.That(computed.MaxAbsDifference(gravity), Is.LessThanOrEqualTo(1e-12));
            }
        }

        [Test]
        public void Compute_PayloadAtTcp_AddsExpectedGravityTorque()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, Options());
            var joints = JointVector.Zero;
            var payload = new PayloadState(5d, Double3.Zero, true);

            JointVector without = solver.Compute(
                joints, JointVector.Zero, JointVector.Zero, PayloadState.None).Value;
            JointVector with = solver.Compute(
                joints, JointVector.Zero, JointVector.Zero, payload).Value;

            double delta1 = with.J1 - without.J1;
            double delta2 = with.J2 - without.J2;
            double expected1 = 5d * Gravity * (model.L1 + model.L2);
            double expected2 = 5d * Gravity * model.L2;

            Assert.That(delta1, Is.EqualTo(expected1).Within(1e-9));
            Assert.That(delta2, Is.EqualTo(expected2).Within(1e-9));
        }

        [Test]
        public void Compute_NegativePayloadMass_ReturnsM4InvalidPayload()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, Options());
            var payload = new PayloadState(-1d, Double3.Zero, true);

            Result<JointVector> result = solver.Compute(
                JointVector.Zero, JointVector.Zero, JointVector.Zero, payload);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M4InvalidPayload));
        }
    }
}
