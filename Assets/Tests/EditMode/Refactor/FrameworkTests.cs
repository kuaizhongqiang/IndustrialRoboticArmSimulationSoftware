using System;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.App.Framework;
using RoboSim.App.Scenes;
using UnityEditor;
using UnityEngine;

namespace RoboSim.Tests.EditMode.Refactor
{
    /// <summary>Stage-R W4 tests: framework lifecycle primitives and boot assets.</summary>
    public sealed class FrameworkTests
    {
        private sealed class CountingService : SingletonBase
        {
            public int InitCount;
            public int DisposeCount;

            protected override void OnInit() => InitCount++;

            protected override void OnDispose() => DisposeCount++;
        }

        [Test]
        public void SingletonBase_InitAndDisposeTwice_RunsHooksOnce()
        {
            var service = new CountingService();
            Assert.IsFalse(service.IsInitialized);
            service.Init();
            service.Init();
            Assert.IsTrue(service.IsInitialized);
            Assert.AreEqual(1, service.InitCount);
            service.Dispose();
            service.Dispose();
            Assert.AreEqual(1, service.DisposeCount);
            Assert.IsFalse(service.IsInitialized);
            Assert.IsTrue(service.IsDisposed);
        }

        [Test]
        public void SingletonBase_InitAfterDispose_ThrowsObjectDisposed()
        {
            var service = new CountingService();
            service.Init();
            service.Dispose();
            Assert.Throws<ObjectDisposedException>(() => service.Init());
        }

        [Test]
        public void AppState_Transitions_ExposeReadOnlyBootFacts()
        {
            var state = new AppState();
            Assert.AreEqual(AppPhase.Created, state.Phase);
            Assert.IsFalse(state.IsReady);
            state.MarkBooting();
            Assert.AreEqual(AppPhase.Booting, state.Phase);
            state.MarkLoadingContent();
            Assert.AreEqual(AppPhase.LoadingContent, state.Phase);
            state.MarkReady(1.25d);
            Assert.IsTrue(state.IsReady);
            Assert.AreEqual(1.25d, state.BootSeconds);
            state.MarkFailed("ERR-TEST", "boom");
            Assert.AreEqual(AppPhase.Failed, state.Phase);
            Assert.AreEqual("ERR-TEST", state.FailureCode);
            Assert.AreEqual("boom", state.FailureMessage);
            state.Dispose();
            state.Dispose();
            Assert.AreEqual(AppPhase.Disposed, state.Phase);
        }

        [Test]
        public void BootAssets_Exist_WithExpectedWiring()
        {
            BootConfig config = AssetDatabase.LoadAssetAtPath<BootConfig>(StageRAssetsBuilderConstants.BootConfigAssetPath);
            Assert.IsNotNull(config);
            Assert.AreEqual("1_MainContent", config.ContentSceneKey);
            Assert.AreEqual(1, config.RobotId);
            Assert.IsNotEmpty(config.ModelConfigKey);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(StageRAssetsBuilderConstants.ManagerPrefabPath);
            Assert.IsNotNull(prefab);
            ManagerRoot root = prefab.GetComponent<ManagerRoot>();
            Assert.IsNotNull(root);
            Assert.IsInstanceOf<GlobalSceneMgr>(root.Managers[0]);
            Assert.IsNotNull(prefab.GetComponent<GlobalSceneMgr>());

            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/0_Setup.scene") != null);
            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/1_MainContent.scene") != null);
        }
    }

    /// <summary>Single source of asset paths for the stage-R edit mode assertions.</summary>
    internal static class StageRAssetsBuilderConstants
    {
        internal const string BootConfigAssetPath = "Assets/Resources/BootConfig.asset";
        internal const string ManagerPrefabPath = "Assets/Resources/Manager.prefab";
    }
}
