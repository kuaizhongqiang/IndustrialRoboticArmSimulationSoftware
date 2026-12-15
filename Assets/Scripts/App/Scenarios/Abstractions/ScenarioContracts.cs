using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.App.Scenarios.Abstractions
{
    /// <summary>Scenario lifecycle state (M07 §5).</summary>
    public enum ScenarioStatus
    {
        /// <summary>Not initialized.</summary>
        Uninitialized = 0,
        /// <summary>Initialized and ready to start.</summary>
        Ready = 1,
        /// <summary>Program playing.</summary>
        Running = 2,
        /// <summary>Paused by the operator.</summary>
        Paused = 3,
        /// <summary>All configured cycles finished.</summary>
        Completed = 4,
        /// <summary>Stopped by a safety violation or planning failure.</summary>
        Faulted = 5
    }

    /// <summary>Read-only scenario metrics exposed to the UI (M07 §4.4).</summary>
    public readonly struct ScenarioMetrics
    {
        /// <summary>Most recent cycle time in seconds.</summary>
        public readonly double LastCycleTime;
        /// <summary>Arithmetic mean cycle time in seconds.</summary>
        public readonly double AverageCycleTime;
        /// <summary>Minimum cycle time in seconds.</summary>
        public readonly double MinCycleTime;
        /// <summary>Maximum cycle time in seconds.</summary>
        public readonly double MaxCycleTime;
        /// <summary>Number of completed cycles.</summary>
        public readonly int CycleCount;
        /// <summary>Maximum path deviation in meters (welding).</summary>
        public readonly double PathDeviationMax;
        /// <summary>Peak absolute torque among J2/J3 in N*m (palletizing).</summary>
        public readonly double TorquePeak;

        /// <summary>Constructs a metrics snapshot.</summary>
        public ScenarioMetrics(
            double lastCycleTime,
            double averageCycleTime,
            double minCycleTime,
            double maxCycleTime,
            int cycleCount,
            double pathDeviationMax,
            double torquePeak)
        {
            LastCycleTime = lastCycleTime;
            AverageCycleTime = averageCycleTime;
            MinCycleTime = minCycleTime;
            MaxCycleTime = maxCycleTime;
            CycleCount = cycleCount;
            PathDeviationMax = pathDeviationMax;
            TorquePeak = torquePeak;
        }
    }

    /// <summary>Services injected into a scenario.</summary>
    public interface IScenarioContext
    {
        /// <summary>Live robot instances ordered by id.</summary>
        IRobotInstanceRegistry Registry { get; }

        /// <summary>Shared collision world.</summary>
        World.Collision.Abstractions.ICollisionWorld CollisionWorld { get; }

        /// <summary>Program player for one robot instance.</summary>
        IProgramPlayer GetProgramPlayer(int robotId);

        /// <summary>Scene object pose and collision control.</summary>
        World.Collision.Abstractions.ISceneObjectController SceneObjects { get; }

        /// <summary>Telemetry recorder.</summary>
        ITelemetryRecorder Telemetry { get; }

        /// <summary>Strongly typed event bus.</summary>
        Core.Events.ISimulationEventBus Events { get; }
    }

    /// <summary>Runnable work-cell scenario (FR-M7-01..05).</summary>
    public interface IScenario
    {
        /// <summary>Stable scenario id.</summary>
        string ScenarioId { get; }

        /// <summary>Display name.</summary>
        string DisplayName { get; }

        /// <summary>Wires references and subscriptions; does not move the robot.</summary>
        void Initialize(IScenarioContext context);

        /// <summary>Starts playback.</summary>
        void Start();

        /// <summary>Stops playback and leaves the robot in place.</summary>
        void Stop();

        /// <summary>Current lifecycle state.</summary>
        ScenarioStatus Status { get; }

        /// <summary>Current metrics snapshot.</summary>
        ScenarioMetrics Metrics { get; }

        /// <summary>Advances one fixed step. The host calls this each simulation step.</summary>
        void Advance(double deltaTime);

        /// <summary>Releases subscriptions and scene objects owned by this scenario (P-07).</summary>
        void Dispose();

        /// <summary>Runs fixed steps until the scenario completes or faults.</summary>
        /// <param name="deltaTime">Fixed step in seconds; defaults to the simulation step.</param>
        /// <param name="maxSteps">Safety bound on steps.</param>
        /// <returns>True when the scenario reached <see cref="ScenarioStatus.Completed"/>.</returns>
        bool RunToCompletion(double deltaTime = 0d, int maxSteps = 5000000);
    }

    /// <summary>One configured scene object (workpiece, table, fixture, pallet).</summary>
    public sealed class ScenarioObjectConfig
    {
        /// <summary>Globally unique object id.</summary>
        public string ObjectId { get; set; }

        /// <summary>Display name.</summary>
        public string DisplayName { get; set; }

        /// <summary>Collision category.</summary>
        public World.Collision.Abstractions.SceneObjectCategory Category { get; set; }

        /// <summary>Mass in kg.</summary>
        public double Mass { get; set; }

        /// <summary>Box size in meters.</summary>
        public Double3 Size { get; set; }

        /// <summary>Initial world pose (m, rad).</summary>
        public Pose Pose { get; set; }

        /// <summary>Placement target for workpieces (m, rad).</summary>
        public Pose? TargetPose { get; set; }

        /// <summary>True when the object never moves.</summary>
        public bool IsStatic { get; set; }
    }

    /// <summary>Parsed scenario configuration (data dictionary §4).</summary>
    public sealed class ScenarioConfig
    {
        /// <summary>Schema version.</summary>
        public string SchemaVersion { get; set; } = "1.0";

        /// <summary>Stable scenario id.</summary>
        public string ScenarioId { get; set; } = string.Empty;

        /// <summary>Display name.</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>Description.</summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>Recommended robot model id.</summary>
        public string RecommendedModel { get; set; } = string.Empty;

        /// <summary>Robot model JSON path (absolute or project-relative).</summary>
        public string ModelConfigPath { get; set; } = string.Empty;

        /// <summary>Scenario prefab path.</summary>
        public string PrefabPath { get; set; } = string.Empty;

        /// <summary>Program file path (absolute or project-relative).</summary>
        public string ProgramPath { get; set; } = string.Empty;

        /// <summary>Target cycle time in seconds; zero disables the target.</summary>
        public double TargetCycleTime { get; set; }

        /// <summary>Robot id used by this scenario.</summary>
        public int RobotId { get; set; } = 1;

        /// <summary>Number of repeat cycles for looping scenarios.</summary>
        public int Cycles { get; set; }

        /// <summary>Scene objects.</summary>
        public List<ScenarioObjectConfig> Objects { get; } = new List<ScenarioObjectConfig>();

        /// <summary>Numeric scenario parameters from <c>parameters</c>.</summary>
        public Dictionary<string, double> Parameters { get; } =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Returns a numeric parameter or the fallback.</summary>
        public double Parameter(string key, double fallback) =>
            Parameters.TryGetValue(key, out double value) ? value : fallback;
    }
}
