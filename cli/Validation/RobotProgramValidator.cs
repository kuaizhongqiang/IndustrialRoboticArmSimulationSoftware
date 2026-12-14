using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace RoboSim.Cli.Validation
{
    /// <summary>
    /// Structural validation of a <c>*.roboprogram</c> file against data dictionary §3.
    /// Limit checking against a machine model needs the M2/M6 algorithms and is blocked by issue #75.
    /// </summary>
    public static class RobotProgramValidator
    {
        /// <summary>Supported program schema.</summary>
        public const string SupportedSchema = "1.0";

        private const string ErrorCodeInvalidProgram = "ERR-M6-005";
        private const string ErrorCodeFileNotFound = "ERR-M6-006";
        private const string ErrorCodeMissingVia = "ERR-M6-007";
        private const string ErrorCodeEmptyProgram = "ERR-M6-001";

        private static readonly HashSet<string> MoveTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "MoveJ", "MoveL", "MoveC",
        };

        private static readonly HashSet<string> KnownTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "MoveJ", "MoveL", "MoveC", "Wait", "SetOutput",
        };

        /// <summary>Outcome of program validation.</summary>
        public sealed class ProgramValidationResult
        {
            /// <summary>Findings collected while reading and validating.</summary>
            public ValidationReport Report { get; } = new ValidationReport();

            /// <summary>Program id when it could be read.</summary>
            public string? ProgramId { get; set; }

            /// <summary>Instruction count when the array could be read.</summary>
            public int InstructionCount { get; set; }

            /// <summary>True when no error severity finding was recorded.</summary>
            public bool Ok => !Report.HasErrors;
        }

        /// <summary>Validates the program at <paramref name="path"/>.</summary>
        public static ProgramValidationResult Validate(string path)
        {
            var result = new ProgramValidationResult();

            if (string.IsNullOrWhiteSpace(path))
            {
                result.Report.AddError(ErrorCodeFileNotFound, "path", "程序文件路径为空。");
                return result;
            }

            if (!File.Exists(path))
            {
                result.Report.AddError(ErrorCodeFileNotFound, "path", "程序文件不存在：" + path);
                return result;
            }

            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Report.AddError(ErrorCodeFileNotFound, "path", "程序文件不可读：" + ex.Message);
                return result;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            }
            catch (JsonException ex)
            {
                result.Report.AddError(ErrorCodeInvalidProgram, "path", "JSON 解析失败：" + ex.Message);
                return result;
            }

            using (document)
            {
                ValidateRoot(document.RootElement, result);
            }

            return result;
        }

        private static void ValidateRoot(JsonElement root, ProgramValidationResult result)
        {
            ValidationReport report = result.Report;

            if (root.ValueKind != JsonValueKind.Object)
            {
                report.AddError(ErrorCodeInvalidProgram, "$", "程序根节点必须是 JSON 对象。");
                return;
            }

            string? schema = ReadString(root, "schema_version");
            if (!string.Equals(schema, SupportedSchema, StringComparison.Ordinal))
            {
                report.AddError(ErrorCodeInvalidProgram, "schema_version",
                    "不支持的 schema_version '" + (schema ?? "<missing>") + "'，应为 '" + SupportedSchema + "'。");
                return;
            }

            result.ProgramId = ReadString(root, "program_id");
            if (string.IsNullOrEmpty(result.ProgramId))
            {
                report.AddError(ErrorCodeInvalidProgram, "program_id", "program_id 必填。");
            }

            if (string.IsNullOrEmpty(ReadString(root, "name")))
            {
                report.AddWarning(ErrorCodeInvalidProgram, "name", "name 缺失，界面将显示 program_id。");
            }

            if (string.IsNullOrEmpty(ReadString(root, "created_at")))
            {
                report.AddWarning(ErrorCodeInvalidProgram, "created_at", "created_at 缺失（ISO 8601 带时区）。");
            }

            double? loopCount = ReadNumber(root, "loop_count");
            if (loopCount.HasValue && loopCount.Value < 0d)
            {
                report.AddError(ErrorCodeInvalidProgram, "loop_count", "loop_count 必须 >= 0（DV-15）。");
            }

            if (root.TryGetProperty("initial_joints_deg", out JsonElement initial)
                && !IsNumberArray(initial, 6))
            {
                report.AddError(ErrorCodeInvalidProgram, "initial_joints_deg",
                    "initial_joints_deg 必须是 6 个数字。");
            }

            if (!root.TryGetProperty("instructions", out JsonElement instructions)
                || instructions.ValueKind != JsonValueKind.Array)
            {
                report.AddError(ErrorCodeInvalidProgram, "instructions", "instructions 必填且必须是数组。");
                return;
            }

            int count = instructions.GetArrayLength();
            result.InstructionCount = count;
            if (count == 0)
            {
                report.AddError(ErrorCodeEmptyProgram, "instructions", "程序不含任何指令（M06 ERR-M6-001）。");
                return;
            }

            int index = 0;
            foreach (JsonElement instruction in instructions.EnumerateArray())
            {
                ValidateInstruction(instruction, index, report);
                index++;
            }
        }

        private static void ValidateInstruction(JsonElement instruction, int index, ValidationReport report)
        {
            string location = "instructions[" + index.ToString(CultureInfo.InvariantCulture) + "]";
            if (instruction.ValueKind != JsonValueKind.Object)
            {
                report.AddError(ErrorCodeInvalidProgram, location, "指令必须是 JSON 对象。");
                return;
            }

            string? type = ReadString(instruction, "type");
            if (string.IsNullOrEmpty(type))
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".type", "指令 type 必填。");
                return;
            }

            if (!KnownTypes.Contains(type))
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".type",
                    "未知指令类型 '" + type + "'，允许 MoveJ / MoveL / MoveC / Wait / SetOutput。");
                return;
            }

            if (MoveTypes.Contains(type))
            {
                ValidateMove(instruction, location, type, report);
                return;
            }

            if (type == "Wait")
            {
                double? duration = ReadNumber(instruction, "duration_s");
                if (!duration.HasValue || !(duration.Value >= 0d))
                {
                    report.AddError(ErrorCodeInvalidProgram, location + ".duration_s",
                        "Wait 指令需要 duration_s >= 0。");
                }

                return;
            }

            // SetOutput
            if (ReadNumber(instruction, "channel") == null)
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".channel", "SetOutput 指令需要 channel。");
            }

            if (!instruction.TryGetProperty("value", out JsonElement value)
                || (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False))
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".value", "SetOutput 指令需要布尔 value。");
            }
        }

        private static void ValidateMove(JsonElement instruction, string location, string type, ValidationReport report)
        {
            if (!instruction.TryGetProperty("waypoint", out JsonElement waypoint)
                || waypoint.ValueKind != JsonValueKind.Object)
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".waypoint",
                    type + " 指令需要 waypoint 对象。");
                return;
            }

            if (string.IsNullOrEmpty(ReadString(waypoint, "id")))
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".waypoint.id", "waypoint.id 必填。");
            }

            double? speedScale = ReadNumber(waypoint, "speed_scale");
            if (speedScale.HasValue && !(speedScale.Value > 0d && speedScale.Value <= 1d))
            {
                report.AddWarning(ErrorCodeInvalidProgram, location + ".waypoint.speed_scale",
                    "speed_scale 应在 (0, 1]，引擎将钳位并告警（DV-14）。");
            }

            if (!waypoint.TryGetProperty("joints_deg", out JsonElement joints) || !IsNumberArray(joints, 6))
            {
                report.AddError(ErrorCodeInvalidProgram, location + ".waypoint.joints_deg",
                    "joints_deg 必须是 6 个数字（点位主数据）。");
            }

            if (type == "MoveC")
            {
                if (!waypoint.TryGetProperty("via_xyz_mm", out JsonElement via))
                {
                    report.AddError(ErrorCodeMissingVia, location + ".waypoint.via_xyz_mm",
                        "MoveC 必须提供 via_xyz_mm（M06 ERR-M6-007）。");
                }
                else if (!IsNumberArray(via, 3))
                {
                    report.AddError(ErrorCodeMissingVia, location + ".waypoint.via_xyz_mm",
                        "via_xyz_mm 必须是 3 个数字（M06 ERR-M6-007）。");
                }
            }
        }

        private static bool IsNumberArray(JsonElement element, int expectedLength)
        {
            if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != expectedLength)
            {
                return false;
            }

            foreach (JsonElement item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number)
                {
                    return false;
                }
            }

            return true;
        }

        private static string? ReadString(JsonElement parent, string name)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out JsonElement element))
            {
                return null;
            }

            return element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        }

        private static double? ReadNumber(JsonElement parent, string name)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out JsonElement element))
            {
                return null;
            }

            if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out double value))
            {
                return null;
            }

            return value;
        }
    }
}
