using System;
using System.Collections.Generic;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Scenarios.Palletizing
{
    /// <summary>
    /// Palletizing demo (FR-M7-03): 27 boxes, serpentine order, layer height 200 mm. Each grasp
    /// attaches the next configured box, each release places it and closes one cycle; J2/J3 torque
    /// peaks are recorded and, since the robot configs now carry <c>rated_torque_nm</c> (issue #59),
    /// <see cref="ScenarioBase.TorqueRatio"/> is compared with it: 80% raises a warning, 100% an
    /// overload flag. One-sided wrist data is still limited: see the J1 note in the data dictionary.
    /// </summary>
    public sealed class PalletizingScenario : ScenarioBase
    {
        private const double PlacementToleranceM = 1e-3d;

        private readonly List<ScenarioObjectConfig> _boxes = new List<ScenarioObjectConfig>();
        private readonly List<CorePose> _boxPoses = new List<CorePose>();
        private ScenarioObjectConfig _activeBox;
        private CorePose _activePose;
        private CorePose _graspOffset;
        private bool _attached;
        private int _outputChannel;
        private double _toolMass;
        private bool _overloaded;

        /// <summary>Constructs the scenario from configuration.</summary>
        public PalletizingScenario(ScenarioConfig config) : base(config)
        {
        }

        /// <summary>Number of boxes released into their target slots.</summary>
        public int PlacedCount { get; private set; }

        /// <summary>True when every box is within tolerance of its target slot.</summary>
        public bool AllPlaced { get; private set; }

        /// <summary>True when the attached payload exceeded the model rated payload.</summary>
        public bool Overloaded => _overloaded;

        /// <summary>Number of boxes configured.</summary>
        public int BoxCount => _boxes.Count;

        /// <summary>Distance of each placed box from its target slot (m).</summary>
        public IReadOnlyList<double> PlacementErrors => _placementErrors;

        private readonly List<double> _placementErrors = new List<double>();

        /// <inheritdoc/>
        protected override void OnInitialize()
        {
            _outputChannel = (int)Config.Parameter("gripper_channel", 0d);
            _toolMass = Config.Parameter("tool_mass_kg", Instance.Model.Tool.PayloadMass);
            for (int index = 0; index < Config.Objects.Count; index++)
            {
                ScenarioObjectConfig item = Config.Objects[index];
                if (item.Category == SceneObjectCategory.Workpiece)
                {
                    _boxes.Add(item);
                    _boxPoses.Add(item.Pose);
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnStart()
        {
            _attached = false;
            _activeBox = null;
            _overloaded = false;
            PlacedCount = 0;
            AllPlaced = false;
            _placementErrors.Clear();
            _boxPoses.Clear();
            for (int index = 0; index < _boxes.Count; index++)
            {
                _boxPoses.Add(_boxes[index].Pose);
                Context.SceneObjects?.SetPose(_boxes[index].ObjectId, _boxes[index].Pose);
                // Stage D / #128: handled boxes are intentional-contact pairs (zero tool offset
                // makes the wrist overlap the box at grasp/release waypoints).
                Context.SceneObjects?.SetPairIgnored(RobotId, _boxes[index].ObjectId, true);
            }
            ApplyToolPayload();
        }

        /// <inheritdoc/>
        protected override void OnAfterAdvance(double deltaTime)
        {
            if (_attached && _activeBox != null)
            {
                _activePose = Instance.TcpPose.Multiply(_graspOffset);
                Context.SceneObjects?.SetPose(_activeBox.ObjectId, _activePose);
            }

            Instance.ComputeDynamics();
            TrackTorque();
        }

        /// <inheritdoc/>
        protected override void OnOutputChanged(OutputChangedEvent output)
        {
            if (output.RobotId != RobotId || output.Channel != _outputChannel)
            {
                return;
            }

            if (output.Value)
            {
                AttachNextBox();
            }
            else if (_attached)
            {
                ReleaseActiveBox();
            }
        }

        private void AttachNextBox()
        {
            int index = PlacedCount;
            if (index >= _boxes.Count || _attached)
            {
                return;
            }

            _activeBox = _boxes[index];
            _activePose = _boxPoses[index];
            _graspOffset = Instance.TcpPose.Inverse().Multiply(_activePose);
            _attached = true;

            double payloadMass = _toolMass + (_activeBox.Mass > 0d ? _activeBox.Mass : 0d);
            Instance.SetPayload(new PayloadState(payloadMass, Double3.Zero, true));
            if (payloadMass > Instance.Model.RatedPayload)
            {
                _overloaded = true;
            }
            Context.SceneObjects?.SetPairIgnored(RobotId, _activeBox.ObjectId, true);
        }

        private void ReleaseActiveBox()
        {
            _attached = false;
            if (_activeBox != null)
            {
                _boxPoses[PlacedCount] = _activePose;
                // Pair remains exempt until the scenario clears: the wrist is still inside the
                // released box collider and only separates during the retreat motion.
                double error = _activeBox.TargetPose.HasValue
                    ? (_activePose.Position - _activeBox.TargetPose.Value.Position).Length
                    : 0d;
                _placementErrors.Add(error);
                PlacedCount++;
            }
            _activeBox = null;
            ApplyToolPayload();
            CompleteCycle();
        }

        /// <inheritdoc/>
        protected override void OnCompleted()
        {
            bool all = PlacedCount == _boxes.Count && _boxes.Count > 0;
            for (int index = 0; index < _placementErrors.Count && all; index++)
            {
                if (_placementErrors[index] > PlacementToleranceM)
                {
                    all = false;
                }
            }
            AllPlaced = all;
            if (!all)
            {
                SetMessage($"Only {PlacedCount} of {_boxes.Count} boxes were placed within tolerance.");
                return;
            }
            if (Config.TargetCycleTime > 0d && Metrics.AverageCycleTime > Config.TargetCycleTime * 3d)
            {
                SetMessage($"Average cycle {Metrics.AverageCycleTime:F2}s is far above target {Config.TargetCycleTime:F2}s.");
            }
        }

        /// <inheritdoc/>
        protected override void OnStop()
        {
            if (_attached && _activeBox != null)
            {
                _attached = false;
            }
            ApplyToolPayload();
        }

        private void ApplyToolPayload()
        {
            Instance.SetPayload(_toolMass > 0d
                ? new PayloadState(_toolMass, Double3.Zero, true)
                : PayloadState.None);
        }
    }
}
