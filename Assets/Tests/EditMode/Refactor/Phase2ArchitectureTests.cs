using System.Collections.Generic;
using System.Reflection;
using Cinemachine;
using NUnit.Framework;
using RoboSim.App.Camera;
using RoboSim.App.Framework;
using RoboSim.App.Managers.Assets;
using RoboSim.App.Managers.Camera;
using RoboSim.App.Managers.Data;
using RoboSim.App.Managers.Simulation;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core.Numerics;
using UnityEditor;
using UnityEngine;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace RoboSim.Tests.EditMode.Refactor
{
    /// <summary>
    /// Stage-R Phase 2 EditMode tests: pure orbit camera math (W5), bridge emitter scheduling
    /// (W8) and structural architecture assertions (bootstrap removed, bridge has no Update
    /// polling, boot assets carry the Phase 2 managers and camera prefab).
    /// </summary>
    public sealed class Phase2ArchitectureTests
    {
        private sealed class RecordingTransport : IBridgeTransport
        {
            public readonly List<string> Sent = new List<string>();
            public bool IsAttached => true;
            public void Send(string json) => Sent.Add(json);
        }

        [Test]
        public void OrbitModel_DefaultState_EyeIsAboveTargetOnPositiveXy()
        {
            OrbitCameraState state = OrbitCameraModel.Default;
            Double3 eye = OrbitCameraModel.ComputeEyeSimulation(state);
            double expectedHorizontal = 2.5d * System.Math.Cos(20d * System.Math.PI / 180d);
            Assert.AreEqual(expectedHorizontal * System.Math.Cos(45d * System.Math.PI / 180d), eye.X, 1e-9);
            Assert.AreEqual(expectedHorizontal * System.Math.Sin(45d * System.Math.PI / 180d), eye.Y, 1e-9);
            Assert.AreEqual(0.8d + 2.5d * System.Math.Sin(20d * System.Math.PI / 180d), eye.Z, 1e-9);
            Assert.Greater(eye.Z, state.TargetMetres.Z, "Negative pitch must place the camera above the target.");
        }

        [Test]
        public void OrbitModel_ComputeEye_YawZeroPitchZero_IsOnPlusXAxis()
        {
            OrbitCameraState state;
            Assert.IsTrue(OrbitCameraModel.TryCreate(0d, 0d, 2d, new Double3(1d, 2d, 3d), out state, out _));
            Double3 eye = OrbitCameraModel.ComputeEyeSimulation(state);
            Assert.AreEqual(3d, eye.X, 1e-12);
            Assert.AreEqual(2d, eye.Y, 1e-12);
            Assert.AreEqual(3d, eye.Z, 1e-12);

            Assert.IsTrue(OrbitCameraModel.TryCreate(System.Math.PI / 2d, 0d, 2d, new Double3(1d, 2d, 3d), out state, out _));
            eye = OrbitCameraModel.ComputeEyeSimulation(state);
            Assert.AreEqual(1d, eye.X, 1e-12);
            Assert.AreEqual(4d, eye.Y, 1e-12);
        }

        [Test]
        public void OrbitModel_TryCreate_ClampsToWebLimitsAndRejectsNonFinite()
        {
            OrbitCameraState state;
            Assert.IsTrue(OrbitCameraModel.TryCreate(0d, 3d, 100d, new Double3(0d, 0d, 0d), out state, out _));
            Assert.AreEqual(OrbitCameraLimits.MaxPitchRadians, state.PitchRadians, 1e-12);
            Assert.AreEqual(OrbitCameraLimits.MaxDistanceMetres, state.DistanceMetres, 1e-12);

            Assert.IsTrue(OrbitCameraModel.TryCreate(0d, -3d, 0.01d, new Double3(0d, 0d, 0d), out state, out _));
            Assert.AreEqual(-OrbitCameraLimits.MaxPitchRadians, state.PitchRadians, 1e-12);
            Assert.AreEqual(OrbitCameraLimits.MinDistanceMetres, state.DistanceMetres, 1e-12);

            Assert.IsFalse(OrbitCameraModel.TryCreate(double.NaN, 0d, 2d, Double3.Zero, out _, out string error));
            Assert.IsNotEmpty(error);
            Assert.IsFalse(OrbitCameraModel.TryCreate(0d, 0d, double.PositiveInfinity, Double3.Zero, out _, out _));
            Assert.IsFalse(OrbitCameraModel.TryCreate(0d, 0d, 2d, new Double3(0d, double.NaN, 0d), out _, out _));
        }

        [Test]
        public void BridgeEmitter_PendingPayload_RaisesScheduledAndReportsRemainingDelay()
        {
            double now = 100d;
            var transport = new RecordingTransport();
            var emitter = new BridgeEmitter(transport, new BridgeStats(), () => now);
            int scheduled = 0;
            emitter.PendingScheduled += () => scheduled++;

            emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 1 } });
            Assert.AreEqual(1, transport.Sent.Count, "First stream payload leaves immediately.");
            Assert.AreEqual(0, emitter.PendingTypeCount);

            emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 2 } });
            emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 3 } });
            Assert.AreEqual(1, transport.Sent.Count, "Payloads inside the window must be merged.");
            Assert.AreEqual(1, emitter.PendingTypeCount);
            Assert.AreEqual(1, scheduled, "Entering the pending state must schedule exactly one wakeup.");
            Assert.IsTrue(emitter.SecondsUntilNextDue().HasValue);
            Assert.AreEqual(0.05d, emitter.SecondsUntilNextDue().Value, 1e-9);

            now = 100.03d;
            Assert.AreEqual(0.02d, emitter.SecondsUntilNextDue().Value, 1e-9);
            Assert.AreEqual(0, emitter.FlushDue(), "Nothing may be sent before the window elapses.");

            now = 100.050001d;
            Assert.AreEqual(1, emitter.FlushDue());
            Assert.AreEqual(2, transport.Sent.Count);
            StringAssert.Contains("\"n\":3", transport.Sent[1], "Only the newest merged payload leaves.");
            Assert.IsNull(emitter.SecondsUntilNextDue());
        }

        [Test]
        public void BridgeEmitter_DiscreteFactInsideWindow_IsSentImmediately()
        {
            double now = 5d;
            var transport = new RecordingTransport();
            var emitter = new BridgeEmitter(transport, new BridgeStats(), () => now);
            emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 1 } });
            emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object> { { "code", "ERR-M6-003" } });
            emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object> { { "code", "ERR-M6-003" } });
            Assert.AreEqual(3, transport.Sent.Count, "Discrete facts never enter the merge window (P-21).");
            Assert.AreEqual(0, emitter.PendingTypeCount);
        }

        [Test]
        public void BridgeBehaviour_HasNoUpdatePollingMethod()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Assert.IsNull(typeof(BridgeBehaviour).GetMethod("Update", flags), "W8: BridgeBehaviour must not poll in Update.");
            Assert.IsNull(typeof(BridgeBehaviour).GetMethod("FixedUpdate", flags));
            Assert.IsNull(typeof(BridgeBehaviour).GetMethod("LateUpdate", flags));
            Assert.IsNotNull(typeof(BridgeBehaviour).GetMethod(BridgeBehaviour.EntryMethodName, BindingFlags.Instance | BindingFlags.Public));
            Assert.AreEqual("Bridge", BridgeBehaviour.BridgeObjectName);
        }

        [Test]
        public void SimulationBootstrap_IsRemoved()
        {
            Assert.IsNull(typeof(GlobalSimulationMgr).Assembly.GetType("RoboSim.App.Bootstrap.SimulationBootstrap", false),
                "W7: SimulationBootstrap must no longer exist in RoboSim.App.");
        }

        [Test]
        public void BootAssets_Phase2Wiring_ManagersCameraAndEntry()
        {
            GameObject cameraPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/MainCamera.prefab");
            Assert.IsNotNull(cameraPrefab);
            Assert.IsNotNull(cameraPrefab.GetComponent<Camera>());
            Assert.IsNotNull(cameraPrefab.GetComponent<CinemachineBrain>());
            Assert.IsNotNull(cameraPrefab.GetComponent<AudioListener>());

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Manager.prefab");
            Assert.IsNotNull(prefab);
            ManagerRoot root = prefab.GetComponent<ManagerRoot>();
            Assert.IsNotNull(root);
            var managers = new List<GlobalManagerBase>(root.Managers);
            Assert.AreEqual(5, managers.Count);
            Assert.AreEqual("GlobalSceneMgr", managers[0].GetType().Name);
            Assert.AreEqual("GlobalCameraMgr", managers[1].GetType().Name);
            Assert.AreEqual("GlobalDataMgr", managers[2].GetType().Name);
            Assert.AreEqual("GlobalAssetsMgr", managers[3].GetType().Name);
            Assert.AreEqual("GlobalSimulationMgr", managers[4].GetType().Name);
            Assert.IsNotNull(prefab.GetComponent<GlobalCameraMgr>());
            Assert.IsNotNull(prefab.GetComponent<GlobalDataMgr>());
            Assert.IsNotNull(prefab.GetComponent<GlobalAssetsMgr>());
            Assert.IsNotNull(prefab.GetComponent<GlobalSimulationMgr>());
            BridgeBehaviour bridge = prefab.GetComponentInChildren<BridgeBehaviour>(true);
            Assert.IsNotNull(bridge);
            Assert.AreEqual("Bridge", bridge.gameObject.name);
            Assert.IsTrue(bridge.transform.IsChildOf(prefab.transform));

            Assert.AreEqual("Assets/Scenes/0_Setup.scene", EditorBuildSettings.scenes[0].path);
            Assert.IsTrue(EditorBuildSettings.scenes[0].enabled);
            Assert.AreEqual("Assets/Scenes/1_MainContent.scene", EditorBuildSettings.scenes[1].path);
            // W12: the legacy SampleScene asset and build-settings entry are removed; only the two
            // stage-R boot scenes remain in the build settings.
            Assert.AreEqual(2, EditorBuildSettings.scenes.Length);
            for (int index = 0; index < EditorBuildSettings.scenes.Length; index++)
            {
                Assert.IsTrue(EditorBuildSettings.scenes[index].enabled, EditorBuildSettings.scenes[index].path + " must be enabled.");
                Assert.AreNotEqual("Assets/Scenes/SampleScene.scene", EditorBuildSettings.scenes[index].path,
                    "Legacy SampleScene must not remain in the build settings.");
            }

            Assert.IsNull(AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/SampleScene.scene"),
                "Legacy SampleScene.scene must be deleted (W12).");
        }

    }
}
