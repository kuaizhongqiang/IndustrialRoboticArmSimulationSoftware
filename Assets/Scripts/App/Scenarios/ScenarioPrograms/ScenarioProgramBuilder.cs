using System;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Scenarios.ScenarioPrograms
{
    /// <summary>
    /// Builds the sample programs for the three M07 scenarios. Endpoint joint values for MoveL and
    /// MoveC are taken from the planned trajectory itself so playback endpoint verification holds
    /// exactly; MoveJ targets are analytic IK results.
    /// </summary>
    public static class ScenarioProgramBuilder
    {
        private const double DegreesPerRadian = 180d / Math.PI;
        private const double DefaultPickApproachM = 0.10d;
        private const double DefaultPalletApproachM = 0.15d;
        private const double WeldTiltRad = Math.PI * 0.92d;

        /// <summary>Builds the pick &amp; place program.</summary>
        public static Result<RobotProgram> BuildPickAndPlace(
            IRobotModel model, IKinematicsSolver kinematics, ScenarioConfig config)
        {
            var builder = new Builder(model, kinematics, config);
            CorePose home = PoseAt(0.50d, 0.0d, 0.50d, Math.PI, 0d);
            Result<JointVector> initial = builder.Solve(home, JointVector.Zero);
            if (!initial.IsSuccess) return Result<RobotProgram>.Fail(initial.ErrorCode, initial.Message);
            builder.SetInitial(initial.Value);

            ScenarioObjectConfig workpiece = FindWorkpiece(config);
            if (workpiece == null)
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M1ConfigInvalid,
                    "PickAndPlace requires a Workpiece object.");
            }

            double approach = config.Parameter("approach_height_m", DefaultPickApproachM);
            int channel = (int)config.Parameter("gripper_channel", 0d);
            double wait = config.Parameter("wait_s", 0.3d);
            CorePose source = workpiece.Pose;
            CorePose target = workpiece.TargetPose ?? workpiece.Pose;
            CorePose sourceApproach = Offset(source, approach);
            CorePose targetApproach = Offset(target, approach);

            Result<bool> step = builder.MoveCartesian(sourceApproach, 0.5d);
            if (!step.IsSuccess) return Fail(step);
            step = builder.MoveCartesian(source, 0.5d);
            if (!step.IsSuccess) return Fail(step);
            builder.Output(channel, true);
            builder.Wait(wait);
            step = builder.MoveCartesian(sourceApproach, 0.5d);
            if (!step.IsSuccess) return Fail(step);
            step = builder.MoveJoint(targetApproach, 0.5d);
            if (!step.IsSuccess) return Fail(step);
            step = builder.MoveCartesian(target, 0.5d);
            if (!step.IsSuccess) return Fail(step);
            builder.Output(channel, false);
            builder.Wait(wait);
            step = builder.MoveCartesian(targetApproach, 0.5d);
            if (!step.IsSuccess) return Fail(step);
            // Return to the initial configuration so repeated loops start from the same state.
            builder.MoveJointTo(initial.Value, home, 0.5d);

            return Result<RobotProgram>.Ok(builder.Build("pick_and_place", "Pick and Place"));
        }

        /// <summary>Builds the welding program with line → arc → line.</summary>
        public static Result<RobotProgram> BuildWelding(
            IRobotModel model, IKinematicsSolver kinematics, ScenarioConfig config)
        {
            var builder = new Builder(model, kinematics, config);
            CorePose home = PoseAt(0.58d, 0.0d, 0.35d, WeldTiltRad, 0d);
            Result<JointVector> initial = builder.Solve(home, JointVector.Zero);
            if (!initial.IsSuccess) return Result<RobotProgram>.Fail(initial.ErrorCode, initial.Message);
            builder.SetInitial(initial.Value);

            int channel = (int)config.Parameter("torch_channel", 1d);
            double weldSpeed = config.Parameter("weld_speed_mm_s", 20d) / 1000d;
            double speedScale = weldSpeed / 0.25d;
            if (speedScale <= 0d || speedScale > 1d) speedScale = 0.08d;
            double wait = config.Parameter("wait_s", 0.2d);

            CorePose start = PoseAt(0.52d, 0.0d, 0.22d, WeldTiltRad, 0d);
            CorePose lineEnd = PoseAt(0.62d, 0.0d, 0.22d, WeldTiltRad, 0d);
            CorePose via = PoseAt(0.66d, 0.03d, 0.22d, WeldTiltRad, 0d);
            CorePose arcEnd = PoseAt(0.62d, 0.06d, 0.22d, WeldTiltRad, 0d);
            CorePose lineEnd2 = PoseAt(0.52d, 0.06d, 0.22d, WeldTiltRad, 0d);

            Result<bool> step = builder.MoveJoint(Offset(start, 0.10d), 0.5d);
            if (!step.IsSuccess) return Fail(step);
            step = builder.MoveCartesian(start, speedScale);
            if (!step.IsSuccess) return Fail(step);
            builder.Output(channel, true);
            builder.Wait(wait);
            step = builder.MoveCartesian(lineEnd, speedScale);
            if (!step.IsSuccess) return Fail(step);
            step = builder.MoveCircular(via, arcEnd, speedScale);
            if (!step.IsSuccess) return Fail(step);
            step = builder.MoveCartesian(lineEnd2, speedScale);
            if (!step.IsSuccess) return Fail(step);
            builder.Output(channel, false);
            builder.Wait(wait);
            step = builder.MoveCartesian(Offset(lineEnd2, 0.05d), 0.5d);
            if (!step.IsSuccess) return Fail(step);

            return Result<RobotProgram>.Ok(builder.Build("welding", "Welding"));
        }

        /// <summary>Builds the palletizing program for the configured boxes.</summary>
        public static Result<RobotProgram> BuildPalletizing(
            IRobotModel model, IKinematicsSolver kinematics, ScenarioConfig config)
        {
            var builder = new Builder(model, kinematics, config);
            CorePose home = PoseAt(0.90d, 0.0d, 0.90d, Math.PI, 0d);
            Result<JointVector> initial = builder.Solve(home, JointVector.Zero);
            if (!initial.IsSuccess) return Result<RobotProgram>.Fail(initial.ErrorCode, initial.Message);
            builder.SetInitial(initial.Value);

            int channel = (int)config.Parameter("gripper_channel", 0d);
            double approach = config.Parameter("approach_height_m", DefaultPalletApproachM);
            double wait = config.Parameter("wait_s", 0.2d);
            int boxes = 0;

            for (int index = 0; index < config.Objects.Count; index++)
            {
                ScenarioObjectConfig box = config.Objects[index];
                if (box.Category != World.Collision.Abstractions.SceneObjectCategory.Workpiece)
                {
                    continue;
                }
                if (box.TargetPose == null)
                {
                    return Result<RobotProgram>.Fail(ErrorCodes.M1ConfigInvalid,
                        $"Palletizing box '{box.ObjectId}' has no target_pose_mm.");
                }
                boxes++;

                Result<bool> step = builder.MoveJoint(Offset(box.Pose, approach), 0.5d);
                if (!step.IsSuccess) return Fail(step);
                step = builder.MoveCartesian(box.Pose, 0.5d);
                if (!step.IsSuccess) return Fail(step);
                builder.Output(channel, true);
                builder.Wait(wait);
                step = builder.MoveCartesian(Offset(box.Pose, approach), 0.5d);
                if (!step.IsSuccess) return Fail(step);
                step = builder.MoveJoint(Offset(box.TargetPose.Value, approach), 0.5d);
                if (!step.IsSuccess) return Fail(step);
                step = builder.MoveCartesian(box.TargetPose.Value, 0.5d);
                if (!step.IsSuccess) return Fail(step);
                builder.Output(channel, false);
                builder.Wait(wait);
                step = builder.MoveCartesian(Offset(box.TargetPose.Value, approach), 0.5d);
                if (!step.IsSuccess) return Fail(step);
            }

            if (boxes == 0)
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M1ConfigInvalid,
                    "Palletizing requires Workpiece objects.");
            }
            return Result<RobotProgram>.Ok(builder.Build("palletizing", "Palletizing"));
        }

        private static ScenarioObjectConfig FindWorkpiece(ScenarioConfig config)
        {
            for (int index = 0; index < config.Objects.Count; index++)
            {
                if (config.Objects[index].Category == World.Collision.Abstractions.SceneObjectCategory.Workpiece)
                {
                    return config.Objects[index];
                }
            }
            return null;
        }

        private static Result<RobotProgram> Fail(Result<bool> result) =>
            Result<RobotProgram>.Fail(result.ErrorCode, result.Message);

        private static CorePose PoseAt(double x, double y, double z, double roll, double yaw) =>
            CorePose.FromXYZRPY(new Double3(x, y, z), new Double3(roll, 0d, yaw));

        private static CorePose Offset(CorePose pose, double height) =>
            new CorePose(pose.Position + new Double3(0d, 0d, height), pose.Rotation);

        private sealed class Builder
        {
            private readonly IRobotModel _model;
            private readonly IKinematicsSolver _kinematics;
            private readonly IMotionPlanner _planner;
            private readonly TeachingOptions _options = new TeachingOptions();
            private readonly System.Collections.Generic.List<Instruction> _instructions =
                new System.Collections.Generic.List<Instruction>();
            private JointVector _current;
            private JointVector _initial;
            private int _waypointIndex;

            internal Builder(IRobotModel model, IKinematicsSolver kinematics, ScenarioConfig config)
            {
                _model = model;
                _kinematics = kinematics;
                _planner = new MotionPlanner(model);
            }

            internal void SetInitial(JointVector initial)
            {
                _initial = initial;
                _current = initial;
            }

            internal Result<JointVector> Solve(CorePose pose, JointVector seed)
            {
                Result<InverseSolutionSet> inverse = _kinematics.Inverse(pose, seed);
                if (!inverse.IsSuccess)
                {
                    return Result<JointVector>.Fail(inverse.ErrorCode, inverse.Message);
                }
                if (inverse.Value.SelectedIndex < 0)
                {
                    return Result<JointVector>.Fail(ErrorCodes.M2NoValidBranch,
                        "No limit-valid inverse solution for a scenario waypoint.");
                }
                return Result<JointVector>.Ok(inverse.Value.Selected);
            }

            internal Result<bool> MoveJoint(CorePose pose, double speedScale)
            {
                Result<JointVector> solved = Solve(pose, _current);
                if (!solved.IsSuccess) return Result<bool>.Fail(solved.ErrorCode, solved.Message);
                _current = solved.Value;
                Waypoint waypoint = NewWaypoint(pose);
                waypoint.SpeedScale = speedScale;
                _instructions.Add(Instruction.MoveJ(waypoint));
                return Result<bool>.Ok(true);
            }

            internal void MoveJointTo(JointVector joints, CorePose pose, double speedScale)
            {
                _current = joints;
                Waypoint waypoint = NewWaypoint(pose);
                waypoint.SpeedScale = speedScale;
                _instructions.Add(Instruction.MoveJ(waypoint));
            }

            internal Result<bool> MoveCartesian(CorePose pose, double speedScale)
            {
                MotionLimits limits = _options.CreateCartesianLimits(speedScale);
                Result<ITrajectory> planned = _planner.PlanLinear(
                    _kinematics, _current, _kinematics.ForwardTcp(_current), pose,
                    limits, VelocityProfileKind.SCurve);
                if (!planned.IsSuccess)
                {
                    return Result<bool>.Fail(planned.ErrorCode, planned.Message);
                }

                JointVector endpoint = planned.Value.Evaluate(planned.Value.Duration).Joints;
                _current = endpoint;
                Waypoint waypoint = NewWaypoint(pose);
                waypoint.SpeedScale = speedScale;
                _instructions.Add(Instruction.MoveL(waypoint));
                return Result<bool>.Ok(true);
            }

            internal Result<bool> MoveCircular(CorePose via, CorePose end, double speedScale)
            {
                MotionLimits limits = _options.CreateCartesianLimits(speedScale);
                Result<ITrajectory> planned = _planner.PlanCircular(
                    _kinematics, _current, _kinematics.ForwardTcp(_current), via, end,
                    limits, VelocityProfileKind.SCurve);
                if (!planned.IsSuccess)
                {
                    return Result<bool>.Fail(planned.ErrorCode, planned.Message);
                }

                JointVector endpoint = planned.Value.Evaluate(planned.Value.Duration).Joints;
                _current = endpoint;
                Waypoint waypoint = NewWaypoint(end);
                waypoint.ViaPose = via;
                waypoint.SpeedScale = speedScale;
                _instructions.Add(Instruction.MoveC(waypoint));
                return Result<bool>.Ok(true);
            }

            internal void Output(int channel, bool value)
            {
                _instructions.Add(Instruction.SetOutput(channel, value));
            }

            internal void Wait(double duration)
            {
                _instructions.Add(Instruction.Wait(duration));
            }

            internal RobotProgram Build(string id, string name)
            {
                var program = new RobotProgram(id, name, _model.ModelId, _initial, 1, _instructions);
                return program;
            }

            private Waypoint NewWaypoint(CorePose pose)
            {
                string id = "wp_" + (_waypointIndex++).ToString("D3");
                return new Waypoint(id, id, _current, pose, true);
            }
        }
    }
}
