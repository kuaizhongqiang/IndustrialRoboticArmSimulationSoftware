using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using RoboSim.Cli.Infrastructure;
using RoboSim.Cli.Validation;

namespace RoboSim.Cli.Commands
{
    /// <summary>Implements <c>model validate</c> and <c>model inspect</c> (M12 §2).</summary>
    public static class ModelCommand
    {
        /// <summary>Runs the model subcommand.</summary>
        public static int Run(IReadOnlyList<string> positionals, CliArgs args, CliOutput output)
        {
            if (positionals.Count < 2)
            {
                output.Error("ERR-M12-020", "model 需要子命令：validate <path> | inspect <path>。");
                return CliExitCode.Argument;
            }

            string subcommand = positionals[1];
            if (!string.Equals(subcommand, "validate", StringComparison.Ordinal)
                && !string.Equals(subcommand, "inspect", StringComparison.Ordinal))
            {
                output.Error("ERR-M12-020", "未知子命令 'model " + subcommand + "'；允许 validate / inspect。");
                return CliExitCode.Argument;
            }

            if (positionals.Count < 3)
            {
                output.Error("ERR-M12-021", "model " + subcommand + " 需要机型配置路径。");
                return CliExitCode.Argument;
            }

            string path = ResolveConfigPath(positionals[2]);
            MachineConfigResult result = MachineConfigValidator.Load(path);

            if (string.Equals(subcommand, "inspect", StringComparison.Ordinal))
            {
                return Inspect(path, result, output);
            }

            return Validate(path, result, output);
        }

