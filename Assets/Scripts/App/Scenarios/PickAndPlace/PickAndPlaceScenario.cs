using System;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Scenarios.PickAndPlace
{
    /// <summary>
    /// Pick &amp; place demo (FR-M7-01): a two-finger gripper moves a workpiece from table A to
    /// table B. Grasp/release is driven by <see cref="OutputChangedEvent"/>; the workpiece follows
    /// the TCP at each fixed step, collision is exempted for the robot/workpiece pair, and the
    /// payload is updated for dynamics (M07 §4.1.3).
    /// </summary>
    public sealed class PickAndPlaceScenario : ScenarioBase
    {
        private ScenarioObjectConfig _workpiece;
        private CorePose _workpiecePose;
        private CorePose _graspOffset;
        private bool _attached;
        private double _toolMass;
        private int _outputChannel;

        /// <summary>Constructs the scenario from configuration.</summary>
        public PickAndPlaceScenario(ScenarioConfig config) : base(config)
        {
        }

        /// <summary>Current workpiece pose (m, rad); updated while grasped.</summary>
        public CorePose WorkpiecePose => _workpiecePose;

        /// <summary>Distance from the released workpiece to its configured target (m).</summary>
        public double PositionError { get; private set; }

        /// <summary>True while the gripper holds the workpiece.</summary>
        public bool IsAttached => _attached;

        /// <inheritdoc/>
        protected override void OnInitialize()
        {
            for (int index = 0; index < Config.Objects.Count; index++)
            {
                if (Config.Objects[index].Category == SceneObjectCategory.Workpiece)
                {
                    _workpiece = Config.Objects[index];
                    break;
                }
            }
            if (_workpiece == null)
            {
                SetMessage("PickAndPlace requires a Workpiece object in scenario.json.");
                return;
            }

            _workpiecePose = _workpiece.Pose;
            _toolMass = Config.Parameter("tool_mass_kg", Instance.Model.Tool.PayloadMass);
            _outputChannel = (int)Config.Parameter("gripper_channel", 0d);
            if (Context.Events != null)
            {
                Context.Events.Subscribe<ProgramLoopCompletedEvent>(OnLoopCompleted);
            }
        }

        /// <inheritdoc/>
        protected override bool EnsureProgram()
        {
            if (!base.EnsureProgram())
            {
                return false;
            }
            if (Config.Cycles > 0)
            {
                Program.LoopCount = Config.Cycles;
            }
            return true;
        }

        /// <inheritdoc/>
        protected override void OnStart()
        {
            _attached = false;
            _workpiecePose = _workpiece.Pose;
            Context.SceneObjects?.SetPose(_workpiece.ObjectId, _workpiecePose);
            // Stage D / #128: the workpiece is now a real collision object. Robot configs carry no
            // gripper/TCP offset, so link colliders overlap the workpiece at the grasp and release
            // waypoints; the manipulated piece stays an intentional-contact pair for the scenario.
            Context.SceneObjects?.SetPairIgnored(RobotId, _workpiece.ObjectId, true);
            ApplyToolPayload();
        }

        /// <inheritdoc/>
        protected override void OnAfterAdvance(double deltaTime)
        {
            if (!_attached)
            {
                return;
            }
            _workpiecePose = Instance.TcpPose.Multiply(_graspOffset);
            Context.SceneObjects?.SetPose(_workpiece.ObjectId, _workpiecePose);
        }

        /// <inheritdoc/>
        protected override void OnOutputChanged(OutputChangedEvent output)
        {
            if (output.RobotId != RobotId || output.Channel != _outputChannel || _workpiece == null)
            {
                return;
            }
            if (output.Value)
            {
                _graspOffset = Instance.TcpPose.Inverse().Multiply(_workpiecePose);
                _attached = true;
                Instance.SetPayload(new PayloadState(
                    _toolMass + _workpiece.Mass, Double3.Zero, true));
                Context.SceneObjects?.SetPairIgnored(RobotId, _workpiece.ObjectId, true);
            }
            else if (_attached)
            {
                _attached = false;
                ApplyToolPayload();
                // The pair stays exempt: the wrist is still inside the workpiece collider at the
                // release waypoint and only clears it during the subsequent retreat motion.
            }
        }

        private void OnLoopCompleted(ProgramLoopCompletedEvent loop)
        {
            if (loop.RobotId != RobotId || _workpiece == null)
            {
                return;
            }

            CompleteCycle();
            bool more = Program != null && (Program.LoopCount == 0 || loop.LoopIndex + 1 < Program.LoopCount);
            if (!more)
            {
                return;
            }

            // Reset for the next demonstration cycle: the workpiece returns to the pick station.
            _attached = false;
            _workpiecePose = _workpiece.Pose;
            Context.SceneObjects?.SetPose(_workpiece.ObjectId, _workpiecePose);
            Context.SceneObjects?.SetPairIgnored(RobotId, _workpiece.ObjectId, true);
            ApplyToolPayload();
        }

        /// <inheritdoc/>
        protected override void OnCompleted()
        {
            if (_workpiece?.TargetPose != null)
            {
                PositionError = (_workpiecePose.Position - _workpiece.TargetPose.Value.Position).Length;
            }
            if (Config.TargetCycleTime > 0d && Metrics.AverageCycleTime > Config.TargetCycleTime * 3d)
            {
                SetMessage($"Cycle time {Metrics.AverageCycleTime:F2}s is far above target {Config.TargetCycleTime:F2}s.");
            }
        }

        /// <inheritdoc/>
        protected override void OnStop()
        {
            if (_attached)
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
