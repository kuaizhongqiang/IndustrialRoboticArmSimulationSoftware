using System;
using System.Collections.Generic;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Scenarios.Welding
{
    /// <summary>
    /// Welding demo (FR-M7-02): straight-line and circular segments with a constant tool attitude.
    /// The scenario measures the maximum deviation of the TCP samples from the theoretical line or
    /// circle and the attitude step continuity, and records the program cycle time.
    /// </summary>
    public sealed class WeldingScenario : ScenarioBase
    {
        private const double PathToleranceM = 5e-5d;

        private readonly List<Double3> _samples = new List<Double3>();
        private int _outputChannel;
        private bool _torchOn;
        private bool _segmentActive;
        private int _segmentInstructionIndex = -1;
        private CorePose _segmentStart;
        private CorePose _segmentEnd;
        private CorePose? _segmentVia;
        private CorePose _previousTcp;
        private double _previousAngularSpeed;
        private bool _hasPreviousAngularSpeed;

        /// <summary>Constructs the scenario from configuration.</summary>
        public WeldingScenario(ScenarioConfig config) : base(config)
        {
        }

        /// <summary>True when the torch output was on at some point.</summary>
        public bool TorchWasOn { get; private set; }

        /// <summary>Maximum step-to-step angular-speed difference within a segment (rad/s).</summary>
        public double AttitudeStepDeltaMax { get; private set; }

        /// <inheritdoc/>
        protected override void OnInitialize()
        {
            _outputChannel = (int)Config.Parameter("torch_channel", 1d);
        }

        /// <inheritdoc/>
        protected override void OnStart()
        {
            _torchOn = false;
            TorchWasOn = false;
            _segmentActive = false;
            _segmentInstructionIndex = -1;
            _samples.Clear();
            AttitudeStepDeltaMax = 0d;
            _previousTcp = Instance.TcpPose;
            _hasPreviousAngularSpeed = false;

            for (int index = 0; index < Config.Objects.Count; index++)
            {
                ScenarioObjectConfig item = Config.Objects[index];
                if (item.Category != SceneObjectCategory.Workpiece)
                {
                    Context.SceneObjects?.SetPairIgnored(RobotId, item.ObjectId, true);
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnAfterAdvance(double deltaTime)
        {
            if (Program == null || Instance == null)
            {
                return;
            }

            int index = Player.CurrentInstructionIndex;
            bool valid = index >= 0 && index < Program.Instructions.Count;
            Instruction current = valid ? Program.Instructions[index] : null;
            bool isMotion = current != null &&
                            (current.Type == InstructionType.MoveL || current.Type == InstructionType.MoveC);

            if (index != _segmentInstructionIndex)
            {
                FinalizeSegment();
                _segmentInstructionIndex = index;
                if (isMotion)
                {
                    BeginSegment(current);
                }
            }

            if (_segmentActive)
            {
                Double3 tcpPosition = Instance.TcpPose.Position;
                _samples.Add(tcpPosition);
                UpdateDeviation(tcpPosition);
                TrackAttitude(Instance.TcpPose, deltaTime);
            }
        }

        /// <inheritdoc/>
        protected override void OnOutputChanged(OutputChangedEvent output)
        {
            if (output.RobotId != RobotId || output.Channel != _outputChannel)
            {
                return;
            }
            _torchOn = output.Value;
            if (output.Value) TorchWasOn = true;
        }

        /// <inheritdoc/>
        protected override void OnCompleted()
        {
            FinalizeSegment();
            RecordCycle(TotalTime);
            if (PathDeviationMax > PathToleranceM)
            {
                SetMessage($"Weld path deviation {PathDeviationMax * 1000d:F3} mm exceeds 0.05 mm.");
            }
        }

        /// <inheritdoc/>
        protected override void OnStop()
        {
            CloseTorch();
        }

        /// <inheritdoc/>
        protected override void OnFault(string message)
        {
            CloseTorch();
        }

        private void BeginSegment(Instruction instruction)
        {
            _segmentActive = true;
            _segmentStart = Instance.TcpPose;
            _segmentEnd = instruction.Waypoint != null && instruction.Waypoint.HasTcpPose
                ? instruction.Waypoint.TcpPose
                : _segmentStart;
            _segmentVia = instruction.Waypoint?.ViaPose;
            _samples.Clear();
            _hasPreviousAngularSpeed = false;
        }

        private void FinalizeSegment()
        {
            if (!_segmentActive)
            {
                return;
            }
            _segmentActive = false;
            for (int index = 0; index < _samples.Count; index++)
            {
                UpdateDeviation(_samples[index]);
            }
        }

        private void UpdateDeviation(Double3 point)
        {
            double deviation;
            if (_segmentVia.HasValue)
            {
                deviation = CircleDeviation(_segmentStart.Position, _segmentVia.Value.Position,
                    _segmentEnd.Position, point);
            }
            else
            {
                deviation = LineDeviation(_segmentStart.Position, _segmentEnd.Position, point);
            }

            if (deviation > PathDeviationMax)
            {
                PathDeviationMax = deviation;
            }
        }

        private void TrackAttitude(CorePose tcp, double deltaTime)
        {
            double angle = RotationAngle(_previousTcp.Rotation, tcp.Rotation);
            double angularSpeed = angle / deltaTime;
            if (_hasPreviousAngularSpeed)
            {
                double difference = Math.Abs(angularSpeed - _previousAngularSpeed);
                if (difference > AttitudeStepDeltaMax)
                {
                    AttitudeStepDeltaMax = difference;
                }
            }
            _previousAngularSpeed = angularSpeed;
            _hasPreviousAngularSpeed = true;
            _previousTcp = tcp;
        }

        private void CloseTorch()
        {
            if (!_torchOn)
            {
                return;
            }
            _torchOn = false;
            Context?.Events?.Publish(new OutputChangedEvent(RobotId, _outputChannel, false));
        }

        private static double LineDeviation(Double3 start, Double3 end, Double3 point)
        {
            Double3 direction = end - start;
            double lengthSquared = direction.LengthSquared;
            if (lengthSquared <= 1e-18d)
            {
                return (point - start).Length;
            }
            double t = Double3.Dot(point - start, direction) / lengthSquared;
            if (t < 0d) t = 0d;
            if (t > 1d) t = 1d;
            return (point - (start + direction * t)).Length;
        }

        private static double CircleDeviation(Double3 a, Double3 b, Double3 c, Double3 point)
        {
            Double3 ab = b - a;
            Double3 ac = c - a;
            Double3 normal = Double3.Cross(ab, ac);
            double normalLength = normal.Length;
            if (normalLength <= 1e-18d)
            {
                return LineDeviation(a, c, point);
            }
            normal = normal / normalLength;
            Double3 center = CircleCenter(a, b, c, normal);
            double radius = (a - center).Length;
            double signed = Double3.Dot(point - center, normal);
            Double3 planar = point - normal * signed;
            return Math.Abs((planar - center).Length - radius);
        }

        private static Double3 CircleCenter(Double3 a, Double3 b, Double3 c, Double3 normal)
        {
            // Solve for center in the plane: |c-a|^2 and |c-b|^2 are linear in center.
            Double3 ab = b - a;
            Double3 ac = c - a;
            double dotAB = Double3.Dot(ab, ab);
            double dotAC = Double3.Dot(ac, ac);
            Double3 cross = Double3.Cross(ab, ac);
            return a + (Double3.Cross(cross, ab) * dotAC + Double3.Cross(ac, cross) * dotAB)
                / (2d * cross.LengthSquared);
        }

        private static double RotationAngle(QuaternionD from, QuaternionD to)
        {
            QuaternionD delta = to * from.Conjugate;
            double w = Math.Abs(delta.W);
            if (w > 1d) w = 1d;
            return 2d * Math.Acos(w);
        }
    }
}
