using System;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Motion;
using RoboSim.Robot.Motion.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Teaching.Support;

namespace RoboSim.Tests.EditMode.Teaching
{
    /// <summary>M06 §8.1: playback state machine, timing carry, safety abort and stepping.</summary>
    public sealed class ProgramPlaybackTests
    {
        private static readonly double DeltaTime = SimConstants.DeltaTime;
        private IRobotModel _model;
        private IKinematicsSolver _kinematics;
        private JointVector _q1;
        private JointVector _q2;

        [SetUp]
        public void SetUp()
        {
            _model = FakeRobotModel.CreateAbb();
            _kinematics = KinematicsTestSupport.CreateSolver(_model);
            _q1 = TeachingTestSupport.Home.Add(new JointVector(0.10d, 0.05d, -0.05d, 0d, 0.05d, 0.10d));
            _q2 = _q1.Add(new JointVector(0.10d, -0.05d, 0.05d, 0.1d, -0.05d, 0.10d));
        }

        [Test]
        public void Playback_ThreeSegments_TotalDurationMatchesPlan()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            RobotProgram program = BuildProgram(1,
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "wp1", _q1)),
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "wp2", _q2)),
                Instruction.Wait(0.5d));
            Assert.That(instance.ProgramPlayer.Load(program).IsSuccess, Is.True);
            Assert.That(instance.ProgramPlayer.Play().IsSuccess, Is.True);

            var planner = new MotionPlanner(_model);
            JointVector velocity = new JointVector(2d, 2d, 2d, 2d, 2d, 2d);
            JointVector acceleration = new JointVector(4d, 4d, 4d, 4d, 4d, 4d);
            JointVector jerk = new JointVector(40d, 40d, 40d, 40d, 40d, 40d);
            double expected = planner.PlanJoint(_kinematics, TeachingTestSupport.Home, _q1,
                velocity, acceleration, jerk, VelocityProfileKind.Trapezoid).Value.Duration +
                planner.PlanJoint(_kinematics, _q1, _q2,
                    velocity, acceleration, jerk, VelocityProfileKind.Trapezoid).Value.Duration + 0.5d;

            double elapsed = RunUntilFinished(instance, 200000);

            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Idle));
            Assert.That(instance.Joints.MaxAbsDifference(_q2), Is.LessThanOrEqualTo(1e-9d));
            Assert.That(elapsed, Is.EqualTo(expected).Within(2d * DeltaTime));
        }

        [Test]
        public void Playback_PauseResume_KeepsPoseContinuous()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            RobotProgram program = BuildProgram(1,
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "wp1", _q2)));
            instance.ProgramPlayer.Load(program);
            instance.ProgramPlayer.Play();

            for (int step = 0; step < 100; step++) instance.AdvanceMotion(DeltaTime);
            instance.ProgramPlayer.Pause();
            JointVector paused = instance.Joints;
            for (int step = 0; step < 50; step++) instance.AdvanceMotion(DeltaTime);

            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Paused));
            Assert.That(instance.Joints.MaxAbsDifference(paused), Is.EqualTo(0d));

            instance.ProgramPlayer.Resume();
            instance.AdvanceMotion(DeltaTime);
            double moved = instance.Joints.MaxAbsDifference(paused);
            Assert.That(moved, Is.GreaterThan(0d));
            Assert.That(moved, Is.LessThan(0.1d));
        }

        [Test]
        public void StepInstruction_PausesAfterEachInstruction()
        {
            var outputs = 0;
            var bus = new SimulationEventBus();
            bus.Subscribe<OutputChangedEvent>(_ => outputs++);
            RobotInstance instance = TeachingTestSupport.CreateInstance(events: bus);

            RobotProgram program = BuildProgram(1,
                Instruction.SetOutput(0, true),
                Instruction.Wait(0.1d),
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "wp1", _q1)));
            instance.ProgramPlayer.Load(program);

            Assert.That(instance.ProgramPlayer.StepInstruction().IsSuccess, Is.True);
            instance.AdvanceMotion(DeltaTime);
            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Paused));
            Assert.That(instance.ProgramPlayer.CurrentInstructionIndex, Is.EqualTo(1));
            Assert.That(outputs, Is.EqualTo(1));

            Assert.That(instance.ProgramPlayer.StepInstruction().IsSuccess, Is.True);
            for (int step = 0; step < 100 && instance.ProgramPlayer.State == PlaybackState.Playing; step++)
            {
                instance.AdvanceMotion(DeltaTime);
            }
            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Paused));
            Assert.That(instance.ProgramPlayer.CurrentInstructionIndex, Is.EqualTo(2));

            Assert.That(instance.ProgramPlayer.StepInstruction().IsSuccess, Is.True);
            for (int step = 0; step < 100000 && instance.ProgramPlayer.State == PlaybackState.Playing; step++)
            {
                instance.AdvanceMotion(DeltaTime);
            }
            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Idle));
        }

        [Test]
        public void Play_EmptyProgram_FailsWithEmptyProgramCode()
        {
            RobotInstance instance = TeachingTestSupport.CreateInstance();
            instance.ProgramPlayer.Load(BuildProgram(1));

            Result<bool> result = instance.ProgramPlayer.Play();

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M6EmptyProgram));
        }

        [Test]
        public void Playback_OutOfLimitTarget_FaultsAndKeepsLastPose()
        {
            var violations = 0;
            var bus = new SimulationEventBus();
            bus.Subscribe<SafetyViolationEvent>(_ => violations++);
            RobotInstance instance = TeachingTestSupport.CreateInstance(events: bus);
            JointVector bad = TeachingTestSupport.Home.WithComponent(
                0, _model.Joints[0].MaxAngle + 0.1d);
            RobotProgram program = BuildProgram(1,
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "bad", bad)));
            instance.ProgramPlayer.Load(program);
            instance.ProgramPlayer.Play();

            for (int step = 0; step < 100000 && instance.ProgramPlayer.State == PlaybackState.Playing; step++)
            {
                instance.AdvanceMotion(DeltaTime);
            }

            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Faulted));
            Assert.That(instance.Joints.J1, Is.LessThanOrEqualTo(_model.Joints[0].MaxAngle + 1e-12d));
            Assert.That(instance.Joints.MaxAbsDifference(TeachingTestSupport.Home), Is.GreaterThan(0d));
            Assert.That(violations, Is.EqualTo(1));
        }

        [Test]
        public void Playback_Collision_Faults()
        {
            var world = new TeachingTestSupport.ScriptedCollisionWorld
            {
                Query = _ => TeachingTestSupport.Contact()
            };
            RobotInstance instance = TeachingTestSupport.CreateInstance(world);
            RobotProgram program = BuildProgram(1,
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "wp1", _q1)));
            instance.ProgramPlayer.Load(program);
            instance.ProgramPlayer.Play();

            instance.AdvanceMotion(DeltaTime);

            Assert.That(instance.ProgramPlayer.State, Is.EqualTo(PlaybackState.Faulted));
        }

        [Test]
        public void SafetyGuard_Overspeed_FlagsOverspeed()
        {
            var guard = new SafetyGuard(_kinematics, null, _model, 1, null);
            JointVector target = TeachingTestSupport.Home.WithComponent(
                0, TeachingTestSupport.Home.J1 + 1d);

            SafetyCheckResult result = guard.Check(target, TeachingTestSupport.Home, DeltaTime);

            Assert.That(result.IsSafe, Is.False);
            Assert.That(result.Violation, Is.EqualTo(SafetyViolation.Overspeed));
        }

        [Test]
        public void Playback_LoopCountTwo_PublishesLoopAndFinishEvents()
        {
            var bus = new SimulationEventBus();
            int loops = 0;
            int finished = 0;
            bus.Subscribe<ProgramLoopCompletedEvent>(_ => loops++);
            bus.Subscribe<ProgramFinishedEvent>(_ => finished++);
            RobotInstance instance = TeachingTestSupport.CreateInstance(events: bus);
            RobotProgram program = BuildProgram(2,
                Instruction.MoveJ(TeachingTestSupport.WaypointFor(_kinematics, "wp1", _q1)));
            instance.ProgramPlayer.Load(program);
            instance.ProgramPlayer.Play();

            RunUntilFinished(instance, 200000);

            Assert.That(loops, Is.EqualTo(2));
            Assert.That(finished, Is.EqualTo(1));
        }

        private static RobotProgram BuildProgram(int loopCount, params Instruction[] instructions)
        {
            return new RobotProgram("test_program", "Test", "FAKE_ABB",
                TeachingTestSupport.Home, loopCount, instructions);
        }

        private static double RunUntilFinished(RobotInstance instance, int maxSteps)
        {
            double elapsed = 0d;
            for (int step = 0; step < maxSteps && instance.ProgramPlayer.State == PlaybackState.Playing; step++)
            {
                instance.AdvanceMotion(DeltaTime);
                elapsed += DeltaTime;
            }
            return elapsed;
        }
    }
}
