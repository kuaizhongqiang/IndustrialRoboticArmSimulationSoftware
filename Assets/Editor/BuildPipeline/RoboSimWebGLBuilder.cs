using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RoboSim.EditorTools
{
    /// <summary>
    /// Stage-R build entry points (W1): configures the Addressables groups (local deployment, no
    /// content update), builds the Addressables content for WebGL and builds/stages the WebGL
    /// player so the catalog, bundles and StreamingAssets JSON ship together.
    /// Reproducible from the editor menu (RoboSim/Build/*) or batch mode
    /// (-executeMethod RoboSim.EditorTools.RoboSimWebGLBuilder.BuildAll).
    /// </summary>
    public static class RoboSimWebGLBuilder
    {
        private const string OutputDir = "BuildTools/WebGL";
        private const string WebStagingDir = "web/assets/WebGL";
        private const string PlayerDirectoryName = "Build";
        private const string PlayerBaseName = "Build";

        private static readonly (string Group, string AssetPath, string Address)[] AddressableEntries =
        {
            ("Robots", "Assets/Robots/IRB1200/IRB1200.prefab", "robots/irb1200"),
            ("Robots", "Assets/Robots/IRB2600/IRB2600.prefab", "robots/irb2600"),
            ("Scenarios", "Assets/Scenarios/PickAndPlace/PickAndPlace.prefab", "scenarios/pickandplace"),
            ("Scenarios", "Assets/Scenarios/Welding/Welding.prefab", "scenarios/welding"),
            ("Scenarios", "Assets/Scenarios/Palletizing/Palletizing.prefab", "scenarios/palletizing"),
            ("Environment", "Assets/Scenes/RobotPreview.scene", "environments/factory"),
        };

        private static readonly string[] GroupOrder = { "Robots", "Scenarios", "Environment" };

        /// <summary>Creates/updates the Addressables settings and groups idempotently.</summary>
        [MenuItem("RoboSim/Build/Configure Addressables")]
        public static void ConfigureAddressables()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null)
            {
                throw new InvalidOperationException("Addressables settings could not be created.");
            }

            foreach (string groupName in GroupOrder)
            {
                AddressableAssetGroup group = settings.FindGroup(groupName);
                if (group == null)
                {
                    group = settings.CreateGroup(
                        groupName, false, false, false, null,
                        typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema));
                }

                BundledAssetGroupSchema schema = group.GetSchema<BundledAssetGroupSchema>();
                if (schema == null)
                {
                    schema = group.AddSchema<BundledAssetGroupSchema>();
                }

                schema.BuildPath.SetVariableByName(settings, AddressableAssetSettings.kLocalBuildPath);
                schema.LoadPath.SetVariableByName(settings, AddressableAssetSettings.kLocalLoadPath);
                schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
                schema.BundleNaming = BundledAssetGroupSchema.BundleNamingStyle.FileNameHash;
                schema.IncludeAddressInCatalog = true;
                schema.IncludeLabelsInCatalog = true;

                ContentUpdateGroupSchema contentUpdate = group.GetSchema<ContentUpdateGroupSchema>();
                if (contentUpdate == null)
                {
                    contentUpdate = group.AddSchema<ContentUpdateGroupSchema>();
                }

                contentUpdate.StaticContent = true;
            }

            // Local deployment only: no remote catalog, no content update workflow (Q27).
            settings.BuildRemoteCatalog = false;
            settings.DisableCatalogUpdateOnStartup = true;
            settings.ContentStateBuildPath = string.Empty;
            settings.OverridePlayerVersion = "1.0.0";

            foreach ((string groupName, string assetPath, string address) in AddressableEntries)
            {
                string guid = AssetDatabase.AssetPathToGUID(assetPath);
                if (string.IsNullOrEmpty(guid))
                {
                    throw new InvalidOperationException("Addressable asset not found: " + assetPath);
                }

                AddressableAssetGroup group = settings.FindGroup(groupName);
                AddressableAssetEntry entry = settings.CreateOrMoveEntry(guid, group, false, false);
                entry.address = address;
                entry.SetLabel("robosim." + groupName.ToLowerInvariant(), true, false);
            }

            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, true);
            AssetDatabase.SaveAssets();
            Debug.Log("[Build] Addressables configured: " + AddressableEntries.Length + " entries in 3 groups (local).");
        }

        /// <summary>Builds the Addressables content for the active build target.</summary>
        [MenuItem("RoboSim/Build/Build Addressables Content")]
        public static void BuildAddressablesContent()
        {
            ConfigureAddressables();
            AddressableAssetSettings.BuildPlayerContent(out AddressablesPlayerBuildResult result);
            if (!string.IsNullOrEmpty(result.Error))
            {
                throw new InvalidOperationException("Addressables content build failed: " + result.Error);
            }

            Debug.Log("[Build] Addressables content built: " + result.Duration + "s, output=" + result.OutputPath);
        }

        /// <summary>Switches the active build target to WebGL when needed.</summary>
        public static void EnsureWebGLTarget()
        {
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.WebGL)
            {
                return;
            }

            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL))
            {
                throw new InvalidOperationException("Switching the active build target to WebGL failed.");
            }
        }

        /// <summary>Builds the WebGL player into BuildTools/WebGL and stages it for web/.</summary>
        [MenuItem("RoboSim/Build/Build WebGL Player")]
        public static void BuildWebGLPlayer()
        {
            EnsureWebGLTarget();
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string outputDir = Path.Combine(projectRoot, OutputDir);
            Directory.CreateDirectory(outputDir);

            string[] scenes = EditorBuildSettings.scenes
                .Where(scene => scene.enabled && !string.IsNullOrEmpty(scene.path))
                .Select(scene => scene.path)
                .ToArray();
            if (scenes.Length == 0)
            {
                throw new InvalidOperationException("No enabled scenes in EditorBuildSettings.");
            }

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                // Unity treats locationPathName as the output folder and writes Build/WebGL.*,
                // StreamingAssets/, TemplateData/ and index.html beneath it.
                locationPathName = outputDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "WebGL build failed: " + report.summary.result + " (" + report.summary.totalErrors + " errors)");
            }

            Debug.Log("[Build] WebGL player built: " + report.summary.totalSize + " bytes, " +
                      report.summary.totalTime + ", scenes=" + string.Join(",", scenes));
            StageWebAssets(projectRoot);
        }

        /// <summary>Builds Addressables content and then the WebGL player, in that order.</summary>
        public static void BuildAll()
        {
            EnsureWebGLTarget();
            BuildAddressablesContent();
            BuildWebGLPlayer();
        }

        /// <summary>
        /// Copies the player output into web/assets/WebGL using the file names the front end
        /// expects (Build.loader.js / Build.data / Build.framework.js / Build.wasm) together with
        /// StreamingAssets (which now contains aa/ catalog + bundles and the small JSON configs).
        /// </summary>
        public static void StageWebAssets(string projectRoot = null)
        {
            projectRoot = projectRoot ?? Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string sourcePlayerDir = Path.Combine(projectRoot, OutputDir, PlayerDirectoryName);
            string stagingDir = Path.Combine(projectRoot, WebStagingDir);
            if (!Directory.Exists(sourcePlayerDir))
            {
                throw new DirectoryNotFoundException("WebGL player output not found: " + sourcePlayerDir);
            }

            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, true);
            }

            Directory.CreateDirectory(stagingDir);

            foreach (string sourceFile in Directory.GetFiles(sourcePlayerDir))
            {
                string fileName = Path.GetFileName(sourceFile);
                string extension = Path.GetExtension(fileName);
                string targetName;
                if (fileName.StartsWith("WebGL", StringComparison.OrdinalIgnoreCase))
                {
                    // WebGL.loader.js -> Build.loader.js
                    targetName = PlayerBaseName + fileName.Substring("WebGL".Length);
                }
                else
                {
                    targetName = fileName;
                }

                File.Copy(sourceFile, Path.Combine(stagingDir, targetName), true);
            }

            string sourceStreaming = Path.Combine(projectRoot, OutputDir, "StreamingAssets");
            if (Directory.Exists(sourceStreaming))
            {
                CopyDirectory(sourceStreaming, Path.Combine(stagingDir, "StreamingAssets"));
            }

            Debug.Log("[Build] Staged WebGL player into " + WebStagingDir);
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
            }

            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(destination, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, true);
            }
        }
    }
}
