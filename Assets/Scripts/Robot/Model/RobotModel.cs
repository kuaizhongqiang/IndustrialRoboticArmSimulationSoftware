using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Model
{
    /// <summary>Immutable robot model. Constructed only by RobotModelLoader after validation.</summary>
    public sealed class RobotModel : IRobotModel
    {
        private readonly JointDescriptor[] _joints;
        private readonly LinkInertia[] _links;
        private readonly Result<bool> _validation;

        internal RobotModel(
            string modelId,
            string displayName,
            JointDescriptor[] joints,
            LinkInertia[] links,
            double ratedPayload,
            double? totalMass,
            double baseMass,
            Pose flange,
            IToolFrame tool,
            KinematicsProfile kinematicsProfile,
            Result<bool> validation)
        {
            ModelId = modelId;
            DisplayName = displayName;
            _joints = joints;
            _links = links;
            RatedPayload = ratedPayload;
            TotalMass = totalMass;
            BaseMass = baseMass;
            Flange = flange;
            Tool = tool;
            KinematicsProfile = kinematicsProfile;
            _validation = validation;
        }

        /// <inheritdoc/>
        public string ModelId { get; }
        /// <inheritdoc/>
        public string DisplayName { get; }
        /// <inheritdoc/>
        public IReadOnlyList<JointDescriptor> Joints => _joints;
        /// <inheritdoc/>
        public IReadOnlyList<LinkInertia> Links => _links;
        /// <inheritdoc/>
        public double RatedPayload { get; }
        /// <inheritdoc/>
        public double? TotalMass { get; }
        /// <inheritdoc/>
        public double BaseMass { get; }
        /// <inheritdoc/>
        public Pose Flange { get; }
        /// <inheritdoc/>
        public IToolFrame Tool { get; }
        /// <inheritdoc/>
        public KinematicsProfile KinematicsProfile { get; }
        /// <inheritdoc/>
        public Result<bool> Validate() => _validation;
    }

    /// <summary>Immutable tool frame.</summary>
    public sealed class ToolFrame : IToolFrame
    {
        /// <inheritdoc/>
        public string Name { get; }
        /// <inheritdoc/>
        public Pose FlangeToTcp { get; }
        /// <inheritdoc/>
        public double PayloadMass { get; }
        /// <inheritdoc/>
        public Double3 PayloadCenterOfMass { get; }

        /// <summary>Constructs a tool frame.</summary>
        public ToolFrame(string name, Pose flangeToTcp, double payloadMass, Double3 payloadCom)
        {
            Name = name;
            FlangeToTcp = flangeToTcp;
            PayloadMass = payloadMass;
            PayloadCenterOfMass = payloadCom;
        }

        /// <inheritdoc/>
        public IToolFrame WithPayload(double mass, Double3 com) =>
            new ToolFrame(Name, FlangeToTcp, mass, com);
    }
}
