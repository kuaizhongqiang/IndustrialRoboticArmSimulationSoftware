using System;
using System.Collections.Generic;
using RoboSim.Core.Numerics;
using RoboSim.World.Collision.Abstractions;
using UnityEngine;

namespace RoboSim.Unity
{
    /// <summary>
    /// Converts Unity <see cref="BoxCollider"/>/<see cref="CapsuleCollider"/>/<see cref="SphereCollider"/>
    /// components authored on a robot prefab into the engine-independent
    /// <see cref="RobotColliderDescriptor"/> list consumed by both collision backends (stage D / #128).
    /// Shapes are expressed in the owning link frame using simulation axes (Z-up, right-handed)
    /// so the pure CPU backend and the offline JSON export agree with the Unity backend.
    /// </summary>
    public static class ColliderGeometryExtractor
    {
        /// <summary>
        /// Extracts link collider descriptors from a robot prefab's colliders. Disabled
        /// colliders are skipped; a MeshCollider or unsupported collider type fails (AR-06).
        /// </summary>
        /// <param name="colliders">Colliders under the robot prefab root.</param>
        /// <param name="error">Failure detail when extraction fails; empty on success.</param>
        /// <returns>Descriptors ordered as the input colliders, or null on failure.</returns>
        public static List<RobotColliderDescriptor> Extract(IReadOnlyList<Collider> colliders, out string error)
        {
            error = string.Empty;
            if (colliders == null)
            {
                error = "Robot colliders are null.";
                return null;
            }

            var result = new List<RobotColliderDescriptor>(colliders.Count);
            for (int index = 0; index < colliders.Count; index++)
            {
                Collider collider = colliders[index];
                if (collider == null || !collider.enabled)
                {
                    continue;
                }
                if (collider is MeshCollider)
                {
                    error = "MeshCollider is not allowed for robot links (AR-06).";
                    return null;
                }

                int linkIndex = ResolveLinkIndex(collider.transform);
                Transform frame = ResolveLinkFrame(collider.transform, linkIndex);
                Vector3 localCenterUnity;
                if (linkIndex == 0)
                {
                    Transform root = collider.transform.root;
                    localCenterUnity = root.InverseTransformPoint(
                        collider.transform.TransformPoint(ColliderCenter(collider)));
                }
                else
                {
                    localCenterUnity = frame.InverseTransformPoint(
                        collider.transform.TransformPoint(ColliderCenter(collider)));
                }

                Double3 centerSim = ToSimulationLocal(localCenterUnity);
                CollisionShape shape;
                switch (collider)
                {
                    case BoxCollider box:
                    {
                        Vector3 sizeUnity = ScaleSize(box.size, box.transform.lossyScale);
                        Double3 sizeSim = new Double3(sizeUnity.x, sizeUnity.z, sizeUnity.y);
                        shape = CollisionShape.Box(sizeSim, centerSim);
                        break;
                    }
                    case CapsuleCollider capsule:
                    {
                        float scale = MaxAbs(capsule.transform.lossyScale);
                        double radius = capsule.radius * scale;
                        double height = Math.Max(capsule.height * scale, radius * 2d);
                        int axisSim = capsule.direction switch
                        {
                            0 => 0,
                            1 => 2,
                            _ => 1,
                        };
                        shape = CollisionShape.Capsule(radius, height, axisSim, centerSim);
                        break;
                    }
                    case SphereCollider sphere:
                    {
                        float scale = MaxAbs(sphere.transform.lossyScale);
                        shape = CollisionShape.Sphere(sphere.radius * scale, centerSim);
                        break;
                    }
                    default:
                        error = "Unsupported robot collider type: " + collider.GetType().Name;
                        return null;
                }

                if (!shape.Validate(out string shapeError))
                {
                    error = $"Robot link {linkIndex} collider '{collider.name}': " + shapeError;
                    return null;
                }
                result.Add(new RobotColliderDescriptor(linkIndex, shape));
            }

            if (result.Count == 0)
            {
                error = "Robot prefab has no enabled Box/Capsule/Sphere collider.";
                return null;
            }
            return result;
        }

        private static Vector3 ColliderCenter(Collider collider)
        {
            switch (collider)
            {
                case BoxCollider box: return box.center;
                case CapsuleCollider capsule: return capsule.center;
                case SphereCollider sphere: return sphere.center;
                default: return Vector3.zero;
            }
        }

        /// <summary>Unity-local vector (Y-up) to simulation-local vector (Z-up): (x, y, z) -> (x, -z, y).</summary>
        private static Double3 ToSimulationLocal(Vector3 value) =>
            new Double3(value.x, -value.z, value.y);

        private static Vector3 ScaleSize(Vector3 size, Vector3 scale)
        {
            Vector3 mapped = new Vector3(
                size.x * Mathf.Abs(scale.x),
                size.y * Mathf.Abs(scale.y),
                size.z * Mathf.Abs(scale.z));
            // Box extents are local to its own transform; an anisotropic link-frame scale is not
            // used by the robot prefabs (all scales are one), so keep the transform's own scale.
            return mapped;
        }

        private static float MaxAbs(Vector3 value) =>
            Mathf.Max(Mathf.Abs(value.x), Mathf.Max(Mathf.Abs(value.y), Mathf.Abs(value.z)));

        private static int ResolveLinkIndex(Transform transform)
        {
            for (Transform current = transform; current != null; current = current.parent)
            {
                string name = current.name;
                if (name.StartsWith("link", StringComparison.Ordinal) &&
                    int.TryParse(name.Substring(4), out int linkIndex) && linkIndex >= 1 && linkIndex <= 6)
                {
                    return linkIndex;
                }
                if (name.StartsWith("J", StringComparison.Ordinal) &&
                    int.TryParse(name.Substring(1), out linkIndex) && linkIndex >= 1 && linkIndex <= 6)
                {
                    return linkIndex;
                }
            }
            return 0;
        }

        private static Transform ResolveLinkFrame(Transform transform, int linkIndex)
        {
            if (linkIndex <= 0)
            {
                return transform.root;
            }

            string jointName = "J" + linkIndex;
            for (Transform current = transform; current != null; current = current.parent)
            {
                if (current.name == jointName)
                {
                    return current;
                }
            }
            string linkName = "link" + linkIndex;
            for (Transform current = transform; current != null; current = current.parent)
            {
                if (current.name == linkName)
                {
                    return current;
                }
            }
            return transform;
        }
    }
}
