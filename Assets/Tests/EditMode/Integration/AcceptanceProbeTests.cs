using System;
using System.Diagnostics;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.Tests.EditMode.Dynamics.Support;
using RoboSim.Tests.EditMode.Kinematics.Support;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// G4 acceptance probe. It asserts nothing beyond basic success; its purpose is to print the
    /// measured numbers that docs/04-物理与数据/物理验证报告.md quotes, so the report stays
    /// reproducible instead of relying on hand-typed values. Run it explicitly:
    /// <c>AcceptanceProbeTests.Probe_PrintPhysicsAndPerformanceMetrics</c>.
    /// </summary>
    [Category("Acceptance")]
    public sealed class AcceptanceProbeTests
    {
        private const int IkSamples = 200;
        private const int DynamicsSamples = 200;

        [Test]
        [Explicit("G4 acceptance probe: run manually to regenerate the physics report numbers")]
        public void Probe_PrintPhysicsAndPerformanceMetrics()
        {
            IRobotModel[] models =
            {
                KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json"),
                KinematicsTestSupport.LoadReal("IRB2600", "irb2600_12_165.json"),
            };

            foreach (IRobotModel model in models)
            {
                ProbeKinematics(model);
                ProbeDynamics(model);
            }

            ProbeCsvExport();
        }

        private static void ProbeKinematics(IRobotModel model)
        {
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            var random = new Random(20261214);
            double maxPosition = 0d;
            double maxRotation = 0d;
            double maxJoint = 0d;
            int verified = 0;
            int attempts = 0;

            while (verified < IkSamples && attempts < IkSamples * 10)
            {
                attempts++;
                JointVector joints = KinematicsTestSupport.RandomJoints(random, model, 1.5d);
                if (solver.EvaluateSingularity(joints).IsSingular)
                {
                    continue;
                }

                Pose target = ReferenceFk.Tcp(model, joints);
                var result = solver.Inverse(target, joints);
                if (!result.IsSuccess)
                {
                    continue;
                }

                JointVector selected = result.Value.Selected;
                Pose reachable = solver.ForwardTcp(selected);
                double position = (reachable.Position - target.Position).Length;
                double rotation = ReferenceFk.RotationAngle(target, reachable);
                double jointError = selected.MaxAbsDifference(joints);

                if (position > maxPosition) maxPosition = position;
                if (rotation > maxRotation) maxRotation = rotation;
                if (jointError > maxJoint) maxJoint = jointError;
                verified++;
            }

            var buffer = new Pose[6];
            JointVector reference = KinematicsTestSupport.RandomJoints(random, model, 1.0d);
            double forwardSeconds = Measure(100000, () => solver.Forward(reference, buffer));
            double jacobianSeconds = Measure(50000, () => solver.ComputeJacobian(reference));

            TestContext.Out.WriteLine(
                "PROBE kinematics model={0} samples={1} ik_max_pos_m={2:E3} ik_max_rot={3:E3} " +
                "ik_max_joint_rad={4:E3} fk_us={5:F3} jacobian_us={6:F3}",
                model.ModelId, verified, maxPosition, maxRotation, maxJoint,
                forwardSeconds * 1e6d, jacobianSeconds * 1e6d);
        }

        private static void ProbeDynamics(IRobotModel model)
        {
            var solver = new InverseDynamicsSolver(model);
            var random = new Random(20261215);
            double maxTorqueError = 0d;
            int verified = 0;

            for (int sample = 0; sample < DynamicsSamples; sample++)
            {
                JointVector joints = KinematicsTestSupport.RandomJoints(random, model, 1.5d);
                JointVector velocities = RandomVector(random, 1.5d);
                JointVector accelerations = RandomVector(random, 2d);
                PayloadState payload = sample % 3 == 0
                    ? new PayloadState(2.5d, new Double3(0.01d, 0d, 0.05d), true)
                    : PayloadState.None;

                Result<JointVector> computed = solver.Compute(joints, velocities, accelerations, payload);
                Assert.That(computed.IsSuccess, Is.True, computed.Message);

                double[] expected = ReferenceRnea.Compute(
                    model, joints, velocities, accelerations, payload, 0d, 0d, -SimConstants.Gravity);
                for (int joint = 0; joint < JointVector.Count; joint++)
                {
                    double error = Math.Abs(computed.Value[joint] - expected[joint]);
                    if (error > maxTorqueError) maxTorqueError = error;
                }
                verified++;
            }

            JointVector q = KinematicsTestSupport.RandomJoints(random, model, 1.0d);
            JointVector v = RandomVector(random, 1.0d);
            JointVector a = RandomVector(random, 1.0d);
            double rneaSeconds = Measure(20000, () => solver.Compute(q, v, a, PayloadState.None));

            TestContext.Out.WriteLine(
                "PROBE dynamics model={0} samples={1} rnea_max_abs_error_nm={2:E3} rnea_us={3:F3}",
                model.ModelId, verified, maxTorqueError, rneaSeconds * 1e6d);
        }

        private static void ProbeCsvExport()
        {
            const int rows = 200000;
            var samples = new TelemetrySample[rows];
            for (int index = 0; index < rows; index++)
            {
                samples[index] = new TelemetrySample(
                    index * (1d / 240d), index, 1,
                    new JointVector(0.1d, -0.2d, 0.3d, -0.4d, 0.5d, -0.6d),
                    JointVector.Zero, JointVector.Zero, Pose.Identity, 1.5d, 3, SampleFlags.TorqueValid);
            }

            var metadata = new ExportMetadata(
                "IRB1200", SimConstants.StepsPerSecond, 4, "probe", "none", false,
                new Double3(0d, 0d, -SimConstants.Gravity));
            var exporter = new CsvExporter();
            var options = new TelemetryOptions();

            exporter.ExportToBytes(samples, metadata, options); // warm-up
            var stopwatch = Stopwatch.StartNew();
            byte[] csv = exporter.ExportToBytes(samples, metadata, options);
            stopwatch.Stop();

            TestContext.Out.WriteLine(
                "PROBE csv rows={0} seconds={1:F3} bytes={2}",
                rows, stopwatch.Elapsed.TotalSeconds, csv.Length);
        }

        private static JointVector RandomVector(Random random, double amplitude)
        {
            var values = new double[JointVector.Count];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = (random.NextDouble() * 2d - 1d) * amplitude;
            }
            return JointVector.FromArray(values);
        }

        private static double Measure(int iterations, Action action)
        {
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < iterations; index++)
            {
                action();
            }
            long end = Stopwatch.GetTimestamp();
            return (end - start) / (double)Stopwatch.Frequency / iterations;
        }
    }
}
