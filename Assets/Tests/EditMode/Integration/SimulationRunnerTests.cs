using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Integration
{
    /// <summary>
    /// Stage D / #126: interactive fast-forward (same frame sequence at 1x/4x/8x) and the
    /// headless full-speed <see cref="SimulationRunner"/> must match frame-by-frame execution.
    /// </summary>
    public sealed class SimulationRunnerTests
    {
        private const int SampleEveryNSteps = 4;
        private const int MaxSamples = 20000;

        private static byte[] RunScenario(double timeScale, double frameDelta, int frames, long limitFrame)
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                var scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                var options = new TelemetryOptions
                {
                    SampleEveryNSteps = SampleEveryNSteps,
                    MaxSamples = MaxSamples,
                };
                rig.Recorder.Start(1, options);
                scenario.Start();
                rig.Host.Clock.SetTimeScale(timeScale);
                rig.Host.Clock.Start();
                for (int frame = 0; frame < frames; frame++)
                {
                    rig.Host.Tick(frameDelta);
                }
                Assert.That(rig.Host.Clock.FrameIndex, Is.EqualTo(limitFrame),
                    "test setup must land on the same frame index");
                Assert.That(rig.Host.Clock.DroppedFrames, Is.EqualTo(0L),
                    "fast-forward within the configured budget must not drop frames");
                rig.Recorder.Stop();
                return IntegrationTestSupport.ExportCsv(
                    rig, IntegrationTestSupport.Irb1200Config, limitFrame, options);
            }
        }

        [Test]
        public void FastForward4x_SameFrameSequenceAs1x_ByteIdenticalCsv()
        {
            byte[] at1x = RunScenario(1d, 1d / 60d, 24, 96L);   // 24 frames * 4 steps = 96
            byte[] at4x = RunScenario(4d, 1d / 60d, 6, 96L);    // 6 frames * 16 steps = 96

            Assert.That(IntegrationTestSupport.Sha256(at4x),
                Is.EqualTo(IntegrationTestSupport.Sha256(at1x)),
                "4x fast-forward must produce the same frame sequence as 1x at the same FrameIndex");
        }

        [Test]
        public void FastForward8x_SameFrameSequenceAs1x_ByteIdenticalCsv()
        {
            byte[] at1x = RunScenario(1d, 1d / 60d, 32, 128L);  // 32 frames * 4 steps = 128
            byte[] at8x = RunScenario(8d, 1d / 30d, 2, 128L);   // 2 frames * 64 steps = 128

            Assert.That(IntegrationTestSupport.Sha256(at8x),
                Is.EqualTo(IntegrationTestSupport.Sha256(at1x)),
                "8x fast-forward must match 1x at the same FrameIndex");
        }

        [Test]
        public void SimulationRunner_RunUntil_MatchesFrameByFrame_ByteIdenticalCsv()
        {
            const long limitFrame = 480L;
            byte[] frameByFrame;
            byte[] headless;

            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                var scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                var options = new TelemetryOptions
                {
                    SampleEveryNSteps = SampleEveryNSteps,
                    MaxSamples = MaxSamples,
                };
                rig.Recorder.Start(1, options);
                scenario.Start();
                IntegrationTestSupport.RunToFrame(rig.Host, 1d / 60d, limitFrame);
                rig.Recorder.Stop();
                frameByFrame = IntegrationTestSupport.ExportCsv(
                    rig, IntegrationTestSupport.Irb1200Config, limitFrame, options);
            }

            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                var scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                var options = new TelemetryOptions
                {
                    SampleEveryNSteps = SampleEveryNSteps,
                    MaxSamples = MaxSamples,
                };
                rig.Recorder.Start(1, options);
                scenario.Start();
                long steps = SimulationRunner.RunUntil(
                    rig.Host, () => rig.Host.Clock.FrameIndex >= limitFrame, 100000L);
                Assert.That(steps, Is.EqualTo(limitFrame));
                Assert.That(rig.Host.Clock.FrameIndex, Is.EqualTo(limitFrame));
                rig.Recorder.Stop();
                headless = IntegrationTestSupport.ExportCsv(
                    rig, IntegrationTestSupport.Irb1200Config, limitFrame, options);
            }

            Assert.That(IntegrationTestSupport.Sha256(headless),
                Is.EqualTo(IntegrationTestSupport.Sha256(frameByFrame)),
                "headless RunUntil must match frame-by-frame execution at the same FrameIndex");
        }

        [Test]
        public void SimulationRunner_RunSteps_ForcesCanonicalScaleAndAdvancesEveryStep()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                rig.Host.Clock.SetTimeScale(4d);

                long steps = SimulationRunner.RunSteps(rig.Host, 10L);

                Assert.That(steps, Is.EqualTo(10L));
                Assert.That(rig.Host.Clock.FrameIndex, Is.EqualTo(10L));
                Assert.That(rig.Host.Clock.TimeScale, Is.EqualTo(1d),
                    "headless full-speed runs at the canonical 1x rate");
                Assert.That(rig.Host.Clock.LastSubSteps, Is.EqualTo(1));
            }
        }
    }
}
