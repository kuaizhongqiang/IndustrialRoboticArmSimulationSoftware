using System;
using System.IO;
using NUnit.Framework;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Tests.EditMode.Teaching.Support;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Teaching
{
    /// <summary>M06 §8.1 U-09: .roboprogram round trip and format failures.</summary>
    public sealed class ProgramSerializerTests
    {
        [Test]
        public void Serializer_RoundTrip_PreservesAllFields()
        {
            IKinematicsSolver kinematics = KinematicsTestSupport.CreateSolver(FakeRobotModel.CreateAbb());
            JointVector start = TeachingTestSupport.Home;
            JointVector target = start.Add(new JointVector(0.2d, -0.1d, 0.1d, 0.2d, 0.1d, -0.2d));
            CorePose targetPose = kinematics.ForwardTcp(target);
            CorePose viaPose = new CorePose(
                (targetPose.Position + kinematics.ForwardTcp(start).Position) * 0.5d +
                new Double3(0d, 0.05d, 0.1d),
                targetPose.Rotation);

            var moveJ = new Waypoint("wp1", "Home", start, kinematics.ForwardTcp(start), true)
            {
                SpeedScale = 0.75d
            };
            var moveL = new Waypoint("wp2", "Approach", target, targetPose, true)
            {
                SpeedScale = 0.5d,
                BlendRadius = 0.002d
            };
            var moveC = new Waypoint("wp3", "Arc end", target, targetPose, true)
            {
                ViaPose = viaPose,
                BlendRadius = 0.002d
            };

            var program = new RobotProgram("roundtrip", "Round Trip", "FAKE_ABB", start, 3)
            {
                CreatedAt = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.FromHours(8))
            };
            program.Add(Instruction.MoveJ(moveJ));
            program.Add(Instruction.MoveL(moveL));
            program.Add(Instruction.MoveC(moveC));
            program.Add(Instruction.Wait(0.25d));
            program.Add(Instruction.SetOutput(2, true));

            string path = Path.Combine(Path.GetTempPath(), "robo_" + Guid.NewGuid().ToString("N") + ".roboprogram");
            try
            {
                var serializer = new ProgramSerializer();
                Assert.That(serializer.Save(program, path).IsSuccess, Is.True);
                var loaded = serializer.Load(path);
                Assert.That(loaded.IsSuccess, Is.True, loaded.Message);

                RobotProgram copy = loaded.Value;
                Assert.That(copy.ProgramId, Is.EqualTo(program.ProgramId));
                Assert.That(copy.Name, Is.EqualTo(program.Name));
                Assert.That(copy.ModelId, Is.EqualTo(program.ModelId));
                Assert.That(copy.LoopCount, Is.EqualTo(3));
                Assert.That(copy.InitialJoints.MaxAbsDifference(start), Is.LessThanOrEqualTo(1e-9d));
                Assert.That(copy.Instructions.Count, Is.EqualTo(5));

                Assert.That(copy.Instructions[0].Type, Is.EqualTo(InstructionType.MoveJ));
                Assert.That(copy.Instructions[0].Waypoint.SpeedScale, Is.EqualTo(0.75d).Within(1e-12d));
                Assert.That(copy.Instructions[0].Waypoint.Joints.MaxAbsDifference(start),
                    Is.LessThanOrEqualTo(1e-9d));

                Assert.That(copy.Instructions[1].Type, Is.EqualTo(InstructionType.MoveL));
                Assert.That(copy.Instructions[1].Waypoint.SpeedScale, Is.EqualTo(0.5d).Within(1e-12d));
                Assert.That(
                    (copy.Instructions[1].Waypoint.TcpPose.Position - targetPose.Position).Length,
                    Is.LessThanOrEqualTo(1e-9d));

                Assert.That(copy.Instructions[2].Type, Is.EqualTo(InstructionType.MoveC));
                Assert.That(copy.Instructions[2].Waypoint.ViaPose.HasValue, Is.True);
                Assert.That(
                    (copy.Instructions[2].Waypoint.ViaPose.Value.Position - viaPose.Position).Length,
                    Is.LessThanOrEqualTo(1e-9d));
                Assert.That(copy.Instructions[2].Waypoint.BlendRadius, Is.EqualTo(0.002d).Within(1e-12d));

                Assert.That(copy.Instructions[3].Type, Is.EqualTo(InstructionType.Wait));
                Assert.That(copy.Instructions[3].Duration, Is.EqualTo(0.25d));
                Assert.That(copy.Instructions[4].Type, Is.EqualTo(InstructionType.SetOutput));
                Assert.That(copy.Instructions[4].Channel, Is.EqualTo(2));
                Assert.That(copy.Instructions[4].Value, Is.True);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Serializer_MissingFile_ReturnsFileNotFound()
        {
            var serializer = new ProgramSerializer();
            var result = serializer.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".roboprogram"));

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M6FileNotFound));
        }

        [Test]
        public void Serializer_UnsupportedSchema_ReturnsInvalidProgram()
        {
            var serializer = new ProgramSerializer();
            var result = serializer.LoadFromJson(
                "{ \"schema_version\": \"2.0\", \"instructions\": [] }");

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(ErrorCodes.M6InvalidProgram));
        }
    }
}
