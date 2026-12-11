using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Motion.Support
{
    /// <summary>Shared helpers for M3 trajectory tests.</summary>
    public static class MotionTestSupport
    {
        /// <summary>Joint configuration used by Cartesian tests; away from singularities.</summary>
        public static JointVector SafeJoints => new JointVector(0.2, 0.3, -0.4, 0.5, 0.7, 0.6);

        /// <summary>Cartesian limits used by tests (m/s, m/s^2, m/s^3, rad/s, rad/s^2, rad/s^3).</summary>
        public static MotionLimits DefaultLimits => new MotionLimits(0.2, 0.5, 2.0, 1.0, 2.0, 10.0);

        /// <summary>Builds a planner bound to the model.</summary>
        public static MotionPlanner CreatePlanner(IRobotModel model) => new MotionPlanner(model);

        /// <summary>Builds the analytic solver for the model.</summary>
        public static IKinematicsSolver CreateSolver(IRobotModel model) =>
            KinematicsTestSupport.CreateSolver(model);

        /// <summary>Distance from <paramref name="point"/> to the infinite line through a and b (m).</summary>
        public static double DistanceToLine(Double3 point, Double3 a, Double3 b)
        {
            Double3 direction = b - a;
            double lengthSquared = direction.LengthSquared;
            if (lengthSquared <= 0d)
            {
                return (point - a).Length;
            }
            double projection = Double3.Dot(point - a, direction) / lengthSquared;
            Double3 closest = a + direction * projection;
            return (point - closest).Length;
        }

        /// <summary>Shortest-arc orientation difference (rad), stable near identity.</summary>
        public static double RotationAngle(QuaternionD a, QuaternionD b)
        {
            QuaternionD delta = a.Conjugate * b;
            if (delta.W < 0d)
            {
                delta = new QuaternionD(-delta.X, -delta.Y, -delta.Z, -delta.W);
            }
            double vectorNorm = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z);
            return 2d * Math.Atan2(vectorNorm, delta.W);
        }

        /// <summary>Largest |joint velocity| / limit across the sample.</summary>
        public static double VelocityRatio(MotionSample sample, IRobotModel model)
        {
            double worst = 0d;
            for (int i = 0; i < JointVector.Count; i++)
            {
                double limit = model.Joints[i].MaxVelocity;
                if (limit > 0d)
                {
                    worst = Math.Max(worst, Math.Abs(sample.JointVelocities[i]) / limit);
                }
            }
            return worst;
        }

        /// <summary>Largest |joint acceleration| / limit across the sample.</summary>
        public static double AccelerationRatio(MotionSample sample, IRobotModel model)
        {
            double worst = 0d;
            for (int i = 0; i < JointVector.Count; i++)
            {
                double limit = model.Joints[i].MaxAcceleration;
                if (limit > 0d)
                {
                    worst = Math.Max(worst, Math.Abs(sample.JointAccelerations[i]) / limit);
                }
            }
            return worst;
        }

        /// <summary>Evaluates the trajectory at <paramref name="samples"/>+1 evenly spaced times.</summary>
        public static MotionSample[] Sample(ITrajectory trajectory, int samples)
        {
            var result = new MotionSample[samples + 1];
            for (int i = 0; i <= samples; i++)
            {
                result[i] = trajectory.Evaluate(trajectory.Duration * i / samples);
            }
            return result;
        }

        /// <summary>Asserts that a plan succeeded and returns its trajectory.</summary>
        public static ITrajectory Require(Result<ITrajectory> result)
        {
            Assert.That(result.IsSuccess, Is.True, $"{result.ErrorCode}: {result.Message}");
            return result.Value;
        }
    }
}
