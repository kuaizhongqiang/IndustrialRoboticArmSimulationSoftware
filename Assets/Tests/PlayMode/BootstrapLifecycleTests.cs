using System.Collections;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.App.Framework;
using RoboSim.App.Scenes;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RoboSim.Tests.PlayMode
{
    /// <summary>
    /// Stage-R W4 PlayMode acceptance: the 0_Setup boot chain initializes managers in explicit
    /// order, additively loads and activates 1_MainContent, publishes the ready state on the
    /// persistent Manager root and unloads 0_Setup; failure paths stop in Failed with a code.
    /// </summary>
    public sealed class BootstrapLifecycleTests
    {
        private const float TimeoutSeconds = 20f;

        private static IEnumerator WaitUntil(System.Func<bool> condition, float timeoutSeconds, string what)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsTrue(condition(), "Timed out waiting for: " + what);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Scene main = SceneManager.GetSceneByName("1_MainContent");
            if (main.IsValid() && main.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(main);
            }

            Scene setupScene = SceneManager.GetSceneByName("0_Setup");
            if (setupScene.IsValid() && setupScene.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(setupScene);
            }

            ManagerRoot[] roots = Object.FindObjectsOfType<ManagerRoot>(true);
            for (int index = 0; index < roots.Length; index++)
            {
                if (roots[index] != null)
                {
                    Object.Destroy(roots[index].gameObject);
                }
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator Boot_SetupScene_LoadsMainContentActivatesItAndUnloadsSetup()
        {
            Scene originalActive = SceneManager.GetActiveScene();
            AsyncOperation load = SceneManager.LoadSceneAsync("0_Setup", LoadSceneMode.Additive);
            Assert.IsNotNull(load, "0_Setup must be registered in the build settings.");
            yield return load;

            ManagerRoot manager = null;
            yield return WaitUntil(() =>
            {
                if (manager == null)
                {
                    GameObject found = GameObject.Find("Manager");
                    if (found != null)
                    {
                        manager = found.GetComponent<ManagerRoot>();
                    }
                }

                return manager != null && manager.State != null && manager.State.IsReady
                       && !SceneManager.GetSceneByName("0_Setup").isLoaded;
            }, TimeoutSeconds, "boot to Ready and 0_Setup unloaded");
            yield return null;

            Assert.IsNotNull(manager);
            AppState state = manager.State;
            Assert.AreEqual(AppPhase.Ready, state.Phase, state.FailureCode + ": " + state.FailureMessage);
            Assert.IsTrue(state.IsReady);
            Assert.AreEqual(string.Empty, state.FailureCode);
            Assert.GreaterOrEqual(state.BootSeconds, 0d);

            Assert.IsTrue(manager.IsPersistent, "Manager root must survive the boot scene unload.");
            Assert.AreEqual("1_MainContent", SceneManager.GetActiveScene().name);
            Assert.IsFalse(SceneManager.GetSceneByName("0_Setup").isLoaded, "0_Setup must be unloaded after boot.");

            GlobalSceneMgr sceneManager = manager.GetComponent<GlobalSceneMgr>();
            Assert.IsNotNull(sceneManager);
            Assert.IsTrue(sceneManager.IsInitialized);
            Assert.IsFalse(sceneManager.IsBusy);
            Assert.IsTrue(sceneManager.IsSceneLoaded("1_MainContent"));
            Assert.AreEqual("1_MainContent", sceneManager.ActiveSceneName);
            Assert.AreEqual("1_MainContent", sceneManager.PersistentSceneName);
            Assert.GreaterOrEqual(sceneManager.CompletedLoads, 1);

            if (originalActive.IsValid() && originalActive.isLoaded)
            {
                SceneManager.SetActiveScene(originalActive);
            }
        }

        [UnityTest]
        public IEnumerator Boot_InvalidContentScene_FailsWithCodeAndLoadsNothing()
        {
            var config = ScriptableObject.CreateInstance<BootConfig>();
            config.Configure("Robots/IRB1200/irb1200_5_90.json", 1, string.Empty, "NoSuchContentScene", true);

            var managerObject = new GameObject("Manager_InvalidContentTest");
            var sceneManager = managerObject.AddComponent<GlobalSceneMgr>();
            var root = managerObject.AddComponent<ManagerRoot>();
            root.Configure(new GlobalManagerBase[] { sceneManager });

            var setupObject = new GameObject("Setup_InvalidContentTest");
            var setup = setupObject.AddComponent<Setup>();
            setup.Configure(config, root);
            yield return null;
            Assert.IsNotNull(root.State);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[Setup\] ERR-R4-001:"));
            setup.BeginBoot();

            yield return WaitUntil(() => setup.State == SetupState.Failed, TimeoutSeconds, "Setup failure state");

            Assert.AreEqual("ERR-R4-001", setup.FailureCode);
            StringAssert.Contains("NoSuchContentScene", setup.FailureMessage);
            Assert.AreEqual(AppPhase.Failed, root.State.Phase);
            Assert.AreEqual("ERR-R4-001", root.State.FailureCode);
            Assert.IsFalse(root.State.IsReady);
            Assert.IsFalse(SceneManager.GetSceneByName("NoSuchContentScene").IsValid());
            Assert.IsFalse(sceneManager.IsSceneLoaded("1_MainContent"));
            Assert.IsFalse(sceneManager.IsBusy);
            Assert.IsTrue(sceneManager.IsInitialized);

            Object.Destroy(setupObject);
            Object.Destroy(managerObject);
            Object.Destroy(config);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Boot_MissingManagerRoot_FailsWithCode()
        {
            var config = ScriptableObject.CreateInstance<BootConfig>();
            config.Configure("Robots/IRB1200/irb1200_5_90.json", 1, string.Empty, "1_MainContent", true);

            var setupObject = new GameObject("Setup_MissingManagerTest");
            var setup = setupObject.AddComponent<Setup>();
            setup.Configure(config, null);
            yield return null;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[Setup\] ERR-R4-011:"));
            setup.BeginBoot();

            yield return WaitUntil(() => setup.State == SetupState.Failed, TimeoutSeconds, "Setup failure state");
            Assert.AreEqual("ERR-R4-011", setup.FailureCode);
            Assert.IsFalse(SceneManager.GetSceneByName("1_MainContent").isLoaded);

            Object.Destroy(setupObject);
            Object.Destroy(config);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Boot_SceneManagerProtectsPersistentScene()
        {
            var managerObject = new GameObject("Manager_PersistentGuardTest");
            var sceneManager = managerObject.AddComponent<GlobalSceneMgr>();
            var root = managerObject.AddComponent<ManagerRoot>();
            root.Configure(new GlobalManagerBase[] { sceneManager });
            yield return sceneManager.InitRoutine();
            Assert.IsTrue(sceneManager.IsInitialized);

            sceneManager.MarkPersistent("1_MainContent");
            SceneLoadOutcome outcome = default;
            bool done = false;
            yield return sceneManager.UnloadRoutine("1_MainContent", result =>
            {
                outcome = result;
                done = true;
            });

            Assert.IsTrue(done);
            Assert.IsFalse(outcome.IsSuccess);
            Assert.AreEqual("ERR-R4-006", outcome.ErrorCode);
            Assert.IsFalse(sceneManager.IsBusy);

            Object.Destroy(managerObject);
            yield return null;
        }
    }
}
