using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Tests.EditMode.Dynamics.Support;

namespace RoboSim.Tests.EditMode.Dynamics
{
    /// <summary>M04 §3.5: optional viscous and Coulomb friction.</summary>
    public sealed class FrictionTests
    {
        private static DynamicsOptions FrictionOptions(double viscous, double coulomb, bool enabled = true)
        {
            var b = new double[6];
            var c = new double[6];
            b[0] = viscous;
            c[0] = coulomb;
            return new DynamicsOptions(
                Double3.Zero,
                frictionEnabled: enabled,
                friction: new FrictionParameters(b, c));
        }

        [Test]
        public void Compute_FrictionEnabled_AddsSmoothedFrictionTorque()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, FrictionOptions(0.1d, 0.05d));
            var joints = JointVector.Zero;
            var velocities = new JointVector(1d, 0d, 0d, 0d, 0d, 0d);

            JointVector torque = solver.Compute(joints, velocities, JointVector.Zero, PayloadState.None).Value;

            double expected = 0.1d + 0.05d * Math.Tanh(1d / Tolerances.DynamicsFrictionVelocity);
            Assert.That(torque.J1, Is.EqualTo(expected).Within(1e-9));
            Assert.That(torque.J2, Is.EqualTo(0d).Within(1e-12));
        }

        [Test]
        public void Compute_FrictionSignFollowsJointVelocity()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, FrictionOptions(0.1d, 0.05d));
            var velocities = new JointVector(-1d, 0d, 0d, 0d, 0d, 0d);

            JointVector torque = solver.Compute(
                JointVector.Zero, velocities, JointVector.Zero, PayloadState.None).Value;

            double expected = -0.1d - 0.05d * Math.Tanh(1d / Tolerances.DynamicsFrictionVelocity);
            Assert.That(torque.J1, Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void Compute_FrictionDisabled_AddsNothing()
        {
            var model = new TwoLinkRobotModel();
            var solver = new InverseDynamicsSolver(model, FrictionOptions(0.1d, 0.05d, enabled: false));
            var velocities = new JointVector(1d, 0d, 0d, 0d, 0d, 0d);

            JointVector torque = solver.Compute(
                JointVector.Zero, velocities, JointVector.Zero, PayloadState.None).Value;

            Assert.That(torque.J1, Is.EqualTo(0d).Within(1e-12));
        }
    }
}
