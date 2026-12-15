using System;
using System.Collections;
using System.Collections.Generic;
using Cinemachine;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.App.Camera;
using RoboSim.App.Framework;
using RoboSim.App.Managers.Assets;
using RoboSim.App.Managers.Camera;
using RoboSim.App.Managers.Data;
using RoboSim.App.Managers.Simulation;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core;
using RoboSim.Core.Numerics;
using RoboSim.World.Simulation.Abstractions;
using RoboSim.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RoboSim.Tests.PlayMode
{
    /// <summary>
    /// Stage-R Phase 2 PlayMode acceptance: the 0_Setup chain initializes the W5–W8 managers,
    /// creates the persistent Cinemachine main camera, starts the simulation through the new
    /// GlobalSimulationMgr (SimulationBootstrap removed), routes camera.set to the orbit virtual
    /// camera, switches scenarios asynchronously, and the W8 bridge flushes merged streams via a
    /// coroutine without any Update polling.
    /// </summary>
    public sealed class Phase2RuntimeTests
    {
        private const float TimeoutSeconds = 30f;

        private readonly List<GameObject> _spawned = new List<GameObject>();

        private sealed class RecordingTransport : IBridgeTransport
        {
            public readonly List<string> Sent = new List<string>();
            public bool IsAttached => true;
            public void Send(string json) => Sent.Add(json);
        }

        private static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds, string what)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.IsTrue(condition(), "Timed out waiting for: " + what);
        }

        private static JObject FindEnvelope(RecordingTransport transport, string type, string id = null, string scenarioId = null)
        {
            for (int index = 0; index < transport.Sent.Count; index++)
            {
                JObject envelope = JObject.Parse(transport.Sent[index]);
                if ((string)envelope["type"] != type)
                {
                    continue;
                }

                JObject payload = envelope["payload"] as JObject;
                if (id != null && payload != null && (string)payload["id"] != id)
                {
                    continue;
                }

                if (scenarioId != null && payload != null && (string)payload["scenarioId"] != scenarioId)
                {
                    continue;
                }

                return envelope;
            }

            return null;
        }

        private static int CountEnvelopes(RecordingTransport transport, string type)
        {
            int count = 0;
            for (int index = 0; index < transport.Sent.Count; index++)
            {
                if ((string)JObject.Parse(transport.Sent[index])["type"] == type)
                {
                    count++;
                }
            }

            return count;
        }

        private IEnumerator BootToReady(Action<ManagerRoot> onReady)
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
            for (int index = 0; index < _spawned.Count; index++)
            {
                if (_spawned[index] != null)
                {
                    UnityEngine.Object.Destroy(_spawned[index]);
                }
            }

            _spawned.Clear();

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
        public IEnumerator Boot_Phase2Chain_StartsSimulationCameraBridgeAndOrbit()
        {
            ManagerRoot manager = null;
            yield return BootToReady(value => manager = value);
            yield return null;

            GlobalSimulationMgr sim = manager.GetComponent<GlobalSimulationMgr>();
            GlobalCameraMgr cameraManager = manager.GetComponent<GlobalCameraMgr>();
            GlobalDataMgr dataManager = manager.GetComponent<GlobalDataMgr>();
            GlobalAssetsMgr assetsManager = manager.GetComponent<GlobalAssetsMgr>();
            Assert.IsNotNull(sim);
            Assert.IsNotNull(cameraManager);
            Assert.IsNotNull(dataManager);
            Assert.IsNotNull(assetsManager);
            Assert.IsTrue(sim.IsInitialized && cameraManager.IsInitialized && dataManager.IsInitialized && assetsManager.IsInitialized);
            Assert.AreEqual(string.Empty, sim.FailureCode, sim.FailureMessage);
            Assert.AreEqual(string.Empty, cameraManager.FailureCode);

            // W7: simulation composition is live without SimulationBootstrap.
            Assert.IsNotNull(sim.Host);
            Assert.IsNotNull(sim.Robot, "Robot must be created from the StreamingAssets model JSON.");
            Assert.AreEqual(1, sim.Robot.RobotId);
            Assert.AreEqual(1, sim.Host.Registry.SnapshotOrdered().Count);
            Assert.IsTrue(manager.IsPersistent);
            Assert.IsTrue(SceneManager.GetSceneByName("0_Setup").isLoaded == false);
            Assert.IsTrue(sim.IsPresentationReady, "The robot prefab must be loaded through GlobalAssetsMgr and presented.");
            Assert.IsTrue(assetsManager.TryGetLoaded<GameObject>("robots/irb1200", out GameObject loadedRobotPrefab),
                "Addressables key robots/irb1200 must be loaded through the GlobalAssetsMgr facade.");
            Assert.IsNotNull(loadedRobotPrefab);
            Assert.IsNotNull(sim.Host.Registry.Get(1).Model, "Robot model must come from the async StreamingAssets JSON read.");
            Assert.IsNotNull(UnityEngine.Object.FindObjectOfType<RoboSim.App.Presentation.RobotView>(),
                "Presentation layer must bind a RobotView to the spawned robot.");

            // W5: exactly one persistent enabled main camera with a Cinemachine brain.
            Assert.IsNotNull(cameraManager.MainCamera);
            Assert.IsTrue(cameraManager.MainCamera.enabled);
            Assert.AreEqual("MainCamera", cameraManager.MainCamera.tag);
            Assert.IsNotNull(cameraManager.Brain);
            Assert.AreEqual(GlobalCameraMgr.OrbitCameraId, cameraManager.ActiveCameraId);
            CinemachineVirtualCamera orbitRig = cameraManager.GetCamera(GlobalCameraMgr.OrbitCameraId);
            Assert.IsNotNull(orbitRig);
            Assert.Greater(orbitRig.Priority, 0);
            Assert.IsTrue(cameraManager.MainCamera.transform.IsChildOf(manager.transform), "The main camera must persist with the Manager root.");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>().Length, "Only the managed main camera may be enabled.");
            yield return null;
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>().Length);

            // W7/W8: Bridge is an explicit child of the Manager prefab; boot facts and clock start.
            BridgeBehaviour bridge = manager.GetComponentInChildren<BridgeBehaviour>(true);
            Assert.IsNotNull(bridge);
            Assert.AreEqual("Bridge", bridge.gameObject.name);
            yield return WaitUntil(() => sim.IsBootPublished && sim.Gateway != null && sim.Host.Clock.State == SimulationState.Running,
                TimeoutSeconds, "boot published and clock running");
            Assert.Greater(sim.TickCount, 0);
            long frameBefore = sim.Host.Clock.FrameIndex;
            int ticksBefore = sim.TickCount;
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.Greater(sim.TickCount, ticksBefore, "GlobalSimulationMgr.Update must drive the single frame entry.");
            Assert.Greater(sim.Host.Clock.FrameIndex, frameBefore, "The fixed-step clock must advance at 1/240 s per step.");

            var transport = new RecordingTransport();
            bridge.SetTransport(transport);

            // W5: camera.set orbit intent reaches the Cinemachine virtual camera and is replied ok.
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"camera.set\",\"id\":\"cam-1\",\"payload\":{\"yaw\":0.5,\"pitch\":-0.4,\"distance\":4.0,\"target\":[1.0,2.0,3.0]}}");
            JObject reply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "cam-1");
            Assert.IsNotNull(reply, "camera.set must produce a command.result with the same id.");
            Assert.IsTrue((bool)reply["payload"]["ok"], (string)reply["payload"]["message"]);
            Assert.AreEqual(0.5d, cameraManager.OrbitState.YawRadians, 1e-9);
            Assert.AreEqual(-0.4d, cameraManager.OrbitState.PitchRadians, 1e-9);
            Assert.AreEqual(4.0d, cameraManager.OrbitState.DistanceMetres, 1e-9);
            Vector3 expectedPosition = SimulationCoordinateMapper.ToUnityPosition(OrbitCameraModel.ComputeEyeSimulation(cameraManager.OrbitState));
            Vector3 actualPosition = orbitRig.transform.position;
            Assert.Less((expectedPosition - actualPosition).magnitude, 1e-4f, "Orbit rig position must equal the simulation-coordinate mapping.");
            Vector3 expectedTarget = SimulationCoordinateMapper.ToUnityPosition(cameraManager.OrbitState.TargetMetres);
            Vector3 forward = orbitRig.transform.forward;
            Assert.Greater(Vector3.Dot(forward, (expectedTarget - actualPosition).normalized), 0.9999f, "Orbit rig must look at the target.");

            // Invalid camera.set is rejected explicitly and leaves the camera unchanged.
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"camera.set\",\"id\":\"cam-2\",\"payload\":{\"yaw\":0.5}}");
            JObject invalidReply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "cam-2");
            Assert.IsNotNull(invalidReply);
            Assert.IsFalse((bool)invalidReply["payload"]["ok"]);
            Assert.AreEqual("ERR-M11-001", (string)invalidReply["payload"]["code"]);
            Assert.AreEqual(0.5d, cameraManager.OrbitState.YawRadians, 1e-9);

            // W7: scenario switch through the bridge is asynchronous and publishes scenario.loaded + robot.limits.
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"scenario.load\",\"id\":\"sc-1\",\"payload\":{\"scenarioId\":\"Welding\"}}");
            Assert.IsNotNull(FindEnvelope(transport, BridgeProtocol.CommandResultType, "sc-1"));
            yield return WaitUntil(() => sim.Scenarios.Current != null && sim.Scenarios.CurrentScenarioId == "Welding",
                TimeoutSeconds, "Welding scenario applied");
            IScenario welding = sim.Scenario;
            Assert.AreEqual(ScenarioStatus.Running, welding.Status, "Welding scenario should start playing.");
            Assert.IsNotNull(FindEnvelope(transport, BridgeProtocol.ScenarioLoadedType, null, "Welding"));
            Assert.GreaterOrEqual(CountEnvelopes(transport, BridgeProtocol.RobotLimitsType), 1, "robot.limits follows scenario.loaded.");

            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"scenario.load\",\"id\":\"sc-2\",\"payload\":{\"scenarioId\":\"PickAndPlace\"}}");
            yield return WaitUntil(() => sim.Scenarios.CurrentScenarioId == "PickAndPlace",
                TimeoutSeconds, "PickAndPlace scenario applied");
            Assert.AreNotSame(welding, sim.Scenario, "Switching scenarios must dispose the previous instance and create a new one.");
            Assert.AreEqual(ScenarioStatus.Running, sim.Scenario.Status);
            Assert.IsNotNull(FindEnvelope(transport, BridgeProtocol.ScenarioLoadedType, null, "PickAndPlace"));

            // Pausing keeps the bridge reply path alive.
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"sim.pause\",\"id\":\"p-1\",\"payload\":{}}");
            yield return WaitUntil(() => sim.Host.Clock.State == SimulationState.Paused, TimeoutSeconds, "clock paused");
            Assert.IsNotNull(FindEnvelope(transport, BridgeProtocol.CommandResultType, "p-1"));
        }

        [UnityTest]
        public IEnumerator CameraManager_MultipleRigs_AreMutuallyExclusiveAndBlendable()
        {
            var cameraObject = new GameObject("CameraMgr_Test");
            _spawned.Add(cameraObject);
            var manager = cameraObject.AddComponent<GlobalCameraMgr>();
            yield return manager.InitRoutine();
            Assert.IsTrue(manager.IsInitialized);
            Assert.AreEqual(string.Empty, manager.FailureCode);
            Assert.AreEqual(GlobalCameraMgr.OrbitCameraId, manager.ActiveCameraId);
            Assert.IsTrue(new List<string>(manager.CameraIds).Contains(GlobalCameraMgr.OrbitCameraId));

            var rigObject = new GameObject("CameraRig_Overview");
            _spawned.Add(rigObject);
            rigObject.transform.SetParent(cameraObject.transform, false);
            var overview = rigObject.AddComponent<CinemachineVirtualCamera>();
            CinemachineVirtualCamera orbit = manager.GetCamera(GlobalCameraMgr.OrbitCameraId);
            Assert.Greater(orbit.Priority, overview.Priority, "Inactive rig must stay below the active rig.");

            string activated = null;
            manager.CameraActivated += id => activated = id;
            Assert.IsTrue(manager.RegisterCameraRig("overview", overview));
            Assert.IsTrue(manager.RegisterCameraRig("overview", overview), "Re-registering the same rig is idempotent.");
            Assert.IsFalse(manager.RegisterCameraRig("overview", orbit), "Same id with a different rig must be rejected.");
            Assert.IsFalse(manager.RegisterCameraRig("orbit", overview));
            Assert.AreEqual(2, manager.CameraIds.Count);

            Assert.IsTrue(manager.SwitchCamera("overview", 0.5f));
            Assert.AreEqual("overview", manager.ActiveCameraId);
            Assert.AreEqual("overview", activated);
            Assert.Greater(overview.Priority, orbit.Priority, "Only the active rig keeps the high priority.");
            Assert.AreEqual(CinemachineBlendDefinition.Style.EaseInOut, manager.Brain.m_DefaultBlend.m_Style);
            Assert.AreEqual(0.5f, manager.Brain.m_DefaultBlend.m_Time, 1e-6f);

            Assert.IsTrue(manager.SwitchCamera("orbit", 0f));
            Assert.AreEqual(GlobalCameraMgr.OrbitCameraId, manager.ActiveCameraId);
            Assert.Greater(orbit.Priority, overview.Priority);
            Assert.AreEqual(CinemachineBlendDefinition.Style.Cut, manager.Brain.m_DefaultBlend.m_Style);
            Assert.AreEqual(0f, manager.Brain.m_DefaultBlend.m_Time, 1e-6f);
            Assert.IsFalse(manager.SwitchCamera("missing", 0.2f), "Unknown camera ids must be rejected.");

            // camera.set targets the orbit rig and makes it active again.
            Assert.IsTrue(manager.SwitchCamera("overview", 0f));
            var target = new Double3(0.5d, 0.25d, 1.0d);
            Assert.IsTrue(manager.ApplyOrbit(1.0d, -0.5d, 3.0d, target));
            Assert.AreEqual(GlobalCameraMgr.OrbitCameraId, manager.ActiveCameraId);
            Assert.AreEqual(1.0d, manager.OrbitState.YawRadians, 1e-9);
            Assert.IsFalse(manager.ApplyOrbit(double.NaN, 0d, 1d, target));
            Assert.AreEqual(1.0d, manager.OrbitState.YawRadians, 1e-9, "Rejected intents must not change the orbit state.");

            Assert.IsTrue(manager.UnregisterCameraRig("overview"));
            Assert.AreEqual(1, manager.CameraIds.Count);
            Assert.IsFalse(manager.UnregisterCameraRig(GlobalCameraMgr.OrbitCameraId), "The built-in orbit rig cannot be removed.");

            // Duplicate scene cameras converge onto the single managed main camera.
            var duplicateObject = new GameObject("DuplicateSceneCamera");
            _spawned.Add(duplicateObject);
            var duplicateCamera = duplicateObject.AddComponent<UnityEngine.Camera>();
            var duplicateListener = duplicateObject.AddComponent<AudioListener>();
            Assert.IsTrue(duplicateCamera.enabled);
            int disabled = manager.ConvergeDuplicateCameras();
            Assert.GreaterOrEqual(disabled, 1);
            Assert.IsFalse(duplicateCamera.enabled);
            Assert.IsFalse(duplicateListener.enabled);
            Assert.IsTrue(manager.MainCamera.enabled, "The managed main camera must stay enabled.");

            manager.Shutdown();
            Assert.IsTrue(manager.IsDisposed);
        }

        [UnityTest]
        public IEnumerator BridgeBehaviour_FlushesMergedStreamsByCoroutine_WithoutUpdateAndWhilePaused()
        {
            var bridgeObject = new GameObject(BridgeBehaviour.BridgeObjectName);
            _spawned.Add(bridgeObject);
            var bridge = bridgeObject.AddComponent<BridgeBehaviour>();
            yield return null;
            var transport = new RecordingTransport();
            bridge.SetTransport(transport);

            // No Update/FixedUpdate/LateUpdate polling methods exist on the bridge (W8).
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
            Assert.IsNull(typeof(BridgeBehaviour).GetMethod("Update", flags));
            Assert.IsNull(typeof(BridgeBehaviour).GetMethod("FixedUpdate", flags));
            Assert.IsNull(typeof(BridgeBehaviour).GetMethod("LateUpdate", flags));

            // Two continuous stream payloads inside the 50 ms window: first leaves now, the
            // second is merged and flushed by the coroutine when the window elapses.
            bridge.Emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 1 } });
            bridge.Emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 2 } });
            bridge.Emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 3 } });
            Assert.AreEqual(1, transport.Sent.Count, "Only the first payload leaves immediately; the rest are merged.");
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.AreEqual(2, transport.Sent.Count, "The scheduled coroutine must flush the merged payload without Update polling.");
            Assert.AreEqual(3, (int)JObject.Parse(transport.Sent[1])["payload"]["n"]);

            // Paused (Time.timeScale = 0): realtime coroutine still flushes; discrete facts bypass the window.
            try
            {
                Time.timeScale = 0f;
                bridge.Emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object> { { "code", "paused.fact" } });
                int afterFact = transport.Sent.Count;
                Assert.AreEqual(3, afterFact, "Discrete facts are emitted immediately even while paused.");
                bridge.Emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 4 } });
                yield return new WaitForSecondsRealtime(0.15f);
                bridge.Emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 5 } });
                yield return new WaitForSecondsRealtime(0.15f);
            }
            finally
            {
                Time.timeScale = 1f;
            }

            int snapshotCount = CountEnvelopes(transport, BridgeProtocol.StateSnapshotType);
            Assert.AreEqual(4, snapshotCount, "Paused frames must not lose merged stream payloads.");
            bool sawFifth = false;
            for (int index = 0; index < transport.Sent.Count; index++)
            {
                JObject envelope = JObject.Parse(transport.Sent[index]);
                if ((string)envelope["type"] == BridgeProtocol.StateSnapshotType && (int)envelope["payload"]["n"] == 5)
                {
                    sawFifth = true;
                }
            }

            Assert.IsTrue(sawFifth, "Latest merged payload after resume-of-realtime must be delivered.");

            // Commands must carry an id and always get a command.result with that id.
            bridge.Hub.RegisterCommand(BridgeProtocol.ProgramPlayType, envelope => CommandResult.Success(envelope.Id));
            int beforeReply = transport.Sent.Count;
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"program.play\",\"id\":\"cmd-42\",\"payload\":{}}");
            Assert.AreEqual(beforeReply + 1, transport.Sent.Count);
            JObject reply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "cmd-42");
            Assert.IsNotNull(reply);
            Assert.IsTrue((bool)reply["payload"]["ok"]);

            long malformedBefore = bridge.Stats.Malformed;
            int beforeMissingId = transport.Sent.Count;
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"program.play\",\"payload\":{}}");
            Assert.AreEqual(beforeMissingId, transport.Sent.Count, "A command without id is rejected as a whole.");
            Assert.AreEqual(malformedBefore + 1, bridge.Stats.Malformed, "Missing command id must be counted as malformed.");
            _spawned.Remove(bridgeObject);
            UnityEngine.Object.Destroy(bridgeObject);
            yield return null;
        }
    }
}
