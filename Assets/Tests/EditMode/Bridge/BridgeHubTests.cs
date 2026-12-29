using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core.Diagnostics;

namespace RoboSim.Tests.EditMode.Bridge
{
    /// <summary>M11 §2/§5 envelope strictness, command replies and outbound merge behaviour.</summary>
    public sealed class BridgeHubTests
    {
        private sealed class CapturingTransport : IBridgeTransport
        {
            public readonly List<string> Sent = new List<string>();

            public bool Attached = true;

            public bool IsAttached => Attached;

            public void Send(string json) => Sent.Add(json);
        }

        private static BridgeEnvelope Parse(string json)
        {
            bool ok = BridgeEnvelope.TryParse(json, out BridgeEnvelope envelope, out BridgeParseError error);
            Assert.That(ok, Is.True, "expected acceptance, got " + error);
            return envelope;
        }

        private static (BridgeHub hub, CapturingTransport transport, BridgeStats stats) CreateHub()
        {
            var stats = new BridgeStats();
            var transport = new CapturingTransport();
            var emitter = new BridgeEmitter(transport, stats, () => 0d);
            var hub = new BridgeHub(stats);
            hub.AttachEmitter(emitter);
            return (hub, transport, stats);
        }

        [Test]
        public void TryParse_ValidCommand_KeepsVersionTypeIdAndPayload()
        {
            BridgeEnvelope envelope = Parse(
                "{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-a1:7\",\"payload\":{\"count\":2}}");

            Assert.That(envelope.V, Is.EqualTo(BridgeProtocol.ProtocolVersion));
            Assert.That(envelope.Type, Is.EqualTo(BridgeProtocol.SimStepType));
            Assert.That(envelope.Id, Is.EqualTo("web-a1:7"));
            Assert.That(envelope.IsCommand, Is.True);
            Assert.That(envelope.HasId, Is.True);

            Assert.That(BridgePayloadReader.TryCreate(envelope.PayloadJson, out BridgePayloadReader reader, out _), Is.True);
            Assert.That(reader.TryGetInt("count", out int count), Is.True);
            Assert.That(count, Is.EqualTo(2));
        }

        [TestCase("", BridgeParseError.Empty)]
        [TestCase("   ", BridgeParseError.Empty)]
        [TestCase("not-json{", BridgeParseError.NotJson)]
        [TestCase("[1,2]", BridgeParseError.NotJson)]
        [TestCase("{\"v\":1,\"payload\":{}}", BridgeParseError.MissingType)]
        [TestCase("{\"v\":1,\"type\":42,\"payload\":{}}", BridgeParseError.FieldTypeMismatch)]
        [TestCase("{\"type\":\"sim.step\",\"id\":\"a\",\"payload\":{}}", BridgeParseError.MissingRequiredField)]
        [TestCase("{\"v\":2,\"type\":\"sim.step\",\"id\":\"a\",\"payload\":{}}", BridgeParseError.VersionMismatch)]
        [TestCase("{\"v\":\"1\",\"type\":\"sim.step\",\"id\":\"a\",\"payload\":{}}", BridgeParseError.FieldTypeMismatch)]
        [TestCase("{\"v\":1,\"type\":\"sim.step\",\"payload\":{}}", BridgeParseError.MissingCommandId)]
        [TestCase("{\"v\":1,\"type\":\"sim.step\",\"id\":7,\"payload\":{}}", BridgeParseError.FieldTypeMismatch)]
        [TestCase("{\"v\":1,\"type\":\"sim.step\",\"id\":\"a\",\"payload\":null}", BridgeParseError.PayloadNotObject)]
        [TestCase("{\"v\":1,\"type\":\"sim.step\",\"id\":\"a\",\"payload\":[1]}", BridgeParseError.PayloadNotObject)]
        [TestCase("{\"v\":1,\"type\":\"sim.step\",\"id\":\"a\",\"payload\":7}", BridgeParseError.PayloadNotObject)]
        [TestCase("{\"v\":1,\"type\":\"sim.step\",\"id\":\"a\"}", BridgeParseError.MissingRequiredField)]
        [TestCase("{\"v\":1,\"type\":\"nope.nope\",\"payload\":{}}", BridgeParseError.UnknownType)]
        public void TryParse_MalformedEnvelope_IsRejectedWhole(string json, BridgeParseError expected)
        {
            bool ok = BridgeEnvelope.TryParse(json, out BridgeEnvelope envelope, out BridgeParseError error);

            Assert.That(ok, Is.False);
            Assert.That(error, Is.EqualTo(expected));
            Assert.That(envelope.Type, Is.Null);
        }

