using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.App;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Bridge
{
    /// <summary>
    /// Stage D / #126: <c>sim.timeScale</c> is a command (id + command.result) with validation
    /// 0.25–8, and <c>state.snapshot</c> exposes actual scale, last sub-steps and dropped frames.
    /// </summary>
    public sealed class BridgeTimeScaleTests
    {
        [Test]
        public void TimeScaleCommand_AppliesScale_AndSnapshotExposesActualSubStepsAndDrops()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new CapturingTransport();
                double now = 1d;
                var emitter = new BridgeEmitter(transport, stats, () => now);
                var adapter = new SimulationBridgeAdapter(
                    rig.Host, hub, emitter, robot, _ => { }, () => now);
                adapter.Wire();

                hub.Receive("{\"v\":1,\"type\":\"sim.timeScale\",\"id\":\"rate-1\",\"payload\":{\"scale\":4.0}}");

                JObject reply = ReplyFor(transport.Sent, "rate-1");
                Assert.That(reply, Is.Not.Null, "sim.timeScale must be answered with command.result");
                Assert.That((bool)reply["payload"]["ok"], Is.True, (string)reply["payload"]["message"]);
                Assert.That(rig.Host.Clock.TimeScale, Is.EqualTo(4d));

                rig.Host.Clock.Start();
                rig.Host.Tick(1d / 60d);
                Assert.That(rig.Host.Clock.LastSubSteps, Is.EqualTo(16));

                transport.Sent.Clear();
                now = 2d;
                adapter.Pump();

                JObject snapshot = transport.Sent
                    .Select(text => JObject.Parse(text))
                    .FirstOrDefault(envelope =>
                        string.Equals((string)envelope["type"], BridgeProtocol.StateSnapshotType, System.StringComparison.Ordinal));
                Assert.That(snapshot, Is.Not.Null, "Pump must emit state.snapshot");
                JObject payload = (JObject)snapshot["payload"];
                Assert.That((double)payload["timeScale"], Is.EqualTo(4d));
                Assert.That((int)payload["lastSubSteps"], Is.EqualTo(16));
                Assert.That((long)payload["droppedFrames"], Is.EqualTo(0L));
            }
        }

        [Test]
        public void TimeScaleCommand_OutOfRange_RepliesFailureAndKeepsScale()
        {
            using (IntegrationTestSupport.Rig rig = IntegrationTestSupport.CreateRig())
            {
                IRobotInstance robot = IntegrationTestSupport.AddInstance(
                    rig, IntegrationTestSupport.Irb1200Config, 1);
                var stats = new BridgeStats();
                var hub = new BridgeHub(stats);
                var transport = new CapturingTransport();
                var emitter = new BridgeEmitter(transport, stats, () => 0d);
                var adapter = new SimulationBridgeAdapter(
                    rig.Host, hub, emitter, robot, _ => { }, () => 0d);
                adapter.Wire();

                hub.Receive("{\"v\":1,\"type\":\"sim.timeScale\",\"id\":\"rate-bad\",\"payload\":{\"scale\":99.0}}");

                JObject reply = ReplyFor(transport.Sent, "rate-bad");
                Assert.That(reply, Is.Not.Null);
                Assert.That((bool)reply["payload"]["ok"], Is.False);
                Assert.That((string)reply["payload"]["code"], Is.EqualTo("ERR-M11-001"));
                Assert.That(rig.Host.Clock.TimeScale, Is.EqualTo(1d), "rejected scale must not change the clock");
            }
        }

        private static JObject ReplyFor(List<string> sent, string id) =>
            sent.Select(text => JObject.Parse(text))
                .FirstOrDefault(envelope =>
                    string.Equals((string)envelope["type"], BridgeProtocol.CommandResultType, System.StringComparison.Ordinal)
                    && string.Equals((string)envelope["payload"]["id"], id, System.StringComparison.Ordinal));

        private sealed class CapturingTransport : IBridgeTransport
        {
            public List<string> Sent { get; } = new List<string>();
            public bool IsAttached => true;
            public void Send(string json) => Sent.Add(json);
        }
    }
}
