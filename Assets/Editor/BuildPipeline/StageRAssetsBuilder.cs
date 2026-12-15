using System.Collections.Generic;
using System.IO;
using Cinemachine;
using RoboSim.App.Bootstrap;
using RoboSim.App.Framework;
using RoboSim.App.Managers.Assets;
using RoboSim.App.Managers.Camera;
using RoboSim.App.Managers.Data;
using RoboSim.App.Managers.Simulation;
using RoboSim.App.Scenes;
using RoboSim.Bridge;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// Deterministic builder for the stage-R boot assets: BootConfig asset in Resources,
    /// MainCamera.prefab (Camera + CinemachineBrain + AudioListener), Manager.prefab
    /// (ManagerRoot + GlobalSceneMgr, GlobalCameraMgr, GlobalDataMgr, GlobalAssetsMgr,
    /// GlobalSimulationMgr in explicit order + child Bridge), 0_Setup.scene (Setup + Manager
    /// prefab instance) and 1_MainContent.scene. Phase 2 integration: the boot chain 0_Setup is
    /// first in the build settings and the legacy SampleScene is disabled (kept until W12).
    /// Run from the menu or via -executeMethod RoboSim.EditorTools.StageRAssetsBuilder.BuildBootAssets.
    /// </summary>
    public static class StageRAssetsBuilder
    {
        /// <summary>Resources path of the boot configuration asset.</summary>
        public const string BootConfigAssetPath = "Assets/Resources/BootConfig.asset";
        /// <summary>Resources path of the Manager prefab.</summary>
        public const string ManagerPrefabPath = "Assets/Resources/Manager.prefab";
        /// <summary>Resources path of the main camera prefab (W5).</summary>
        public const string MainCameraPrefabPath = "Assets/Resources/MainCamera.prefab";
        /// <summary>Path of the boot scene.</summary>
        public const string SetupScenePath = "Assets/Scenes/0_Setup.scene";
        /// <summary>Path of the persistent content scene.</summary>
        public const string MainContentScenePath = "Assets/Scenes/1_MainContent.scene";
        /// <summary>Legacy sample scene; disabled in the build settings in Phase 2, deleted in W12.</summary>
        public const string LegacySampleScenePath = "Assets/Scenes/SampleScene.scene";

        /// <summary>Rebuilds the main camera prefab, BootConfig asset, Manager.prefab and both boot scenes.</summary>
        [MenuItem("RoboSim/Build/Stage R - Rebuild Boot Assets")]
        public static void BuildBootAssets()
        {
            EnsureFolder("Assets/Resources");
            EnsureFolder("Assets/Scenes");

            BootConfig config = AssetDatabase.LoadAssetAtPath<BootConfig>(BootConfigAssetPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<BootConfig>();
                AssetDatabase.CreateAsset(config, BootConfigAssetPath);
            }

            BuildMainCameraPrefab();
            GameObject managerPrefab = BuildManagerPrefab(config);
            BuildSetupScene(config, managerPrefab);
            BuildMainContentScene();
            EnsureBootScenesFirst();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Build] Stage-R boot assets rebuilt.");
        }

        private static GameObject BuildMainCameraPrefab()
        {
            var cameraObject = new GameObject("MainCamera");
            try
            {
                cameraObject.tag = "MainCamera";
                Camera camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.fieldOfView = 60f;
                camera.nearClipPlane = 0.03f;
                camera.farClipPlane = 1000f;
                cameraObject.AddComponent<AudioListener>();
                var brain = cameraObject.AddComponent<CinemachineBrain>();
                brain.m_DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f);
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(cameraObject, MainCameraPrefabPath);
                if (prefab == null)
                {
                    throw new System.InvalidOperationException("Failed to save " + MainCameraPrefabPath);
                }

                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(cameraObject);
            }
        }

        private static GameObject BuildManagerPrefab(BootConfig config)
        {
            var managerObject = new GameObject("Manager");
            try
            {
                var root = managerObject.AddComponent<ManagerRoot>();
                var sceneManager = managerObject.AddComponent<GlobalSceneMgr>();
                var cameraManager = managerObject.AddComponent<GlobalCameraMgr>();
                var dataManager = managerObject.AddComponent<GlobalDataMgr>();
                var assetsManager = managerObject.AddComponent<GlobalAssetsMgr>();
                var simulationManager = managerObject.AddComponent<GlobalSimulationMgr>();

                var bridgeObject = new GameObject(BridgeBehaviour.BridgeObjectName);
                bridgeObject.transform.SetParent(managerObject.transform, false);
                var bridge = bridgeObject.AddComponent<BridgeBehaviour>();

                GameObject mainCameraPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainCameraPrefabPath);
                cameraManager.Configure(mainCameraPrefab);
                simulationManager.Configure(config, dataManager, assetsManager, bridge, cameraManager);
                root.Configure(new GlobalManagerBase[]
                {
                    sceneManager, cameraManager, dataManager, assetsManager, simulationManager,
                });

                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(managerObject, ManagerPrefabPath);
                if (prefab == null)
                {
                    throw new System.InvalidOperationException("Failed to save " + ManagerPrefabPath);
                }

                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(managerObject);
            }
        }

        private static void BuildSetupScene(BootConfig config, GameObject managerPrefab)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var managerInstance = (GameObject)PrefabUtility.InstantiatePrefab(managerPrefab);
            managerInstance.name = "Manager";
            var managerRoot = managerInstance.GetComponent<ManagerRoot>();

            var setupObject = new GameObject("Setup");
            var setup = setupObject.AddComponent<Setup>();
            setup.Configure(config, managerRoot, true);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, SetupScenePath))
            {
                throw new System.InvalidOperationException("Failed to save " + SetupScenePath);
            }

            AddSceneToBuildSettings(SetupScenePath);
        }

        private static void BuildMainContentScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, MainContentScenePath))
            {
                throw new System.InvalidOperationException("Failed to save " + MainContentScenePath);
            }

            AddSceneToBuildSettings(MainContentScenePath);
        }

        private static void AddSceneToBuildSettings(string scenePath)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int index = 0; index < scenes.Count; index++)
            {
                if (scenes[index].path == scenePath)
                {
                    scenes[index].enabled = true;
                    EditorBuildSettings.scenes = scenes.ToArray();
                    return;
                }
            }

            scenes.Add(new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        /// <summary>
        /// Phase 2 entry switch: 0_Setup is build index 0, 1_MainContent follows; every other
        /// scene keeps its relative order. The legacy SampleScene stays on disk (W12 cleanup) but
        /// is disabled in the build settings so the old SimulationBootstrap entry is not shipped.
        /// </summary>
        private static void EnsureBootScenesFirst()
        {
            var existing = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            EditorBuildSettingsScene setup = null;
            EditorBuildSettingsScene content = null;
            var others = new List<EditorBuildSettingsScene>();
            for (int index = 0; index < existing.Count; index++)
            {
                EditorBuildSettingsScene entry = existing[index];
                if (entry.path == SetupScenePath)
                {
                    setup = entry;
                }
                else if (entry.path == MainContentScenePath)
                {
                    content = entry;
                }
                else
                {
                    if (entry.path == LegacySampleScenePath)
                    {
                        entry.enabled = false;
                    }

                    others.Add(entry);
                }
            }

            var ordered = new List<EditorBuildSettingsScene>();
            if (setup != null)
            {
                setup.enabled = true;
                ordered.Add(setup);
            }

            if (content != null)
            {
                content.enabled = true;
                ordered.Add(content);
            }

            ordered.AddRange(others);
            EditorBuildSettings.scenes = ordered.ToArray();
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string name = Path.GetFileName(folder);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolder(parent);
            }

            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
