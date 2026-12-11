using RoboSim.Core.Numerics;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode.Kinematics.Support
{
    /// <summary>Deterministic low-discrepancy sampling for manipulability calibration.</summary>
    public static class HaltonSequence
    {
        private static readonly int[] Bases = { 2, 3, 5, 7, 11, 13 };

        public static double Next(int index, int dimension)
        {
            double result = 0d;
            double fraction = 1d;
            int i = index + 1;
            int basis = Bases[dimension % Bases.Length];
            while (i > 0)
            {
                fraction /= basis;
                result += fraction * (i % basis);
                i /= basis;
            }
            return result;
        }

        public static JointVector Joints(int index, IRobotModel model)
        {
            var values = new double[6];
            for (int i = 0; i < 6; i++)
            {
                JointDescriptor joint = model.Joints[i];
                values[i] = joint.MinAngle + (joint.MaxAngle - joint.MinAngle) * Next(index, i);
            }
            return new JointVector(values[0], values[1], values[2], values[3], values[4], values[5]);
        }
    }
}