        [Test]
        public void Receive_EightMalformedClasses_DropAndCountWithoutThrowing()
        {
            var (hub, transport, stats) = CreateHub();

            string[] malformed =
            {
                string.Empty,                                                        // 1 empty string
                "{\"v\":1,\"payload\":{}}",                                          // 2 missing type
                "{\"v\":2,\"type\":\"sim.step\",\"id\":\"a\",\"payload\":{}}",        // 3 version mismatch
                "{\"v\":1,\"type\":\"sim.step\",\"payload\":{}}",                     // 4 missing required (command id)
                "{\"v\":\"1\",\"type\":\"sim.step\",\"id\":\"a\",\"payload\":{}}",    // 5 field type mismatch
                "{\"v\":1,\"type\":\"sim.step\",\"id\":\"a\",\"payload\":null}",      // 6 payload not object
                "{\"v\":1,\"type\":\"unknown.type\",\"payload\":{}}",                 // 7 unknown type
                "not json at all",                                                   // 8 not JSON
            };

            foreach (string json in malformed)
            {
                Assert.DoesNotThrow(() => hub.Receive(json), "Receive must never throw: " + json);
            }

            Assert.That(stats.Malformed, Is.EqualTo(7));
            Assert.That(stats.Unknown, Is.EqualTo(1));
            Assert.That(stats.Dropped, Is.EqualTo(8));
            Assert.That(stats.Sent, Is.EqualTo(0));
            Assert.That(transport.Sent, Is.Empty);
        }

        [Test]
        public void Receive_ValidCommand_InvokesHandlerAndRepliesWithSameId()
        {
            var (hub, transport, stats) = CreateHub();
            BridgeEnvelope seen = default;
            hub.Register(BridgeProtocol.SimStepType, envelope => seen = envelope);

            hub.Receive("{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-a1:7\",\"payload\":{\"count\":1}}");

            Assert.That(seen.Id, Is.EqualTo("web-a1:7"));
            Assert.That(stats.Malformed, Is.EqualTo(0));
            Assert.That(stats.Sent, Is.EqualTo(1));
            Assert.That(transport.Sent, Has.Count.EqualTo(1));

            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["v"], Is.EqualTo("1"));
            Assert.That((string)reply["type"], Is.EqualTo(BridgeProtocol.CommandResultType));
            Assert.That((string)reply["payload"]["id"], Is.EqualTo("web-a1:7"));
            Assert.That((bool)reply["payload"]["ok"], Is.True);
        }

