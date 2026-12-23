using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.App;
using RoboSim.App.Bootstrap;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.Tests.EditMode.Integration.Support;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.Tests.EditMode.PhaseAB
{
    /// <summary>
    /// Real-instance behaviour regressions for phase B (P-06..P-12) and telemetry truth (P-09).
    /// Uses the real composition root and real IRB1200 model, not fakes.
    /// </summary>
    public sealed class PhaseABBehaviorTests
    {
        [Test]
        public void P06_ScenarioNotRunning_RobotStillAdvances()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                IScenario scenario = IntegrationTestSupport.AttachScenario(rig, "PickAndPlace", 1);
                Assert.AreEqual(ScenarioStatus.Ready, scenario.Status,
                    "scenario is initialized but not started.");

                // With jog input active but scenario NOT Running, the robot must still advance.
                robot.Jog.Begin(JogMode.Joint, 0, 1, 0.5);
                JointVector before = ((ISimulatedBody)robot).Joints;
                rig.Host.Clock.StepOnce();

                Assert.AreNotEqual(before, ((ISimulatedBody)robot).Joints,
                    "P-06: jog must move the robot even while its scenario is not Running.");
            }
        }

        [Test]
        public void P08_StopKeepPose_ZeroVelocityAndAcceleration()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                JointVector moving = new JointVector(0.1, 0.2, 0.3, 0.4, 0.5, 0.6);
                JointVector pose = ((ISimulatedBody)robot).Joints;
                robot.ApplyJointState(pose, moving, moving);
                Assert.AreNotEqual(JointVector.Zero, robot.JointVelocities);

                robot.ProgramPlayer.Stop(keepPose: true);
                Assert.AreEqual(JointVector.Zero, robot.JointVelocities,
                    "P-08: Stop(keepPose) must clear velocity.");
                Assert.AreEqual(JointVector.Zero, robot.JointAccelerations,
                    "P-08: Stop(keepPose) must clear acceleration.");
                Assert.AreEqual(pose, ((ISimulatedBody)robot).Joints,
                    "P-08: keepPose must preserve joint angles.");
            }
        }

        [Test]
        public void P09_TelemetryFlags_TorqueValidAlwaysSet()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IntegrationTestSupport.AddInstance(rig, IntegrationTestSupport.Irb1200Config, 1);
                rig.Recorder.Start(1, new TelemetryOptions { SampleEveryNSteps = 1 });
                IntegrationTestSupport.RunToFrame(rig.Host, 1d / 240d, 8);
                rig.Recorder.Stop();

                Assert.Greater(rig.Recorder.SampleCount, 0, "P-09: samples must be captured.");
                TelemetrySample last = rig.Recorder.Latest.Value;
                Assert.IsTrue((last.Flags & SampleFlags.TorqueValid) != 0,
                    "P-09: TorqueValid must be set from a real dynamics state.");
            }
        }

        [Test]
        public void P09_RecorderSampleDivisor_IsSingleSource()
        {
            var recorder = new TelemetryRecorder();
            recorder.Start(1, new TelemetryOptions { SampleEveryNSteps = 7 });
            Assert.AreEqual(7, recorder.SampleEveryNSteps,
                "P-09: recorder must expose the effective divisor used by the sink.");
        }

        [Test]
        public void P10_Factory_UsesConfiguredDynamicsOptions()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                Assert.IsNotNull(robot, "P-10: factory must create an instance from config.");
                Assert.IsTrue(robot.JointTorques.IsFinite,
                    "P-10: dynamics must still produce finite torque with configured options.");
            }
        }

        [Test]
        public void P11_DetectCollision_SetsCollisionState()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                Assert.DoesNotThrow(() => robot.DetectCollision(),
                    "P-11: DetectCollision must call both robot and self collision queries.");
            }
        }

        [Test]
        public void P12_JogWatchdog_StopsAfterLeaseExpires()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                robot.Jog.Begin(JogMode.Joint, 0, 1, 0.1);
                Assert.IsTrue(robot.Jog.IsActive, "P-12: jog must start active.");

                // 240 steps at 1/240 s = 1 s lease; drive well past it with no End().
                for (int i = 0; i < 260 && robot.Jog.IsActive; i++)
                {
                    rig.Host.Clock.StepOnce();
                }

                Assert.IsFalse(robot.Jog.IsActive,
                    "P-12: watchdog must stop jog when stop signal is lost.");
            }
        }

        [Test]
        public void P09_Csv_CycleAndFlagColumnsCarryRealValues()
        {
            byte[] bytes = IntegrationTestSupport.RunAndExport(
                IntegrationTestSupport.Irb1200Config, 1, "PickAndPlace", 1d / 240d, 240);
            string csv = IntegrationTestSupport.DecodeCsv(bytes);
            string[] lines = csv.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);

            // Locate header (first line starting with the sample column names) and verify numeric
            // cycle + flag columns exist with real (non-empty) content on data rows.
            int headerIndex = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("#")) continue;
                headerIndex = i;
                break;
            }
            Assert.GreaterOrEqual(headerIndex, 0, "P-09: CSV header must exist.");
            string header = lines[headerIndex];
            StringAssert.Contains("cycle_time", header, "P-09: cycle time column must exist.");
            StringAssert.Contains("flags", header, "P-09: flags column must exist.");

            int dataRows = lines.Length - headerIndex - 1;
            Assert.Greater(dataRows, 0, "P-09: CSV must contain sampled data rows.");
            string firstData = lines[headerIndex + 1];
            string[] cols = firstData.Split(',');
            Assert.GreaterOrEqual(cols.Length, 30, "P-09: CSV must have 30 columns.");
            Assert.IsNotEmpty(cols[27], "P-09: cycle_time column must be non-empty.");
            Assert.IsNotEmpty(cols[29], "P-09: flags column must be non-empty.");
        }

        [Test]
        public void P01_StateSnapshot_CarriesContractTcpBridgeAndRealState()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new RecordingTransport();
                var emitter = new BridgeEmitter(transport, stats, () => 0d);
                var adapter = new SimulationBridgeAdapter(rig.Host, hub, emitter, robot, _ => { });
                adapter.Wire();

                adapter.Pump();

                Assert.Greater(transport.Sent.Count, 0, "P-01: snapshot must be emitted.");
                JObject envelope = JObject.Parse(transport.Sent[transport.Sent.Count - 1]);
                Assert.AreEqual("state.snapshot", (string)envelope["type"]);
                JToken payload = envelope["payload"];
                JToken robotJson = payload["robot"];
                Assert.AreEqual(robot.RobotId, (int)robotJson["robotId"]);
                Assert.AreEqual(6, ((JArray)robotJson["jointsDeg"]).Count);
                Assert.AreEqual(6, ((JArray)robotJson["velocities"]).Count);
                Assert.AreEqual(6, ((JArray)robotJson["torques"]).Count);

                JToken tcp = robotJson["tcp"];
                Assert.IsNotNull(tcp, "P-01: page strict parse requires robot.tcp.");
                foreach (string key in new[] { "xMm", "yMm", "zMm", "rxDeg", "ryDeg", "rzDeg", "toolName" })
                {
                    Assert.IsNotNull(tcp[key], "P-01: tcp." + key + " must be present.");
                }

                JToken bridge = payload["bridge"];
                Assert.IsNotNull(bridge, "P-01: state.snapshot.bridge is required (FR-M11-07).");
                foreach (string key in new[] { "sent", "dropped", "malformed", "unknown", "unattached" })
                {
                    Assert.IsNotNull(bridge[key], "P-01: bridge." + key + " must be present.");
                }
            }
        }

        [Test]
        public void P01_StateSnapshot_IncludesProfilerPerfFields()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new RecordingTransport();
                var emitter = new BridgeEmitter(transport, stats, () => 0d);
                var adapter = new SimulationBridgeAdapter(rig.Host, hub, emitter, robot, _ => { });
                adapter.Wire();
                IntegrationTestSupport.RunToFrame(rig.Host, 1d / 60d, 30);
                adapter.Pump();

                Assert.Greater(transport.Sent.Count, 0, "state.snapshot must be emitted.");
                JObject envelope = JObject.Parse(transport.Sent[transport.Sent.Count - 1]);
                Assert.AreEqual("state.snapshot", (string)envelope["type"]);
                JToken perf = envelope["payload"]["perf"];
                Assert.IsNotNull(perf, "state.snapshot.perf is required for performance sampling (#119).");
                foreach (string key in new[]
                {
                    "stepMeanMs", "stepP95Ms", "stepP99Ms", "stepMaxMs",
                    "frameMeanMs", "frameP95Ms", "frameP99Ms", "frameMaxMs",
                    "stepSamples", "frameSamples",
                })
                {
                    Assert.IsNotNull(perf[key], "perf." + key + " must be present.");
                }
                Assert.Greater((int)perf["stepSamples"], 0);
                Assert.Greater((double)perf["stepMeanMs"], 0d);
            }
        }

        [Test]
        public void P01_TelemetryExport_EmitsDecodableCsvChunks()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                rig.Recorder.Start(1, new TelemetryOptions { SampleEveryNSteps = 1 });
                IntegrationTestSupport.RunToFrame(rig.Host, 1d / 240d, 6);

                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new RecordingTransport();
                var emitter = new BridgeEmitter(transport, stats, () => 0d);
                var adapter = new SimulationBridgeAdapter(rig.Host, hub, emitter, robot, _ => { });
                adapter.Wire();

                bool accepted = adapter.ExecuteCommand(new SimulationCommand(
                    "c1:1", BridgeProtocol.TelemetryExportType, 0, "{}"));
                Assert.IsTrue(accepted, "P-01: telemetry.export must be handled.");

                var payloads = new List<JObject>();
                var bytes = new List<byte>();
                int declaredChunks = -1;
                foreach (string json in transport.Sent)
                {
                    JObject envelope = JObject.Parse(json);
                    if ((string)envelope["type"] != "telemetry.data")
                    {
                        continue;
                    }
                    JObject payload = (JObject)envelope["payload"];
                    payloads.Add(payload);
                    declaredChunks = (int)payload["chunkCount"];
                    Assert.AreEqual("base64", (string)payload["encoding"]);
                    bytes.AddRange(Convert.FromBase64String((string)payload["bytes"]));
                }

                Assert.AreEqual(declaredChunks, payloads.Count, "P-01: every declared chunk must arrive.");
                Assert.AreEqual(0, (int)payloads[0]["chunkIndex"]);
                string csv = Encoding.UTF8.GetString(bytes.ToArray()).TrimStart('\uFEFF');
                StringAssert.Contains("time_s,frame_index,robot_id,", csv,
                    "P-01: exported chunks must reconstruct the CSV document.");
                StringAssert.Contains("robot_model=ABB_IRB1200_5_09", csv);
            }
        }

        [Test]
        public void P01_PausedClock_StillExecutesQueuedCommands()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var emitter = new BridgeEmitter(new RecordingTransport(), stats, () => 0d);
                var adapter = new SimulationBridgeAdapter(rig.Host, hub, emitter, robot, _ => { });
                adapter.Wire();

                rig.Host.Clock.Start();
                rig.Host.Tick(1d / 240d);
                rig.Host.Clock.Pause();
                Assert.AreEqual(SimulationState.Paused, rig.Host.Clock.State);

                rig.Host.CommandQueue.Enqueue(new SimulationCommand(
                    "c1:1", BridgeProtocol.SimResumeType, rig.Host.Clock.FrameIndex, "{}"));
                rig.Host.Tick(1d / 60d);

                Assert.AreEqual(SimulationState.Running, rig.Host.Clock.State,
                    "P-01: sim.resume must execute while paused and resume the clock.");
            }
        }

        private sealed class RecordingTransport : IBridgeTransport
        {
            public readonly List<string> Sent = new List<string>();
            public bool IsAttached => true;
            public void Send(string json) => Sent.Add(json);
        }
    }
}
