using System;
using System.Collections.Generic;
using RoboSim.Bridge;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Projects a loaded robot model onto the <c>robot.limits</c> payload (M11 §3; issues #87 / #88).
    /// Pure function: no Unity types, no scene lookups, so it is covered by EditMode tests.
    /// </summary>
    public static class RobotLimitsFactory
    {
        private const double RadToDeg = 180.0 / Math.PI;

        /// <summary>
        /// Builds the limits payload for one engine instance.
        /// </summary>
        /// <param name="robotId">Engine instance id echoed to the page.</param>
        /// <param name="model">Loaded model; must not be null.</param>
        /// <returns>Payload carrying raw asymmetric travel limits in degrees.</returns>
        /// <remarks>
        /// Angles stay raw (<c>minDeg</c> / <c>maxDeg</c>) instead of being collapsed to a single
        /// symmetric envelope: IRB axes are asymmetric (IRB1200 J2 = -99.98/+130.00, IRB2600 J2 =
        /// -154.99/+95.00), and collapsing loses up to 39% of the negative-side travel, which makes the
        /// page miss a real over-travel. <c>ratedTorque</c> stays <c>null</c> when the vendor publishes
        /// no value (J1 is a vertical axis with zero static gravity torque).
        /// </remarks>
        public static RobotLimitsPayload FromModel(int robotId, IRobotModel model)
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            IReadOnlyList<JointDescriptor> joints = model.Joints;
            var entries = new List<JointLimitEntry>(joints.Count);
            for (int index = 0; index < joints.Count; index++)
            {
                JointDescriptor joint = joints[index];
                // Publish the descriptor's own index rather than the loop counter: the contract orders
                // joints J1..J6 today, but a reordered model would otherwise silently shift every axis
                // by one and report the wrong limits (AR-09: deterministic by index).
                entries.Add(new JointLimitEntry(
                    joint.Index,
                    joint.MinAngle * RadToDeg,
                    joint.MaxAngle * RadToDeg,
                    joint.RatedTorque));
            }

            return new RobotLimitsPayload(robotId, entries);
        }
    }
}
