using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Numerics;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.World.Collision
{
    /// <summary>
    /// Loads offline-exported robot link collision geometry
    /// (<c>&lt;model&gt;.colliders.json</c>, produced by RoboSim.EditorTools.RobotColliderExporter
    /// from the robot prefab's Box/Capsule/Sphere colliders). Pure .NET so the CLI headless
    /// kernel can register the same geometry the Unity backend uses (stage D / #128).
    /// </summary>
    public static class RobotColliderGeometryLoader
    {
        /// <summary>Supported export schema version.</summary>
        public const string SchemaVersion = "1.0";

        /// <summary>Returns the collider JSON path that sits next to a model configuration file.</summary>
        /// <param name="modelConfigPath">Model JSON path, e.g. <c>Assets/Robots/IRB1200/irb1200_5_90.json</c>.</param>
        /// <returns>Sibling path with the <c>.colliders.json</c> suffix.</returns>
        public static string ResolvePath(string modelConfigPath)
        {
            if (string.IsNullOrEmpty(modelConfigPath))
            {
                return string.Empty;
            }
            return Path.ChangeExtension(modelConfigPath, ".colliders.json");
        }

        /// <summary>Loads collider geometry from the sibling file of a model configuration.</summary>
        /// <param name="modelConfigPath">Model JSON path.</param>
        /// <returns>Descriptors or a failure result.</returns>
        public static Result<IReadOnlyList<RobotColliderDescriptor>> LoadFromModelPath(string modelConfigPath)
        {
            string path = ResolvePath(modelConfigPath);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return Result<IReadOnlyList<RobotColliderDescriptor>>.Fail(
                    ErrorCodes.M1ConfigInvalid, $"Collider geometry file not found: {path}");
            }
            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return Result<IReadOnlyList<RobotColliderDescriptor>>.Fail(
                    ErrorCodes.M1ConfigInvalid, $"Collider geometry file could not be read: {exception.Message}");
            }
            return Parse(json);
        }

        /// <summary>Parses collider geometry JSON text (no file system access).</summary>
        /// <param name="json">Export JSON text.</param>
        /// <returns>Descriptors or a failure result.</returns>
        public static Result<IReadOnlyList<RobotColliderDescriptor>> Parse(string json)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException exception)
            {
                return Result<IReadOnlyList<RobotColliderDescriptor>>.Fail(
                    ErrorCodes.M1ConfigInvalid, "Invalid collider JSON: " + exception.Message);
            }

            string schema = root["schema_version"]?.ToString();
            if (!string.Equals(schema, SchemaVersion, StringComparison.Ordinal))
            {
                return Result<IReadOnlyList<RobotColliderDescriptor>>.Fail(
                    ErrorCodes.M1UnsupportedSchema,
                    $"Unsupported collider schema_version '{schema}'; expected '{SchemaVersion}'.");
            }

            if (!(root["shapes"] is JArray shapes) || shapes.Count == 0)
            {
                return Result<IReadOnlyList<RobotColliderDescriptor>>.Fail(
                    ErrorCodes.M1ConfigInvalid, "collider JSON requires a non-empty shapes array.");
            }

            var descriptors = new List<RobotColliderDescriptor>(shapes.Count);
            for (int index = 0; index < shapes.Count; index++)
            {
                if (!(shapes[index] is JObject entry))
                {
                    return Fail(index, "entry must be an object.");
                }
                if (!TryInt(entry["link"], out int link) || link < 0 || link > 6)
                {
                    return Fail(index, "link must be an integer in 0..6.");
                }
                if (!TryVector(entry["center_m"], out Double3 center))
                {
                    return Fail(index, "center_m must be three numbers.");
                }

                string kind = entry["kind"]?.ToString();
                CollisionShape shape;
                switch (kind)
                {
                    case "Box":
                        if (!TryVector(entry["size_m"], out Double3 size))
                        {
                            return Fail(index, "Box requires size_m with three numbers.");
                        }
                        shape = CollisionShape.Box(size, center);
                        break;
                    case "Capsule":
                        if (!TryDouble(entry["radius_m"], out double capsuleRadius) ||
                            !TryDouble(entry["height_m"], out double height) ||
                            !TryInt(entry["axis"], out int axis) || axis < 0 || axis > 2)
                        {
                            return Fail(index, "Capsule requires radius_m, height_m and axis 0..2.");
                        }
                        shape = CollisionShape.Capsule(capsuleRadius, height, axis, center);
                        break;
                    case "Sphere":
                        if (!TryDouble(entry["radius_m"], out double sphereRadius))
                        {
                            return Fail(index, "Sphere requires radius_m.");
                        }
                        shape = CollisionShape.Sphere(sphereRadius, center);
                        break;
                    default:
                        return Fail(index, $"unknown shape kind '{kind}'.");
                }

                if (!shape.Validate(out string shapeError))
                {
                    return Fail(index, shapeError);
                }
                descriptors.Add(new RobotColliderDescriptor(link, shape));
            }

            return Result<IReadOnlyList<RobotColliderDescriptor>>.Ok(descriptors);
        }

        private static Result<IReadOnlyList<RobotColliderDescriptor>> Fail(int index, string message) =>
            Result<IReadOnlyList<RobotColliderDescriptor>>.Fail(
                ErrorCodes.M1ConfigInvalid, $"colliders.shapes[{index}]: {message}");

        private static bool TryDouble(JToken token, out double value)
        {
            value = 0d;
            if (token == null || (token.Type != JTokenType.Float && token.Type != JTokenType.Integer))
            {
                return false;
            }
            double parsed = token.Value<double>();
            if (double.IsNaN(parsed) || double.IsInfinity(parsed))
            {
                return false;
            }
            value = parsed;
            return true;
        }

        private static bool TryInt(JToken token, out int value)
        {
            value = 0;
            if (token == null || token.Type != JTokenType.Integer)
            {
                return false;
            }
            long parsed = token.Value<long>();
            if (parsed < int.MinValue || parsed > int.MaxValue)
            {
                return false;
            }
            value = (int)parsed;
            return true;
        }

        private static bool TryVector(JToken token, out Double3 value)
        {
            if (token is JArray array && array.Count == 3 &&
                TryDouble(array[0], out double x) &&
                TryDouble(array[1], out double y) &&
                TryDouble(array[2], out double z))
            {
                value = new Double3(x, y, z);
                return true;
            }
            value = default;
            return false;
        }
    }
}
