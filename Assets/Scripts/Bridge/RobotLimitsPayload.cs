using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using RoboSim.Bridge.Generated;

namespace RoboSim.Bridge
{
    /// <summary>
    /// One joint's limits as published to the page (M11 §3 <c>robot.limits</c>; issues #87 / #88).
    /// Angles are degrees and torque is N·m at this boundary (AR-11).
    /// </summary>
    public readonly struct JointLimitEntry
    {
        /// <summary>Creates an entry.</summary>
        /// <param name="index">Zero-based joint index (0 = J1).</param>
        /// <param name="minDeg">Lower travel limit in degrees.</param>
        /// <param name="maxDeg">Upper travel limit in degrees.</param>
        /// <param name="ratedTorqueNm">Rated torque in N·m, or <c>null</c> when the vendor publishes none.</param>
        public JointLimitEntry(int index, double minDeg, double maxDeg, double? ratedTorqueNm)
        {
            Index = index;
            MinDeg = minDeg;
            MaxDeg = maxDeg;
            RatedTorqueNm = ratedTorqueNm;
        }

        /// <summary>Zero-based joint index (0 = J1).</summary>
        public int Index { get; }

        /// <summary>Lower travel limit in degrees (raw, not symmetric-collapsed).</summary>
        public double MinDeg { get; }

        /// <summary>Upper travel limit in degrees (raw, not symmetric-collapsed).</summary>
        public double MaxDeg { get; }

        /// <summary>
        /// Rated torque in N·m; <c>null</c> when unavailable. Must never be 0: the page treats 0 as
        /// "configured" and would then render 0% usage and never warn (M11 §3 note).
        /// </summary>
        public double? RatedTorqueNm { get; }

        /// <summary>Builds the wire object, omitting <c>ratedTorqueNm</c> when unset.</summary>
        /// <returns>JSON object for this joint.</returns>
        public JObject ToJObject()
        {
            var joint = new JObject
            {
                ["index"] = Index,
                ["minDeg"] = MinDeg,
                ["maxDeg"] = MaxDeg,
            };

            // The contract requires the field to be absent, not null and not 0, so the consumer can
            // tell "not configured" (J1 is a vertical axis with no static gravity torque) from a real
            // rating. A 0 here would silently disable overload detection for that axis.
            if (RatedTorqueNm.HasValue && RatedTorqueNm.Value > 0d)
            {
                joint["ratedTorqueNm"] = RatedTorqueNm.Value;
            }

            return joint;
        }
    }

    /// <summary>
    /// Payload of the <c>robot.limits</c> fact (M11 §3): per-joint travel and torque limits of the
    /// currently loaded model. Pushed once after <c>boot.ready</c> and again after every
    /// <c>scenario.loaded</c>, so the page never shows another model's limits.
    /// </summary>
    public readonly struct RobotLimitsPayload
    {
        /// <summary>Creates a payload.</summary>
        /// <param name="robotId">Engine instance id; the page drops tables whose id does not match.</param>
        /// <param name="joints">Per-joint limits in J1..J6 order.</param>
        public RobotLimitsPayload(int robotId, IReadOnlyList<JointLimitEntry> joints)
        {
            RobotId = robotId;
            Joints = joints ?? new JointLimitEntry[0];
        }

        /// <summary>Engine instance id used by the page to discard stale tables.</summary>
        public int RobotId { get; }

        /// <summary>Per-joint limits in J1..J6 order.</summary>
        public IReadOnlyList<JointLimitEntry> Joints { get; }

        /// <summary>Builds the wire payload object.</summary>
        /// <returns>JSON object accepted by <c>IBridgeEmitter.EmitImmediate</c>.</returns>
        public JObject ToJObject()
        {
            var array = new JArray();
            for (int index = 0; index < Joints.Count; index++)
            {
                array.Add(Joints[index].ToJObject());
            }

            return new JObject
            {
                ["robotId"] = RobotId,
                ["joints"] = array,
            };
        }

        /// <summary>Publishes this payload as the <c>robot.limits</c> fact.</summary>
        /// <param name="emitter">Emitter to publish through; must not be null.</param>
        /// <remarks>
        /// Uses the immediate path: the page needs the table before it can paint limits, and a merged
        /// 50 ms window could otherwise deliver the previous model's table right after a scenario switch.
        /// </remarks>
        public void EmitTo(IBridgeEmitter emitter)
        {
            if (emitter == null)
            {
                throw new ArgumentNullException(nameof(emitter));
            }

            emitter.EmitImmediate(BridgeProtocol.RobotLimitsType, ToJObject());
        }
    }
}
