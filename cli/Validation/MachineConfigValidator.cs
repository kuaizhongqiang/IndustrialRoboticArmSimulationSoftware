using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Telemetry.Implementation;

namespace RoboSim.Cli.Validation
{
    /// <summary>
    /// Validates a machine configuration with the engine's own <c>RobotModelLoader</c> (M01 §7.1 V-01..V-12,
    /// M01 §7.2) and maps the resulting <see cref="IRobotModel"/> back to the CLI data structures.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Since issue #75 was decided as option B (algorithms and the model loader sink into <c>RoboSim.Core</c>),
    /// this type no longer re-implements validation: <c>model validate</c> and the engine accept/reject the very
    /// same files with the very same rules and <c>ERR-M1-*</c> codes. <c>cli/Core/RoboSim.Core.csproj</c>
    /// compiles the Unity assembly definition as a plain .NET library, which is only possible because that
    /// asmdef declares <c>noEngineReferences: true</c>.
    /// </para>
    /// <para>
    /// Known behaviour differences against the previous self-built validator are listed in
    /// <c>cli/README.md</c> and reported to the caller: the loader stops at the first error instead of
    /// collecting every finding, requires exactly seven link entries (base + 6), and treats a missing
    /// <c>visual.mesh_root</c> mesh file as an error (ERR-M1-006) rather than a warning.
    /// </para>
    /// </remarks>
    public static class MachineConfigValidator
    {
        /// <summary>Supported configuration schema; mirrors <c>RobotModelLoader</c>.</summary>
        public const string SupportedSchema = "1.0";

