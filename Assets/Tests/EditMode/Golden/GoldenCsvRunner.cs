using System;
using System.IO;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Golden
{
    /// <summary>
    /// Shared headless runner for the golden CSV hash regression (P-27 / #129, docs/05 §5.3.2).
    /// Drives the real composition root with the scenario started and the clock advanced in the
    /// requested manner, then exports the same 30-column CSV the UI and CLI use. Every dimension
    /// lands on the same fixed <see cref="LimitFrame"/> so golden entries are comparable.
    /// </summary>
    public static class GoldenCsvRunner
    {
        /// <summary>Fixed end frame (6 s at 240 Hz); covers at least one target cycle of every scenario.</summary>
        public const long LimitFrame = 1440;

        /// <summary>Telemetry sampling stride used by the acceptance tests.</summary>
        public const int SampleEveryNSteps = 4;

        /// <summary>Telemetry buffer limit (bounded, far above the sampled count of one run).</summary>
        public const int MaxSamples = 20000;

        /// <summary>Robot id configured in every scenario.json.</summary>
        public const int RobotId = 1;

        /// <summary>Frame rates covered by the golden matrix.</summary>
        public static readonly int[] Fps = { 30, 60, 120, 144 };

        /// <summary>Clock advance modes covered by the golden matrix.</summary>
        public static readonly string[] AdvanceModes = { "continuous", "pause-resume", "step-once" };

        /// <summary>Scenario ids covered by the golden matrix.</summary>
        public static readonly string[] ScenarioIds = { "PickAndPlace", "Welding", "Palletizing" };

        /// <summary>Resolves the model configuration used by a scenario (palletizing is gated to the IRB 2600).</summary>
        public static string ModelConfigFor(string scenarioId) =>
            string.Equals(scenarioId, "Palletizing", StringComparison.Ordinal)
                ? IntegrationTestSupport.Irb2600Config
                : IntegrationTestSupport.Irb1200Config;

        /// <summary>Model identifier written into the CSV metadata header (file name without extension).</summary>
        public static string ModelIdFor(string scenarioId) =>
            Path.GetFileNameWithoutExtension(ModelConfigFor(scenarioId));

        /// <summary>
        /// Runs one golden scenario combination and returns the exported CSV bytes.
        /// </summary>
        /// <param name="scenarioId">Scenario folder name under <c>Assets/Scenarios</c>.</param>
        /// <param name="fps">Frame delta for <c>Tick</c> (<c>1 / fps</c>).</param>
        /// <param name="advanceMode">One of <see cref="AdvanceModes"/>.</param>
        /// <returns>UTF-8 CSV bytes including the BOM and the fixed metadata comment lines.</returns>
        public static byte[] RunAndExport(string scenarioId, int fps, string advanceMode)
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                string modelConfig = ModelConfigFor(scenarioId);
                IntegrationTestSupport.AddInstance(rig, modelConfig, RobotId);
                IScenario scenario = IntegrationTestSupport.AttachScenario(rig, scenarioId, RobotId);
                var options = new TelemetryOptions
                {
                    SampleEveryNSteps = SampleEveryNSteps,
                    MaxSamples = MaxSamples,
                };
                rig.Recorder.Start(RobotId, options);
                scenario.Start();

                double frameDelta = 1d / fps;
                switch (advanceMode)
                {
                    case "continuous":
                        DriveFrames(rig, frameDelta, LimitFrame);
                        break;
                    case "pause-resume":
                    {
                        DriveFrames(rig, frameDelta, LimitFrame / 2);
                        long pausedAt = rig.Host.Clock.FrameIndex;
                        rig.Host.Clock.Pause();
                        rig.Host.Tick(frameDelta);
                        rig.Host.Tick(frameDelta);
                        if (rig.Host.Clock.FrameIndex != pausedAt)
                        {
                            throw new InvalidOperationException(
                                "Paused clock advanced from " + pausedAt + " to " + rig.Host.Clock.FrameIndex + ".");
                        }
                        DriveFrames(rig, frameDelta, LimitFrame);
                        break;
                    }
                    case "step-once":
                    {
                        int guard = 0;
                        while (rig.Host.Clock.FrameIndex < LimitFrame && guard++ < 1000000)
                        {
                            rig.Host.Clock.StepOnce();
                        }
                        break;
                    }
                    default:
                        throw new ArgumentException("Unknown advance mode: " + advanceMode, nameof(advanceMode));
                }

                if (rig.Host.Clock.FrameIndex < LimitFrame)
                {
                    throw new InvalidOperationException(
                        "Run stopped before limit frame: " + rig.Host.Clock.FrameIndex + " < " + LimitFrame + ".");
                }

                rig.Recorder.Stop();
                return IntegrationTestSupport.ExportCsv(rig, modelConfig, LimitFrame, options);
            }
        }

        private static void DriveFrames(IntegrationTestSupport.Rig rig, double frameDelta, long targetFrame)
        {
            rig.Host.Clock.Start();
            int guard = 0;
            while (rig.Host.Clock.FrameIndex < targetFrame && guard++ < 1000000)
            {
                rig.Host.Tick(frameDelta);
            }
        }
    }
}
