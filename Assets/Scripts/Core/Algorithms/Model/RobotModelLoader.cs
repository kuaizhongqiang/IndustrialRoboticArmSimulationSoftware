using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;

namespace RoboSim.Robot.Model
{
    /// <summary>Loads and validates robot model configuration. Implements V-01..V-12 from M01 spec.</summary>
    public sealed class RobotModelLoader : IRobotModelLoader
    {
        private readonly ILogSink _log;
        private const string SupportedSchema = "1.0";
        private const double MassToleranceRatio = 0.05;
        private const double AxisUnitTolerance = 1e-6;

        /// <summary>Constructs a loader with an injected log sink.</summary>
        public RobotModelLoader(ILogSink log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <inheritdoc/>
        public Result<IRobotModel> Load(string configPath)
        {
            if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath))
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1ConfigInvalid, $"Config file not found: {configPath}");
            }
            string json = File.ReadAllText(configPath);
            // visual.mesh_root is relative to the configuration file (M01 schema).
            string root = Path.GetDirectoryName(configPath) ?? string.Empty;
            return LoadFromJson(json, root);
        }

        /// <inheritdoc/>
        public Result<IRobotModel> LoadFromJson(string json, string resourceRoot)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException ex)
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1ConfigInvalid, $"Invalid JSON: {ex.Message}");
            }

            // V-02: schema version
            string schema = String(root, "schema_version");
            if (schema != SupportedSchema)
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1UnsupportedSchema,
                    $"Unsupported schema_version '{schema}'; expected '{SupportedSchema}'.");
            }

            string modelId = String(root, "model_id");
            string displayName = String(root, "display_name");
            if (string.IsNullOrEmpty(modelId) || string.IsNullOrEmpty(displayName))
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1ConfigInvalid, "model_id / display_name is required.");
            }

            // V-11: rated payload
            double? ratedPayload = NullableDouble(root, "rated_payload_kg");
            if (!ratedPayload.HasValue || ratedPayload.Value <= 0d)
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1InvalidInertia, "rated_payload_kg must be > 0.");
            }

            double? totalMass = NullableDouble(root, "total_mass_kg");
            double baseMass = NullableDouble(root, "base_mass_kg") ?? 0d;

            // V-03/V-04/V-06/V-12: joints
            JArray jointArray = root["joints"] as JArray;
            if (jointArray == null || jointArray.Count != 6)
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1JointCount,
                    $"joints.Length must be 6 (V-03), got {jointArray?.Count ?? 0}.");
            }
            var joints = new JointDescriptor[6];
            for (int i = 0; i < 6; i++)
            {
                Result<JointDescriptor> jr = ParseJoint((JObject)jointArray[i], i);
                if (!jr.IsSuccess)
                {
                    return Result<IRobotModel>.Fail(jr.ErrorCode, jr.Message);
                }
                joints[i] = jr.Value;
            }

            // V-07/V-08: links
            JArray linkArray = root["links"] as JArray;
            if (linkArray == null || linkArray.Count != 7)
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1InvalidInertia,
                    $"links.Length must be 7 (base + 6 links), got {linkArray?.Count ?? 0}.");
            }
            var links = new LinkInertia[7];
            for (int i = 0; i < 7; i++)
            {
                Result<LinkInertia> lr = ParseLink((JObject)linkArray[i], i, ErrorCodes.M1InvalidInertia);
                if (!lr.IsSuccess)
                {
                    return Result<IRobotModel>.Fail(lr.ErrorCode, lr.Message);
                }
                links[i] = lr.Value;
            }

            // flange (J6 -> flange) and tool (flange -> TCP)
            bool hasFlange = root["flange"] is JObject;
            Pose flange = ParsePose(root["flange"] as JObject, "flange", "origin_xyz_m", "origin_rpy_deg", Pose.Identity);
            if (!hasFlange)
            {
                _log.Log(LogSeverity.Warning, ErrorCodes.M1ConfigInvalid,
                    "flange block missing; identity transform assumed. FK orientation will be wrong when the URDF has a fixed link_6-tool0 rotation.");
            }
            JObject toolObj = root["tool"] as JObject;
            string toolName = toolObj == null ? "Flange" : String(toolObj, "name") ?? "Flange";
            Pose flangeToTcp = ParsePose(toolObj, "tool", "flange_to_tcp_xyz_m", "flange_to_tcp_rpy_deg", Pose.Identity);
            // Actual generated JSON uses names without unit suffix.
            if (toolObj != null && toolObj["flange_to_tcp_xyz_m"] == null && toolObj["flange_to_tcp_xyz"] != null)
            {
                flangeToTcp = ParsePose(toolObj, "tool", "flange_to_tcp_xyz", "flange_to_tcp_rpy", Pose.Identity);
            }
            double payloadMass = toolObj == null ? 0d : NullableDouble(toolObj, "payload_mass_kg") ?? 0d;
            Double3 payloadCom = toolObj == null ? Double3.Zero :
                Vector3(toolObj["payload_com_m"] as JArray, Double3.Zero, "tool.payload_com_m");
            IToolFrame tool = new ToolFrame(toolName, flangeToTcp, payloadMass, payloadCom);
            KinematicsProfile kinematics = ParseKinematics(root["kinematics"] as JObject);

            // V-09: resource existence is checked by the factory (Unity boundary) via resourceRoot.
            string visualMeshRoot = (root["visual"]?["mesh_root"]?.ToString()) ?? "Meshes/";
            string meshProbe = Path.Combine(resourceRoot ?? string.Empty,
                visualMeshRoot.TrimEnd('/', '\\'), "base.fbx");
            if (!string.IsNullOrEmpty(resourceRoot) && !File.Exists(meshProbe))
            {
                return Result<IRobotModel>.Fail(ErrorCodes.M1MeshMissing,
                    $"Mesh resource not found: {meshProbe} (V-09).");
            }

            // V-10: mass check (Warning level only)
            double sumLinks = 0d;
            for (int i = 0; i < links.Length; i++) sumLinks += links[i].Mass;
            if (totalMass.HasValue && totalMass.Value > 0d)
            {
                double deviation = Math.Abs(sumLinks + baseMass - totalMass.Value) / totalMass.Value;
                if (deviation > MassToleranceRatio)
                {
                    _log.Log(LogSeverity.Warning, ErrorCodes.M1MassCheck,
                        $"Mass check exceeds 5%: sumLinks+base={sumLinks + baseMass:F5}, total={totalMass.Value:F5}, deviation={deviation:P1}.");
                }
            }
            else
            {
                _log.Log(LogSeverity.Warning, ErrorCodes.M1MassCheck,
                    $"total_mass_kg not supplied; mass check skipped (sumLinks+base={sumLinks + baseMass:F5}).");
            }

            // Validation result: errors already returned above; here we record warnings-only success.
            Result<bool> validation = Result<bool>.Ok(true);
            var model = new RobotModel(modelId, displayName, joints, links, ratedPayload.Value,
                totalMass, baseMass, flange, tool, kinematics, validation);
            return Result<IRobotModel>.Ok(model);
        }

        private KinematicsProfile ParseKinematics(JObject obj)
        {
            if (obj == null) return KinematicsProfile.Uncalibrated;

            double length = NullableDouble(obj, "characteristic_length_m") ?? 0d;
            double warning = NullableDouble(obj, "manipulability_warning") ?? 0d;
            double fault = NullableDouble(obj, "manipulability_fault") ?? 0d;
            string source = String(obj, "calibration_source");
            if (length <= 0d || warning <= 0d || fault <= 0d || warning <= fault)
            {
                _log.Log(LogSeverity.Warning, ErrorCodes.M1ConfigInvalid,
                    "kinematics block is incomplete or inconsistent; manipulability thresholds disabled.");
                return KinematicsProfile.Uncalibrated;
            }
            return new KinematicsProfile(length, warning, fault, true, source);
        }

        private Result<JointDescriptor> ParseJoint(JObject j, int index)
        {
            int idx = Int(j, "index", -1);
            if (idx != index)
            {
                return Result<JointDescriptor>.Fail(ErrorCodes.M1JointCount,
                    $"V-04: joints[{index}].index={idx}, expected {index}.");
            }
            string name = String(j, "name") ?? $"J{index + 1}";
            Double3 axis = Vector3(j["axis"] as JArray, Double3.Zero, $"joints[{index}].axis");
            double axisLen = axis.Length;
            if (axisLen <= 0d)
            {
                return Result<JointDescriptor>.Fail(ErrorCodes.M1InvalidJointLimit,
                    $"V-12: joints[{index}].axis is a zero vector.");
            }
            if (Math.Abs(axisLen - 1d) > AxisUnitTolerance)
            {
                _log.Log(LogSeverity.Warning, ErrorCodes.M1InvalidJointLimit,
                    $"V-12: joints[{index}].axis length {axisLen:F6} != 1; normalized automatically.");
                axis = axis / axisLen;
            }

            Double3 origin = Vector3((j["origin_xyz_m"] ?? j["origin_xyz"]) as JArray, Double3.Zero,
                $"joints[{index}].origin");
            JArray rpy = (j["origin_rpy_deg"] ?? j["origin_rpy"]) as JArray;
            QuaternionD originRot = RpyToQuaternion(rpy, $"joints[{index}].origin_rpy");

            double? minDeg = NullableDouble(j, "min_deg");
            double? maxDeg = NullableDouble(j, "max_deg");
            if (!minDeg.HasValue || !maxDeg.HasValue || minDeg.Value >= maxDeg.Value)
            {
                return Result<JointDescriptor>.Fail(ErrorCodes.M1InvalidJointLimit,
                    $"V-05: joints[{index}] requires min_deg < max_deg.");
            }

            double? vMax = NullableDouble(j, "max_velocity_deg_s");
            double? aMax = NullableDouble(j, "max_acceleration_deg_s2");
            if (!vMax.HasValue || vMax.Value <= 0d || !aMax.HasValue || aMax.Value <= 0d)
            {
                return Result<JointDescriptor>.Fail(ErrorCodes.M1InvalidJointLimit,
                    $"V-06: joints[{index}] max_velocity_deg_s and max_acceleration_deg_s2 must be > 0; " +
                    "missing acceleration cannot be silently defaulted (M01 §7.2).");
            }
            double? jerkDeg = NullableDouble(j, "max_jerk_deg_s3");
            if (jerkDeg.HasValue && jerkDeg.Value <= 0d)
            {
                return Result<JointDescriptor>.Fail(ErrorCodes.M1InvalidJointLimit,
                    $"V-06: joints[{index}].max_jerk_deg_s3 must be > 0 when provided.");
            }
            double jerk = jerkDeg ?? (aMax.Value * 10d);
            if (!jerkDeg.HasValue)
            {
                _log.Log(LogSeverity.Warning, ErrorCodes.M1InvalidJointLimit,
                    $"joints[{index}].max_jerk_deg_s3 missing; estimated as 10 * a_max = {jerk:F3} deg/s^3.");
            }

            double? torque = NullableDouble(j, "rated_torque_nm");
            bool periodic = j["is_periodic"]?.Value<bool>() ??
                            ((maxDeg.Value - minDeg.Value) > 360d);

            const double degToRad = Math.PI / 180d;
            return Result<JointDescriptor>.Ok(new JointDescriptor(
                index, name, axis, origin, originRot,
                minDeg.Value * degToRad, maxDeg.Value * degToRad,
                vMax.Value * degToRad, aMax.Value * degToRad, jerk * degToRad,
                periodic, torque.HasValue ? torque.Value * 0.0 + torque.Value : (double?)null));
        }

        private Result<LinkInertia> ParseLink(JObject j, int index, string errorCode)
        {
            int idx = Int(j, "index", -1);
            string name = String(j, "name") ?? $"link{index}";
            double? mass = NullableDouble(j, "mass_kg");
            if (!mass.HasValue || mass.Value <= 0d)
            {
                return Result<LinkInertia>.Fail(errorCode,
                    $"V-07: links[{index}] ({name}) mass_kg must be > 0; missing inertia cannot be silently defaulted (M01 §7.2).");
            }
            JArray comArray = j["com_m"] as JArray;
            Double3 com = Vector3(comArray, Double3.Zero, $"links[{index}].com_m");

            JObject inert = j["inertia_kgm2"] as JObject;
            if (inert == null)
            {
                return Result<LinkInertia>.Fail(errorCode,
                    $"V-08: links[{index}] inertia_kgm2 is missing; non-positive-definite inertia is rejected at load time.");
            }
            double ixx = NullableDouble(inert, "ixx") ?? 0d;
            double ixy = NullableDouble(inert, "ixy") ?? 0d;
            double ixz = NullableDouble(inert, "ixz") ?? 0d;
            double iyy = NullableDouble(inert, "iyy") ?? 0d;
            double iyz = NullableDouble(inert, "iyz") ?? 0d;
            double izz = NullableDouble(inert, "izz") ?? 0d;
            if (ixx <= 0d || iyy <= 0d || izz <= 0d)
            {
                return Result<LinkInertia>.Fail(errorCode,
                    $"V-08: links[{index}] inertia diagonal must be > 0.");
            }
            double det = ixx * (iyy * izz - iyz * iyz)
                       - ixy * (ixy * izz - iyz * ixz)
                       + ixz * (ixy * iyz - iyy * ixz);
            if (det <= 0d)
            {
                return Result<LinkInertia>.Fail(errorCode,
                    $"V-08: links[{index}] inertia tensor is not positive-definite (det={det:E3}).");
            }
            var inertia = new Matrix3(ixx, ixy, ixz, ixy, iyy, iyz, ixz, iyz, izz);
            return Result<LinkInertia>.Ok(new LinkInertia(idx, name, mass.Value, com, inertia));
        }

        private static Pose ParsePose(JObject obj, string path, string xyzKey, string rpyKey, Pose fallback)
        {
            if (obj == null) return fallback;
            Double3 pos = Vector3(obj[xyzKey] as JArray, Double3.Zero, $"{path}.{xyzKey}");
            QuaternionD rot = RpyToQuaternion(obj[rpyKey] as JArray, $"{path}.{rpyKey}");
            return new Pose(pos, rot);
        }

        private static QuaternionD RpyToQuaternion(JArray rpy, string path)
        {
            if (rpy == null || rpy.Count != 3) return QuaternionD.Identity;
            double degToRad = Math.PI / 180d;
            double r = Value(rpy[0]) * degToRad;
            double p = Value(rpy[1]) * degToRad;
            double y = Value(rpy[2]) * degToRad;
            // R = Rz(yaw) * Ry(pitch) * Rx(roll)
            QuaternionD qx = QuaternionD.FromAxisAngle(Double3.UnitX, r);
            QuaternionD qy = QuaternionD.FromAxisAngle(Double3.UnitY, p);
            QuaternionD qz = QuaternionD.FromAxisAngle(Double3.UnitZ, y);
            return (qz * qy * qx).Normalized();
        }

        private static Double3 Vector3(JArray a, Double3 fallback, string path)
        {
            if (a == null || a.Count != 3) return fallback;
            return new Double3(Value(a[0]), Value(a[1]), Value(a[2]));
        }

        private static double Value(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return 0d;
            return t.Value<double>();
        }

        private static string String(JObject o, string key) => o?[key]?.ToString();
        private static double? NullableDouble(JObject o, string key)
        {
            JToken t = o?[key];
            if (t == null || t.Type == JTokenType.Null) return null;
            return t.Value<double>();
        }
        private static int Int(JObject o, string key, int fallback)
        {
            JToken t = o?[key];
            return t == null || t.Type == JTokenType.Null ? fallback : t.Value<int>();
        }
    }
}