        /// <summary>Loads and validates the configuration at <paramref name="path"/>.</summary>
        public static MachineConfigResult Load(string path)
        {
            var result = new MachineConfigResult();
            result.Config.SourcePath = path;
            ValidationReport report = result.Report;

            // V-01: the file must exist and be readable before the loader is asked to parse it.
            if (string.IsNullOrWhiteSpace(path))
            {
                report.AddError(ErrorCodes.M1ConfigInvalid, "path", "配置路径为空。");
                return result;
            }

            if (!File.Exists(path))
            {
                report.AddError(ErrorCodes.M1ConfigInvalid, "path", "机型配置文件不存在：" + path);
                return result;
            }

            var sink = new CollectingLogSink();
            Result<IRobotModel> loaded;
            try
            {
                loaded = new RobotModelLoader(sink).Load(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                report.AddError(ErrorCodes.M1ConfigInvalid, "path", "配置不可读：" + ex.Message);
                return result;
            }

            if (!loaded.IsSuccess)
            {
                // The loader reports the first violated rule; keep its code and message verbatim.
                report.AddError(loaded.ErrorCode, InferLocation(loaded.ErrorCode, loaded.Message), loaded.Message);
                return result;
            }

            IRobotModel model = loaded.Value;
            result.Model = model;
            MapModel(model, result.Config);
            CopyLogEntries(sink, report);
            ReadPresentationFields(path, result.Config, report);

            // Informational: what the CLI deliberately does not check.
            report.AddInfo(ErrorCodes.M1MeshMissing, "visual.prefab",
                "Prefab 与配置的一致性（V-09 第二半 / ERR-M1-007）需要 Unity 资产，CLI 不校验。");

            return result;
        }

        private static void MapModel(IRobotModel model, MachineConfig config)
        {
            config.SchemaVersion = SupportedSchema;
            config.ModelId = model.ModelId;
            config.DisplayName = model.DisplayName;
            config.RatedPayloadKg = model.RatedPayload;
            config.TotalMassKg = model.TotalMass;
            config.BaseMassKg = model.BaseMass;

            foreach (JointDescriptor joint in model.Joints)
            {
                var spec = new JointSpec
                {
                    Index = joint.Index,
                    Name = joint.Name,
                    Axis = ToArray(joint.Axis),
                    OriginXyzM = ToArray(joint.Origin),
                    // URDF rpy is Z-Y-X intrinsic; the loader stored a quaternion, so convert back.
                    OriginRpyDeg = ToRpyDegrees(joint.OriginRotation),
                    MinDeg = joint.MinAngle * CsvFormat.DegreesPerRadian,
                    MaxDeg = joint.MaxAngle * CsvFormat.DegreesPerRadian,
                    MaxVelocityDegPerSec = joint.MaxVelocity * CsvFormat.DegreesPerRadian,
                    MaxAccelerationDegPerSec2 = joint.MaxAcceleration * CsvFormat.DegreesPerRadian,
                    MaxJerkDegPerSec3 = joint.MaxJerk * CsvFormat.DegreesPerRadian,
                    RatedTorqueNm = joint.RatedTorque,
                    IsPeriodic = joint.IsPeriodic,
                };
                config.Joints.Add(spec);
            }

            foreach (LinkInertia link in model.Links)
            {
                Matrix3 inertia = link.Inertia;
                config.Links.Add(new LinkSpec
                {
                    Index = link.Index,
                    Name = link.Name,
                    MassKg = link.Mass,
                    ComM = ToArray(link.CenterOfMass),
                    Ixx = inertia[0, 0],
                    Ixy = inertia[0, 1],
                    Ixz = inertia[0, 2],
                    Iyy = inertia[1, 1],
                    Iyz = inertia[1, 2],
                    Izz = inertia[2, 2],
                });
            }

            config.Flange = new PoseSpec
            {
                XyzM = ToArray(model.Flange.Position),
                RpyDeg = ToRpyDegrees(model.Flange.Rotation),
            };
            config.ToolName = model.Tool.Name;
            config.ToolPayloadMassKg = model.Tool.PayloadMass;
            config.FlangeToTcp = new PoseSpec
            {
                XyzM = ToArray(model.Tool.FlangeToTcp.Position),
                RpyDeg = ToRpyDegrees(model.Tool.FlangeToTcp.Rotation),
            };

            KinematicsProfile profile = model.KinematicsProfile;
            if (profile.IsCalibrated)
            {
                config.CharacteristicLengthM = profile.CharacteristicLengthM;
                config.ManipulabilityWarning = profile.ManipulabilityWarning;
                config.ManipulabilityFault = profile.ManipulabilityFault;
                config.CalibrationSource = profile.CalibrationSource;
            }
        }

        /// <summary>
        /// Reads the few identity/description fields that <see cref="IRobotModel"/> intentionally does not expose
        /// (they never influence a computed value). Validation never depends on them.
        /// </summary>
        private static void ReadPresentationFields(string path, MachineConfig config, ValidationReport report)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                report.AddWarning(ErrorCodes.M1ConfigInvalid, "$",
                    "无法读取展示字段（manufacturer / variant / repeatability_mm）：" + ex.Message);
                return;
            }

            using (document)
            {
                JsonElement root = document.RootElement;
                config.Manufacturer = ReadString(root, "manufacturer");
                config.Variant = ReadString(root, "variant");
                config.RepeatabilityMm = ReadNumber(root, "repeatability_mm");

                if (root.TryGetProperty("visual", out JsonElement visual) && visual.ValueKind == JsonValueKind.Object)
                {
                    config.MeshRoot = ReadString(visual, "mesh_root");
                    config.Material = ReadString(visual, "material");
                }
            }

            if (string.IsNullOrEmpty(config.Manufacturer))
            {
                report.AddWarning(ErrorCodes.M1ConfigInvalid, "manufacturer",
                    "manufacturer 缺失；数据字典标记为必填，引擎加载器容忍。");
            }

            if (string.IsNullOrEmpty(config.Variant))
            {
                report.AddWarning(ErrorCodes.M1ConfigInvalid, "variant",
                    "variant 缺失；数据字典标记为必填，引擎加载器容忍。");
            }
        }

        private static void CopyLogEntries(CollectingLogSink sink, ValidationReport report)
        {
            foreach (LogEntry entry in sink.Entries)
            {
                string location = InferLocation(entry.Code, entry.Message);
                switch (entry.Severity)
                {
                    case LogSeverity.Error:
                    case LogSeverity.Fatal:
                        report.AddError(entry.Code, location, entry.Message);
                        break;
                    case LogSeverity.Warning:
                        report.AddWarning(entry.Code, location, entry.Message);
                        break;
                    default:
                        report.AddInfo(entry.Code, location, entry.Message);
                        break;
                }
            }
        }

