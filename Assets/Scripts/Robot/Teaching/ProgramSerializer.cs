using System;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Teaching.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Robot.Teaching
{
    /// <summary>
    /// Reads and writes <c>.roboprogram</c> files (M06 §4.8). Files use degrees and millimetres;
    /// in-memory data uses radians and metres.
    /// </summary>
    public sealed class ProgramSerializer : IProgramSerializer
    {
        private const string SupportedSchema = "1.0";
        private const double DegreesPerRadian = 180d / Math.PI;
        private const double RadiansPerDegree = Math.PI / 180d;

        /// <inheritdoc/>
        public Result<RobotProgram> Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M6FileNotFound, $"Program file not found: {path}");
            }

            string json;
            try
            {
                json = File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception exception)
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M6FileNotFound,
                    $"Program file cannot be read: {exception.Message}");
            }

            return LoadFromJson(json);
        }

        /// <summary>Loads a program from JSON text.</summary>
        public Result<RobotProgram> LoadFromJson(string json)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException exception)
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M6InvalidProgram,
                    $"Invalid program JSON: {exception.Message}");
            }

            string schema = (string)root["schema_version"];
            if (!string.Equals(schema, SupportedSchema, StringComparison.Ordinal))
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M6InvalidProgram,
                    $"Unsupported schema_version '{schema}'; expected '{SupportedSchema}'.");
            }

            JArray instructionsJson = root["instructions"] as JArray;
            if (instructionsJson == null)
            {
                return Result<RobotProgram>.Fail(ErrorCodes.M6InvalidProgram,
                    "instructions must be an array.");
            }

            JointVector initial = ParseJoints(root["initial_joints_deg"], "initial_joints_deg");
            int loopCount = root["loop_count"] == null ? 1 : (int)root["loop_count"];
            if (loopCount < 0) loopCount = 0;

            var program = new RobotProgram(
                (string)root["program_id"] ?? string.Empty,
                (string)root["name"] ?? string.Empty,
                (string)root["model_id"] ?? string.Empty,
                initial,
                loopCount);
            string createdAt = (string)root["created_at"];
            if (!string.IsNullOrEmpty(createdAt) &&
                DateTimeOffset.TryParse(createdAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTimeOffset parsedCreatedAt))
            {
                program.CreatedAt = parsedCreatedAt;
            }

            for (int index = 0; index < instructionsJson.Count; index++)
            {
                Result<Instruction> instruction = ParseInstruction(instructionsJson[index] as JObject, index);
                if (!instruction.IsSuccess)
                {
                    return Result<RobotProgram>.Fail(instruction.ErrorCode, instruction.Message);
                }
                program.Add(instruction.Value);
            }

            return Result<RobotProgram>.Ok(program);
        }

        /// <inheritdoc/>
        public Result<bool> Save(RobotProgram program, string path)
        {
            if (program == null)
            {
                return Result<bool>.Fail(ErrorCodes.M6InvalidProgram, "Program is null.");
            }
            if (string.IsNullOrEmpty(path))
            {
                return Result<bool>.Fail(ErrorCodes.M6InvalidProgram, "Save path is empty.");
            }

            string json = WriteJson(program);
#if UNITY_WEBGL && !UNITY_EDITOR
            // AR-13 / P-03: direct System.IO writes do not exist in WebGL. The page exports the
            // JSON produced by WriteJson() via a Blob download instead; never pretend it saved.
            return Result<bool>.Fail(ErrorCodes.M6FileNotFound,
                "Direct file save is unavailable in WebGL; use WriteJson() and a Blob download.");
#else
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllText(path, json, new UTF8Encoding(false));
                return Result<bool>.Ok(true);
            }
            catch (Exception exception)
            {
                return Result<bool>.Fail(ErrorCodes.M6FileNotFound,
                    $"Program file cannot be written: {exception.Message}");
            }
