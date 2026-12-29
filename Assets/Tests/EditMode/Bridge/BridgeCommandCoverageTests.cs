using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.App;
using RoboSim.App.Camera;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Bridge
{
    /// <summary>
    /// P-26 / #121: every command declared in contracts/bridge.json must be wired through the real
    /// BridgeHub + SimulationBridgeAdapter and answered with a command.result that never carries
    /// bridge.no_handler; events are delivered while paused and state.snapshot respects 20 Hz.
    /// </summary>
    public sealed class BridgeCommandCoverageTests
    {
        [Test]
        public void EveryContractCommand_IsWiredAndAcknowledgedWithoutNoHandler()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new CapturingTransport();
                var emitter = new BridgeEmitter(transport, stats, () => 0d);
                int scenarioLoads = 0;
                var camera = new RecordingCameraTarget();
                var adapter = new SimulationBridgeAdapter(
                    rig.Host, hub, emitter, robot, _ => scenarioLoads++, () => 0d, camera);
                adapter.Wire();

                var failures = new List<string>();
                foreach (string type in BridgeProtocol.CommandTypes)
                {
                    string id = "cmd-" + type;
                    transport.Sent.Clear();
                    string json = "{\"v\":1,\"type\":\"" + type + "\",\"id\":\"" + id
                        + "\",\"payload\":" + PayloadFor(type) + "}";
                    hub.Receive(json);

                    JObject reply = transport.Sent
                        .Select(text => JObject.Parse(text))
                        .FirstOrDefault(envelope =>
                            string.Equals((string)envelope["type"], BridgeProtocol.CommandResultType, StringComparison.Ordinal)
                            && string.Equals((string)envelope["payload"]["id"], id, StringComparison.Ordinal));
                    if (reply == null)
                    {
                        failures.Add(type + ": no command.result with matching id");
                        continue;
                    }

                    bool ok = (bool)reply["payload"]["ok"];
                    string code = (string)reply["payload"]["code"];
                    if (!ok)
                    {
                        failures.Add(type + ": ok=false code=" + code);
                    }
                    if (string.Equals(code, BridgeHub.NoHandlerCode, StringComparison.Ordinal))
                    {
                        failures.Add(type + ": bridge.no_handler");
                    }
                }

                Assert.That(failures, Is.Empty,
                    "Every command in contracts/bridge.json must be handled by the wired adapter:\n"
                    + string.Join("\n", failures));
                Assert.That(camera.Calls, Is.EqualTo(1), "camera.set must reach the orbit camera target");

                // Most commands are acknowledged at enqueue and executed at the step boundary.
                bool executed = adapter.ExecuteCommand(new SimulationCommand(
                    "exec-scenario", BridgeProtocol.ScenarioLoadType, rig.Host.Clock.FrameIndex,
                    "{\"scenarioId\":\"PickAndPlace\"}"));
                Assert.That(executed, Is.True, "scenario.load must execute at the step boundary");
                Assert.That(scenarioLoads, Is.EqualTo(1), "scenario.load must reach the scenario loader callback");
            }
        }

        [Test]
        public void Adapter_SnapshotThrottle_And_PausedEvents_AreNeverDropped()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new CapturingTransport();
                double now = 0d;
                var emitter = new BridgeEmitter(transport, stats, () => now);
                var adapter = new SimulationBridgeAdapter(
                    rig.Host, hub, emitter, robot, _ => { }, () => now);
                adapter.Wire();

                adapter.Pump();
                now = 0.02d;
                adapter.Pump();
                Assert.That(CountType(transport.Sent, BridgeProtocol.StateSnapshotType), Is.EqualTo(1),
                    "state.snapshot is throttled to 20 Hz: two pumps inside 50 ms send once");
                now = 0.06d;
                adapter.Pump();
                Assert.That(CountType(transport.Sent, BridgeProtocol.StateSnapshotType), Is.EqualTo(2));

                rig.Host.Clock.Pause();
                int before = transport.Sent.Count;
                rig.Host.EventBus.Publish(new ProgramFinishedEvent(1, "prog-a"));
                rig.Host.EventBus.Publish(new SafetyViolationEvent(1, SafetyViolation.Overspeed, "speed"));
                rig.Host.EventBus.Publish(new ProgramFinishedEvent(1, "prog-b"));

                Assert.That(transport.Sent.Count - before, Is.EqualTo(3),
                    "events raised while paused must still be emitted as alert.raise (not merged away)");
                var codes = transport.Sent.Skip(before)
                    .Select(text => JObject.Parse(text))
                    .Select(envelope => (string)envelope["payload"]["code"])
                    .ToList();
                Assert.That(codes, Is.EqualTo(new[] { "program.finished", "ERR-M6-003", "program.finished" }));
            }
        }

        private static int CountType(List<string> sent, string type) =>
            sent.Count(text => string.Equals((string)JObject.Parse(text)["type"], type, StringComparison.Ordinal));

        private static string PayloadFor(string type)
        {
            switch (type)
            {
                case BridgeProtocol.SimStepType:
                    return "{\"count\":1}";
                case BridgeProtocol.SimResetType:
                    return "{\"keepProgram\":false}";
                case BridgeProtocol.SimTimeScaleType:
                    return "{\"scale\":4.0}";
                case BridgeProtocol.CameraSetType:
                    return "{\"yaw\":0.1,\"pitch\":-0.2,\"distance\":2.0,\"target\":[0,0,0.8]}";
                case BridgeProtocol.FocusObjectType:
                    return "{\"objectId\":\"workpiece_1\"}";
                case BridgeProtocol.InteractPickType:
                    return "{\"xNdc\":0.0,\"yNdc\":0.0,\"button\":1}";
                case BridgeProtocol.JogStartType:
                    return "{\"frame\":\"joint\",\"axis\":2,\"direction\":1,\"speedScale\":0.5}";
                case BridgeProtocol.JogStopType:
                    return "{\"frame\":\"joint\",\"axis\":2}";
                case BridgeProtocol.ProgramPlayType:
                    return "{\"programId\":\"p\"}";
                case BridgeProtocol.WaypointRecordType:
                    return "{\"name\":\"p1\"}";
                case BridgeProtocol.WaypointRenameType:
                    return "{\"id\":1,\"name\":\"p2\"}";
                case BridgeProtocol.WaypointDeleteType:
                    return "{\"id\":1}";
                case BridgeProtocol.WaypointMoveType:
                    return "{\"id\":1,\"toIndex\":0}";
                case BridgeProtocol.ScenarioLoadType:
                    return "{\"scenarioId\":\"PickAndPlace\"}";
                case BridgeProtocol.TelemetryExportType:
                    return "{\"columns\":[\"time_s\"],\"format\":\"csv\"}";
                case BridgeProtocol.StepJumpType:
                    return "{\"process\":\"program\",\"step\":1}";
                default:
                    return "{}";
            }
        }

        private sealed class CapturingTransport : IBridgeTransport
        {
            public List<string> Sent { get; } = new List<string>();
            public bool IsAttached => true;
            public void Send(string json) => Sent.Add(json);
        }

        private sealed class RecordingCameraTarget : ICameraOrbitTarget
        {
            public int Calls { get; private set; }

            public bool ApplyOrbit(double yawRadians, double pitchRadians, double distanceMetres, Double3 targetMetres)
            {
                Calls++;
                return true;
            }
        }
    }
}
