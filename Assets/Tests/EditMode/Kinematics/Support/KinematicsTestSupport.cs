using System;
using System.IO;
using NUnit.Framework;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Tests.EditMode.Kinematics.Support
{
    /// <summary>Shared helpers for kinematics tests.</summary>
    public static class KinematicsTestSupport
    {
        private sealed class NullLog : ILogSink
        {
            public void Log(LogSeverity severity, string code, string message) { }
        }

        public static string RealConfig(string model, string file)
        {
            string root = FindProjectRoot();
            if (root == null) return null;
            string path = Path.Combine(root, "Assets", "Robots", model, file);
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        }

        private static string FindProjectRoot()
        {
            string[] starts =
            {
                TestContext.CurrentContext.TestDirectory,
                Directory.GetCurrentDirectory(),
                AppContext.BaseDirectory,
            };

            foreach (string start in starts)
            {
                DirectoryInfo directory = new DirectoryInfo(start);
                for (int depth = 0; depth < 12 && directory != null; depth++)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "Assets", "Robots")))
                    {
                        return directory.FullName;
                    }
                    directory = directory.Parent;
                }
            }
            return null;
        }

        public static IRobotModel LoadReal(string model, string file)
        {
            string path = RealConfig(model, file);
            if (path == null) Assert.Ignore($"Real model config not available: {model}/{file}");

            var result = new RobotModelLoader(new NullLog()).Load(path);
            Assert.That(result.IsSuccess, Is.True, result.Message);
            return result.Value;
        }

        public static IKinematicsSolver CreateSolver(IRobotModel model)
        {
            var result = KinematicsFactory.Create(model, log: new NullLog());
            Assert.That(result.IsSuccess, Is.True, result.Message);
            return result.Value;
        }

        public static JointVector RandomJoints(Random random, IRobotModel model, double marginDeg = 1d)
        {
            const double degToRad = Math.PI / 180d;
            double margin = marginDeg * degToRad;
            var values = new double[6];
            for (int i = 0; i < 6; i++)
            {
                JointDescriptor joint = model.Joints[i];
                double low = joint.MinAngle + margin;
                double high = joint.MaxAngle - margin;
                if (high <= low)
                {
                    low = joint.MinAngle;
                    high = joint.MaxAngle;
                }
                values[i] = low + (high - low) * random.NextDouble();
            }
            return new JointVector(values[0], values[1], values[2], values[3], values[4], values[5]);
        }

        public static double Theta0(IRobotModel model) =>
            Math.Atan2(model.Joints[4].Origin.X, model.Joints[3].Origin.Z);

        public static double L3(IRobotModel model)
        {
            double a3 = model.Joints[3].Origin.Z;
            double d4 = model.Joints[4].Origin.X;
            return Math.Sqrt(a3 * a3 + d4 * d4);
        }

        public static Double3 RotationVector(QuaternionD delta)
        {
            QuaternionD q = delta;
            if (q.W < 0d) q = new QuaternionD(-q.X, -q.Y, -q.Z, -q.W);
            double vectorNorm = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z);
            if (vectorNorm <= 1e-15) return Double3.Zero;
            double angle = 2d * Math.Atan2(vectorNorm, q.W);
            return new Double3(q.X, q.Y, q.Z) * (angle / vectorNorm);
        }

        public static void AssertPoseMatches(Pose expected, Pose actual, double tolerance, string context)
        {
            double positionError = (expected.Position - actual.Position).Length;
            Assert.That(positionError, Is.LessThanOrEqualTo(tolerance),
                $"{context}: position error {positionError:E3} > {tolerance:E3}");
            double angle = ReferenceFk.RotationAngle(expected, actual);
            Assert.That(angle, Is.LessThanOrEqualTo(tolerance),
                $"{context}: rotation error {angle:E3} > {tolerance:E3}");
        }
    }
}