        [Test]
        public void Receive_CommandWithoutHandler_StillRepliesNotOk()
        {
            var (hub, transport, stats) = CreateHub();

            hub.Receive("{\"v\":1,\"type\":\"sim.reset\",\"id\":\"cli-9:3\",\"payload\":{}}");

            Assert.That(transport.Sent, Has.Count.EqualTo(1));
            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["payload"]["id"], Is.EqualTo("cli-9:3"));
            Assert.That((bool)reply["payload"]["ok"], Is.False);
            Assert.That((string)reply["payload"]["code"], Is.EqualTo(BridgeHub.NoHandlerCode));
            Assert.That(stats.Sent, Is.EqualTo(1));
        }

        [Test]
        public void Receive_CommandHandlerFailure_RepliesWithHandlerCode()
        {
            var (hub, transport, _) = CreateHub();
            hub.RegisterCommand(BridgeProtocol.ScenarioLoadType, envelope => CommandResult.Failure(envelope.Id, "scenario.unknown", "no such scenario"));

            hub.Receive("{\"v\":1,\"type\":\"scenario.load\",\"id\":\"web-b:1\",\"payload\":{\"scenarioId\":\"x\"}}");

            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["payload"]["id"], Is.EqualTo("web-b:1"));
            Assert.That((bool)reply["payload"]["ok"], Is.False);
            Assert.That((string)reply["payload"]["code"], Is.EqualTo("scenario.unknown"));
        }

        [Test]
        public void Receive_KnownNonCommandWithoutHandler_DropsWithoutReply()
        {
            var (hub, transport, stats) = CreateHub();

            hub.Receive("{\"v\":1,\"type\":\"state.snapshot\",\"payload\":{}}");

            Assert.That(stats.Dropped, Is.EqualTo(1));
            Assert.That(stats.Malformed, Is.EqualTo(0));
            Assert.That(stats.Unknown, Is.EqualTo(0));
            Assert.That(transport.Sent, Is.Empty);
        }

        [Test]
        public void Receive_TimeScaleCommandWithoutId_IsMalformed()
        {
            var (hub, transport, stats) = CreateHub();
            bool handled = false;
            hub.RegisterCommand(BridgeProtocol.SimTimeScaleType, envelope =>
            {
                handled = true;
                return CommandResult.Success(envelope.Id);
            });

            hub.Receive("{\"v\":1,\"type\":\"sim.timeScale\",\"payload\":{\"scale\":0.5}}");

            Assert.That(handled, Is.False, "commands require an id (M11 §2)");
            Assert.That(stats.Malformed, Is.EqualTo(1));
            Assert.That(transport.Sent, Is.Empty);
        }

        [Test]
        public void Dispatch_WithoutHandler_FailsWithStableCode()
        {
            var hub = new BridgeHub();
            var envelope = new BridgeEnvelopeAccessor()
                .With("sim.step", "id-1", "{}")
                .Build();

            var result = hub.Dispatch(envelope);

            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorCode, Is.EqualTo(BridgeHub.NoHandlerCode));
        }

        [Test]
        public void Emit_WithinWindow_MergesToLatestPayloadAndSendsOnFlush()
        {
            var stats = new BridgeStats();
            var transport = new CapturingTransport();
            double now = 0d;
            var emitter = new BridgeEmitter(transport, stats, () => now);

            emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(1));
            now = 0.010d;
            emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(2));
            now = 0.040d;
            emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(3));

            Assert.That(transport.Sent, Has.Count.EqualTo(1));
            Assert.That(emitter.PendingTypeCount, Is.EqualTo(1));

            Assert.That(emitter.FlushDue(), Is.EqualTo(0), "window still open");

            now = 0.050d;
            Assert.That(emitter.FlushDue(), Is.EqualTo(1));
            Assert.That(transport.Sent, Has.Count.EqualTo(2));
            Assert.That((int)JObject.Parse(transport.Sent[1])["payload"]["n"], Is.EqualTo(3), "only the latest payload survives");
        }

        [Test]
        public void Emit_SixtyFramesAtSixtyFps_StaysInsideThrottleWindow()
        {
            var stats = new BridgeStats();
            var transport = new CapturingTransport();
            double now = 0d;
            var emitter = new BridgeEmitter(transport, stats, () => now);

            for (int frame = 0; frame < 60; frame++)
            {
                emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(frame));
                emitter.FlushDue();
                now += 1d / 60d;
            }

            Assert.That(transport.Sent.Count, Is.InRange(15, 22), "60 frames at 60 FPS collapse into ~20 messages (50 ms window)");
            Assert.That(stats.Sent, Is.EqualTo(transport.Sent.Count));
        }

        [Test]
        public void EmitImmediate_BypassesWindowAndResetsIt()
        {
            var stats = new BridgeStats();
            var transport = new CapturingTransport();
            double now = 0d;
            var emitter = new BridgeEmitter(transport, stats, () => now);

            emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(1));
            emitter.EmitImmediate(BridgeProtocol.CommandResultType, Payload(2));
            emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(3));

            Assert.That(transport.Sent, Has.Count.EqualTo(2));
            Assert.That((string)JObject.Parse(transport.Sent[0])["type"], Is.EqualTo(BridgeProtocol.StateSnapshotType));
            Assert.That((string)JObject.Parse(transport.Sent[1])["type"], Is.EqualTo(BridgeProtocol.CommandResultType));
        }

        [Test]
        public void Emit_UnattachedTransport_CountsUnattachedAndDrops()
        {
            var stats = new BridgeStats();
            var transport = new CapturingTransport { Attached = false };
            var emitter = new BridgeEmitter(transport, stats, () => 0d);

            emitter.Emit(BridgeProtocol.StateSnapshotType, Payload(1));

            Assert.That(transport.Sent, Is.Empty);
            Assert.That(stats.Unattached, Is.EqualTo(1));
            Assert.That(stats.Dropped, Is.EqualTo(1));
            Assert.That(stats.Sent, Is.EqualTo(0));
        }

        [Test]
        public void PayloadReader_MissingField_IsDistinctFromDefaultValue()
        {
            Assert.That(BridgePayloadReader.TryCreate("{\"keepProgram\":false}", out BridgePayloadReader present, out _), Is.True);
            Assert.That(present.Has("keepProgram"), Is.True);
            Assert.That(present.TryGetBool("keepProgram", out bool keep), Is.True);
            Assert.That(keep, Is.False);

            Assert.That(BridgePayloadReader.TryCreate("{}", out BridgePayloadReader absent, out _), Is.True);
            Assert.That(absent.Has("keepProgram"), Is.False);
            Assert.That(absent.TryGetBool("keepProgram", out _), Is.False, "absent must not look like false");

            Assert.That(absent.TryGetInt("count", out _), Is.False);
            Assert.That(absent.TryGetDouble("scale", out _), Is.False);
            Assert.That(absent.TryGetDoubleArray("target", out _), Is.False);
        }

        [Test]
        public void PayloadReader_WrongType_ReportsAbsent()
        {
            Assert.That(BridgePayloadReader.TryCreate("{\"count\":\"2\"}", out BridgePayloadReader reader, out _), Is.True);

            Assert.That(reader.Has("count"), Is.True);
            Assert.That(reader.TryGetInt("count", out _), Is.False);
            Assert.That(reader.TryGetString("count", out _), Is.True);
        }

        [Test]
        public void PayloadReader_NonObjectPayload_FailsWithStableCode()
        {
            Assert.That(BridgePayloadReader.TryCreate("[1,2]", out _, out string error), Is.False);
            Assert.That(error, Is.EqualTo("payload.not_object"));

            Assert.That(BridgePayloadReader.TryCreate("{oops", out _, out string parseError), Is.False);
            Assert.That(parseError, Is.EqualTo("payload.not_json"));
        }

        [Test]
        public void Emitter_BuildEnvelopeJson_AlwaysCarriesVersionTypeAndObjectPayload()
        {
            string json = BridgeEmitter.BuildEnvelopeJson(BridgeProtocol.BootReadyType, null, null);
            JObject envelope = JObject.Parse(json);

            Assert.That((int)envelope["v"], Is.EqualTo(BridgeProtocol.ProtocolVersion));
            Assert.That((string)envelope["type"], Is.EqualTo(BridgeProtocol.BootReadyType));
            Assert.That(envelope["id"], Is.Null, "facts do not carry an id");
            Assert.That(envelope["payload"].Type, Is.EqualTo(JTokenType.Object));
        }

        // ---- issue #79: M11 §5 handshake gate (opt-in) ----

        [Test]
        public void Receive_GateOff_CommandBeforeHandshake_ExecutesNormally()
        {
            var (hub, transport, stats) = CreateHub();
            bool handled = false;
            hub.Register(BridgeProtocol.SimStepType, _ => handled = true);

            Assert.That(hub.EnforceHandshake, Is.False, "opt-in: the default must stay off so existing callers do not regress");
            Assert.That(hub.HandshakeCompleted, Is.False);

            hub.Receive("{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-c:1\",\"payload\":{}}");

            Assert.That(handled, Is.True);
            Assert.That(stats.Dropped, Is.EqualTo(0));
            Assert.That((bool)JObject.Parse(transport.Sent[0])["payload"]["ok"], Is.True);
        }

        [Test]
        public void Receive_GateOn_CommandBeforeHandshake_IsDroppedCountedAndRepliesHandshakeRequired()
        {
            var (hub, transport, stats) = CreateHub();
            hub.EnforceHandshake = true;
            bool handled = false;
            hub.Register(BridgeProtocol.SimStepType, _ => handled = true);

            hub.Receive("{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-c:2\",\"payload\":{\"count\":1}}");

            Assert.That(handled, Is.False, "no handler may run before the handshake");
            Assert.That(stats.Dropped, Is.EqualTo(1));
            Assert.That(stats.Sent, Is.EqualTo(1));
            Assert.That(transport.Sent, Has.Count.EqualTo(1));

            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["type"], Is.EqualTo(BridgeProtocol.CommandResultType));
            Assert.That((string)reply["payload"]["id"], Is.EqualTo("web-c:2"), "the caller must still be able to correlate");
            Assert.That((bool)reply["payload"]["ok"], Is.False);
            Assert.That((string)reply["payload"]["code"], Is.EqualTo(BridgeHub.HandshakeRequiredCode));
        }

        [Test]
        public void Receive_GateOn_NonCommandBeforeHandshake_IsStillDispatched()
        {
            var (hub, transport, stats) = CreateHub();
            hub.EnforceHandshake = true;
            bool handled = false;
            hub.Register(BridgeProtocol.StateSnapshotType, _ => handled = true);

            hub.Receive("{\"v\":1,\"type\":\"state.snapshot\",\"payload\":{}}");

            Assert.That(handled, Is.True, "the gate covers commands only");
            Assert.That(stats.Dropped, Is.EqualTo(0));
            Assert.That(transport.Sent, Is.Empty);
        }

        [TestCase(BridgeProtocol.BridgeHelloType, "{\"protocol\":\"robo-bridge\",\"buildId\":\"b\",\"capabilities\":[]}")]
        [TestCase(BridgeProtocol.BootReadyType, "{}")]
        public void Receive_GateOn_HandshakeType_CompletesHandshakeAndLetsCommandsThrough(string handshakeType, string payloadJson)
        {
            var (hub, transport, _) = CreateHub();
            hub.EnforceHandshake = true;
            bool handled = false;
            hub.Register(BridgeProtocol.SimStepType, _ => handled = true);

            hub.Receive("{\"v\":1,\"type\":\"" + handshakeType + "\",\"payload\":" + payloadJson + "}");

            Assert.That(hub.HandshakeCompleted, Is.True, handshakeType + " must complete the handshake");

            hub.Receive("{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-c:3\",\"payload\":{\"count\":1}}");

            Assert.That(handled, Is.True);
            Assert.That(transport.Sent, Has.Count.EqualTo(1), "the handshake itself is never answered");
            Assert.That((bool)JObject.Parse(transport.Sent[0])["payload"]["ok"], Is.True);
        }

        [Test]
        public void MarkHandshakeComplete_OpensTheGateForLaterCommands()
        {
            var (hub, transport, _) = CreateHub();
            hub.EnforceHandshake = true;
            bool handled = false;
            hub.Register(BridgeProtocol.SimStepType, _ => handled = true);

            hub.Receive("{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-c:4\",\"payload\":{}}");
            Assert.That(handled, Is.False);

            hub.MarkHandshakeComplete();
            hub.Receive("{\"v\":1,\"type\":\"sim.step\",\"id\":\"web-c:5\",\"payload\":{}}");

            Assert.That(handled, Is.True);
            Assert.That(transport.Sent, Has.Count.EqualTo(2));
            Assert.That((bool)JObject.Parse(transport.Sent[1])["payload"]["ok"], Is.True);
        }

        // ---- issues #76/#86: the six new contract types register and dispatch ----

        [TestCase(BridgeProtocol.ProgramStepType, "web-n:1", "{}")]
        [TestCase(BridgeProtocol.WaypointRenameType, "web-n:2", "{\"id\":3,\"name\":\"P3\"}")]
        [TestCase(BridgeProtocol.WaypointDeleteType, "web-n:3", "{\"id\":4}")]
        [TestCase(BridgeProtocol.WaypointMoveType, "web-n:4", "{\"id\":5,\"toIndex\":1}")]
        [TestCase(BridgeProtocol.InteractPickType, "web-n:5", "{\"xNdc\":0.25,\"yNdc\":-0.5}")]
        public void Register_NewContractType_DispatchesAndRepliesWithSameId(string type, string id, string payloadJson)
        {
            var (hub, transport, stats) = CreateHub();
            var seen = new List<BridgeEnvelope>();
            hub.Register(type, envelope => seen.Add(envelope));

            Assert.That(BridgeEnvelope.IsCommandType(type), Is.True, type + " must be a command in contracts/bridge.json");

            hub.Receive("{\"v\":1,\"type\":\"" + type + "\",\"id\":\"" + id + "\",\"payload\":" + payloadJson + "}");

            Assert.That(seen, Has.Count.EqualTo(1));
            Assert.That(seen[0].Type, Is.EqualTo(type));
            Assert.That(stats.Dropped, Is.EqualTo(0));

            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["payload"]["id"], Is.EqualTo(id));
            Assert.That((bool)reply["payload"]["ok"], Is.True);
        }

        [Test]
        public void RegisterCommand_NewContractType_WithoutSugar_UsesCommandResultOfHandler()
        {
            var (hub, transport, _) = CreateHub();
            hub.RegisterCommand(BridgeProtocol.ProgramStepType, envelope => CommandResult.Success(envelope.Id));

            hub.Receive("{\"v\":1,\"type\":\"program.step\",\"id\":\"web-n:6\",\"payload\":{}}");

            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["payload"]["id"], Is.EqualTo("web-n:6"));
            Assert.That((bool)reply["payload"]["ok"], Is.True);
        }

        [Test]
        public void RegisterWaypointRenameHandler_ForwardsParsedPayloadAndHubFillsId()
        {
            var (hub, transport, _) = CreateHub();
            int seenId = -1;
            string seenName = null;
            hub.RegisterWaypointRenameHandler((id, name) =>
            {
                seenId = id;
                seenName = name;
                return CommandResult.Success(null);
            });

            hub.Receive("{\"v\":1,\"type\":\"waypoint.rename\",\"id\":\"web-w:1\",\"payload\":{\"id\":7,\"name\":\"Home\"}}");

            Assert.That(seenId, Is.EqualTo(7));
            Assert.That(seenName, Is.EqualTo("Home"));

            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((string)reply["payload"]["id"], Is.EqualTo("web-w:1"), "a handler without an id inherits the envelope id");
            Assert.That((bool)reply["payload"]["ok"], Is.True);
        }

        [Test]
        public void RegisterWaypointMoveHandler_MissingToIndex_RepliesMalformedWithoutCallingBusiness()
        {
            var (hub, transport, _) = CreateHub();
            bool called = false;
            hub.RegisterWaypointMoveHandler((id, toIndex) =>
            {
                called = true;
                return CommandResult.Success(null);
            });

            hub.Receive("{\"v\":1,\"type\":\"waypoint.move\",\"id\":\"web-w:2\",\"payload\":{\"id\":1}}");

            Assert.That(called, Is.False);
            JObject reply = JObject.Parse(transport.Sent[0]);
            Assert.That((bool)reply["payload"]["ok"], Is.False);
            Assert.That((string)reply["payload"]["code"], Is.EqualTo(ErrorCodes.M11MalformedMessage));
        }

        [Test]
        public void RegisterInteractPickHandler_OptionalButton_IsNullWhenAbsent()
        {
            var (hub, transport, _) = CreateHub();
            double seenX = 0d;
            double seenY = 0d;
            int? seenButton = -1;
            hub.RegisterInteractPickHandler((x, y, button) =>
            {
                seenX = x;
                seenY = y;
                seenButton = button;
                return CommandResult.Success(null);
            });

            hub.Receive("{\"v\":1,\"type\":\"interact.pick\",\"id\":\"web-p:1\",\"payload\":{\"xNdc\":0.5,\"yNdc\":-0.25}}");

            Assert.That(seenX, Is.EqualTo(0.5d));
            Assert.That(seenY, Is.EqualTo(-0.25d));
            Assert.That(seenButton, Is.Null, "an absent button must not degrade into button 0");

            hub.Receive("{\"v\":1,\"type\":\"interact.pick\",\"id\":\"web-p:2\",\"payload\":{\"xNdc\":0,\"yNdc\":0,\"button\":2}}");
            Assert.That(seenButton, Is.EqualTo(2));
            Assert.That(transport.Sent, Has.Count.EqualTo(2));
        }

        [TestCase(null)]
        [TestCase("robot_link_3")]
        public void Emit_InteractPickedFact_IsSentWithoutCommandReply(string objectId)
        {
            var stats = new BridgeStats();
            var transport = new CapturingTransport();
            var emitter = new BridgeEmitter(transport, stats, () => 0d);

            BridgeCommandHandlers.EmitInteractPicked(emitter, objectId, 0.1d, -0.2d);

            Assert.That(transport.Sent, Has.Count.EqualTo(1));
            JObject fact = JObject.Parse(transport.Sent[0]);
            Assert.That((string)fact["type"], Is.EqualTo(BridgeProtocol.InteractPickedType));
            Assert.That((string)fact["payload"]["objectId"], Is.EqualTo(objectId));
            Assert.That((double)fact["payload"]["xNdc"], Is.EqualTo(0.1d).Within(1e-9));
            Assert.That(fact["id"], Is.Null, "facts carry no correlation id");
            Assert.That(stats.Sent, Is.EqualTo(1));
            Assert.That(stats.Dropped, Is.EqualTo(0), "a fact never triggers a command.result");
        }

        private static Dictionary<string, object> Payload(int n) =>
            new Dictionary<string, object> { { "n", n } };

        /// <summary>Builds a parsed envelope through the public parser so Dispatch tests do not re-implement parsing.</summary>
        private sealed class BridgeEnvelopeAccessor
        {
            private string _type;
            private string _id;
            private string _payloadJson;

            public BridgeEnvelopeAccessor With(string type, string id, string payloadJson)
            {
                _type = type;
                _id = id;
                _payloadJson = payloadJson;
                return this;
            }

            public BridgeEnvelope Build()
            {
                string json = "{\"v\":1,\"type\":\"" + _type + "\",\"id\":\"" + _id + "\",\"payload\":" + _payloadJson + "}";
                Assert.That(BridgeEnvelope.TryParse(json, out BridgeEnvelope envelope, out BridgeParseError error), Is.True, error.ToString());
                return envelope;
            }
        }
    }
}
