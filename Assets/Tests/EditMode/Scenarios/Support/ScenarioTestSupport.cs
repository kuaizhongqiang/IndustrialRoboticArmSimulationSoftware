using System;
using System.Collections.Generic;
using System.IO;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Dynamics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.World.Collision.Abstractions;
using RoboSim.World.Simulation;
using RoboSim.World.Simulation.Abstractions;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Scenarios.Support
{
    /// <summary>Builds real-model instances and scenario contexts for M07 tests.</summary>
    public static class ScenarioTestSupport
    {
        /// <summary>Resolves a path relative to the Unity project.</summary>
        public static string ProjectPath(string relative) =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", relative));

        /// <summary>Loads the scenario.json of a scenario folder.</summary>
        public static ScenarioConfig LoadScenario(string scenarioId)
        {
            string path = ProjectPath($"Assets/Scenarios/{scenarioId}/scenario.json");
            Result<ScenarioConfig> result = LoadScenarioFile(path);
            if (!result.IsSuccess)
            {
                throw new InvalidOperationException($"{result.ErrorCode}: {result.Message}");
            }
            return result.Value;
        }

        /// <summary>
        /// Test-only synchronous scenario file reader (W12): mirrors the removed runtime
        /// <c>ScenarioConfigLoader.Load(path)</c> helper on top of the retained
        /// <c>LoadFromJson(json, baseDirectory)</c> entry.
        /// </summary>
        /// <param name="path">Absolute scenario.json path.</param>
        /// <returns>Parsed configuration or a validation failure.</returns>
        public static Result<ScenarioConfig> LoadScenarioFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return Result<ScenarioConfig>.Fail(RoboSim.Core.Diagnostics.ErrorCodes.M1ConfigInvalid,
                    $"Scenario file not found: {path}");
            }

            try
            {
                string json = File.ReadAllText(path);
                return new ScenarioConfigLoader().LoadFromJson(json, Path.GetDirectoryName(path));
            }
            catch (Exception exception)
            {
                return Result<ScenarioConfig>.Fail(RoboSim.Core.Diagnostics.ErrorCodes.M1ConfigInvalid,
                    $"Scenario file cannot be read: {exception.Message}");
            }
        }

        /// <summary>Creates a real-model instance with no collision world.</summary>
        public static RobotInstance CreateInstance(ScenarioConfig config, ISimulationEventBus events)
        {
            var log = NullLogSink.Instance;
            Result<IRobotModel> loaded = new RobotModelLoader(log).Load(config.ModelConfigPath);
            if (!loaded.IsSuccess)
            {
                throw new InvalidOperationException($"{loaded.ErrorCode}: {loaded.Message}");
            }
            IRobotModel model = loaded.Value;
            Result<IKinematicsSolver> kinematics = KinematicsFactory.Create(model, null, null, log);
            if (!kinematics.IsSuccess)
            {
                throw new InvalidOperationException($"{kinematics.ErrorCode}: {kinematics.Message}");
            }
            return new RobotInstance(
                config.RobotId,
                model,
                kinematics.Value,
                new MotionPlanner(model),
                new InverseDynamicsSolver(model),
                null,
                events,
                log,
                new TeachingOptions { VelocityProfile = RoboSim.Robot.Motion.Abstractions.VelocityProfileKind.SCurve });
        }

        /// <summary>Builds a context around one instance.</summary>
        public static IScenarioContext CreateContext(
            RobotInstance instance,
            RecordingSceneObjects sceneObjects,
            ISimulationEventBus events)
        {
            var registry = new RobotInstanceRegistry();
            registry.Register(instance);
            return new ScenarioContext(registry, null, sceneObjects, new NullTelemetry(), events);
        }

        /// <summary>Collision-free, in-memory scene object controller.</summary>
        public sealed class RecordingSceneObjects : ISceneObjectController
        {
            /// <summary>Last pose written per object id.</summary>
            public Dictionary<string, CorePose> Poses { get; } = new Dictionary<string, CorePose>(StringComparer.Ordinal);

            /// <summary>Current pair-ignore flags.</summary>
            public Dictionary<string, bool> IgnoredPairs { get; } = new Dictionary<string, bool>(StringComparer.Ordinal);

            /// <inheritdoc/>
            public void SetPose(string objectId, CorePose worldPose) => Poses[objectId] = worldPose;

            /// <inheritdoc/>
            public void SetCollisionEnabled(string objectId, bool enabled) { }

            /// <inheritdoc/>
            public void SetPairIgnored(int robotId, string objectId, bool ignored) =>
                IgnoredPairs[robotId + "/" + objectId] = ignored;
        }

        /// <summary>Telemetry recorder that discards samples.</summary>
        public sealed class NullTelemetry : ITelemetryRecorder
        {
            /// <inheritdoc/>
            public bool IsRecording { get; private set; }
            /// <inheritdoc/>
            public int SampleEveryNSteps => 4;
            /// <inheritdoc/>
            public long SampleCount { get; private set; }
            /// <inheritdoc/>
            public TelemetrySample? Latest => null;
            /// <inheritdoc/>
            public IReadOnlyList<TelemetrySample> Buffer => Array.Empty<TelemetrySample>();
            /// <inheritdoc/>
            /// <remarks>No-op accessors: this test double never raises the event.</remarks>
            public event Action BufferFull { add { } remove { } }

            /// <inheritdoc/>
            public void Start(int robotId, TelemetryOptions options) => IsRecording = true;
            /// <inheritdoc/>
            public void Stop() => IsRecording = false;
            /// <inheritdoc/>
            public void Clear() => SampleCount = 0L;
            /// <inheritdoc/>
            public void Record(in TelemetrySample sample) => SampleCount++;
        }
    }
}
