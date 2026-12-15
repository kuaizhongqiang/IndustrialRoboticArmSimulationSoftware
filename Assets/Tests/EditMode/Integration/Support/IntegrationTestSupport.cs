using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RoboSim.App.Bootstrap;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.Tests.EditMode.Scenarios.Support;
using RoboSim.World.Collision;
using RoboSim.World.Simulation;
using UnityEngine;

namespace RoboSim.Tests.EditMode.Integration.Support
{
    /// <summary>
    /// Wires the real composition root (<see cref="SimulationHost"/> + scheduler + telemetry +
    /// registry) so the IT-0x acceptance cases run the same code path as the scene driver.
    /// </summary>
    public static class IntegrationTestSupport
    {
        /// <summary>Relative path of the IRB 1200 model configuration.</summary>
        public const string Irb1200Config = "Assets/Robots/IRB1200/irb1200_5_90.json";

        /// <summary>Relative path of the IRB 2600 model configuration.</summary>
        public const string Irb2600Config = "Assets/Robots/IRB2600/irb2600_12_165.json";

        /// <summary>One fully wired runtime for a single test.</summary>
        public sealed class Rig : IDisposable
        {
            /// <summary>Composition root under test.</summary>
            public SimulationHost Host { get; internal set; }
            /// <summary>Shared registry.</summary>
            public RobotInstanceRegistry Registry { get; internal set; }
            /// <summary>Recording channel.</summary>
            public TelemetryRecorder Recorder { get; internal set; }
            /// <summary>Event bus.</summary>
            public SimulationEventBus Events { get; internal set; }
            /// <summary>Collision world (also the scene-object controller).</summary>
            public CollisionWorld World { get; internal set; }
            /// <summary>Scene objects used by scenarios; records poses instead of touching Unity.</summary>
            public ScenarioTestSupport.RecordingSceneObjects SceneObjects { get; internal set; }
            /// <summary>Factory used to create instances.</summary>
            public RobotInstanceFactory Factory { get; internal set; }

            /// <inheritdoc/>
            public void Dispose()
            {
                Host?.Clock.Stop();
                Recorder?.Stop();
            }
        }

        /// <summary>Resolves a project-relative path to an absolute path.</summary>
        public static string ProjectPath(string relative) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));

        /// <summary>Creates the composition root with real implementations.</summary>
        public static Rig CreateRig()
        {
            var log = NullLogSink.Instance;
            var registry = new RobotInstanceRegistry();
            var world = new CollisionWorld(log: log);
            var recorder = new TelemetryRecorder(log);
            var events = new SimulationEventBus();

            var host = new SimulationHost(
                new SimulationClock(log),
                registry,
                world,
                recorder,
                new LiveTelemetry(),
                events,
                new SimulationCommandQueue());
            host.InitializeStepHooks();

            return new Rig
            {
                Host = host,
                Registry = registry,
                Recorder = recorder,
                Events = events,
                World = world,
                SceneObjects = new ScenarioTestSupport.RecordingSceneObjects(),
                Factory = new RobotInstanceFactory(new RobotModelLoader(log), world, events, log),
            };
        }

        /// <summary>Creates and registers a real-model robot instance.</summary>
        public static IRobotInstance AddInstance(Rig rig, string modelConfigPath, int robotId)
        {
            Result<IRobotInstance> created = rig.Factory.Create(ProjectPath(modelConfigPath), robotId, null);
            if (!created.IsSuccess)
            {
                throw new InvalidOperationException(created.ErrorCode + ": " + created.Message);
            }

            rig.Registry.Register(created.Value);
            return created.Value;
        }

        /// <summary>Loads a scenario configuration and attaches it to the scheduler.</summary>
        public static IScenario AttachScenario(Rig rig, string scenarioId, int robotId)
        {
            string path = ProjectPath("Assets/Scenarios/" + scenarioId + "/scenario.json");
            Result<ScenarioConfig> loaded = ScenarioTestSupport.LoadScenarioFile(path);
            if (!loaded.IsSuccess)
            {
                throw new InvalidOperationException(loaded.ErrorCode + ": " + loaded.Message);
            }

            var context = new ScenarioContext(
                rig.Registry,
                rig.World,
                rig.SceneObjects,
                rig.Recorder,
                rig.Events);
            IScenario scenario = ScenarioFactory.Create(loaded.Value);
            scenario.Initialize(context);
            rig.Host.SetScenario(scenario, robotId);
            return scenario;
        }

        /// <summary>Starts the clock and drives whole frames until the target frame index is reached.</summary>
        public static void RunToFrame(SimulationHost host, double frameDelta, long targetFrame)
        {
            host.Clock.Start();
            int guard = 0;
            while (host.Clock.FrameIndex < targetFrame && guard < 1000000)
            {
                host.Tick(frameDelta);
                guard++;
            }
        }

        /// <summary>
        /// Runs a fixed-length session and returns the exported CSV bytes. Samples past
        /// <paramref name="limitFrame"/> are dropped so different frame rates produce identical
        /// documents even when the last frame overshoots.
        /// </summary>
        public static byte[] RunAndExport(
            string modelConfigPath,
            int robotId,
            string scenarioId,
            double frameDelta,
            long limitFrame)
        {
            using (Rig rig = CreateRig())
            {
                AddInstance(rig, modelConfigPath, robotId);
                if (!string.IsNullOrEmpty(scenarioId))
                {
                    AttachScenario(rig, scenarioId, robotId);
                }

                var options = new TelemetryOptions { SampleEveryNSteps = 4, MaxSamples = 20000 };
                rig.Recorder.Start(robotId, options);
                RunToFrame(rig.Host, frameDelta, limitFrame);
                rig.Recorder.Stop();
                return ExportCsv(rig, modelConfigPath, limitFrame, options);
            }
        }

        /// <summary>Exports the buffered samples up to <paramref name="limitFrame"/> as CSV bytes.</summary>
        public static byte[] ExportCsv(Rig rig, string modelConfigPath, long limitFrame, TelemetryOptions options)
        {
            IReadOnlyList<TelemetrySample> buffer = rig.Recorder.Buffer;
            var kept = new List<TelemetrySample>(buffer.Count);
            for (int index = 0; index < buffer.Count; index++)
            {
                if (buffer[index].FrameIndex <= limitFrame)
                {
                    kept.Add(buffer[index]);
                }
            }

            var metadata = new ExportMetadata(
                Path.GetFileNameWithoutExtension(modelConfigPath),
                SimConstants.StepsPerSecond,
                options.SampleEveryNSteps,
                "it-acceptance",
                "none",
                false,
                new Double3(0d, 0d, -SimConstants.Gravity));
            return new CsvExporter().ExportToBytes(kept, metadata, options);
        }

        /// <summary>Returns the CSV text without the UTF-8 BOM.</summary>
        public static string DecodeCsv(byte[] bytes)
        {
            string text = new UTF8Encoding(true).GetString(bytes);
            return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
        }

        /// <summary>Lower-case hexadecimal SHA-256 of the given bytes.</summary>
        public static string Sha256(byte[] bytes)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var builder = new StringBuilder(hash.Length * 2);
                for (int index = 0; index < hash.Length; index++)
                {
                    builder.Append(hash[index].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                }
                return builder.ToString();
            }
        }
    }
}
