using System;
using System.Diagnostics;
using System.Globalization;
using NUnit.Framework;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// M10 acceptance: the integration cases IT-01/08/09/10 plus the deterministic and frame
    /// budget gates in docs/05-工程/测试与验收策略.md §5.3 and §7. They drive the real composition
    /// root instead of hand-built doubles, so a missing wiring fails here.
    /// </summary>
    public sealed class AcceptanceIntegrationTests
    {
        private const double Frame60 = 1d / 60d;
        private const int SampleEvery = 4;

        [Test]
        public void IT01_LoadRunExport_ProducesWellFormedCsv()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                IScenario scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                scenario.Start();

                var options = new TelemetryOptions { SampleEveryNSteps = SampleEvery, MaxSamples = 20000 };
                rig.Recorder.Start(1, options);
                IntegrationTestSupport.RunToFrame(rig.Host, Frame60, 240);
                rig.Recorder.Stop();

                Assert.That(robot.TcpPose.Position.Length, Is.GreaterThan(0d));
                Assert.That(
                    scenario.Status == ScenarioStatus.Running || scenario.Status == ScenarioStatus.Completed,
                    Is.True,
                    "scenario must be running after start; actual=" + scenario.Status);
                Assert.That(rig.Recorder.SampleCount, Is.GreaterThan(0L));

                byte[] csv = IntegrationTestSupport.ExportCsv(
                    rig, IntegrationTestSupport.Irb1200Config, 240, options);
                string text = IntegrationTestSupport.DecodeCsv(csv);
                string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);

                Assert.That(lines.Length, Is.EqualTo(4 + rig.Recorder.SampleCount),
                    "3 comment lines + header + one line per sample");
                Assert.That(lines[0].StartsWith("# robot_model=", StringComparison.Ordinal), Is.True);
                Assert.That(lines[3].Split(',').Length, Is.EqualTo(30), "fixed 30-column header");
                for (int index = 4; index < lines.Length; index++)
                {
                    Assert.That(lines[index].Split(',').Length, Is.EqualTo(30),
                        "row " + index.ToString(CultureInfo.InvariantCulture) + " must keep 30 columns");
                }
            }
        }

        [Test]
        public void IT08_TwoInstances_StayIsolatedAndCsvCarriesRobotId()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                IRobotInstance second = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb2600Config, 2);
                var frozen = new JointVector(0.1d, -0.2d, 0.3d, -0.4d, 0.5d, -0.6d);
                second.SetJoints(frozen);

                IScenario scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                scenario.Start();

                var options = new TelemetryOptions { SampleEveryNSteps = SampleEvery, MaxSamples = 20000 };
                rig.Recorder.Start(1, options);
                IntegrationTestSupport.RunToFrame(rig.Host, Frame60, 240);
                rig.Recorder.Stop();

                JointVector secondJoints = ((ISimulatedBody)second).Joints;
                Assert.That(secondJoints.J1, Is.EqualTo(frozen.J1).Within(1e-12d),
                    "the second instance must not be advanced by scenario 1");

                int robot1Samples = 0;
                int robot2Samples = 0;
                for (int index = 0; index < rig.Recorder.Buffer.Count; index++)
                {
                    int id = rig.Recorder.Buffer[index].RobotId;
                    if (id == 1) robot1Samples++;
                    if (id == 2) robot2Samples++;
                }

                Assert.That(robot1Samples, Is.GreaterThan(0));
                Assert.That(robot2Samples, Is.EqualTo(robot1Samples),
                    "every sampled step records one row per registered instance");
            }
        }

        [Test]
        public void IT09_PauseResumeAndSingleStep_KeepPoseContinuous()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                IScenario scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                scenario.Start();

                IntegrationTestSupport.RunToFrame(rig.Host, Frame60, 120);
                long frameBeforePause = rig.Host.Clock.FrameIndex;
                rig.Host.Clock.Pause();

                rig.Host.Tick(Frame60);
                Assert.That(rig.Host.Clock.FrameIndex, Is.EqualTo(frameBeforePause),
                    "a paused clock must not advance while real time passes");

                JointVector before = ((ISimulatedBody)robot).Joints;
                rig.Host.Clock.StepOnce();
                Assert.That(rig.Host.Clock.FrameIndex, Is.EqualTo(frameBeforePause + 1),
                    "single step advances exactly one fixed step");
                Assert.That(((ISimulatedBody)robot).Joints.J2, Is.EqualTo(before.J2).Within(1e-3d),
                    "one fixed step must not jump the pose");

                IntegrationTestSupport.RunToFrame(rig.Host, Frame60, frameBeforePause + 61);
                Assert.That(rig.Host.Clock.FrameIndex, Is.GreaterThan(frameBeforePause + 1),
                    "resuming the clock keeps advancing");
            }
        }

        [Test]
        public void IT10_TimeScale_HalvesSubStepsButKeepsStepSequence()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                rig.Host.Clock.Start();

                long start = rig.Host.Clock.FrameIndex;
                rig.Host.Tick(Frame60);
                long fullSpeedSteps = rig.Host.Clock.FrameIndex - start;
                Assert.That(fullSpeedSteps, Is.EqualTo(4), "60 FPS over 1/240 s is four sub-steps");

                rig.Host.Clock.SetTimeScale(0.5d);
                long midScale = rig.Host.Clock.FrameIndex;
                rig.Host.Tick(Frame60);
                long halfSpeedSteps = rig.Host.Clock.FrameIndex - midScale;

                Assert.That(halfSpeedSteps, Is.EqualTo(2),
                    "time scale 0.5 halves the sub-steps of the same real frame");
                Assert.That(rig.Host.Clock.DeltaTime, Is.EqualTo(1d / 240d),
                    "the fixed step itself never scales");
            }
        }

        [Test]
        public void Determinism_SameInputTwice_ProducesIdenticalCsv()
        {
            byte[] first = IntegrationTestSupport.RunAndExport(
                IntegrationTestSupport.Irb1200Config, 1, "PickAndPlace", Frame60, 1200);
            byte[] second = IntegrationTestSupport.RunAndExport(
                IntegrationTestSupport.Irb1200Config, 1, "PickAndPlace", Frame60, 1200);

            Assert.That(IntegrationTestSupport.Sha256(second),
                Is.EqualTo(IntegrationTestSupport.Sha256(first)),
                "two identical runs must export byte-identical CSV");
            Assert.That(first.Length, Is.GreaterThan(1024));
        }

        [Test]
        public void Determinism_ThirtySixtyOneTwentyFps_ProduceIdenticalCsv()
        {
            byte[] at30 = IntegrationTestSupport.RunAndExport(
                IntegrationTestSupport.Irb1200Config, 1, "PickAndPlace", 1d / 30d, 1200);
            byte[] at60 = IntegrationTestSupport.RunAndExport(
                IntegrationTestSupport.Irb1200Config, 1, "PickAndPlace", Frame60, 1200);
            byte[] at120 = IntegrationTestSupport.RunAndExport(
                IntegrationTestSupport.Irb1200Config, 1, "PickAndPlace", 1d / 120d, 1200);

            string hash30 = IntegrationTestSupport.Sha256(at30);
            Assert.That(IntegrationTestSupport.Sha256(at60), Is.EqualTo(hash30),
                "30 FPS and 60 FPS must reach the same frame indices with the same values");
            Assert.That(IntegrationTestSupport.Sha256(at120), Is.EqualTo(hash30),
                "30 FPS and 120 FPS must reach the same frame indices with the same values");
        }

        [Test]
        public void FrameBudget_SingleStepAndSingleFrame_StayWithinBudget()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                IScenario scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                scenario.Start();
                rig.Host.Clock.Start();

                // Warm-up: JIT, first-touch allocations and the first planning pass.
                IntegrationTestSupport.RunToFrame(rig.Host, Frame60, 600);

                const int frames = 300;
                long startFrame = rig.Host.Clock.FrameIndex;
                var stopwatch = Stopwatch.StartNew();
                for (int frame = 0; frame < frames; frame++)
                {
                    rig.Host.Tick(Frame60);
                }
                stopwatch.Stop();

                long steps = rig.Host.Clock.FrameIndex - startFrame;
                double perFrameMs = stopwatch.Elapsed.TotalMilliseconds / frames;
                double perStepMs = stopwatch.Elapsed.TotalMilliseconds / steps;

                TestContext.Out.WriteLine(
                    "FrameBudget: frames={0} steps={1} perFrameMs={2:F4} perStepMs={3:F4}",
                    frames, steps, perFrameMs, perStepMs);

                Assert.That(perStepMs, Is.LessThan(4d), "AR budget: single sub-step <= 4 ms");
                Assert.That(perFrameMs, Is.LessThan(8d), "AR budget: single frame <= 8 ms");
            }
        }
    }
}
