using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.App.Framework;
using RoboSim.App.Managers.Camera;
using RoboSim.App.Managers.Simulation;
using RoboSim.App.Scenes;
using RoboSim.Bridge;
using RoboSim.Core;
using RoboSim.World.Simulation.Abstractions;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RoboSim.Tests.PlayMode
{
    /// <summary>
    /// Stage-R W10 acceptance net (PlayMode): the 0_Setup boot chain can be torn down and run
    /// again without leaking cameras, audio listeners, managers or bridge objects; the manager
    /// root initializes the five managers in the explicit prefab order; GlobalSceneMgr returns
    /// stable failure codes for invalid requests without changing scene state.
    /// </summary>
    public sealed class Phase3LifecycleTests
    {
        private const float TimeoutSeconds = 30f;

        private static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds, string what)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsTrue(condition(), "Timed out waiting for: " + what);
        }

        private static IEnumerator BootToReady(Action<ManagerRoot> onReady)
        {
            AsyncOperation load = SceneManager.LoadSceneAsync("0_Setup", LoadSceneMode.Additive);
            Assert.IsNotNull(load, "0_Setup must be registered in the build settings.");
            yield return load;

            ManagerRoot manager = null;
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (manager == null)
                {
                    manager = UnityEngine.Object.FindObjectOfType<ManagerRoot>();
                }

                if (manager != null && manager.State != null && manager.State.IsReady &&
                    !SceneManager.GetSceneByName("0_Setup").isLoaded)
                {
                    break;
                }

                yield return null;
            }

            Assert.IsNotNull(manager, "ManagerRoot was not created by 0_Setup.");
            Assert.AreEqual(AppPhase.Ready, manager.State.Phase, manager.State.FailureCode + ": " + manager.State.FailureMessage);
            onReady(manager);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.timeScale = 1f;
            Scene main = SceneManager.GetSceneByName("1_MainContent");
            if (main.IsValid() && main.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(main);
            }

            Scene setup = SceneManager.GetSceneByName("0_Setup");
            if (setup.IsValid() && setup.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(setup);
            }

            ManagerRoot[] roots = UnityEngine.Object.FindObjectsOfType<ManagerRoot>(true);
            for (int index = 0; index < roots.Length; index++)
            {
                if (roots[index] != null)
                {
                    UnityEngine.Object.Destroy(roots[index].gameObject);
                }
            }

            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator Boot_TeardownReleasesCameraAndBridge_SecondBootLeavesSingleInstances()
        {
            ManagerRoot first = null;
            yield return BootToReady(root => first = root);
            yield return null;

            GlobalSimulationMgr firstSim = first.GetComponent<GlobalSimulationMgr>();
            Assert.IsNotNull(firstSim);
            Assert.IsTrue(first.IsPersistent, "Manager root must live in DontDestroyOnLoad.");
            Assert.IsTrue(firstSim.IsBootPublished, "boot.ready + initial scenario.loaded must be published.");
            Assert.IsTrue(SceneManager.GetSceneByName("0_Setup").isLoaded == false);
            Assert.AreEqual("1_MainContent", SceneManager.GetActiveScene().name);

            // W10: explicit manager initialization order from Manager.prefab is preserved at runtime.
            var order = new List<string>();
            for (int index = 0; index < first.Managers.Count; index++)
            {
                order.Add(first.Managers[index].GetType().Name);
                Assert.IsTrue(first.Managers[index].IsInitialized, first.Managers[index].GetType().Name + " must be initialized in Ready.");
            }

            Assert.AreEqual(
                new[] { "GlobalSceneMgr", "GlobalCameraMgr", "GlobalDataMgr", "GlobalAssetsMgr", "GlobalSimulationMgr" },
                order.ToArray());

            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true).Length,
                "Boot must leave exactly one camera (the managed main camera).");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<AudioListener>(true).Length);
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<BridgeBehaviour>(true).Length);
            yield return WaitUntil(() => firstSim.Host.Clock.State == SimulationState.Running, TimeoutSeconds, "first run clock running");

            // Tear the persistent root down: every manager shuts down, the camera and bridge die with it.
            UnityEngine.Object.Destroy(first.gameObject);
            yield return null;
            yield return null;

            Assert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<ManagerRoot>(true).Length, "ManagerRoot must not survive Destroy.");
            Assert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<GlobalSimulationMgr>(true).Length);
            Assert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<GlobalCameraMgr>(true).Length);
            Assert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true).Length,
                "Managed main camera must be destroyed with the Manager root (no leak).");
            Assert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<AudioListener>(true).Length,
                "AudioListener must be destroyed with the Manager root (no leak).");
            Assert.AreEqual(0, UnityEngine.Object.FindObjectsOfType<BridgeBehaviour>(true).Length,
                "Bridge is a child of Manager.prefab and must be destroyed with it.");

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

            yield return null;

            // Second boot in the same player session: fresh manager root, still exactly one of each.
            ManagerRoot second = null;
            yield return BootToReady(root => second = root);
            yield return null;

            Assert.AreNotSame(first, second, "Second boot must create a fresh Manager root.");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<ManagerRoot>(true).Length);
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true).Length,
                "Second boot must not accumulate cameras.");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<AudioListener>(true).Length,
                "Second boot must not accumulate AudioListeners.");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<BridgeBehaviour>(true).Length,
                "Second boot must not accumulate Bridge behaviours.");

            GlobalSimulationMgr secondSim = second.GetComponent<GlobalSimulationMgr>();
            GlobalCameraMgr secondCamera = second.GetComponent<GlobalCameraMgr>();
            Assert.IsNotNull(secondSim);
            Assert.IsNotNull(secondCamera);
            Assert.IsTrue(secondSim.IsBootPublished);
            Assert.IsTrue(secondCamera.IsInitialized);
            Assert.IsNotNull(secondCamera.MainCamera);
            Assert.IsTrue(secondCamera.MainCamera.enabled, "The single managed main camera must be enabled.");
            Assert.AreEqual(GlobalCameraMgr.OrbitCameraId, secondCamera.ActiveCameraId);
            yield return WaitUntil(() => secondSim.Host.Clock.State == SimulationState.Running, TimeoutSeconds, "second run clock running");
            Assert.Greater(secondSim.TickCount, 0);
        }

        [UnityTest]
        public IEnumerator Boot_ActiveSetupScene_PresentationAndCollisionProxiesSurviveUnload()
        {
            // Built players start with 0_Setup as the active scene while managers initialize;
            // runtime objects created then must survive the boot-scene unload (issue #165).
            Scene originalActive = SceneManager.GetActiveScene();
            AsyncOperation load = SceneManager.LoadSceneAsync("0_Setup", LoadSceneMode.Additive);
            Assert.IsNotNull(load);
            yield return load;
            Assert.IsTrue(SceneManager.SetActiveScene(SceneManager.GetSceneByName("0_Setup")));

            ManagerRoot manager = null;
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (manager == null)
                {
                    manager = UnityEngine.Object.FindObjectOfType<ManagerRoot>();
                }

                if (manager != null && manager.State != null && manager.State.IsReady &&
                    !SceneManager.GetSceneByName("0_Setup").isLoaded)
                {
                    break;
                }

                yield return null;
            }

            Assert.IsNotNull(manager);
            Assert.AreEqual(AppPhase.Ready, manager.State.Phase,
                manager.State.FailureCode + ": " + manager.State.FailureMessage);
            GlobalSimulationMgr sim = manager.GetComponent<GlobalSimulationMgr>();
            Assert.IsNotNull(sim);
            Assert.IsTrue(sim.IsPresentationReady, "Presentation must be ready after boot.");
            Assert.IsNotNull(UnityEngine.Object.FindObjectOfType<RoboSim.App.Presentation.RobotView>(),
                "RobotView created during boot must survive the 0_Setup unload.");
            Assert.IsNotNull(GameObject.Find("CollisionProxy_1"),
                "Collision proxy created during boot must survive the 0_Setup unload.");

            yield return WaitUntil(() => sim.Host.Clock.State == SimulationState.Running,
                TimeoutSeconds, "clock running with setup unloaded");
            for (int frame = 0; frame < 30; frame++)
            {
                yield return null;
            }

            Assert.IsNotNull(UnityEngine.Object.FindObjectOfType<RoboSim.App.Presentation.RobotView>(),
                "RobotView must remain alive after fixed steps run.");
            Assert.IsNotNull(GameObject.Find("CollisionProxy_1"),
                "Collision proxy must remain alive after fixed steps run.");
            Assert.Greater(sim.Host.Clock.FrameIndex, 0);

            if (originalActive.IsValid() && originalActive.isLoaded)
            {
                SceneManager.SetActiveScene(originalActive);
            }
        }

        [UnityTest]
        public IEnumerator GlobalSceneMgr_InvalidRequests_ReturnStableCodesAndLeaveStateUntouched()
        {
            var managerObject = new GameObject("SceneMgr_InvalidRequests_Test");
            var sceneManager = managerObject.AddComponent<GlobalSceneMgr>();
            try
            {
                yield return sceneManager.InitRoutine();
                Assert.IsTrue(sceneManager.IsInitialized);
                Assert.IsFalse(sceneManager.IsBusy);
                Assert.AreEqual(0, sceneManager.CompletedLoads);

                SceneLoadOutcome outcome = default;
                yield return sceneManager.LoadAdditiveRoutine(string.Empty, result => outcome = result);
                Assert.AreEqual("ERR-R4-003", outcome.ErrorCode);
                Assert.IsFalse(outcome.IsSuccess);

                outcome = default;
                yield return sceneManager.LoadAdditiveRoutine("NoSuchContentScene_W10", result => outcome = result);
                Assert.AreEqual("ERR-R4-001", outcome.ErrorCode);
                Assert.IsFalse(outcome.IsSuccess);
                Assert.IsFalse(sceneManager.IsSceneLoaded("NoSuchContentScene_W10"));

                sceneManager.MarkPersistent("1_MainContent");
                Assert.AreEqual("1_MainContent", sceneManager.PersistentSceneName);

                outcome = default;
                yield return sceneManager.UnloadRoutine("1_MainContent", result => outcome = result);
                Assert.AreEqual("ERR-R4-006", outcome.ErrorCode, "The persistent scene must be protected.");
                Assert.IsFalse(outcome.IsSuccess);

                outcome = default;
                yield return sceneManager.UnloadRoutine("UnloadedScene_W10", result => outcome = result);
                Assert.AreEqual("ERR-R4-007", outcome.ErrorCode);
                Assert.IsFalse(outcome.IsSuccess);

                outcome = default;
                yield return sceneManager.UnloadRoutine(string.Empty, result => outcome = result);
                Assert.AreEqual("ERR-R4-003", outcome.ErrorCode);

                Assert.IsFalse(sceneManager.SetActiveScene("NoSuchContentScene_W10"));
                Assert.IsFalse(sceneManager.SetActiveScene(string.Empty));
                Assert.IsFalse(sceneManager.CanLoadScene(string.Empty));
                Assert.IsFalse(sceneManager.IsSceneLoaded(string.Empty));
                Assert.IsFalse(sceneManager.IsBusy, "Failed validation must never leave the manager busy.");
                Assert.AreEqual(0, sceneManager.CompletedLoads, "Failed validation must not count as a completed load.");
                Assert.AreEqual(string.Empty, sceneManager.ActiveSceneName);
            }
            finally
            {
                UnityEngine.Object.Destroy(managerObject);
            }

            yield return null;
        }
    }
}
