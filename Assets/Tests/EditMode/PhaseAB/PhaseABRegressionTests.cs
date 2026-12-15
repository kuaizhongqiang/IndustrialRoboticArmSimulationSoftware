using System;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.Bridge;
using RoboSim.Bridge.Generated;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.World.Simulation;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.Tests.EditMode.PhaseAB
{
    /// <summary>Regression cases for the phase A/B integration and correctness fixes.</summary>
    public sealed class PhaseABRegressionTests
    {
        [Test]
        public void EventBus_HandlerThrows_LaterHandlersStillReceive()
        {
            var bus = new SimulationEventBus();
            int received = 0;
            bus.Subscribe<TestEvent>(_ => throw new InvalidOperationException("boom"));
            bus.Subscribe<TestEvent>(_ => received++);

            bus.Publish(new TestEvent(1));

            Assert.AreEqual(1, received);
        }

        [Test]
        public void EventBus_SubscribeDuringPublish_DoesNotChangeCurrentFanout()
        {
            var bus = new SimulationEventBus();
            int first = 0;
            int late = 0;
            bus.Subscribe<TestEvent>(_ =>
            {
                first++;
                bus.Subscribe<TestEvent>(__ => late++);
            });

            bus.Publish(new TestEvent(1));

            Assert.AreEqual(1, first);
            Assert.AreEqual(0, late);
        }

        [Test]
        public void Clock_SetStepCallback_KeepsAddStepListeners()
        {
            var clock = new SimulationClock(RoboSim.Core.Events.NullLogSink.Instance);
            int legacy = 0;
            int listener = 0;
            clock.AddStepListener(_ => listener++);
            clock.SetStepCallback(_ => legacy++);

            clock.StepOnce();

            Assert.AreEqual(1, legacy);
            Assert.AreEqual(1, listener);
        }

        [Test]
        public void Clock_ListenerThrows_LaterListenersStillRun()
        {
            var clock = new SimulationClock(RoboSim.Core.Events.NullLogSink.Instance);
            int later = 0;
            clock.AddStepListener(_ => throw new InvalidOperationException("boom"));
            clock.AddStepListener(_ => later++);

            clock.StepOnce();

            Assert.AreEqual(1, later);
        }

        [Test]
        public void BridgeEmitter_AlertFact_IsSentImmediately()
        {
            var transport = new RecordingTransport();
            var emitter = new BridgeEmitter(transport, new BridgeStats(), () => 0d);

            emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object> { { "code", "A" } });
            emitter.Emit(BridgeProtocol.AlertRaiseType, new Dictionary<string, object> { { "code", "B" } });

            Assert.AreEqual(2, transport.Sent.Count);
            StringAssert.Contains("\"code\":\"A\"", transport.Sent[0]);
            StringAssert.Contains("\"code\":\"B\"", transport.Sent[1]);
        }

        [Test]
        public void BridgeEmitter_SnapshotStream_IsStillMerged()
        {
            double now = 0d;
            var transport = new RecordingTransport();
            var emitter = new BridgeEmitter(transport, new BridgeStats(), () => now);

            // First emit sends immediately; a second inside the window is merged (kept newest).
            emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 1 } });
            emitter.Emit(BridgeProtocol.StateSnapshotType, new Dictionary<string, object> { { "n", 2 } });

            Assert.AreEqual(1, transport.Sent.Count);
            StringAssert.Contains("\"n\":1", transport.Sent[0]);

            // Once the window elapses, FlushDue sends the newest merged payload.
            now = BridgeEmitter.ThrottleWindowSeconds + 0.01d;
            emitter.FlushDue();
            Assert.AreEqual(2, transport.Sent.Count);
            StringAssert.Contains("\"n\":2", transport.Sent[1]);
        }

        [Test]
        public void JointVectorLerp_EndpointAndMidpoint_AreExact()
        {
            JointVector a = new JointVector(0d, 1d, 2d, 3d, 4d, 5d);
            JointVector b = new JointVector(6d, 7d, 8d, 9d, 10d, 11d);

            JointVector atZero = JointVector.Lerp(a, b, 0d);
            JointVector atOne = JointVector.Lerp(a, b, 1d);
            JointVector atHalf = JointVector.Lerp(a, b, 0.5d);

            Assert.AreEqual(a, atZero);
            Assert.AreEqual(b, atOne);
            Assert.AreEqual(3d, atHalf.J1, 1e-12);
            Assert.AreEqual(8d, atHalf.J6, 1e-12);
        }

        [Test]
        public void CollisionTolerance_IsAboveFloatPrecision()
        {
            Assert.Greater(Tolerances.CollisionPenetration, 1e-5,
                "P-22: threshold must be reproducible above float ULP near 1 m.");
        }

        private readonly struct TestEvent
        {
            public readonly int Value;
            public TestEvent(int value) { Value = value; }
        }

        private sealed class RecordingTransport : IBridgeTransport
        {
            public readonly List<string> Sent = new List<string>();
            public bool IsAttached => true;
            public void Send(string json) => Sent.Add(json);
        }
    }
}
