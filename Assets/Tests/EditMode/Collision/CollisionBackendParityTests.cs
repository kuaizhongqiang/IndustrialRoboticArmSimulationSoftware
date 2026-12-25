using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Model.Unity;
using RoboSim.Unity;
using RoboSim.World.Collision;
using RoboSim.World.Collision.Abstractions;
using UnityEditor;
using UnityEngine;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.Tests.EditMode.Collision
{
    /// <summary>
    /// M05 / #128: parity between the pure CPU collision backend and the Unity Physics backend
    /// on identical geometry descriptors, plus export-vs-prefab consistency checks.
    /// </summary>
    public sealed class CollisionBackendParityTests
    {
        private const double PenetrationToleranceMeters = 1e-3d;

        private sealed class BackendPair : IDisposable
        {
            public readonly CollisionWorld Unity = new CollisionWorld();
            public readonly CpuCollisionWorld Cpu = new CpuCollisionWorld();
            private readonly List<int> _robots = new List<int>();
            private readonly List<string> _sceneIds = new List<string>();

            public void RegisterRobot(int robotId, IReadOnlyList<RobotColliderDescriptor> descriptors)
            {
                Result<bool> unityResult = Unity.RegisterRobot(robotId, descriptors);
                Result<bool> cpuResult = Cpu.RegisterRobot(robotId, descriptors);
                Assert.That(unityResult.IsSuccess && unityResult.Value, Is.True, "Unity: " + unityResult.Message);
                Assert.That(cpuResult.IsSuccess && cpuResult.Value, Is.True, "CPU: " + cpuResult.Message);
                _robots.Add(robotId);
            }

            public void RegisterScene(SceneObjectDescriptor descriptor)
            {
                Unity.RegisterSceneObject(descriptor);
                Cpu.RegisterSceneObject(descriptor);
                _sceneIds.Add(descriptor.ObjectId);
            }

            public void UnregisterScene(string objectId)
            {
                Unity.UnregisterSceneObject(objectId);
                Cpu.UnregisterSceneObject(objectId);
                _sceneIds.Remove(objectId);
            }

            public void Dispose()
            {
                for (int index = 0; index < _sceneIds.Count; index++)
                {
                    Unity.UnregisterSceneObject(_sceneIds[index]);
                    Cpu.UnregisterSceneObject(_sceneIds[index]);
                }
                _sceneIds.Clear();
                for (int index = 0; index < _robots.Count; index++)
                {
                    Unity.UnregisterRobot(_robots[index]);
                    Cpu.UnregisterRobot(_robots[index]);
                }
                _robots.Clear();
            }
        }

        [TestCase("IRB1200", "irb1200_5_90.json", "Assets/Robots/IRB1200/IRB1200.prefab", "Assets/Robots/IRB1200/irb1200_5_90.colliders.json")]
        [TestCase("IRB2600", "irb2600_12_165.json", "Assets/Robots/IRB2600/IRB2600.prefab", "Assets/Robots/IRB2600/irb2600_12_165.colliders.json")]
        public void ExportedColliderJson_MatchesPrefabColliders(
            string modelName, string modelFile, string prefabPath, string colliderPath)
        {
            string modelPath = "Assets/Robots/" + modelName + "/" + modelFile;
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.That(prefab, Is.Not.Null);
            Collider[] colliders = prefab.GetComponentsInChildren<Collider>(true);
            List<RobotColliderDescriptor> fromPrefab =
                ColliderGeometryExtractor.Extract(colliders, out string error);
            Assert.That(fromPrefab, Is.Not.Null, error);

            Result<IReadOnlyList<RobotColliderDescriptor>> loaded =
                RobotColliderGeometryLoader.LoadFromModelPath(modelPath);
            Assert.That(loaded.IsSuccess, Is.True, loaded.ErrorCode + ": " + loaded.Message);
            IReadOnlyList<RobotColliderDescriptor> fromJson = loaded.Value;

            Assert.That(fromJson.Count, Is.EqualTo(fromPrefab.Count), "shape count");
            for (int index = 0; index < fromPrefab.Count; index++)
            {
                RobotColliderDescriptor expected = fromPrefab[index];
                RobotColliderDescriptor actual = fromJson[index];
                Assert.That(actual.LinkIndex, Is.EqualTo(expected.LinkIndex), "link index " + index);
                Assert.That(actual.Shape.Kind, Is.EqualTo(expected.Shape.Kind), "kind " + index);
                AssertClose(actual.Shape.Center, expected.Shape.Center, "center " + index);
                AssertClose(actual.Shape.Size, expected.Shape.Size, "size " + index);
                Assert.That(actual.Shape.Radius, Is.EqualTo(expected.Shape.Radius).Within(1e-9d), "radius " + index);
                Assert.That(actual.Shape.Height, Is.EqualTo(expected.Shape.Height).Within(1e-9d), "height " + index);
                Assert.That(actual.Shape.Axis, Is.EqualTo(expected.Shape.Axis), "axis " + index);
            }
            Assert.That(File.Exists(colliderPath), Is.True);
        }

        [Test]
        public void CpuAndUnity_RealRobotRandomPoses_AgreeOnContactsWithinTolerance()
        {
            IRobotModel model = new RobotModelLoader(NullLogSink.Instance).Load(
                "Assets/Robots/IRB1200/irb1200_5_90.json").Value;
            IKinematicsSolver solver = KinematicsFactory.Create(model, null, null, null).Value;
            Result<IReadOnlyList<RobotColliderDescriptor>> geometry =
                RobotColliderGeometryLoader.LoadFromModelPath("Assets/Robots/IRB1200/irb1200_5_90.json");
            Assert.That(geometry.IsSuccess, Is.True, geometry.Message);

            using (var pair = new BackendPair())
            {
                pair.RegisterRobot(1, geometry.Value);
                pair.RegisterScene(TableBox("table_a", 0.5d, -0.27d, 0.225d, 0.6d, 0.3d, 0.05d));
                pair.RegisterScene(TableBox("table_b", 0.5d, 0.27d, 0.225d, 0.6d, 0.3d, 0.05d));
                pair.RegisterScene(new SceneObjectDescriptor(
                    "wp_01", "wp_01", SceneObjectCategory.Workpiece,
                    CollisionShape.Box(new Double3(0.1d, 0.1d, 0.1d)), CollisionLayers.Workpiece,
                    new CorePose(new Double3(0.5d, -0.2d, 0.3d), QuaternionD.Identity), true, 2d));
                pair.RegisterScene(TableBox("fixture_probe", 0.28d, 0d, 0.2d, 0.16d, 0.16d, 0.16d));

                var random = new System.Random(20261224);
                var poses = new CorePose[6];
                int samples = 240;
                int sceneHits = 0;
                int selfHits = 0;
                int sceneComparisons = 0;
                int selfComparisons = 0;
                double maxSceneDepthDiff = 0d;
                double maxSelfDepthDiff = 0d;

                for (int sample = 0; sample < samples; sample++)
                {
                    var joints = new JointVector(
                        Next(random, -0.8d, 0.8d),
                        Next(random, -0.6d, 0.6d),
                        Next(random, -0.8d, 0.8d),
                        Next(random, -1.0d, 1.0d),
                        Next(random, -0.8d, 0.8d),
                        Next(random, -1.0d, 1.0d));
                    solver.Forward(joints, poses);

                    pair.Unity.QueryRobotAndSelf(1, poses, out CollisionQueryResult unityScene, out CollisionQueryResult unitySelf);
                    pair.Cpu.QueryRobotAndSelf(1, poses, out CollisionQueryResult cpuScene, out CollisionQueryResult cpuSelf);

                    CompareResult("scene#" + sample, unityScene, cpuScene, ref sceneComparisons, ref maxSceneDepthDiff);
                    if (unityScene.HasCollision)
                    {
                        sceneHits++;
                    }
                    CompareResult("self#" + sample, unitySelf, cpuSelf, ref selfComparisons, ref maxSelfDepthDiff);
                    if (unitySelf.HasCollision)
                    {
                        selfHits++;
                    }
                }

                TestContext.WriteLine(
                    $"samples={samples} sceneHits={sceneHits} sceneContactsCompared={sceneComparisons} maxSceneDepthDiff={maxSceneDepthDiff.ToString("E3", CultureInfo.InvariantCulture)} m; " +
                    $"selfHits={selfHits} selfContactsCompared={selfComparisons} maxSelfDepthDiff={maxSelfDepthDiff.ToString("E3", CultureInfo.InvariantCulture)} m");
                Assert.That(sceneHits, Is.GreaterThan(0), "Scene fixture must produce contacts in the sampled pose set.");
                Assert.That(maxSceneDepthDiff, Is.LessThanOrEqualTo(PenetrationToleranceMeters));
                Assert.That(maxSelfDepthDiff, Is.LessThanOrEqualTo(PenetrationToleranceMeters));
            }
        }

        [Test]
        public void CpuAndUnity_SyntheticShapePairs_AgreeOnClassificationAndDepth()
        {
            CollisionShape[] shapes =
            {
                CollisionShape.Box(new Double3(0.1d, 0.1d, 0.1d)),
                CollisionShape.Capsule(0.05d, 0.2d, 2),
                CollisionShape.Sphere(0.05d),
            };
            double[] offsets = { 0.02d, 0.05d, 0.08d, 0.095d, 0.105d, 0.13d };
            double[] yaw = { 0d, 0.4d };
            double[] pitch = { 0d, 0.5d };
            int cases = 0;
            int contacts = 0;
            double maxDepthDiff = 0d;

            for (int a = 0; a < shapes.Length; a++)
            {
                for (int b = 0; b < shapes.Length; b++)
                {
                    using (var pair = new BackendPair())
                    {
                        pair.RegisterRobot(1, new[]
                        {
                            new RobotColliderDescriptor(1, shapes[a]),
                        });
                        for (int offsetIndex = 0; offsetIndex < offsets.Length; offsetIndex++)
                        {
                            for (int yawIndex = 0; yawIndex < yaw.Length; yawIndex++)
                            {
                                for (int pitchIndex = 0; pitchIndex < pitch.Length; pitchIndex++)
                                {
                                    string id = "obj_" + cases.ToString(CultureInfo.InvariantCulture);
                                    QuaternionD rotation = QuaternionD.FromAxisAngle(Double3.UnitZ, yaw[yawIndex])
                                        * QuaternionD.FromAxisAngle(Double3.UnitX, pitch[pitchIndex]);
                                    var pose = new CorePose(new Double3(offsets[offsetIndex], 0.01d, 0.005d), rotation);
                                    var scene = new SceneObjectDescriptor(
                                        id, id, SceneObjectCategory.Table, shapes[b], CollisionLayers.Table,
                                        pose, true, 1d);
                                    pair.RegisterScene(scene);

                                    var linkPoses = new CorePose[6];
                                    for (int link = 0; link < 6; link++)
                                    {
                                        linkPoses[link] = new CorePose(
                                            new Double3(10d + link, 0d, 0d), QuaternionD.Identity);
                                    }
                                    linkPoses[0] = CorePose.Identity;

                                    CollisionQueryResult unity = pair.Unity.QueryRobot(1, linkPoses);
                                    CollisionQueryResult cpu = pair.Cpu.QueryRobot(1, linkPoses);
                                    cases++;
                                    Assert.That(cpu.HasCollision, Is.EqualTo(unity.HasCollision),
                                        $"kindA={shapes[a].Kind} kindB={shapes[b].Kind} offset={offsets[offsetIndex]} yaw={yaw[yawIndex]} pitch={pitch[pitchIndex]}: unity={unity.MaxPenetration} cpu={cpu.MaxPenetration}");
                                    if (unity.HasCollision && cpu.HasCollision)
                                    {
                                        contacts++;
                                        double diff = Math.Abs(unity.MaxPenetration - cpu.MaxPenetration);
                                        if (diff > maxDepthDiff)
                                        {
                                            maxDepthDiff = diff;
                                        }
                                        Assert.That(diff, Is.LessThanOrEqualTo(PenetrationToleranceMeters),
                                            $"kindA={shapes[a].Kind} kindB={shapes[b].Kind} offset={offsets[offsetIndex]} yaw={yaw[yawIndex]} pitch={pitch[pitchIndex]}: unity={unity.MaxPenetration} cpu={cpu.MaxPenetration}");
                                    }
                                    pair.UnregisterScene(id);
                                }
                            }
                        }
                    }
                }
            }

            TestContext.WriteLine(
                $"cases={cases} contacts={contacts} maxDepthDiff={maxDepthDiff.ToString("E3", CultureInfo.InvariantCulture)} m");
            Assert.That(contacts, Is.GreaterThan(0));
            Assert.That(maxDepthDiff, Is.LessThanOrEqualTo(PenetrationToleranceMeters));
        }

        [Test]
        public void CpuBackend_Performance_EmptyAndRealScene_ReportedSeparately()
        {
            nearGeometry(out IReadOnlyList<RobotColliderDescriptor> descriptors);
            var cpu = new CpuCollisionWorld();
            Assert.That(cpu.RegisterRobot(1, descriptors).IsSuccess, Is.True);
            var poses = new CorePose[6];
            for (int link = 0; link < 6; link++)
            {
                poses[link] = new CorePose(new Double3(100d + link, 0d, 0d), QuaternionD.Identity);
            }

            double emptyMs = MeasureAverageMs(cpu, poses, 2000);
            cpu.RegisterSceneObject(TableBox("table_a", 0.5d, -0.27d, 0.225d, 0.6d, 0.3d, 0.05d));
            cpu.RegisterSceneObject(TableBox("table_b", 0.5d, 0.27d, 0.225d, 0.6d, 0.3d, 0.05d));
            cpu.RegisterSceneObject(TableBox("fixture_probe", 0.28d, 0d, 0.2d, 0.16d, 0.16d, 0.16d));
            double realMs = MeasureAverageMs(cpu, poses, 2000);

            TestContext.WriteLine(
                $"CPU QueryRobot average: empty={emptyMs.ToString("F4", CultureInfo.InvariantCulture)} ms, realScene={realMs.ToString("F4", CultureInfo.InvariantCulture)} ms (budget 0.5 ms)");
            Assert.That(emptyMs, Is.LessThan(0.5d));
            Assert.That(realMs, Is.LessThan(0.5d));
        }

        private static double MeasureAverageMs(CpuCollisionWorld world, CorePose[] poses, int iterations)
        {
            for (int warmup = 0; warmup < 200; warmup++)
            {
                world.QueryRobot(1, poses);
            }
            long start = Stopwatch.GetTimestamp();
            for (int index = 0; index < iterations; index++)
            {
                world.QueryRobot(1, poses);
            }
            long end = Stopwatch.GetTimestamp();
            return (end - start) * 1000d / Stopwatch.Frequency / iterations;
        }

        private static void nearGeometry(out IReadOnlyList<RobotColliderDescriptor> descriptors)
        {
            Result<IReadOnlyList<RobotColliderDescriptor>> loaded =
                RobotColliderGeometryLoader.LoadFromModelPath("Assets/Robots/IRB1200/irb1200_5_90.json");
            Assert.That(loaded.IsSuccess, Is.True, loaded.Message);
            descriptors = loaded.Value;
        }

        private static double Next(System.Random random, double min, double max) =>
            min + (max - min) * random.NextDouble();

        private static SceneObjectDescriptor TableBox(
            string id, double x, double y, double z, double sx, double sy, double sz)
        {
            return new SceneObjectDescriptor(
                id, id, SceneObjectCategory.Table,
                CollisionShape.Box(new Double3(sx, sy, sz)), CollisionLayers.Table,
                new CorePose(new Double3(x, y, z), QuaternionD.Identity), true, 1d);
        }

        private static void CompareResult(
            string label,
            CollisionQueryResult unity,
            CollisionQueryResult cpu,
            ref int compared,
            ref double maxDepthDiff)
        {
            Assert.That(cpu.HasCollision, Is.EqualTo(unity.HasCollision),
                $"{label}: unity={unity.HasCollision}/{unity.MaxPenetration} cpu={cpu.HasCollision}/{cpu.MaxPenetration}");

            var unityByKey = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int index = 0; index < unity.Contacts.Count; index++)
            {
                ContactInfo contact = unity.Contacts[index];
                string key = contact.LinkName + "|" + contact.OtherObjectId;
                if (!unityByKey.TryGetValue(key, out double existing) || contact.Penetration > existing)
                {
                    unityByKey[key] = contact.Penetration;
                }
            }
            var cpuByKey = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int index = 0; index < cpu.Contacts.Count; index++)
            {
                ContactInfo contact = cpu.Contacts[index];
                string key = contact.LinkName + "|" + contact.OtherObjectId;
                if (!cpuByKey.TryGetValue(key, out double existing) || contact.Penetration > existing)
                {
                    cpuByKey[key] = contact.Penetration;
                }
            }

            foreach (KeyValuePair<string, double> entry in unityByKey)
            {
                Assert.That(cpuByKey.ContainsKey(entry.Key), Is.True,
                    $"{label}: CPU is missing contact {entry.Key} (depth {entry.Value})");
                double diff = Math.Abs(entry.Value - cpuByKey[entry.Key]);
                compared++;
                if (diff > maxDepthDiff)
                {
                    maxDepthDiff = diff;
                }
                Assert.That(diff, Is.LessThanOrEqualTo(PenetrationToleranceMeters),
                    $"{label}: contact {entry.Key} depth unity={entry.Value} cpu={cpuByKey[entry.Key]}");
            }
            foreach (KeyValuePair<string, double> entry in cpuByKey)
            {
                Assert.That(unityByKey.ContainsKey(entry.Key), Is.True,
                    $"{label}: Unity is missing contact {entry.Key} (depth {entry.Value})");
            }
        }

        private static void AssertClose(Double3 actual, Double3 expected, string label)
        {
            Assert.That(actual.X, Is.EqualTo(expected.X).Within(1e-12d), label + ".X");
            Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(1e-12d), label + ".Y");
            Assert.That(actual.Z, Is.EqualTo(expected.Z).Within(1e-12d), label + ".Z");
        }
    }
}
