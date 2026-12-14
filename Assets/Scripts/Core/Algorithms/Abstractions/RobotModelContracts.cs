using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;

namespace RoboSim.Robot.Model.Abstractions
{
    /// <summary>Immutable joint description. Angles in radians, lengths in meters.</summary>
    public readonly struct JointDescriptor
    {
        /// <summary>Joint index 0..5 (J1..J6).</summary>
        public readonly int Index;
        /// <summary>Joint name, e.g. J1.</summary>
        public readonly string Name;
        /// <summary>Rotation axis in the parent frame.</summary>
        public readonly Double3 Axis;
        /// <summary>Translation from parent link frame, meters.</summary>
        public readonly Double3 Origin;
        /// <summary>Static rotation from parent frame (URDF RPY order).</summary>
        public readonly QuaternionD OriginRotation;
        /// <summary>Lower limit, radians.</summary>
        public readonly double MinAngle;
        /// <summary>Upper limit, radians.</summary>
        public readonly double MaxAngle;
        /// <summary>Maximum velocity, rad/s.</summary>
        public readonly double MaxVelocity;
        /// <summary>Maximum acceleration, rad/s^2.</summary>
        public readonly double MaxAcceleration;
        /// <summary>Maximum jerk, rad/s^3.</summary>
        public readonly double MaxJerk;
        /// <summary>Whether the joint travel exceeds 2*pi.</summary>
        public readonly bool IsPeriodic;
        /// <summary>Optional rated torque in N*m; null when unavailable.</summary>
        public readonly double? RatedTorque;

        /// <summary>Constructs a joint descriptor.</summary>
        public JointDescriptor(int index, string name, Double3 axis, Double3 origin, QuaternionD originRotation,
            double minAngle, double maxAngle, double maxVelocity, double maxAcceleration, double maxJerk,
            bool isPeriodic, double? ratedTorque)
        {
            Index = index;
            Name = name;
            Axis = axis;
            Origin = origin;
            OriginRotation = originRotation;
            MinAngle = minAngle;
            MaxAngle = maxAngle;
            MaxVelocity = maxVelocity;
            MaxAcceleration = maxAcceleration;
            MaxJerk = maxJerk;
            IsPeriodic = isPeriodic;
            RatedTorque = ratedTorque;
        }
    }

    /// <summary>Link inertial properties in the link frame.</summary>
    public readonly struct LinkInertia
    {
        /// <summary>Link index 0..6.</summary>
        public readonly int Index;
        /// <summary>Link name.</summary>
        public readonly string Name;
        /// <summary>Mass in kg.</summary>
        public readonly double Mass;
        /// <summary>Center of mass in meters.</summary>
        public readonly Double3 CenterOfMass;
        /// <summary>Inertia tensor about the link frame, kg*m^2.</summary>
        public readonly Matrix3 Inertia;

        /// <summary>Constructs link inertia.</summary>
        public LinkInertia(int index, string name, double mass, Double3 com, Matrix3 inertia)
        {
            Index = index;
            Name = name;
            Mass = mass;
            CenterOfMass = com;
            Inertia = inertia;
        }
    }

    /// <summary>Tool frame configuration. Payload is the configured default, not runtime state.</summary>
    public interface IToolFrame
    {
        /// <summary>Tool name.</summary>
        string Name { get; }
        /// <summary>Flange to TCP transform.</summary>
        Pose FlangeToTcp { get; }
        /// <summary>Configured default payload mass in kg.</summary>
        double PayloadMass { get; }
        /// <summary>Configured default payload center of mass in meters.</summary>
        Double3 PayloadCenterOfMass { get; }
        /// <summary>Returns a copy with a different payload; never mutates this instance.</summary>
        IToolFrame WithPayload(double mass, Double3 com);
    }

    /// <summary>Immutable robot model loaded from configuration.</summary>
    public interface IRobotModel
    {
        /// <summary>Stable model identifier.</summary>
        string ModelId { get; }
        /// <summary>Display name.</summary>
        string DisplayName { get; }
        /// <summary>Six joints in J1..J6 order.</summary>
        IReadOnlyList<JointDescriptor> Joints { get; }
        /// <summary>Link inertias in index order.</summary>
        IReadOnlyList<LinkInertia> Links { get; }
        /// <summary>Rated payload in kg.</summary>
        double RatedPayload { get; }
        /// <summary>Total mass in kg, or null when not yet supplied.</summary>
        double? TotalMass { get; }
        /// <summary>Static base mass in kg.</summary>
        double BaseMass { get; }
        /// <summary>J6 to flange transform.</summary>
        Pose Flange { get; }
        /// <summary>Tool frame.</summary>
        IToolFrame Tool { get; }
        /// <summary>Calibrated manipulability profile; uncalibrated when the config has no kinematics block.</summary>
        KinematicsProfile KinematicsProfile { get; }
        /// <summary>Validation result cached at load time.</summary>
        Result<bool> Validate();
    }

    /// <summary>Loads robot models from JSON configuration.</summary>
    public interface IRobotModelLoader
    {
        /// <summary>Loads a model from a configuration file path.</summary>
        Result<IRobotModel> Load(string configPath);
        /// <summary>Loads a model from JSON text.</summary>
        Result<IRobotModel> LoadFromJson(string json, string resourceRoot);
    }
}
