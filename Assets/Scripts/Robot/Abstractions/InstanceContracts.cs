using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;

namespace RoboSim.Robot.Instance.Abstractions
{
    /// <summary>Minimum simulated-body view used by the simulation scheduler (M09 §4.1).</summary>
    public interface ISimulatedBody
    {
        /// <summary>Stable robot id.</summary>
        int RobotId { get; }

        /// <summary>Current joint angles (rad).</summary>
        JointVector Joints { get; }

        /// <summary>Joint angles before the current step, for render interpolation (rad).</summary>
        JointVector PreviousJoints { get; }

        /// <summary>Six link poses in simulation coordinates (m, rad).</summary>
        IReadOnlyList<Pose> LinkPoses { get; }

        /// <summary>Phase 1: jog or playback evaluation, FK, and safety pre-check.</summary>
        void AdvanceMotion(double fixedDeltaTime);

        /// <summary>Phase 2: publishes the collision state using the current link poses.</summary>
        void DetectCollision();

        /// <summary>Phase 3: computes joint torques on demand.</summary>
        void ComputeDynamics();

        /// <summary>Restores the initial joint configuration and clears payload motion state.</summary>
        void ResetToInitial();
    }

    /// <summary>Robot instance visible to teaching, scenarios and the simulation world.</summary>
    public interface IRobotInstance : ISimulatedBody, IJointMotionSink
    {
        /// <summary>Read-only robot model.</summary>
        IRobotModel Model { get; }

        /// <summary>Program player owned by this instance.</summary>
        IProgramPlayer ProgramPlayer { get; }

        /// <summary>Jog controller owned by this instance.</summary>
        IJogController Jog { get; }

        /// <summary>Current joint velocities (rad/s).</summary>
        JointVector JointVelocities { get; }

        /// <summary>Current joint accelerations (rad/s^2).</summary>
        JointVector JointAccelerations { get; }

        /// <summary>Last computed joint torques (N*m).</summary>
        JointVector JointTorques { get; }

        /// <summary>Current TCP pose in simulation coordinates (m, rad).</summary>
        Pose TcpPose { get; }

        /// <summary>Attached payload; default is the configured tool payload.</summary>
        PayloadState Payload { get; }

        /// <summary>True when the last collision query found a contact.</summary>
        bool IsColliding { get; }

        /// <summary>Object id of the first contact from the last query; empty when none.</summary>
        string LastCollisionObjectId { get; }

        /// <summary>True when the last query found a robot self-collision (P-11).</summary>
        bool IsSelfColliding { get; }

        /// <summary>True when the arm is near a kinematic singularity (P-09).</summary>
        bool IsNearSingularity { get; }

        /// <summary>True when the attached payload exceeds the configured rating (P-09).</summary>
        bool IsOverloaded { get; }

        /// <summary>True when playback faulted or was safety-aborted (P-09).</summary>
        bool IsAborted { get; }

        /// <summary>Updates the attached payload (grasp/release).</summary>
        void SetPayload(PayloadState payload);

        /// <summary>Sets joint angles and zeroes velocities and accelerations.</summary>
        void SetJoints(JointVector joints);
    }

    /// <summary>Creates robot instances from model configuration (M01/M09).</summary>
    public interface IRobotInstanceFactory
    {
        /// <summary>Creates a headless instance; the caller registers collision colliders separately.</summary>
        /// <param name="modelConfigPath">Path to the robot JSON configuration.</param>
        /// <param name="robotId">Stable robot id (positive).</param>
        /// <param name="displayName">Optional display name override.</param>
        Result<IRobotInstance> Create(string modelConfigPath, int robotId, string displayName);
    }
}
