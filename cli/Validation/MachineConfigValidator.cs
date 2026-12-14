using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace RoboSim.Cli.Validation
{
    /// <summary>
    /// Validates a machine configuration against M01 §7.1 (V-01..V-12) and the data dictionary §9 (DV-xx),
    /// using the same rule ids and ERR codes as the engine loader so results stay comparable.
    /// </summary>
    /// <remarks>
    /// The CLI cannot reference <c>RoboSim.Robot</c> (it pulls in <c>RoboSim.World.Abstractions</c> and therefore
    /// <c>UnityEngine.Collider</c>), so this is a re-implementation over System.Text.Json rather than a reuse of
    /// <c>RobotModelLoader</c>. Divergences are documented in cli/README.md and tracked by issue #75.
    /// </remarks>
    public static class MachineConfigValidator
    {
        /// <summary>Supported configuration schema; mirrors <c>RobotModelLoader.SupportedSchema</c>.</summary>
        public const string SupportedSchema = "1.0";

        private const double MassToleranceRatio = 0.05;
        private const double AxisUnitTolerance = 1e-6;
        private const int ExpectedJointCount = 6;

        /// <summary>Loads and validates the configuration at <paramref name="path"/>.</summary>
        public static MachineConfigResult Load(string path)
        {
            var result = new MachineConfigResult();
            result.Config.SourcePath = path;

            // V-01: file exists and is readable.
            if (string.IsNullOrWhiteSpace(path))
            {
                result.Report.AddError(ErrorCodeConfigInvalid, "path", "配置路径为空。");
                return result;
            }

            if (!File.Exists(path))
            {
                result.Report.AddError(ErrorCodeConfigInvalid, "path", "机型配置文件不存在：" + path);
                return result;
            }

            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Report.AddError(ErrorCodeConfigInvalid, "path", "配置不可读：" + ex.Message);
                return result;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json, new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Skip,
                });
            }
            catch (JsonException ex)
            {
                result.Report.AddError(ErrorCodeConfigInvalid, "path", "JSON 解析失败：" + ex.Message);
                return result;
            }

            using (document)
            {
                Validate(document.RootElement, result);
            }

            return result;
        }

        // Error codes copied from RoboSim.Core.Diagnostics.ErrorCodes (the CLI must not reference the assembly).
        private const string ErrorCodeConfigInvalid = "ERR-M1-001";
        private const string ErrorCodeUnsupportedSchema = "ERR-M1-002";
        private const string ErrorCodeJointCount = "ERR-M1-003";
        private const string ErrorCodeInvalidJointLimit = "ERR-M1-004";
        private const string ErrorCodeInvalidInertia = "ERR-M1-005";
        private const string ErrorCodeMeshMissing = "ERR-M1-006";
        private const string ErrorCodeMassCheck = "ERR-M1-008";

        private static void Validate(JsonElement root, MachineConfigResult result)
        {
            ValidationReport report = result.Report;
            MachineConfig config = result.Config;

            if (root.ValueKind != JsonValueKind.Object)
            {
                report.AddError(ErrorCodeConfigInvalid, "$", "配置根节点必须是 JSON 对象。");
                return;
            }

            // V-02 / DV-12: schema version.
            config.SchemaVersion = ReadString(root, "schema_version");
            if (!string.Equals(config.SchemaVersion, SupportedSchema, StringComparison.Ordinal))
            {
                report.AddError(ErrorCodeUnsupportedSchema, "schema_version",
                    "不支持的 schema_version '" + (config.SchemaVersion ?? "<missing>")
                    + "'，应为 '" + SupportedSchema + "'。");
                return;
            }

            // Required identity fields (data dictionary §2.1).
            config.ModelId = ReadString(root, "model_id");
            config.DisplayName = ReadString(root, "display_name");
            config.Manufacturer = ReadString(root, "manufacturer");
            config.Variant = ReadString(root, "variant");

            if (string.IsNullOrEmpty(config.ModelId))
            {
                report.AddError(ErrorCodeConfigInvalid, "model_id", "model_id 必填且非空。");
            }
            else if (!IsModelIdLegal(config.ModelId))
            {
                report.AddError(ErrorCodeConfigInvalid, "model_id",
                    "model_id 只允许 A-Z a-z 0-9 与下划线，实际为 '" + config.ModelId + "'。");
            }

            if (string.IsNullOrEmpty(config.DisplayName))
            {
                report.AddError(ErrorCodeConfigInvalid, "display_name", "display_name 必填且非空。");
            }

            if (string.IsNullOrEmpty(config.Manufacturer))
            {
                report.AddWarning(ErrorCodeConfigInvalid, "manufacturer",
                    "manufacturer 缺失；引擎加载器容忍该情况，数据字典标记为必填。");
            }

            if (string.IsNullOrEmpty(config.Variant))
            {
                report.AddWarning(ErrorCodeConfigInvalid, "variant",
                    "variant 缺失；引擎加载器容忍该情况，数据字典标记为必填。");
            }

            // V-11 / DV-11: rated payload.
            config.RatedPayloadKg = ReadNumber(root, "rated_payload_kg");
            if (!config.RatedPayloadKg.HasValue)
            {
                report.AddError(ErrorCodeInvalidInertia, "rated_payload_kg", "rated_payload_kg 必填。");
            }
            else if (!IsFinitePositive(config.RatedPayloadKg.Value))
            {
                report.AddError(ErrorCodeInvalidInertia, "rated_payload_kg",
                    "rated_payload_kg 必须为有限正数，实际为 " + Format(config.RatedPayloadKg.Value) + "。");
            }

            config.TotalMassKg = ReadNumber(root, "total_mass_kg");
            config.BaseMassKg = ReadNumber(root, "base_mass_kg");
            config.RepeatabilityMm = ReadNumber(root, "repeatability_mm");

            if (config.TotalMassKg.HasValue && !(config.TotalMassKg.Value > 0d))
            {
                report.AddError(ErrorCodeInvalidInertia, "total_mass_kg",
                    "total_mass_kg 必须 > 0，实际为 " + Format(config.TotalMassKg.Value) + "。");
            }

            ReadJoints(root, config, report);
            ReadLinks(root, config, report);
            ReadFlangeAndTool(root, config, report);
            ReadKinematics(root, config, report);
            ReadVisual(root, config, report, result.Config.SourcePath);

            // V-10 / DV-08: mass check, warning only.
            CheckTotalMass(config, report);

            // Informational: what the CLI deliberately does not check.
            report.AddInfo(ErrorCodeMeshMissing, "visual.prefab",
                "Prefab 与配置的一致性（V-09 第二半 / ERR-M1-007）需要 Unity 资产，CLI 不校验。");
        }

        private static void ReadJoints(JsonElement root, MachineConfig config, ValidationReport report)
        {
            if (!root.TryGetProperty("joints", out JsonElement joints) || joints.ValueKind != JsonValueKind.Array)
            {
                report.AddError(ErrorCodeJointCount, "joints", "joints 必填且必须是数组（V-03）。");
                return;
            }

            int count = joints.GetArrayLength();
            if (count != ExpectedJointCount)
            {
                report.AddError(ErrorCodeJointCount, "joints",
                    "joints 长度必须为 " + ExpectedJointCount.ToString(CultureInfo.InvariantCulture)
                    + "（V-03），实际为 " + count.ToString(CultureInfo.InvariantCulture) + "。");
                return;
            }

            int index = 0;
            foreach (JsonElement joint in joints.EnumerateArray())
            {
                string location = "joints[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                if (joint.ValueKind != JsonValueKind.Object)
                {
                    report.AddError(ErrorCodeJointCount, location, "关节条目必须是 JSON 对象。");
                    index++;
                    continue;
                }

                var spec = new JointSpec { Index = ReadInt(joint, "index", -1) };
                spec.Name = ReadString(joint, "name") ?? ("J" + (index + 1).ToString(CultureInfo.InvariantCulture));

                // V-04: index must match the array position.
                if (spec.Index != index)
                {
                    report.AddError(ErrorCodeJointCount, location + ".index",
                        "index=" + spec.Index.ToString(CultureInfo.InvariantCulture)
                        + " 与数组下标 " + index.ToString(CultureInfo.InvariantCulture) + " 不一致（V-04）。");
                }

                string type = ReadString(joint, "type") ?? "revolute";
                if (!string.Equals(type, "revolute", StringComparison.Ordinal))
                {
                    report.AddWarning(ErrorCodeInvalidJointLimit, location + ".type",
                        "本期仅支持 revolute，实际为 '" + type + "'。");
                }

                // V-12: axis must be a unit vector; a zero vector is an error.
                if (!ReadVector3(joint, "axis", null, out double[] axis))
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location + ".axis",
                        "axis 必须是 3 个数字（V-12）。");
                }
                else
                {
                    double length = Math.Sqrt((axis[0] * axis[0]) + (axis[1] * axis[1]) + (axis[2] * axis[2]));
                    if (length <= 0d)
                    {
                        report.AddError(ErrorCodeInvalidJointLimit, location + ".axis",
                            "axis 为零向量（V-12）。");
                    }
                    else if (Math.Abs(length - 1d) > AxisUnitTolerance)
                    {
                        report.AddWarning(ErrorCodeInvalidJointLimit, location + ".axis",
                            "axis 模长 " + Format(length) + " != 1，引擎将自动归一化（V-12 / DV-09）。");
                    }

                    spec.Axis = axis;
                }

                // Origin: data dictionary names carry unit suffixes, generated files do not.
                if (ReadVector3(joint, "origin_xyz_m", "origin_xyz", out double[] origin))
                {
                    spec.OriginXyzM = origin;
                }
                else
                {
                    report.AddWarning(ErrorCodeConfigInvalid, location + ".origin",
                        "缺少 origin_xyz_m / origin_xyz，按 0,0,0 处理。");
                }

                if (ReadVector3(joint, "origin_rpy_deg", "origin_rpy", out double[] rpy))
                {
                    spec.OriginRpyDeg = rpy;
                }
                else
                {
                    report.AddWarning(ErrorCodeConfigInvalid, location + ".origin_rpy",
                        "缺少 origin_rpy_deg / origin_rpy，按 0,0,0 处理。");
                }

                // V-05: min < max.
                double? minDeg = ReadNumber(joint, "min_deg");
                double? maxDeg = ReadNumber(joint, "max_deg");
                if (!minDeg.HasValue || !maxDeg.HasValue)
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location,
                        "min_deg / max_deg 必填（V-05）。");
                }
                else if (!IsFinite(minDeg.Value) || !IsFinite(maxDeg.Value))
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location, "限位必须是有限数值（DV-11）。");
                }
                else if (!(minDeg.Value < maxDeg.Value))
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location + ".min_deg",
                        "min_deg >= max_deg（" + Format(minDeg.Value) + " >= " + Format(maxDeg.Value) + "，V-05）。");
                }
                else
                {
                    spec.MinDeg = minDeg.Value;
                    spec.MaxDeg = maxDeg.Value;
                }

                // V-06: velocity / acceleration / jerk strictly positive.
                double? velocity = ReadNumber(joint, "max_velocity_deg_s");
                if (!velocity.HasValue || !(velocity.Value > 0d))
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location + ".max_velocity_deg_s",
                        "max_velocity_deg_s 必填且 > 0（V-06）。");
                }
                else
                {
                    spec.MaxVelocityDegPerSec = velocity.Value;
                }

                double? acceleration = ReadNumber(joint, "max_acceleration_deg_s2");
                if (!acceleration.HasValue || !(acceleration.Value > 0d))
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location + ".max_acceleration_deg_s2",
                        "max_acceleration_deg_s2 必填且 > 0（V-06）；缺失不得静默取默认值（M01 §7.2）。");
                }
                else
                {
                    spec.MaxAccelerationDegPerSec2 = acceleration.Value;
                }

                double? jerk = ReadNumber(joint, "max_jerk_deg_s3");
                if (jerk.HasValue && !(jerk.Value > 0d))
                {
                    report.AddError(ErrorCodeInvalidJointLimit, location + ".max_jerk_deg_s3",
                        "max_jerk_deg_s3 提供时必须 > 0（V-06）。");
                }
                else if (jerk.HasValue)
                {
                    spec.MaxJerkDegPerSec3 = jerk.Value;
                }
                else if (acceleration.HasValue && acceleration.Value > 0d)
                {
                    spec.MaxJerkDegPerSec3 = acceleration.Value * 10d;
                    report.AddWarning(ErrorCodeInvalidJointLimit, location + ".max_jerk_deg_s3",
                        "max_jerk_deg_s3 缺失，按 10 x a_max = "
                        + Format(spec.MaxJerkDegPerSec3) + " deg/s^3 估算。");
                }

                spec.RatedTorqueNm = ReadNumber(joint, "rated_torque_nm");
                if (joint.TryGetProperty("is_periodic", out JsonElement periodic)
                    && (periodic.ValueKind == JsonValueKind.True || periodic.ValueKind == JsonValueKind.False))
                {
                    spec.IsPeriodic = periodic.GetBoolean();
                }

                config.Joints.Add(spec);
                index++;
            }
        }

        private static void ReadLinks(JsonElement root, MachineConfig config, ValidationReport report)
        {
            if (!root.TryGetProperty("links", out JsonElement links) || links.ValueKind != JsonValueKind.Array)
            {
                report.AddError(ErrorCodeInvalidInertia, "links", "links 必填且必须是数组（V-07）。");
                return;
            }

            int count = links.GetArrayLength();
            if (count == 6)
            {
                report.AddWarning(ErrorCodeInvalidInertia, "links",
                    "links 长度为 6（数据字典 V-07 口径，未含静态基座）；引擎加载器要求 7 条"
                    + "（base + 6），会在整机加载时报 ERR-M1-005。");
            }
            else if (count != 7)
            {
                report.AddError(ErrorCodeInvalidInertia, "links",
                    "links 长度必须为 7（base + 6 连杆，引擎口径）或 6（数据字典 V-07），实际为 "
                    + count.ToString(CultureInfo.InvariantCulture) + "。");
                return;
            }

            int index = 0;
            foreach (JsonElement link in links.EnumerateArray())
            {
                string location = "links[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                if (link.ValueKind != JsonValueKind.Object)
                {
                    report.AddError(ErrorCodeInvalidInertia, location, "连杆条目必须是 JSON 对象。");
                    index++;
                    continue;
                }

                var spec = new LinkSpec
                {
                    Index = ReadInt(link, "index", -1),
                    Name = ReadString(link, "name") ?? ("link" + index.ToString(CultureInfo.InvariantCulture)),
                };

                if (spec.Index != index)
                {
                    report.AddError(ErrorCodeInvalidInertia, location + ".index",
                        "index=" + spec.Index.ToString(CultureInfo.InvariantCulture)
                        + " 与数组下标 " + index.ToString(CultureInfo.InvariantCulture) + " 不一致（V-04 同口径）。");
                }

                double? mass = ReadNumber(link, "mass_kg");
                if (!mass.HasValue || !(mass.Value > 0d))
                {
                    report.AddError(ErrorCodeInvalidInertia, location + ".mass_kg",
                        "mass_kg 必填且 > 0（V-07）；缺失惯性参数不得静默取默认值。");
                }
                else
                {
                    spec.MassKg = mass.Value;
                }

                if (ReadVector3(link, "com_m", null, out double[] com))
                {
                    spec.ComM = com;
                }
                else
                {
                    report.AddWarning(ErrorCodeInvalidInertia, location + ".com_m",
                        "com_m 缺失或不是 3 个数字，按 0,0,0 处理。");
                }

                if (!link.TryGetProperty("inertia_kgm2", out JsonElement inertia)
                    || inertia.ValueKind != JsonValueKind.Object)
                {
                    report.AddError(ErrorCodeInvalidInertia, location + ".inertia_kgm2",
                        "inertia_kgm2 必填（V-08 / DV-07）。");
                    index++;
                    continue;
                }

                spec.Ixx = ReadNumber(inertia, "ixx") ?? 0d;
                spec.Ixy = ReadNumber(inertia, "ixy") ?? 0d;
                spec.Ixz = ReadNumber(inertia, "ixz") ?? 0d;
                spec.Iyy = ReadNumber(inertia, "iyy") ?? 0d;
                spec.Iyz = ReadNumber(inertia, "iyz") ?? 0d;
                spec.Izz = ReadNumber(inertia, "izz") ?? 0d;

                if (!(spec.Ixx > 0d) || !(spec.Iyy > 0d) || !(spec.Izz > 0d))
                {
                    report.AddError(ErrorCodeInvalidInertia, location + ".inertia_kgm2",
                        "惯性张量对角项必须 > 0（V-08）。");
                }
                else if (!(spec.Determinant > 0d))
                {
                    report.AddError(ErrorCodeInvalidInertia, location + ".inertia_kgm2",
                        "惯性张量非正定（det=" + spec.Determinant.ToString("E3", CultureInfo.InvariantCulture)
                        + "，V-08 / DV-07），加载期拒绝且运行期不钳位。");
                }
                else if (!TriangleInequalityHolds(spec))
                {
                    report.AddWarning(ErrorCodeInvalidInertia, location + ".inertia_kgm2",
                        "惯性张量违反三角不等式（Ixx+Iyy >= Izz 等，DV-06），仅告警。");
                }

                config.Links.Add(spec);
                index++;
            }
        }

        private static void ReadFlangeAndTool(JsonElement root, MachineConfig config, ValidationReport report)
        {
            if (root.TryGetProperty("flange", out JsonElement flange) && flange.ValueKind == JsonValueKind.Object)
            {
                var pose = new PoseSpec();
                if (ReadVector3(flange, "origin_xyz_m", "origin_xyz", out double[] xyz))
                {
                    pose.XyzM = xyz;
                }

                if (ReadVector3(flange, "origin_rpy_deg", "origin_rpy", out double[] rpy))
                {
                    pose.RpyDeg = rpy;
                }

                config.Flange = pose;
            }
            else
            {
                report.AddWarning(ErrorCodeConfigInvalid, "flange",
                    "flange 块缺失，引擎按单位变换处理；若 URDF 含 link_6-tool0 固定旋转，FK 朝向会差 90°。");
            }

            if (!root.TryGetProperty("tool", out JsonElement tool) || tool.ValueKind != JsonValueKind.Object)
            {
                report.AddError(ErrorCodeConfigInvalid, "tool", "tool 块必填（数据字典 §2.5）。");
                return;
            }

            config.ToolName = ReadString(tool, "name");
            if (string.IsNullOrEmpty(config.ToolName))
            {
                report.AddWarning(ErrorCodeConfigInvalid, "tool.name", "tool.name 缺失，引擎回退为 'Flange'。");
            }

            var tcp = new PoseSpec();
            if (ReadVector3(tool, "flange_to_tcp_xyz_m", "flange_to_tcp_xyz", out double[] tcpXyz))
            {
                tcp.XyzM = tcpXyz;
            }
            else
            {
                report.AddWarning(ErrorCodeConfigInvalid, "tool.flange_to_tcp_xyz",
                    "flange_to_tcp_xyz_m / flange_to_tcp_xyz 缺失，按 0,0,0 处理。");
            }

            if (ReadVector3(tool, "flange_to_tcp_rpy_deg", "flange_to_tcp_rpy", out double[] tcpRpy))
            {
                tcp.RpyDeg = tcpRpy;
            }
            else
            {
                report.AddWarning(ErrorCodeConfigInvalid, "tool.flange_to_tcp_rpy",
                    "flange_to_tcp_rpy_deg / flange_to_tcp_rpy 缺失，按 0,0,0 处理。");
            }

            config.FlangeToTcp = tcp;

            config.ToolPayloadMassKg = ReadNumber(tool, "payload_mass_kg");
            if (config.ToolPayloadMassKg.HasValue && config.ToolPayloadMassKg.Value < 0d)
            {
                report.AddError(ErrorCodeInvalidInertia, "tool.payload_mass_kg",
                    "payload_mass_kg 不得为负（M04 ERR-M4-002 同口径）。");
            }

            if (config.ToolPayloadMassKg.HasValue && config.RatedPayloadKg.HasValue
                && config.ToolPayloadMassKg.Value > config.RatedPayloadKg.Value)
            {
                report.AddWarning(ErrorCodeInvalidInertia, "tool.payload_mass_kg",
                    "负载 " + Format(config.ToolPayloadMassKg.Value) + " kg 超过额定负载 "
                    + Format(config.RatedPayloadKg.Value) + " kg（M04 告警级）。");
            }
        }

        private static void ReadKinematics(JsonElement root, MachineConfig config, ValidationReport report)
        {
            if (!root.TryGetProperty("kinematics", out JsonElement kinematics)
                || kinematics.ValueKind != JsonValueKind.Object)
            {
                report.AddInfo(ErrorCodeConfigInvalid, "kinematics",
                    "未提供 kinematics 标定块，M2 不启用可操作度阈值（有意的缺省）。");
                return;
            }

            config.CharacteristicLengthM = ReadNumber(kinematics, "characteristic_length_m");
            config.ManipulabilityWarning = ReadNumber(kinematics, "manipulability_warning");
            config.ManipulabilityFault = ReadNumber(kinematics, "manipulability_fault");
            config.CalibrationSource = ReadString(kinematics, "calibration_source");

            bool consistent = config.CharacteristicLengthM.HasValue && config.CharacteristicLengthM.Value > 0d
                              && config.ManipulabilityWarning.HasValue && config.ManipulabilityWarning.Value > 0d
                              && config.ManipulabilityFault.HasValue && config.ManipulabilityFault.Value > 0d
                              && config.ManipulabilityWarning.Value > config.ManipulabilityFault.Value;

            if (!consistent)
            {
                report.AddWarning(ErrorCodeConfigInvalid, "kinematics",
                    "kinematics 块不完整或不自洽（需 L_c>0、warning>0、fault>0、warning>fault），"
                    + "引擎将停用可操作度阈值。");
            }

            if (string.IsNullOrEmpty(config.CalibrationSource))
            {
                report.AddWarning(ErrorCodeConfigInvalid, "kinematics.calibration_source",
                    "calibration_source 缺失，标定结果不可追溯。");
            }
        }

        private static void ReadVisual(JsonElement root, MachineConfig config, ValidationReport report, string configPath)
        {
            if (!root.TryGetProperty("visual", out JsonElement visual) || visual.ValueKind != JsonValueKind.Object)
            {
                report.AddWarning(ErrorCodeConfigInvalid, "visual",
                    "visual 块缺失，无法定位网格目录（不影响运动学与动力学）。");
                return;
            }

            config.MeshRoot = ReadString(visual, "mesh_root");
            config.Material = ReadString(visual, "material");

            if (string.IsNullOrEmpty(config.MeshRoot))
            {
                report.AddWarning(ErrorCodeConfigInvalid, "visual.mesh_root",
                    "visual.mesh_root 缺失，引擎回退为 Meshes/。");
                return;
            }

            // V-09 first half: the mesh directory must exist next to the configuration file.
            string directory = Path.GetDirectoryName(configPath) ?? string.Empty;
            string meshDirectory = Path.Combine(directory, config.MeshRoot.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(meshDirectory))
            {
                report.AddWarning(ErrorCodeMeshMissing, "visual.mesh_root",
                    "网格目录不存在：" + meshDirectory + "（V-09，引擎在 Unity 侧报 ERR-M1-006）。");
            }
        }

        private static void CheckTotalMass(MachineConfig config, ValidationReport report)
        {
            if (!config.TotalMassKg.HasValue || config.TotalMassKg.Value <= 0d)
            {
                report.AddWarning(ErrorCodeMassCheck, "total_mass_kg",
                    "未提供 total_mass_kg，质量校核跳过（V-10 / DV-08，仅告警）。");
                return;
            }

            double sum = config.SumLinkMassKg;
            double baseMass = config.LinksIncludeBase ? 0d : config.BaseMassKg ?? 0d;
            double deviation = Math.Abs(sum + baseMass - config.TotalMassKg.Value) / config.TotalMassKg.Value;
            if (deviation > MassToleranceRatio)
            {
                report.AddWarning(ErrorCodeMassCheck, "total_mass_kg",
                    "连杆质量和 " + Format(sum + baseMass) + " kg 与整机 " + Format(config.TotalMassKg.Value)
                    + " kg 偏差 " + (deviation * 100d).ToString("F2", CultureInfo.InvariantCulture)
                    + "% 超过 5%（V-10 / DV-08）。");
            }
        }

        private static bool TriangleInequalityHolds(LinkSpec link) =>
            link.Ixx + link.Iyy >= link.Izz
            && link.Iyy + link.Izz >= link.Ixx
            && link.Ixx + link.Izz >= link.Iyy;

        private static bool IsModelIdLegal(string value)
        {
            foreach (char c in value)
            {
                bool legal = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
                if (!legal)
                {
                    return false;
                }
            }

            return value.Length > 0;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsFinitePositive(double value) => IsFinite(value) && value > 0d;

        private static string Format(double value) => value.ToString("G6", CultureInfo.InvariantCulture);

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

        private static int ReadInt(JsonElement parent, string name, int fallback)
        {
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out JsonElement element))
            {
                return fallback;
            }

            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out int value))
            {
                return fallback;
            }

            return value;
        }

        private static bool ReadVector3(JsonElement parent, string primaryKey, string? fallbackKey, out double[] values)
        {
            values = Array.Empty<double>();
            if (parent.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            JsonElement element = default;
            bool found = parent.TryGetProperty(primaryKey, out element);
            if (!found && fallbackKey != null)
            {
                found = parent.TryGetProperty(fallbackKey, out element);
            }

            if (!found || element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != 3)
            {
                return false;
            }

            var triple = new double[3];
            int index = 0;
            foreach (JsonElement item in element.EnumerateArray())
            {
                if (index >= 3 || item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out double value))
                {
                    return false;
                }

                triple[index++] = value;
            }

            values = triple;
            return true;
        }
    }
}
