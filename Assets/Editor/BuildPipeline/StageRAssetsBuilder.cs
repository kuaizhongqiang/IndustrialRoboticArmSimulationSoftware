using System.Collections.Generic;
using System.IO;
using RoboSim.App.Bootstrap;
using RoboSim.App.Framework;
using RoboSim.App.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// Deterministic builder for the stage-R W4 boot assets: BootConfig asset in Resources,
    /// Manager.prefab (ManagerRoot + GlobalSceneMgr in explicit order), 0_Setup.scene (Setup +
    /// Manager prefab instance) and 1_MainContent.scene. Run from the menu or via
    /// -executeMethod RoboSim.EditorTools.StageRAssetsBuilder.BuildBootAssets.
    /// </summary>
    public static class StageRAssetsBuilder
    {
        /// <summary>Resources path of the boot configuration asset.</summary>
        public const string BootConfigAssetPath = "Assets/Resources/BootConfig.asset";
        /// <summary>Resources path of the Manager prefab.</summary>
        public const string ManagerPrefabPath = "Assets/Resources/Manager.prefab";
        /// <summary>Path of the boot scene.</summary>
        public const string SetupScenePath = "Assets/Scenes/0_Setup.scene";
        /// <summary>Path of the persistent content scene.</summary>
        public const string MainContentScenePath = "Assets/Scenes/1_MainContent.scene";

        /// <summary>Rebuilds the BootConfig asset, Manager.prefab and both boot scenes.</summary>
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

            GameObject managerPrefab = BuildManagerPrefab();
            BuildSetupScene(config, managerPrefab);
            BuildMainContentScene();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Build] Stage-R boot assets rebuilt.");
        }

        private static GameObject BuildManagerPrefab()
        {
            var managerObject = new GameObject("Manager");
            try
            {
                var root = managerObject.AddComponent<ManagerRoot>();
                var sceneManager = managerObject.AddComponent<GlobalSceneMgr>();
                root.Configure(new GlobalManagerBase[] { sceneManager });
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
