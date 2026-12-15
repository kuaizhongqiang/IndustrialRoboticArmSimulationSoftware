using System;
using System.Collections.Generic;
using RoboSim.Core.Numerics;

namespace RoboSim.Telemetry.Abstractions
{
    /// <summary>Telemetry sample captured at one fixed simulation step.</summary>
    public readonly struct TelemetrySample
    {
        /// <summary>Simulation time in seconds.</summary>
        public readonly double SimulationTime;
        /// <summary>Frame index at capture time.</summary>
        public readonly long FrameIndex;
        /// <summary>Robot identifier.</summary>
        public readonly int RobotId;
        /// <summary>Joint angles in radians.</summary>
        public readonly JointVector Joints;
        /// <summary>Joint velocities in radians per second.</summary>
        public readonly JointVector JointVelocities;
        /// <summary>Joint torques in newton-meters.</summary>
        public readonly JointVector JointTorques;
        /// <summary>TCP pose: position in meters, rotation as a unit quaternion.</summary>
        public readonly Pose TcpPose;
        /// <summary>Elapsed time of the current cycle in seconds.</summary>
        public readonly double CycleTime;
        /// <summary>Current cycle identifier.</summary>
        public readonly int CycleId;
        /// <summary>Validity and status bits for this sample.</summary>
        public readonly SampleFlags Flags;

        /// <summary>Constructs a telemetry sample.</summary>
        /// <param name="simulationTime">Simulation time in seconds.</param>
        /// <param name="frameIndex">Frame index at capture time.</param>
        /// <param name="robotId">Robot identifier.</param>
        /// <param name="joints">Joint angles in radians.</param>
        /// <param name="jointVelocities">Joint velocities in radians per second.</param>
        /// <param name="jointTorques">Joint torques in newton-meters.</param>
        /// <param name="tcpPose">TCP pose in meters / radians.</param>
        /// <param name="cycleTime">Elapsed cycle time in seconds.</param>
        /// <param name="cycleId">Cycle identifier.</param>
        /// <param name="flags">Validity and status bits.</param>
        public TelemetrySample(double simulationTime, long frameIndex, int robotId,
            JointVector joints, JointVector jointVelocities, JointVector jointTorques,
            Pose tcpPose, double cycleTime, int cycleId, SampleFlags flags)
        {
            SimulationTime = simulationTime;
            FrameIndex = frameIndex;
            RobotId = robotId;
            Joints = joints;
            JointVelocities = jointVelocities;
            JointTorques = jointTorques;
            TcpPose = tcpPose;
            CycleTime = cycleTime;
            CycleId = cycleId;
            Flags = flags;
        }
    }

    /// <summary>Recording channel with a bounded, chunked buffer.</summary>
    public interface ITelemetryRecorder
    {
        /// <summary>Starts a recording session for one robot.</summary>
        /// <param name="robotId">Robot identifier.</param>
        /// <param name="options">Recording configuration.</param>
        void Start(int robotId, TelemetryOptions options);

        /// <summary>Stops the current recording session.</summary>
        void Stop();

        /// <summary>Clears all buffered samples and resets the counters.</summary>
        void Clear();

        /// <summary>Records one sample; rejected when the buffer is full.</summary>
        /// <param name="sample">Sample to append.</param>
        void Record(in TelemetrySample sample);

        /// <summary>Whether a recording session is active.</summary>
        bool IsRecording { get; }

        /// <summary>Effective sampling divisor of the active session (P-09).</summary>
        int SampleEveryNSteps { get; }

        /// <summary>Total number of samples accepted by the recorder.</summary>
        long SampleCount { get; }

        /// <summary>Most recently accepted sample, or null when none exists.</summary>
        TelemetrySample? Latest { get; }

        /// <summary>Read-only view over buffered samples in capture order.</summary>
        IReadOnlyList<TelemetrySample> Buffer { get; }

        /// <summary>Raised once when the buffer reaches its capacity.</summary>
        event Action BufferFull;
    }
}
