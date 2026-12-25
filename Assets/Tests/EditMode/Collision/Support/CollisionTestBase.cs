using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Model.Unity;
using RoboSim.Tests.EditMode.Kinematics.Support;
using RoboSim.Unity;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using UnityEditor;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Collision.Support
{
    /// <summary>Creates collision worlds, synthetic robots and scene boxes, and cleans them up.</summary>
    public abstract class CollisionTestBase
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<KeyValuePair<CollisionWorld, int>> _registered = new List<KeyValuePair<CollisionWorld, int>>();

        /// <summary>Creates a collision world tracked for cleanup.</summary>
        protected CollisionWorld NewWorld(CollisionWorldOptions options = null, CollisionLayerMatrix matrix = null) =>
            new CollisionWorld(options, matrix);

        /// <summary>Creates a scene box in Unity world coordinates (helper used by legacy call sites).</summary>
        protected GameObject NewBox(string name, int layer, Vector3 position, Vector3 size)
        {
            var box = new GameObject(name);
            box.hideFlags = HideFlags.HideAndDontSave;
            box.layer = layer;
            box.transform.position = position;
            var collider = box.AddComponent<BoxCollider>();
            collider.size = size;
            _created.Add(box);
            return box;
        }

        /// <summary>
        /// Creates a six-link synthetic robot with 10 cm box colliders named link1..link6.
        /// Stage D / #128: collision geometry is passed as pure descriptors; the RenderRoot is
        /// kept only so tests can assert queries never move authored GameObjects.
        /// </summary>
        protected RobotColliderDescriptor[] NewSyntheticRobot(out GameObject root)
        {
            root = new GameObject("SyntheticRobot");
            root.hideFlags = HideFlags.HideAndDontSave;
            _created.Add(root);
            var descriptors = new RobotColliderDescriptor[6];
            for (int link = 1; link <= 6; link++)
            {
                descriptors[link - 1] = new RobotColliderDescriptor(
                    link, CollisionShape.Box(new Double3(0.1d, 0.1d, 0.1d)));
            }
            return descriptors;
        }

        /// <summary>Registers a robot from pure descriptors and schedules it for cleanup.</summary>
        protected void RegisterRobot(
            CollisionWorld world, int robotId, IReadOnlyList<RobotColliderDescriptor> colliders)
        {
            var result = world.RegisterRobot(robotId, colliders);
            Assert.That(result.IsSuccess, Is.True, $"{result.ErrorCode}: {result.Message}");
            _registered.Add(new KeyValuePair<CollisionWorld, int>(world, robotId));
        }

        /// <summary>Extracts pure descriptors from a spawned prefab's colliders (single geometry source).</summary>
        protected static IReadOnlyList<RobotColliderDescriptor> ExtractColliders(RobotSpawn spawn)
        {
            List<RobotColliderDescriptor> descriptors =
                ColliderGeometryExtractor.Extract(spawn.LinkColliders, out string error);
            Assert.That(descriptors, Is.Not.Null, error);
            return descriptors;
        }

        /// <summary>Registers a table box and returns its descriptor.</summary>
        protected SceneObjectDescriptor RegisterBox(
            CollisionWorld world, string objectId, GameObject box, int layer)
        {
            BoxCollider boxCollider = box.GetComponent<BoxCollider>();
            Vector3 sizeUnity = boxCollider != null ? Vector3.Scale(boxCollider.size, box.transform.lossyScale)
                : Vector3.zero;
            Double3 sizeSim = new Double3(sizeUnity.x, sizeUnity.z, sizeUnity.y);
            CorePose pose = new CorePose(
                SimulationCoordinateMapper.ToSimulationPosition(box.transform.position),
                QuaternionD.Identity);
            var descriptor = new SceneObjectDescriptor(
                objectId, objectId, SceneObjectCategory.Table,
                CollisionShape.Box(sizeSim), layer, pose, true, 1d);
            world.RegisterSceneObject(descriptor);
            return descriptor;
        }

        /// <summary>Builds six link poses whose Unity positions are supplied by index.</summary>
        protected static CorePose[] LinkPosesAt(params Vector3[] unityPositions)
        {
            var positions = new Vector3[6];
            for (int index = 0; index < positions.Length; index++)
            {
                positions[index] = new Vector3(100f + index * 10f, 0f, 0f);
            }
            for (int index = 0; index < unityPositions.Length && index < 6; index++)
            {
                positions[index] = unityPositions[index];
            }

            var poses = new CorePose[6];
            for (int index = 0; index < poses.Length; index++)
            {
                poses[index] = new CorePose(
                    SimulationCoordinateMapper.ToSimulationPosition(positions[index]),
                    QuaternionD.Identity);
            }
            return poses;
        }

        /// <summary>Builds six link poses with only the specified links moved to the given positions.</summary>
        protected static CorePose[] LinkPosesAt(int[] links, Vector3[] unityPositions)
        {
            var positions = new Vector3[6];
            for (int index = 0; index < positions.Length; index++)
            {
                positions[index] = new Vector3(100f + index * 10f, 0f, 0f);
            }
            for (int index = 0; index < links.Length; index++)
            {
                positions[links[index] - 1] = unityPositions[index];
            }

            var poses = new CorePose[6];
            for (int index = 0; index < poses.Length; index++)
            {
                poses[index] = new CorePose(
                    SimulationCoordinateMapper.ToSimulationPosition(positions[index]),
                    QuaternionD.Identity);
            }
            return poses;
        }

        /// <summary>Loads the IRB1200 model, solver and prefab instance (registered for cleanup).</summary>
        protected (IRobotModel model, IKinematicsSolver solver, RobotSpawn spawn) LoadIrb1200()
        {
            IRobotModel model = KinematicsTestSupport.LoadReal("IRB1200", "irb1200_5_90.json");
            IKinematicsSolver solver = KinematicsTestSupport.CreateSolver(model);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Robots/IRB1200/IRB1200.prefab");
            Assert.That(prefab, Is.Not.Null);
            Result<RobotSpawn> created = new RobotFactory().Create(
                model, prefab, null, Vector3.zero, Quaternion.identity);
            Assert.That(created.IsSuccess, Is.True, created.Message);
            _created.Add(created.Value.Root);
            return (model, solver, created.Value);
        }

        /// <summary>Unregisters robots and destroys every created GameObject.</summary>
        [TearDown]
        public void Cleanup()
        {
            foreach (KeyValuePair<CollisionWorld, int> entry in _registered)
            {
                entry.Key.UnregisterRobot(entry.Value);
            }
            _registered.Clear();

            foreach (GameObject created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }
            _created.Clear();
        }
    }
}