#endif
        }

        /// <summary>Serializes a program to JSON text.</summary>
        public string WriteJson(RobotProgram program)
        {
            var root = new JObject
            {
                ["schema_version"] = program.SchemaVersion,
                ["program_id"] = program.ProgramId,
                ["name"] = program.Name,
                ["model_id"] = program.ModelId,
                ["created_at"] = program.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
                ["loop_count"] = program.LoopCount,
                ["initial_joints_deg"] = JointsToDegrees(program.InitialJoints),
                ["instructions"] = new JArray()
            };

            var instructions = (JArray)root["instructions"];
            for (int index = 0; index < program.Instructions.Count; index++)
            {
                instructions.Add(WriteInstruction(program.Instructions[index]));
            }

            var builder = new StringBuilder();
            using (var writer = new JsonTextWriter(new StringWriter(builder, CultureInfo.InvariantCulture)))
            {
                writer.Formatting = Formatting.Indented;
                writer.Indentation = 2;
                root.WriteTo(writer);
            }
            return builder.ToString();
        }

        private static JObject WriteInstruction(Instruction instruction)
        {
            var json = new JObject { ["type"] = instruction.Type.ToString() };
            if (instruction.Type == InstructionType.Wait)
            {
                json["duration_s"] = instruction.Duration;
            }
            else if (instruction.Type == InstructionType.SetOutput)
            {
                json["channel"] = instruction.Channel;
                json["value"] = instruction.Value;
            }
            else if (instruction.IsMotion)
            {
                json["waypoint"] = WriteWaypoint(instruction.Waypoint);
            }

            if (!string.IsNullOrEmpty(instruction.Comment))
            {
                json["comment"] = instruction.Comment;
            }
            return json;
        }

        private static JObject WriteWaypoint(Waypoint waypoint)
        {
            var json = new JObject
            {
                ["id"] = waypoint.Id,
                ["name"] = waypoint.Name,
                ["joints_deg"] = JointsToDegrees(waypoint.Joints)
            };

            if (waypoint.HasTcpPose)
            {
                json["tcp_xyz_mm"] = PositionToMillimetres(waypoint.TcpPose.Position);
                json["tcp_rpy_deg"] = RotationToRpyDegrees(waypoint.TcpPose.Rotation);
            }
            if (waypoint.ViaPose.HasValue)
            {
                json["via_xyz_mm"] = PositionToMillimetres(waypoint.ViaPose.Value.Position);
                json["via_rpy_deg"] = RotationToRpyDegrees(waypoint.ViaPose.Value.Rotation);
            }
            json["speed_scale"] = waypoint.SpeedScale;
            if (waypoint.BlendRadius > 0d)
            {
                json["blend_radius_mm"] = waypoint.BlendRadius * 1000d;
            }
            return json;
        }

        private static Result<Instruction> ParseInstruction(JObject json, int index)
        {
            if (json == null)
            {
                return Result<Instruction>.Fail(ErrorCodes.M6InvalidProgram,
                    $"instructions[{index}] is not an object.");
            }

            string type = (string)json["type"];
            switch (type)
            {
                case "MoveJ":
                case "MoveL":
                case "MoveC":
                {
                    Result<Waypoint> waypoint = ParseWaypoint(json["waypoint"] as JObject, index);
                    if (!waypoint.IsSuccess)
                    {
                        return Result<Instruction>.Fail(waypoint.ErrorCode, waypoint.Message);
                    }
                    Instruction instruction = type == "MoveJ"
                        ? Instruction.MoveJ(waypoint.Value)
                        : type == "MoveL"
                            ? Instruction.MoveL(waypoint.Value)
                            : Instruction.MoveC(waypoint.Value);
                    instruction.Comment = (string)json["comment"];
                    return Result<Instruction>.Ok(instruction);
                }
                case "Wait":
                {
                    double duration = json["duration_s"] == null ? 0d : (double)json["duration_s"];
                    if (duration < 0d || double.IsNaN(duration))
                    {
                        return Result<Instruction>.Fail(ErrorCodes.M6InvalidProgram,
                            $"instructions[{index}].duration_s must be non-negative.");
                    }
                    return Result<Instruction>.Ok(Instruction.Wait(duration));
                }
                case "SetOutput":
                {
                    if (json["channel"] == null || json["value"] == null)
                    {
                        return Result<Instruction>.Fail(ErrorCodes.M6InvalidProgram,
                            $"instructions[{index}] SetOutput requires channel and value.");
                    }
                    return Result<Instruction>.Ok(
                        Instruction.SetOutput((int)json["channel"], (bool)json["value"]));
                }
                case "Call":
                    return Result<Instruction>.Ok(Instruction.Call((string)json["comment"]));
                default:
                    return Result<Instruction>.Fail(ErrorCodes.M6InvalidProgram,
                        $"instructions[{index}] has unknown type '{type}'.");
            }
        }

        private static Result<Waypoint> ParseWaypoint(JObject json, int index)
        {
            if (json == null)
            {
                return Result<Waypoint>.Fail(ErrorCodes.M6InvalidProgram,
                    $"instructions[{index}].waypoint is required.");
            }

            string id = (string)json["id"];
            if (string.IsNullOrEmpty(id))
            {
                return Result<Waypoint>.Fail(ErrorCodes.M6InvalidProgram,
                    $"instructions[{index}].waypoint.id is required.");
            }

            JToken jointsJson = json["joints_deg"];
            if (jointsJson == null || ((JArray)jointsJson).Count != JointVector.Count)
            {
                return Result<Waypoint>.Fail(ErrorCodes.M6InvalidProgram,
                    $"instructions[{index}].waypoint.joints_deg must contain six values.");
            }

            JointVector joints = ParseJoints(jointsJson, "joints_deg");
            bool hasTcp = json["tcp_xyz_mm"] != null && json["tcp_rpy_deg"] != null;
            CorePose tcp = hasTcp
                ? ParsePose(json["tcp_xyz_mm"], json["tcp_rpy_deg"], "tcp")
                : CorePose.Identity;

            string name = (string)json["name"];
            var waypoint = new Waypoint(id, string.IsNullOrEmpty(name) ? id : name, joints, tcp, hasTcp);
            waypoint.SpeedScale = json["speed_scale"] == null ? 1d : (double)json["speed_scale"];
            waypoint.BlendRadius = json["blend_radius_mm"] == null ? 0d : (double)json["blend_radius_mm"] / 1000d;

            if (json["via_xyz_mm"] != null)
            {
                JToken viaRpy = json["via_rpy_deg"] ?? json["tcp_rpy_deg"];
                if (viaRpy == null)
                {
                    return Result<Waypoint>.Fail(ErrorCodes.M6InvalidProgram,
                        $"instructions[{index}].waypoint.via_rpy_deg or tcp_rpy_deg is required with via_xyz_mm.");
                }
                waypoint.ViaPose = ParsePose(json["via_xyz_mm"], viaRpy, "via");
            }

            return Result<Waypoint>.Ok(waypoint);
        }

        private static JointVector ParseJoints(JToken token, string field)
        {
            if (token == null)
            {
                return JointVector.Zero;
            }
            JArray array = token as JArray;
            if (array == null || array.Count != JointVector.Count)
            {
                return JointVector.Zero;
            }
            return new JointVector(
                (double)array[0] * RadiansPerDegree,
                (double)array[1] * RadiansPerDegree,
                (double)array[2] * RadiansPerDegree,
                (double)array[3] * RadiansPerDegree,
                (double)array[4] * RadiansPerDegree,
                (double)array[5] * RadiansPerDegree);
        }

        private static CorePose ParsePose(JToken xyz, JToken rpy, string prefix)
        {
            var position = new Double3(
                (double)xyz[0] / 1000d,
                (double)xyz[1] / 1000d,
                (double)xyz[2] / 1000d);
            var rotation = new Double3(
                (double)rpy[0] * RadiansPerDegree,
                (double)rpy[1] * RadiansPerDegree,
                (double)rpy[2] * RadiansPerDegree);
            _ = prefix;
            return CorePose.FromXYZRPY(position, rotation);
        }

        private static JArray JointsToDegrees(JointVector joints)
        {
            return new JArray(
                joints.J1 * DegreesPerRadian,
                joints.J2 * DegreesPerRadian,
                joints.J3 * DegreesPerRadian,
                joints.J4 * DegreesPerRadian,
                joints.J5 * DegreesPerRadian,
                joints.J6 * DegreesPerRadian);
        }

        private static JArray PositionToMillimetres(Double3 position)
        {
            return new JArray(position.X * 1000d, position.Y * 1000d, position.Z * 1000d);
        }

        private static JArray RotationToRpyDegrees(QuaternionD rotation)
        {
            Matrix3 matrix = rotation.ToMatrix3();
            double sinPitch = -matrix[2, 0];
            if (sinPitch > 1d) sinPitch = 1d;
            if (sinPitch < -1d) sinPitch = -1d;
            double pitch = Math.Asin(sinPitch);
            double roll;
            double yaw;
            if (Math.Abs(sinPitch) < 1d - 1e-9d)
            {
                roll = Math.Atan2(matrix[2, 1], matrix[2, 2]);
                yaw = Math.Atan2(matrix[1, 0], matrix[0, 0]);
            }
            else
            {
                roll = Math.Atan2(-matrix[0, 1], matrix[1, 1]);
                yaw = 0d;
            }

            return new JArray(
                roll * DegreesPerRadian,
                pitch * DegreesPerRadian,
                yaw * DegreesPerRadian);
        }
    }
}
