using System;

namespace RoboSim.Telemetry.Abstractions
{
    /// <summary>Telemetry sample recorded at a fixed step.</summary>
    public readonly struct TelemetrySample
    {
        /// <summary>Frame index.</summary>
        public readonly long FrameIndex;
        /// <summary>Simulation time in seconds.</summary>
        public readonly double SimulationTime;
        /// <summary>Joint angles in radians.</summary>
        public readonly double[] JointsRad;

        /// <summary>Constructs a sample.</summary>
        public TelemetrySample(long frameIndex, double simulationTime, double[] jointsRad)
        {
            FrameIndex = frameIndex;
            SimulationTime = simulationTime;
            JointsRad = jointsRad;
        }
    }

    /// <summary>Recording channel with bounded buffer.</summary>
    public interface ITelemetryRecorder
    {
        /// <summary>Starts recording.</summary>
        void Start();
        /// <summary>Stops recording.</summary>
        void Stop();
        /// <summary>Records one sample; rejected when buffer is full.</summary>
        /// <returns>False when the buffer is full.</returns>
        bool Record(in TelemetrySample sample);
        /// <summary>Number of recorded samples.</summary>
        int Count { get; }
    }

    /// <summary>Live channel for UI at display rate; independent of recording.</summary>
    public interface ILiveTelemetry
    {
        /// <summary>Most recent sample; updated every step.</summary>
        TelemetrySample Latest { get; }
    }
}
