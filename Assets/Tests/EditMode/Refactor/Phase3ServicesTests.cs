using System.Collections;
using NUnit.Framework;
using RoboSim.App.Framework;
using RoboSim.App.Scenes;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoboSim.Tests.EditMode.Refactor
{
    /// <summary>
    /// Stage-R W10 EditMode service tests: GlobalSceneMgr state logic (persistent protection,
    /// validation failure codes, no busy/completed side effects on rejected requests) and the
    /// AppState terminal-failure facts. Driven synchronously — validation paths never start a
    /// Unity scene operation.
    /// </summary>
    public sealed class Phase3ServicesTests
    {
        private static void Drive(IEnumerator routine)
        {
            while (routine.MoveNext())
            {
                if (routine.Current is IEnumerator nested)
                {
                    Drive(nested);
                }
            }
        }

        private static SceneLoadOutcome CaptureLoad(GlobalSceneMgr manager, string sceneName)
        {
            SceneLoadOutcome outcome = default;
            Drive(manager.LoadAdditiveRoutine(sceneName, result => outcome = result));
            return outcome;
        }

        private static SceneLoadOutcome CaptureUnload(GlobalSceneMgr manager, string sceneName)
        {
            SceneLoadOutcome outcome = default;
            Drive(manager.UnloadRoutine(sceneName, result => outcome = result));
            return outcome;
        }

        [Test]
        public void GlobalSceneMgr_Init_StartsIdleWithNoNamedActiveScene()
        {
            var managerObject = new GameObject("GlobalSceneMgr_Init_EditModeTest");
            try
            {
                var manager = managerObject.AddComponent<GlobalSceneMgr>();
                Drive(manager.InitRoutine());
                Assert.IsTrue(manager.IsInitialized);
                Assert.IsFalse(manager.IsBusy);
                Assert.AreEqual(0, manager.CompletedLoads);
                Assert.AreEqual(string.Empty, manager.PersistentSceneName);
                Assert.AreEqual(string.Empty, manager.ActiveSceneName);
            }
            finally
            {
                Object.DestroyImmediate(managerObject);
            }
        }

        [Test]
        public void GlobalSceneMgr_LoadInvalidRequests_FailWithStableCodesAndNoBusyState()
        {
            var managerObject = new GameObject("GlobalSceneMgr_LoadInvalid_EditModeTest");
            try
            {
                var manager = managerObject.AddComponent<GlobalSceneMgr>();
                Drive(manager.InitRoutine());

                SceneLoadOutcome empty = CaptureLoad(manager, string.Empty);
                Assert.IsFalse(empty.IsSuccess);
                Assert.AreEqual("ERR-R4-003", empty.ErrorCode);
                Assert.AreEqual(string.Empty, empty.SceneName);

                SceneLoadOutcome missing = CaptureLoad(manager, "NoSuchContentScene_W10EditMode");
                Assert.IsFalse(missing.IsSuccess);
                Assert.AreEqual("ERR-R4-001", missing.ErrorCode);
                Assert.AreEqual("NoSuchContentScene_W10EditMode", missing.SceneName);
                StringAssert.Contains("NoSuchContentScene_W10EditMode", missing.Message);

                Assert.IsFalse(manager.IsBusy);
                Assert.AreEqual(0, manager.CompletedLoads);
                Assert.IsFalse(manager.IsSceneLoaded("NoSuchContentScene_W10EditMode"));
                Assert.IsFalse(manager.CanLoadScene(string.Empty));
                Assert.IsFalse(manager.IsSceneLoaded(string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(managerObject);
            }
        }

        [Test]
        public void GlobalSceneMgr_UnloadPersistentOrUnknownScene_FailsWithoutChangingCounters()
        {
            var managerObject = new GameObject("GlobalSceneMgr_UnloadInvalid_EditModeTest");
            try
            {
                var manager = managerObject.AddComponent<GlobalSceneMgr>();
                Drive(manager.InitRoutine());

                manager.MarkPersistent("1_MainContent");
                Assert.AreEqual("1_MainContent", manager.PersistentSceneName);

                SceneLoadOutcome persistent = CaptureUnload(manager, "1_MainContent");
                Assert.IsFalse(persistent.IsSuccess);
                Assert.AreEqual("ERR-R4-006", persistent.ErrorCode);
                StringAssert.Contains("1_MainContent", persistent.Message);

                SceneLoadOutcome empty = CaptureUnload(manager, string.Empty);
                Assert.IsFalse(empty.IsSuccess);
                Assert.AreEqual("ERR-R4-003", empty.ErrorCode);

                SceneLoadOutcome notLoaded = CaptureUnload(manager, "UnloadedScene_W10EditMode");
                Assert.IsFalse(notLoaded.IsSuccess);
                Assert.AreEqual("ERR-R4-007", notLoaded.ErrorCode);
                Assert.AreEqual("UnloadedScene_W10EditMode", notLoaded.SceneName);

                Assert.IsFalse(manager.IsBusy, "Rejected unloads must never leave the manager busy.");
                Assert.AreEqual(0, manager.CompletedLoads);
                Assert.AreEqual("1_MainContent", manager.PersistentSceneName, "Rejected unloads must keep the persistent mark.");
            }
            finally
            {
                Object.DestroyImmediate(managerObject);
            }
        }

        [Test]
        public void GlobalSceneMgr_SetActiveScene_UnknownOrEmpty_ReturnsFalseAndKeepsState()
        {
            var managerObject = new GameObject("GlobalSceneMgr_SetActive_EditModeTest");
            try
            {
                var manager = managerObject.AddComponent<GlobalSceneMgr>();
                Drive(manager.InitRoutine());
                Assert.IsFalse(manager.SetActiveScene("NoSuchContentScene_W10EditMode"));
                Assert.IsFalse(manager.SetActiveScene(string.Empty));
                Assert.AreEqual(string.Empty, manager.ActiveSceneName);
                Assert.IsFalse(SceneManager.GetSceneByName("NoSuchContentScene_W10EditMode").IsValid());
            }
            finally
            {
                Object.DestroyImmediate(managerObject);
            }
        }

        [Test]
        public void AppState_FailureAfterReady_IsTerminalAndNotReady()
        {
            var state = new AppState();
            state.MarkBooting();
            state.MarkLoadingContent();
            state.MarkReady(0.75d);
            Assert.IsTrue(state.IsReady);
            state.MarkFailed("ERR-R7-301", "BootConfig missing");
            Assert.AreEqual(AppPhase.Failed, state.Phase);
            Assert.IsFalse(state.IsReady);
            Assert.AreEqual("ERR-R7-301", state.FailureCode);
            Assert.AreEqual("BootConfig missing", state.FailureMessage);
            Assert.AreEqual(0.75d, state.BootSeconds);

            // Idempotent disposal keeps the terminal phase and does not throw on repeated calls.
            state.Dispose();
            state.Dispose();
            Assert.AreEqual(AppPhase.Disposed, state.Phase);
            Assert.IsFalse(state.IsReady);
        }
    }
}
