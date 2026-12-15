using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.World.Collision.Abstractions;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Scenarios
{
    /// <summary>Loads <c>scenario.json</c>; file positions use millimetres and degrees.</summary>
    public sealed class ScenarioConfigLoader
    {
        private const string SupportedSchema = "1.0";
        private const double RadiansPerDegree = Math.PI / 180d;

        /// <summary>Loads a scenario configuration from a file.</summary>
        public Result<ScenarioConfig> Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return Result<ScenarioConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"Scenario file not found: {path}");
            }

            try
            {
                string json = File.ReadAllText(path);
                Result<ScenarioConfig> result = LoadFromJson(json);
                if (result.IsSuccess)
                {
                    ResolveRelativePaths(result.Value, Path.GetDirectoryName(path));
                }
                return result;
            }
            catch (Exception exception)
            {
                return Result<ScenarioConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"Scenario file cannot be read: {exception.Message}");
            }
        }

        /// <summary>
        /// Loads a scenario configuration from JSON text read asynchronously (W7) and resolves its
        /// relative <c>model_config</c> / <c>prefab</c> / <c>program</c> paths against
        /// <paramref name="baseDirectory"/>.
        /// </summary>
        /// <param name="json">Scenario JSON text.</param>
        /// <param name="baseDirectory">Directory the scenario JSON was read from; empty skips resolution.</param>
        /// <returns>Parsed configuration or a failure result.</returns>
        public Result<ScenarioConfig> LoadFromJson(string json, string baseDirectory)
        {
            Result<ScenarioConfig> result = LoadFromJson(json);
            if (result.IsSuccess && !string.IsNullOrEmpty(baseDirectory))
            {
                ResolveRelativePaths(result.Value, baseDirectory);
            }

            return result;
        }

        /// <summary>Loads a scenario configuration from JSON text.</summary>
        public Result<ScenarioConfig> LoadFromJson(string json)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException exception)
            {
                return Result<ScenarioConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"Invalid scenario JSON: {exception.Message}");
            }

            string schema = (string)root["schema_version"];
            if (!string.Equals(schema, SupportedSchema, StringComparison.Ordinal))
            {
                return Result<ScenarioConfig>.Fail(ErrorCodes.M1UnsupportedSchema,
                    $"Unsupported scenario schema_version '{schema}'.");
            }

            var config = new ScenarioConfig
            {
                SchemaVersion = schema,
                ScenarioId = (string)root["scenario_id"] ?? string.Empty,
                DisplayName = (string)root["display_name"] ?? string.Empty,
                Description = (string)root["description"] ?? string.Empty,
                RecommendedModel = (string)root["recommended_model"] ?? string.Empty,
                ModelConfigPath = (string)root["model_config"] ?? string.Empty,
                PrefabPath = (string)root["prefab"] ?? string.Empty,
                ProgramPath = (string)root["program"] ?? string.Empty,
                TargetCycleTime = root["target_cycle_time_s"] == null
                    ? 0d
                    : (double)root["target_cycle_time_s"],
                RobotId = root["robot_id"] == null ? 1 : (int)root["robot_id"],
                Cycles = root["cycles"] == null ? 0 : (int)root["cycles"]
            };

            JToken parameters = root["parameters"];
            if (parameters is JObject parameterObject)
            {
                foreach (JProperty property in parameterObject.Properties())
                {
                    if (property.Value.Type == JTokenType.Integer || property.Value.Type == JTokenType.Float)
                    {
                        config.Parameters[property.Name] = (double)property.Value;
                    }
                }
            }

            JArray objects = root["objects"] as JArray;
            if (objects != null)
            {
                for (int index = 0; index < objects.Count; index++)
                {
                    Result<ScenarioObjectConfig> parsed = ParseObject(objects[index] as JObject, index);
                    if (!parsed.IsSuccess)
                    {
                        return Result<ScenarioConfig>.Fail(parsed.ErrorCode, parsed.Message);
                    }
                    config.Objects.Add(parsed.Value);
                }
            }

            return Result<ScenarioConfig>.Ok(config);
        }

        private static Result<ScenarioObjectConfig> ParseObject(JObject json, int index)
        {
            if (json == null)
            {
                return Result<ScenarioObjectConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"objects[{index}] must be an object.");
            }

            string objectId = (string)json["id"];
            if (string.IsNullOrEmpty(objectId))
            {
                return Result<ScenarioObjectConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"objects[{index}].id is required.");
            }

            var config = new ScenarioObjectConfig
            {
                ObjectId = objectId,
                DisplayName = (string)json["name"] ?? objectId,
                Category = ParseCategory((string)json["category"]),
                Mass = json["mass_kg"] == null ? 0d : (double)json["mass_kg"],
                Size = ParseVector(json["size_mm"], 1d / 1000d),
                Pose = ParsePose(json["pose_mm"], json["rpy_deg"]),
                IsStatic = json["static"] != null && (bool)json["static"]
            };

            if (json["target_pose_mm"] != null)
            {
                config.TargetPose = ParsePose(json["target_pose_mm"], json["target_rpy_deg"] ?? json["rpy_deg"]);
            }
            return Result<ScenarioObjectConfig>.Ok(config);
        }

        private static SceneObjectCategory ParseCategory(string category)
        {
            switch (category)
            {
                case "Workpiece": return SceneObjectCategory.Workpiece;
                case "Fixture": return SceneObjectCategory.Fixture;
                case "Table": return SceneObjectCategory.Table;
                case "Fence": return SceneObjectCategory.Fence;
                default: return SceneObjectCategory.Other;
            }
        }

        private static Double3 ParseVector(JToken token, double scale)
        {
            if (token is JArray array && array.Count >= 3)
            {
                return new Double3((double)array[0] * scale, (double)array[1] * scale, (double)array[2] * scale);
            }
            return Double3.Zero;
        }

        private static CorePose ParsePose(JToken position, JToken rotation)
        {
            Double3 xyz = ParseVector(position, 1d / 1000d);
            if (!(rotation is JArray rpyArray) || rpyArray.Count < 3)
            {
                return new CorePose(xyz, QuaternionD.Identity);
            }
            var rpy = new Double3(
                (double)rpyArray[0] * RadiansPerDegree,
                (double)rpyArray[1] * RadiansPerDegree,
                (double)rpyArray[2] * RadiansPerDegree);
            return CorePose.FromXYZRPY(xyz, rpy);
        }

        private static void ResolveRelativePaths(ScenarioConfig config, string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }
            config.ModelConfigPath = Resolve(config.ModelConfigPath, directory);
            config.ProgramPath = Resolve(config.ProgramPath, directory);
            config.PrefabPath = Resolve(config.PrefabPath, directory);
        }

        private static string Resolve(string path, string directory)
        {
            if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path))
            {
                return path;
            }
            return Path.GetFullPath(Path.Combine(directory, path));
        }
    }
}
