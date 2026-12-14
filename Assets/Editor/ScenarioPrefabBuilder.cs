using System;
using System.IO;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.App.Scenarios.Unity;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Unity;
using RoboSim.World.Collision.Abstractions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using CorePose = RoboSim.Core.Numerics.Pose;
using Object = UnityEngine.Object;

namespace RoboSim.Editor
{
    /// <summary>
    /// Builds the M07 scenario prefabs and preview images. Robot instances are not placed in the
    /// prefab: only the <see cref="ScenarioMount"/> installation point is stored (M07 §3).
    /// </summary>
    public static class ScenarioPrefabBuilder
    {
        private static readonly string[] ScenarioIds = { "PickAndPlace", "Welding", "Palletizing" };

        /// <summary>Rebuilds every scenario prefab and preview.</summary>
        [MenuItem("Tools/RoboSim/Build Scenario Prefabs")]
        public static void BuildAll()
        {
            var summary = new System.Text.StringBuilder();
            foreach (string id in ScenarioIds)
            {
                summary.AppendLine(Build(id));
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[M07] Prefabs: " + summary);
        }

        /// <summary>Builds one prefab; returns a one-line summary.</summary>
        public static string Build(string scenarioId)
        {
            string configPath = $"Assets/Scenarios/{scenarioId}/scenario.json";
            Result<ScenarioConfig> configResult = new ScenarioConfigLoader().Load(configPath);
            if (!configResult.IsSuccess)
            {
                return $"{scenarioId}: config failed: {configResult.Message}";
            }
            ScenarioConfig config = configResult.Value;

            var root = new GameObject(scenarioId);
            try
            {
                var scenarioRoot = root.AddComponent<ScenarioRoot>();
                scenarioRoot.ScenarioId = config.ScenarioId;
                scenarioRoot.ScenarioConfigPath = configPath;
                scenarioRoot.ModelConfigPath = ToProjectPath(config.ModelConfigPath);
                scenarioRoot.ProgramPath = ToProjectPath(config.ProgramPath);

                var mount = new GameObject("RobotMount");
                mount.transform.SetParent(root.transform, false);
                var mountComponent = mount.AddComponent<ScenarioMount>();
                mountComponent.ModelId = config.RecommendedModel;

                for (int index = 0; index < config.Objects.Count; index++)
                {
                    ScenarioObjectConfig item = config.Objects[index];
                    CorePose pose = item.IsStatic || item.TargetPose == null ? item.Pose : item.TargetPose.Value;
                    CreateBox(root.transform, item, pose);
                }

                AddCameraAndLight(root.transform, WorkcellCenter(scenarioId), CameraOffset(scenarioId));

                string prefabPath = $"Assets/Scenarios/{scenarioId}/{scenarioId}.prefab";
                Object prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                if (prefab == null)
                {
                    return $"{scenarioId}: prefab save failed.";
                }

                bool preview = TryRenderPreview((GameObject)prefab, scenarioId, WorkcellCenter(scenarioId));
                return $"{scenarioId}: prefab + {(preview ? "preview" : "no preview")}.";
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void CreateBox(Transform parent, ScenarioObjectConfig item, CorePose pose)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = item.ObjectId;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = SimulationCoordinateMapper.ToUnityPosition(pose.Position);
            box.transform.localRotation = SimulationCoordinateMapper.ToUnityRotation(pose.Rotation);
            box.transform.localScale = new Vector3(
                (float)item.Size.X, (float)item.Size.Z, (float)item.Size.Y);
            box.layer = CollisionLayers.LayerFor(item.Category);
        }

        private static Vector3 CameraOffset(string scenarioId)
        {
            // The welding workcell is small and its 4 mm root gap is only readable up close.
            return scenarioId == "Welding"
                ? new Vector3(0.95f, 0.72f, -0.95f)
                : new Vector3(1.4f, 1.1f, -1.5f);
        }

        private static void AddCameraAndLight(Transform parent, Double3 targetSimulation, Vector3 offset)
        {
            Vector3 target = SimulationCoordinateMapper.ToUnityPosition(targetSimulation);
            var cameraObject = new GameObject("PreviewCamera");
            cameraObject.transform.SetParent(parent, false);
            cameraObject.transform.position = target + offset;
            cameraObject.transform.LookAt(target);
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 45f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 50f;

            var lightObject = new GameObject("KeyLight");
            lightObject.transform.SetParent(parent, false);
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
        }

        private static bool TryRenderPreview(GameObject prefab, string scenarioId, Double3 targetSimulation)
        {
            GameObject instance = null;
            Camera camera = null;
            RenderTexture texture = null;
            Scene previewScene = default;
            System.Collections.Generic.List<(GameObject root, bool active)> deactivated = null;
            try
            {
                previewScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, previewScene);
                camera = instance.GetComponentInChildren<Camera>();
                if (camera == null)
                {
                    return false;
                }

                deactivated = new System.Collections.Generic.List<(GameObject root, bool active)>();
                for (int index = 0; index < SceneManager.sceneCount; index++)
                {
                    Scene scene = SceneManager.GetSceneAt(index);
                    if (scene == previewScene) continue;
                    foreach (GameObject sceneRoot in scene.GetRootGameObjects())
                    {
                        deactivated.Add((sceneRoot, sceneRoot.activeSelf));
                        sceneRoot.SetActive(false);
                    }
                }

                texture = new RenderTexture(512, 512, 24);
                camera.targetTexture = texture;
                camera.Render();

                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = texture;
                var image = new Texture2D(512, 512, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                image.Apply();
                RenderTexture.active = previous;

                byte[] png = image.EncodeToPNG();
                Object.DestroyImmediate(image);

                string path = $"Assets/Scenarios/{scenarioId}/Preview.png";
                File.WriteAllBytes(path, png);
                AssetDatabase.ImportAsset(path);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[M07] Preview for {scenarioId} failed: {exception.Message}");
                return false;
            }
            finally
            {
                if (deactivated != null)
                {
                    for (int index = 0; index < deactivated.Count; index++)
                    {
                        if (deactivated[index].root != null)
                        {
                            deactivated[index].root.SetActive(deactivated[index].active);
                        }
                    }
                }
                if (camera != null) camera.targetTexture = null;
                if (texture != null) Object.DestroyImmediate(texture);
                if (instance != null) Object.DestroyImmediate(instance);
                if (previewScene.IsValid()) EditorSceneManager.CloseScene(previewScene, true);
            }
        }

        private static Double3 WorkcellCenter(string scenarioId)
        {
            switch (scenarioId)
            {
                case "PickAndPlace": return new Double3(0.5d, 0d, 0.30d);
                case "Welding": return new Double3(0.58d, 0.03d, 0.22d);
                default: return new Double3(0.90d, 0d, 0.45d);
            }
        }

        private static string ToProjectPath(string absoluteOrRelative)
        {
            if (string.IsNullOrEmpty(absoluteOrRelative))
            {
                return absoluteOrRelative;
            }
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            string normalizedRoot = Path.GetFullPath(projectRoot).Replace('\\', '/') + "/";
            string normalized = Path.GetFullPath(absoluteOrRelative).Replace('\\', '/');
            return normalized.StartsWith(normalizedRoot, StringComparison.Ordinal)
                ? normalized.Substring(normalizedRoot.Length)
                : normalized;
        }
    }
}