        /// <summary>
        /// The loader returns one code plus a message, not a JSON path. Derive a path for output
        /// compatibility with the previous validator (which reported per-field locations).
        /// </summary>
        private static string InferLocation(string code, string message)
        {
            string text = message ?? string.Empty;

            if (string.Equals(code, ErrorCodes.M1MassCheck, StringComparison.Ordinal))
            {
                return "total_mass_kg";
            }

            if (string.Equals(code, ErrorCodes.M1MeshMissing, StringComparison.Ordinal))
            {
                return "visual.mesh_root";
            }

            if (string.Equals(code, ErrorCodes.M1UnsupportedSchema, StringComparison.Ordinal))
            {
                return "schema_version";
            }

            if (text.IndexOf("rated_payload_kg", StringComparison.Ordinal) >= 0)
            {
                return "rated_payload_kg";
            }

            if (text.IndexOf("links.Length", StringComparison.Ordinal) >= 0)
            {
                return "links";
            }

            if (text.IndexOf("joints.Length", StringComparison.Ordinal) >= 0)
            {
                return "joints";
            }

            int jointIndex = IndexOfBracketToken(text, "joints[");
            if (jointIndex >= 0)
            {
                return "joints[" + jointIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            }

            int linkIndex = IndexOfBracketToken(text, "links[");
            if (linkIndex >= 0)
            {
                return "links[" + linkIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
            }

            if (text.IndexOf("flange", StringComparison.Ordinal) >= 0)
            {
                return "flange";
            }

            if (text.IndexOf("kinematics", StringComparison.Ordinal) >= 0)
            {
                return "kinematics";
            }

            if (text.IndexOf("model_id", StringComparison.Ordinal) >= 0
                || text.IndexOf("display_name", StringComparison.Ordinal) >= 0)
            {
                return "model_id";
            }

            return "$";
        }

        /// <summary>Parses the integer in <c>token[id]</c>; -1 when the token is absent.</summary>
        private static int IndexOfBracketToken(string text, string token)
        {
            int start = text.IndexOf(token, StringComparison.Ordinal);
            if (start < 0)
            {
                return -1;
            }

            int digitsStart = start + token.Length;
            int digitsEnd = text.IndexOf(']', digitsStart);
            if (digitsEnd <= digitsStart)
            {
                return -1;
            }

            string digits = text.Substring(digitsStart, digitsEnd - digitsStart);
            return int.TryParse(digits, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : -1;
        }

        private static double[] ToArray(Double3 value) => new[] { value.X, value.Y, value.Z };

        /// <summary>
        /// RPY in degrees for display. -0 is normalised to 0 so console/CSV output never shows "-0".
        /// </summary>
        private static double[] ToRpyDegrees(QuaternionD rotation)
        {
            Double3 rpy = CsvFormat.RotationToRpyDegrees(rotation);
            return new[]
            {
                NormalizeZero(rpy.X),
                NormalizeZero(rpy.Y),
                NormalizeZero(rpy.Z),
            };
        }

        private static double NormalizeZero(double value) => value == 0d ? 0d : value;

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

            return element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out double value) ? value : null;
        }

        /// <summary>Captures the loader's log entries so they become validation findings.</summary>
        private sealed class CollectingLogSink : ILogSink
        {
            private readonly List<LogEntry> _entries = new List<LogEntry>();

            public IReadOnlyList<LogEntry> Entries => _entries;

            public void Log(LogSeverity severity, string code, string message) =>
                _entries.Add(new LogEntry(severity, code, message));
        }

        private readonly struct LogEntry
        {
            public LogEntry(LogSeverity severity, string code, string message)
            {
                Severity = severity;
                Code = code;
                Message = message;
            }

            public LogSeverity Severity { get; }
            public string Code { get; }
            public string Message { get; }
        }
    }
}
