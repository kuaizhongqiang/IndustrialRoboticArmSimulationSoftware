using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.App.Framework;
using RoboSim.App.Managers.Simulation;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.World.Simulation.Abstractions;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace RoboSim.Tests.PlayMode
{
    /// <summary>
    /// P-26 / #121: PlayMode vertical slice over the real 0_Setup → 1_MainContent chain:
    /// load → ready → pause → single step → telemetry export, and the scenario switch / failure
    /// path (an unknown scenario id logs and leaves the current scenario untouched).
    /// WebGL scenario.load is blocked by #142 and is exercised by the browser e2e instead.
    /// </summary>
    public sealed class PhaseCMainChainTests
    {
        private const float TimeoutSeconds = 30f;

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

        private static JObject FindEnvelope(RecordingTransport transport, string type, string id = null)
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
            Assert.AreEqual(AppPhase.Ready, manager.State.Phase,
                manager.State.FailureCode + ": " + manager.State.FailureMessage);
            onReady(manager);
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
        public IEnumerator MainChain_LoadReadyPauseStepAndExport_ThroughRealBridge()
        {
            ManagerRoot manager = null;
            yield return BootToReady(value => manager = value);

            GlobalSimulationMgr sim = manager.GetComponent<GlobalSimulationMgr>();
            BridgeBehaviour bridge = manager.GetComponentInChildren<BridgeBehaviour>(true);
            Assert.IsNotNull(sim);
            Assert.IsNotNull(bridge);
            Assert.IsNotNull(sim.Host);
            Assert.IsNotNull(sim.Robot);
            yield return WaitUntil(() => sim.IsBootPublished && sim.Gateway != null, TimeoutSeconds, "boot published");

            var transport = new RecordingTransport();
            bridge.SetTransport(transport);

            // Pause first so sim.step advances exactly one fixed step.
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"sim.pause\",\"id\":\"mc-pause\",\"payload\":{}}");
            JObject pauseReply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "mc-pause");
            Assert.IsNotNull(pauseReply, "sim.pause must reply with command.result.");
            Assert.IsTrue((bool)pauseReply["payload"]["ok"]);
            yield return WaitUntil(() => sim.Host.Clock.State == SimulationState.Paused, TimeoutSeconds, "clock paused");
            yield return null;

            long frameBefore = sim.Host.Clock.FrameIndex;
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"sim.step\",\"id\":\"mc-step\",\"payload\":{\"count\":1}}");
            JObject stepReply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "mc-step");
            Assert.IsNotNull(stepReply);
            Assert.IsTrue((bool)stepReply["payload"]["ok"]);
            yield return WaitUntil(() => sim.Host.Clock.FrameIndex == frameBefore + 1,
                TimeoutSeconds, "sim.step advances exactly one fixed step");

            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"telemetry.export\",\"id\":\"mc-export\",\"payload\":{}}");
            JObject exportReply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "mc-export");
            Assert.IsNotNull(exportReply);
            Assert.IsTrue((bool)exportReply["payload"]["ok"]);
            yield return WaitUntil(() => CountEnvelopes(transport, BridgeProtocol.TelemetryDataType) > 0,
                TimeoutSeconds, "telemetry.data chunks");

            var chunks = new SortedDictionary<int, byte[]>();
            int declaredChunks = -1;
            for (int index = 0; index < transport.Sent.Count; index++)
            {
                JObject envelope = JObject.Parse(transport.Sent[index]);
                if ((string)envelope["type"] != BridgeProtocol.TelemetryDataType)
                {
                    continue;
                }

                JObject payload = (JObject)envelope["payload"];
                int chunkIndex = (int)payload["chunkIndex"];
                declaredChunks = (int)payload["chunkCount"];
                chunks[chunkIndex] = Convert.FromBase64String((string)payload["bytes"]);
            }

            Assert.GreaterOrEqual(declaredChunks, 1, "telemetry.export must emit at least one chunk.");
            Assert.AreEqual(declaredChunks, chunks.Count, "every declared chunk must arrive.");
            byte[] document;
            using (var stream = new MemoryStream())
            {
                for (int index = 0; index < declaredChunks; index++)
                {
                    byte[] chunk = chunks[index];
                    stream.Write(chunk, 0, chunk.Length);
                }

                document = stream.ToArray();
            }

            string csv = Encoding.UTF8.GetString(document);
            if (csv.Length > 0 && csv[0] == '\uFEFF')
            {
                csv = csv.Substring(1);
            }

            string[] lines = csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            Assert.GreaterOrEqual(lines.Length, 4, "3 comment lines + header (+ data rows)");
            Assert.IsTrue(lines[0].StartsWith("# robot_model=", StringComparison.Ordinal), lines[0]);
            Assert.AreEqual(30, lines[3].Split(',').Length, "fixed 30-column header");
        }

        [UnityTest]
        public IEnumerator ScenarioLoad_UnknownId_LogsFailureAndKeepsCurrentScenario()
        {
            ManagerRoot manager = null;
            yield return BootToReady(value => manager = value);
            GlobalSimulationMgr sim = manager.GetComponent<GlobalSimulationMgr>();
            BridgeBehaviour bridge = manager.GetComponentInChildren<BridgeBehaviour>(true);
            yield return WaitUntil(() => sim.IsBootPublished && sim.Gateway != null, TimeoutSeconds, "boot published");

            var transport = new RecordingTransport();
            bridge.SetTransport(transport);

            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"scenario.load\",\"id\":\"mc-welding\",\"payload\":{\"scenarioId\":\"Welding\"}}");
            yield return WaitUntil(() => sim.Scenarios.Current != null && sim.Scenarios.CurrentScenarioId == "Welding",
                TimeoutSeconds, "Welding scenario applied");
            Assert.AreEqual(ScenarioStatus.Running, sim.Scenarios.Current.Status);

            LogAssert.Expect(
                LogType.Error,
                new Regex("Scenario configuration not found: Scenarios/DoesNotExist/scenario\\.json"));
            LogAssert.Expect(
                LogType.Error,
                new Regex("Scenario 'DoesNotExist' could not be loaded:"));
            bridge.OnBridgeMessage("{\"v\":1,\"type\":\"scenario.load\",\"id\":\"mc-bad\",\"payload\":{\"scenarioId\":\"DoesNotExist\"}}");
            JObject badReply = FindEnvelope(transport, BridgeProtocol.CommandResultType, "mc-bad");
            Assert.IsNotNull(badReply, "scenario.load is acknowledged at enqueue time.");
            Assert.IsTrue((bool)badReply["payload"]["ok"]);
            yield return new WaitForSecondsRealtime(0.5f);

            Assert.AreEqual("Welding", sim.Scenarios.CurrentScenarioId,
                "a failed scenario load must not replace the current scenario");
            Assert.IsNotNull(sim.Scenarios.Current);
            Assert.AreEqual(ScenarioStatus.Running, sim.Scenarios.Current.Status);
            Assert.AreEqual(string.Empty, sim.FailureCode, sim.FailureMessage);
        }
    }
}
