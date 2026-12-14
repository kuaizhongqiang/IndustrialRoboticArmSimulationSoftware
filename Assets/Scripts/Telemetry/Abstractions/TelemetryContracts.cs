using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;

namespace RoboSim.Telemetry.Abstractions
{
    /// <summary>Validity and status bits attached to a telemetry sample.</summary>
    [Flags]
    public enum SampleFlags
    {
        /// <summary>No flags set.</summary>
        None = 0,
        /// <summary>Joint torque values are valid.</summary>
        TorqueValid = 1 << 0,
        /// <summary>A collision was active at capture time.</summary>
        CollisionActive = 1 << 1,
        /// <summary>The robot was near a kinematic singularity.</summary>
        NearSingularity = 1 << 2,
        /// <summary>An overload condition was detected.</summary>
        Overload = 1 << 3,
        /// <summary>The cycle was aborted by a safety violation.</summary>
        Aborted = 1 << 4
    }

    /// <summary>Configuration for a telemetry recording session and CSV export.</summary>
    public sealed class TelemetryOptions
    {
        /// <summary>Record one sample every N simulation steps.</summary>
        public int SampleEveryNSteps { get; set; } = 4;

        /// <summary>Whether joint torques are captured and exported.</summary>
        public bool RecordTorque { get; set; } = true;

        /// <summary>Whether the TCP pose is captured and exported.</summary>
        public bool RecordTcpPose { get; set; } = true;

        /// <summary>Whether cycle timing is captured and exported.</summary>
        public bool RecordCycleTime { get; set; } = true;

        /// <summary>Maximum number of buffered samples; overflow stops recording.</summary>
        public int MaxSamples { get; set; } = SimConstants.DefaultMaxSamples;

        /// <summary>Numeric format used for exported floating-point values.</summary>
        public string TimeFormat { get; set; } = "F6";

        /// <summary>Whether the CSV document includes the fixed 30-column header row.</summary>
        public bool IncludeHeader { get; set; } = true;

        /// <summary>Whether the CSV document includes the leading comment lines (data dictionary §5.4).</summary>
        public bool IncludeHeaderComment { get; set; } = true;
    }

    /// <summary>Static per-export context supplied by the caller; M8 never hard-codes it.</summary>
    public readonly struct ExportMetadata
    {
        /// <summary>Robot model identifier.</summary>
        public readonly string RobotModelId;
        /// <summary>Simulation steps per second.</summary>
        public readonly int StepsPerSecond;
        /// <summary>Sampling divisor used during the recorded session.</summary>
        public readonly int SampleEveryNSteps;
        /// <summary>Simulator version string.</summary>
        public readonly string SimVersion;
        /// <summary>"none" or a description of the active degradation.</summary>
        public readonly string Degraded;
        /// <summary>Whether friction was enabled during the recorded session.</summary>
        public readonly bool FrictionEnabled;
        /// <summary>Gravity vector in meters per second squared.</summary>
        public readonly Double3 Gravity;

        /// <summary>Constructs export metadata.</summary>
        /// <param name="robotModelId">Robot model identifier.</param>
        /// <param name="stepsPerSecond">Simulation steps per second.</param>
        /// <param name="sampleEveryNSteps">Sampling divisor.</param>
        /// <param name="simVersion">Simulator version string.</param>
        /// <param name="degraded">"none" or active degradation description.</param>
        /// <param name="frictionEnabled">Whether friction was enabled.</param>
        /// <param name="gravity">Gravity vector in meters per second squared.</param>
        public ExportMetadata(string robotModelId, int stepsPerSecond, int sampleEveryNSteps,
            string simVersion, string degraded, bool frictionEnabled, Double3 gravity)
        {
            RobotModelId = robotModelId;
            StepsPerSecond = stepsPerSecond;
            SampleEveryNSteps = sampleEveryNSteps;
            SimVersion = simVersion;
            Degraded = degraded;
            FrictionEnabled = frictionEnabled;
            Gravity = gravity;
        }
    }

    /// <summary>Source capable of capturing one telemetry sample for a robot.</summary>
    public interface ITelemetrySource
    {
        /// <summary>Robot identifier of this source.</summary>
        int RobotId { get; }

        /// <summary>Captures the current state as a telemetry sample.</summary>
        /// <param name="frameIndex">Current frame index.</param>
        /// <param name="simulationTime">Current simulation time in seconds.</param>
        /// <param name="includeTorque">Whether torque values should be included.</param>
        /// <returns>The captured sample.</returns>
        TelemetrySample Capture(long frameIndex, double simulationTime, bool includeTorque);
    }

    /// <summary>Serializes telemetry samples into a deterministic CSV document.</summary>
    public interface ICsvExporter
    {
        /// <summary>Exports samples to a CSV file under the given directory.</summary>
        /// <param name="samples">Samples in capture order.</param>
        /// <param name="metadata">Static context written into the file header.</param>
        /// <param name="options">Telemetry and formatting options.</param>
        /// <param name="directory">Target directory, created when missing.</param>
        /// <param name="fileNamePrefix">Prefix of the generated file name.</param>
        /// <returns>Path of the written file, or a failure result with a stable error code.</returns>
        Result<string> Export(IReadOnlyList<TelemetrySample> samples, ExportMetadata metadata,
            TelemetryOptions options, string directory, string fileNamePrefix);
    }
}
