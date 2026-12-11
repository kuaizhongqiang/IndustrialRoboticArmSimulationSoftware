using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Kinematics
{
    /// <summary>
    /// Default solution selector: minimum summed joint distance among limit-valid branches,
    /// with lexicographic J1..J6 tie-breaking for determinism.
    /// </summary>
    public sealed class NearestJointDistanceSelector : IInverseSolutionSelector
    {
        /// <inheritdoc/>
        public int Select(IReadOnlyList<JointVector> solutions, JointVector current, IRobotModel model)
        {
            if (solutions == null || solutions.Count == 0) return -1;

            int bestIndex = -1;
            double bestDistance = double.PositiveInfinity;

            for (int index = 0; index < solutions.Count; index++)
            {
                JointVector candidate = solutions[index];
                if (!WithinLimits(candidate, model)) continue;

                double distance = JointDistance(candidate, current);
                if (bestIndex < 0 ||
                    distance < bestDistance ||
                    (distance.Equals(bestDistance) && CompareLexicographic(candidate, solutions[bestIndex]) < 0))
                {
                    bestIndex = index;
                    bestDistance = distance;
                }
            }

            return bestIndex;
        }

        /// <summary>Allocation-free overload used by the analytic solver's internal buffer.</summary>
        public int Select(JointVector[] solutions, int count, JointVector current, JointDescriptor[] joints)
        {
            if (solutions == null || count <= 0) return -1;

            int bestIndex = -1;
            double bestDistance = double.PositiveInfinity;

            for (int index = 0; index < count; index++)
            {
                JointVector candidate = solutions[index];
                if (!WithinLimits(candidate, joints)) continue;

                double distance = JointDistance(candidate, current);
                if (bestIndex < 0 ||
                    distance < bestDistance ||
                    (distance.Equals(bestDistance) && CompareLexicographic(candidate, solutions[bestIndex]) < 0))
                {
                    bestIndex = index;
                    bestDistance = distance;
                }
            }

            return bestIndex;
        }

        private static bool WithinLimits(JointVector q, JointDescriptor[] joints)
        {
            return q.J1 >= joints[0].MinAngle - Tolerances.JointLimit
                   && q.J1 <= joints[0].MaxAngle + Tolerances.JointLimit
                   && q.J2 >= joints[1].MinAngle - Tolerances.JointLimit
                   && q.J2 <= joints[1].MaxAngle + Tolerances.JointLimit
                   && q.J3 >= joints[2].MinAngle - Tolerances.JointLimit
                   && q.J3 <= joints[2].MaxAngle + Tolerances.JointLimit
                   && q.J4 >= joints[3].MinAngle - Tolerances.JointLimit
                   && q.J4 <= joints[3].MaxAngle + Tolerances.JointLimit
                   && q.J5 >= joints[4].MinAngle - Tolerances.JointLimit
                   && q.J5 <= joints[4].MaxAngle + Tolerances.JointLimit
                   && q.J6 >= joints[5].MinAngle - Tolerances.JointLimit
                   && q.J6 <= joints[5].MaxAngle + Tolerances.JointLimit;
        }

        private static double JointDistance(JointVector a, JointVector b)
        {
            return System.Math.Abs(a.J1 - b.J1)
                   + System.Math.Abs(a.J2 - b.J2)
                   + System.Math.Abs(a.J3 - b.J3)
                   + System.Math.Abs(a.J4 - b.J4)
                   + System.Math.Abs(a.J5 - b.J5)
                   + System.Math.Abs(a.J6 - b.J6);
        }

        private static bool WithinLimits(JointVector q, IRobotModel model)
        {
            for (int i = 0; i < JointVector.Count; i++)
            {
                JointDescriptor joint = model.Joints[i];
                if (q[i] < joint.MinAngle - Tolerances.JointLimit) return false;
                if (q[i] > joint.MaxAngle + Tolerances.JointLimit) return false;
            }
            return true;
        }

        private static int CompareLexicographic(JointVector a, JointVector b)
        {
            for (int i = 0; i < JointVector.Count; i++)
            {
                int comparison = a[i].CompareTo(b[i]);
                if (comparison != 0) return comparison;
            }
            return 0;
        }
    }
}
