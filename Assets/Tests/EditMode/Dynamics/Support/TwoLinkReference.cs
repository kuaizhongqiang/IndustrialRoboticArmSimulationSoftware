using System;
using RoboSim.Core.Numerics;

namespace RoboSim.Tests.EditMode.Dynamics.Support
{
    /// <summary>Closed-form planar two-link dynamics (M04 §8.1). Gravity acts along -Y.</summary>
    public static class TwoLinkReference
    {
        /// <summary>Computes the two joint torques (N·m) from the closed-form equations.</summary>
        public static JointVector Compute(
            TwoLinkRobotModel model,
            JointVector joints,
            JointVector velocities,
            JointVector accelerations,
            double gravity)
        {
            double q1 = joints.J1;
            double q2 = joints.J2;
            double qd1 = velocities.J1;
            double qd2 = velocities.J2;
            double qdd1 = accelerations.J1;
            double qdd2 = accelerations.J2;

            MassTerms(model, q2, out double m11, out double m12, out double m22);
            double h = -model.M2 * model.L1 * model.Lc2 * Math.Sin(q2);

            double c1 = h * (2d * qd1 * qd2 + qd2 * qd2);
            double c2 = -h * qd1 * qd1;

            double g1 = (model.M1 * model.Lc1 + model.M2 * model.L1) * gravity * Math.Cos(q1)
                        + model.M2 * model.Lc2 * gravity * Math.Cos(q1 + q2);
            double g2 = model.M2 * model.Lc2 * gravity * Math.Cos(q1 + q2);

            double tau1 = m11 * qdd1 + m12 * qdd2 + c1 + g1;
            double tau2 = m12 * qdd1 + m22 * qdd2 + c2 + g2;
            return new JointVector(tau1, tau2, 0d, 0d, 0d, 0d);
        }

        /// <summary>Computes the 2x2 mass matrix terms.</summary>
        public static void MassTerms(
            TwoLinkRobotModel model,
            double q2,
            out double m11,
            out double m12,
            out double m22)
        {
            double cos2 = Math.Cos(q2);
            m11 = model.I1 + model.I2
                  + model.M1 * model.Lc1 * model.Lc1
                  + model.M2 * (model.L1 * model.L1 + model.Lc2 * model.Lc2
                                + 2d * model.L1 * model.Lc2 * cos2);
            m12 = model.I2 + model.M2 * (model.Lc2 * model.Lc2 + model.L1 * model.Lc2 * cos2);
            m22 = model.I2 + model.M2 * model.Lc2 * model.Lc2;
        }
    }
}
