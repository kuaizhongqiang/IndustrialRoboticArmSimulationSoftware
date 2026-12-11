using System;
using System.Collections.Generic;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Robot.Model.Abstractions;
using UnityEngine;

namespace RoboSim.Robot.Model.Unity
{
    /// <summary>Spawn result carrying the instantiated prefab hierarchy and its key nodes.</summary>
    public readonly struct RobotSpawn
    {
        /// <summary>Root GameObject.</summary>
        public readonly GameObject Root;
        /// <summary>Six joint transforms in J1..J6 order.</summary>
        public readonly IReadOnlyList<Transform> JointTransforms;
        /// <summary>TCP anchor transform.</summary>
        public readonly Transform TcpAnchor;
        /// <summary>Colliders found under the root, in stable child order.</summary>
        public readonly IReadOnlyList<Collider> LinkColliders;

        /// <summary>Constructs a spawn result.</summary>
        public RobotSpawn(GameObject root, IReadOnlyList<Transform> joints, Transform tcpAnchor,
            IReadOnlyList<Collider> colliders)
        {
            Root = root;
            JointTransforms = joints;
            TcpAnchor = tcpAnchor;
            LinkColliders = colliders;
        }
    }

    /// <summary>Instantiates an existing robot prefab; never rebuilds the hierarchy.</summary>
    public interface IRobotFactory
    {
        /// <summary>Creates an independent robot hierarchy under the given parent.</summary>
        Result<RobotSpawn> Create(IRobotModel model, GameObject prefab, Transform parent, Vector3 position, Quaternion rotation);
    }

    /// <summary>Prefab-based robot factory. V-09: verifies prefab node counts match the model config.</summary>
    public sealed class RobotFactory : IRobotFactory
    {
        /// <inheritdoc/>
        public Result<RobotSpawn> Create(IRobotModel model, GameObject prefab, Transform parent,
            Vector3 position, Quaternion rotation)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (prefab == null)
            {
                return Result<RobotSpawn>.Fail(ErrorCodes.M1MeshMissing, "Prefab is null (V-09).");
            }

            GameObject root;
            try
            {
                root = UnityEngine.Object.Instantiate(prefab, position, rotation, parent);
            }
            catch (Exception ex)
            {
                return Result<RobotSpawn>.Fail(ErrorCodes.M1MeshMissing, $"Prefab instantiation failed: {ex.Message}");
            }
            root.name = $"{model.ModelId}_{Guid.NewGuid():N}";

            var joints = new Transform[6];
            for (int i = 0; i < 6; i++)
            {
                Transform t = FindChildRecursive(root.transform, $"J{i + 1}");
                if (t == null)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                    return Result<RobotSpawn>.Fail(ErrorCodes.M1PrefabMismatch,
                        $"V-09: prefab is missing joint J{i + 1}.");
                }
                joints[i] = t;
            }

            Transform tcp = FindChildRecursive(root.transform, "TcpAnchor");
            if (tcp == null)
            {
                UnityEngine.Object.DestroyImmediate(root);
                return Result<RobotSpawn>.Fail(ErrorCodes.M1PrefabMismatch,
                    "V-09: prefab is missing TcpAnchor.");
            }

            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] is MeshCollider)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                    return Result<RobotSpawn>.Fail(ErrorCodes.M1PrefabMismatch,
                        "V-09: MeshCollider is forbidden on robot links (AR-06).");
                }
            }

            return Result<RobotSpawn>.Ok(new RobotSpawn(root, joints, tcp, colliders));
        }

        private static Transform FindChildRecursive(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindChildRecursive(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