        private static string ResolveConfigPath(string path)
        {
            if (File.Exists(path))
            {
                return path;
            }

            string? root = RepoLayout.FindRoot();
            if (root != null)
            {
                string candidate = RepoLayout.Resolve(root, path);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return path;
        }

        private static int Validate(string path, MachineConfigResult result, CliOutput output)
        {
            if (output.NdJson)
            {
                output.Event("model.validate",
                    ("ok", CliOutput.Val(result.Ok)),
                    ("path", CliOutput.Val(path)),
                    ("modelId", CliOutput.Val(result.Config.ModelId)),
                    ("schemaVersion", CliOutput.Val(result.Config.SchemaVersion)),
                    ("jointCount", CliOutput.Val(result.Config.Joints.Count)),
                    ("linkCount", CliOutput.Val(result.Config.Links.Count)),
                    ("errorCount", CliOutput.Val(result.Report.Count(FindingSeverity.Error))),
                    ("warningCount", CliOutput.Val(result.Report.Count(FindingSeverity.Warning))),
                    ("findings", result.Report.ToJson()));
            }
            else
            {
                output.Human("机型配置  " + path);
                if (result.Config.ModelId != null)
                {
                    output.Human("  model_id   " + result.Config.ModelId
                                 + (result.Config.DisplayName == null ? string.Empty : "  (" + result.Config.DisplayName + ")"));
                }

                PrintFindings(result, output);

                output.Section("结论");
                if (result.Ok)
                {
                    output.Human("  合法：" + result.Config.Joints.Count.ToString(CultureInfo.InvariantCulture) + " 关节 / "
                                 + result.Config.Links.Count.ToString(CultureInfo.InvariantCulture) + " 连杆，"
                                 + result.Report.Count(FindingSeverity.Warning).ToString(CultureInfo.InvariantCulture)
                                 + " 条告警。");
                }
                else
                {
                    output.Human("  非法：" + result.Report.Count(FindingSeverity.Error).ToString(CultureInfo.InvariantCulture)
                                 + " 个错误，" + result.Report.Count(FindingSeverity.Warning).ToString(CultureInfo.InvariantCulture)
                                 + " 条告警。");
                }
            }

            foreach (ValidationFinding finding in result.Report.Findings)
            {
                switch (finding.Severity)
                {
                    case FindingSeverity.Error:
                        output.Error(finding.Code, finding.Location + " — " + finding.Message);
                        break;
                    case FindingSeverity.Warning:
                        output.Warn(finding.Code, finding.Location + " — " + finding.Message);
                        break;
                }
            }

            return result.Ok ? CliExitCode.Success : CliExitCode.Validation;
        }

        private static int Inspect(string path, MachineConfigResult result, CliOutput output)
        {
            MachineConfig config = result.Config;

            if (output.NdJson)
            {
                output.Event("model.inspect",
                    ("ok", CliOutput.Val(result.Ok)),
                    ("path", CliOutput.Val(path)),
                    ("modelId", CliOutput.Val(config.ModelId)),
                    ("displayName", CliOutput.Val(config.DisplayName)),
                    ("manufacturer", CliOutput.Val(config.Manufacturer)),
                    ("variant", CliOutput.Val(config.Variant)),
                    ("ratedPayloadKg", CliOutput.Val(config.RatedPayloadKg)),
                    ("totalMassKg", CliOutput.Val(config.TotalMassKg)),
                    ("repeatabilityMm", CliOutput.Val(config.RepeatabilityMm)),
                    ("joints", JointsJson(config)),
                    ("links", LinksJson(config)),
                    ("tool", ToolJson(config)),
                    ("kinematics", KinematicsJson(config)),
                    ("findings", result.Report.ToJson()));
            }
            else
            {
                output.Human("机型配置  " + path);
                output.Human("  model_id     " + (config.ModelId ?? "<missing>"));
                output.Human("  display_name " + (config.DisplayName ?? "<missing>"));
                output.Human("  厂商 / 变体  " + (config.Manufacturer ?? "-") + " / " + (config.Variant ?? "-"));
                output.Human("  额定负载     " + Num(config.RatedPayloadKg) + " kg");
                output.Human("  整机质量     " + Num(config.TotalMassKg) + " kg（连杆合计 "
                             + config.SumLinkMassKg.ToString("F5", CultureInfo.InvariantCulture) + " kg）");
                output.Human("  重复定位     " + Num(config.RepeatabilityMm) + " mm");

                output.Section("关节（角度 deg，长度 m）");
                output.Header("  idx name  axis                            origin xyz                          min        max        vmax       amax");
                foreach (JointSpec joint in config.Joints)
                {
                    output.Human("  " + joint.Index.ToString(CultureInfo.InvariantCulture).PadRight(4)
                                 + joint.Name.PadRight(6)
                                 + Vec(joint.Axis).PadRight(32)
                                 + Vec(joint.OriginXyzM).PadRight(36)
                                 + Num(joint.MinDeg, 2).PadLeft(10)
                                 + Num(joint.MaxDeg, 2).PadLeft(11)
                                 + Num(joint.MaxVelocityDegPerSec, 2).PadLeft(11)
                                 + Num(joint.MaxAccelerationDegPerSec2, 2).PadLeft(11));
                }

                output.Section("连杆（质量 kg，质心 m，惯量 kg·m²）");
                output.Header("  idx  name     mass       com xyz                    Ixx        Iyy        Izz");
                foreach (LinkSpec link in config.Links)
                {
                    output.Human("  " + link.Index.ToString(CultureInfo.InvariantCulture).PadRight(4)
                                 + link.Name.PadRight(9)
                                 + link.MassKg.ToString("F5", CultureInfo.InvariantCulture).PadLeft(9)
                                 + "  " + Vec(link.ComM).PadRight(27)
                                 + link.Ixx.ToString("G5", CultureInfo.InvariantCulture).PadLeft(10)
                                 + link.Iyy.ToString("G5", CultureInfo.InvariantCulture).PadLeft(11)
                                 + link.Izz.ToString("G5", CultureInfo.InvariantCulture).PadLeft(11));
                }

                output.Section("工具与法兰");
                output.Human("  tool           " + (config.ToolName ?? "-"));
                output.Human("  flange→TCP xyz " + Vec(config.FlangeToTcp?.XyzM) + " m");
                output.Human("  flange→TCP rpy " + Vec(config.FlangeToTcp?.RpyDeg) + " deg");
                output.Human("  负载质量       " + Num(config.ToolPayloadMassKg) + " kg");
                output.Human("  J6→flange xyz  " + Vec(config.Flange?.XyzM) + " m");
                output.Human("  J6→flange rpy  " + Vec(config.Flange?.RpyDeg) + " deg");

                output.Section("可操作度标定");
                if (config.ManipulabilityWarning.HasValue && config.ManipulabilityFault.HasValue)
                {
                    output.Human("  L_c            " + Num(config.CharacteristicLengthM) + " m");
                    output.Human("  warning / fault " + Num(config.ManipulabilityWarning) + " / "
                                 + Num(config.ManipulabilityFault));
                    output.Human("  来源           " + (config.CalibrationSource ?? "-"));
                }
                else
                {
                    output.Human("  未标定（不启用 w 阈值）");
                }

                PrintFindings(result, output);
            }

            foreach (ValidationFinding finding in result.Report.Findings)
            {
                if (finding.Severity == FindingSeverity.Error)
                {
                    output.Error(finding.Code, finding.Location + " — " + finding.Message);
                }
            }

            return result.Ok ? CliExitCode.Success : CliExitCode.Validation;
        }

        private static void PrintFindings(MachineConfigResult result, CliOutput output)
        {
            int warnings = result.Report.Count(FindingSeverity.Warning);
            if (warnings == 0)
            {
                return;
            }

            output.Section("告警");
            foreach (ValidationFinding finding in result.Report.Findings)
            {
                if (finding.Severity == FindingSeverity.Warning)
                {
                    output.Human("  [" + finding.Code + "] " + finding.Location + " — " + finding.Message);
                }
            }
        }

        private static JsonArray JointsJson(MachineConfig config)
        {
            var array = new JsonArray();
            foreach (JointSpec joint in config.Joints)
            {
                array.Add(new JsonObject
                {
                    ["index"] = joint.Index,
                    ["name"] = joint.Name,
                    ["axis"] = VecJson(joint.Axis),
                    ["originXyzM"] = VecJson(joint.OriginXyzM),
                    ["originRpyDeg"] = VecJson(joint.OriginRpyDeg),
                    ["minDeg"] = joint.MinDeg,
                    ["maxDeg"] = joint.MaxDeg,
                    ["maxVelocityDegPerSec"] = joint.MaxVelocityDegPerSec,
                    ["maxAccelerationDegPerSec2"] = joint.MaxAccelerationDegPerSec2,
                    ["maxJerkDegPerSec3"] = joint.MaxJerkDegPerSec3,
                    ["ratedTorqueNm"] = CliOutput.Val(joint.RatedTorqueNm),
                });
            }

            return array;
        }

        private static JsonArray LinksJson(MachineConfig config)
        {
            var array = new JsonArray();
            foreach (LinkSpec link in config.Links)
            {
                array.Add(new JsonObject
                {
                    ["index"] = link.Index,
                    ["name"] = link.Name,
                    ["massKg"] = link.MassKg,
                    ["comM"] = VecJson(link.ComM),
                    ["ixx"] = link.Ixx,
                    ["ixy"] = link.Ixy,
                    ["ixz"] = link.Ixz,
                    ["iyy"] = link.Iyy,
                    ["iyz"] = link.Iyz,
                    ["izz"] = link.Izz,
                });
            }

            return array;
        }

        private static JsonObject ToolJson(MachineConfig config) => new JsonObject
        {
            ["name"] = config.ToolName,
            ["flangeToTcpXyzM"] = VecJson(config.FlangeToTcp?.XyzM),
            ["flangeToTcpRpyDeg"] = VecJson(config.FlangeToTcp?.RpyDeg),
            ["payloadMassKg"] = CliOutput.Val(config.ToolPayloadMassKg),
            ["flangeOriginXyzM"] = VecJson(config.Flange?.XyzM),
            ["flangeOriginRpyDeg"] = VecJson(config.Flange?.RpyDeg),
        };

        private static JsonObject KinematicsJson(MachineConfig config) => new JsonObject
        {
            ["characteristicLengthM"] = CliOutput.Val(config.CharacteristicLengthM),
            ["manipulabilityWarning"] = CliOutput.Val(config.ManipulabilityWarning),
            ["manipulabilityFault"] = CliOutput.Val(config.ManipulabilityFault),
            ["calibrationSource"] = config.CalibrationSource,
        };

        private static JsonArray VecJson(double[]? values)
        {
            var array = new JsonArray();
            if (values == null)
            {
                return array;
            }

            foreach (double value in values)
            {
                array.Add(value);
            }

            return array;
        }

        private static string Vec(double[]? values) =>
            values == null || values.Length != 3
                ? "-"
                : string.Format(CultureInfo.InvariantCulture, "{0,8:F4} {1,8:F4} {2,8:F4}",
                    values[0], values[1], values[2]);

        private static string Num(double? value) =>
            value.HasValue ? value.Value.ToString("F5", CultureInfo.InvariantCulture) : "-";

        private static string Num(double? value, int decimals) =>
            value.HasValue
                ? value.Value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
                : "-";
    }
}
