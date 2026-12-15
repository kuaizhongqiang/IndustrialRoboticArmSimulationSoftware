using System;
using System.Collections.Generic;
using NUnit.Framework;
using RoboSim.App.Bootstrap;
using RoboSim.Core.Events;
using RoboSim.Core.Numerics;
using RoboSim.Robot.Dynamics.Abstractions;
using RoboSim.Robot.Instance.Abstractions;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Teaching.Abstractions;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;
using RoboSim.World.Simulation;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.Tests.EditMode.Telemetry
{
    public sealed class StepPhaseTests
    {
        [Test]
        public void OnStep_EveryStepUpdatesLive_RecordOnlyOnSampledSteps()
        {
            var clock = new SimulationClock(new NullLog());
            var registry = new FakeRegistry();
            var instance = new FakeInstance(1, null);
            registry.Register(instance);

            var options = new TelemetryOptions { SampleEveryNSteps = 4, MaxSamples = 64 };
            var recorder = new TelemetryRecorder();
            recorder.Start(1, options);

            var live = new LiveTelemetry();
            var sink = new TelemetryStepSink(clock, registry, recorder, live, options: options);
            sink.Initialize();

            for (int i = 0; i < 12; i++)
            {
                clock.StepOnce();
            }

            Assert.That(clock.FrameIndex, Is.EqualTo(12L));
            Assert.That(live.TryGetLatest(1, out var latest), Is.True);
            Assert.That(latest.FrameIndex, Is.EqualTo(12L));
            Assert.That(recorder.SampleCount, Is.EqualTo(3L));
            Assert.That(recorder.Buffer.Count, Is.EqualTo(3));
            Assert.That(recorder.Buffer[0].FrameIndex, Is.EqualTo(4L));
            Assert.That(recorder.Buffer[2].FrameIndex, Is.EqualTo(12L));
            Assert.That(latest.Flags, Is.EqualTo(SampleFlags.TorqueValid));
        }

        [Test]
        public void OnStep_InstancesAreProcessedInAscendingRobotIdOrder()
        {
            var clock = new SimulationClock(new NullLog());
            var registry = new FakeRegistry();
            var processed = new List<int>();

            // Register out of order; the registry contract returns ascending robotId snapshots.
            registry.Register(new FakeInstance(3, processed));
            registry.Register(new FakeInstance(1, processed));
            registry.Register(new FakeInstance(2, processed));

            var recorder = new TelemetryRecorder();
            var live = new LiveTelemetry();
            var sink = new TelemetryStepSink(
                clock, registry, recorder, live,
                options: new TelemetryOptions { SampleEveryNSteps = 4, MaxSamples = 64 });
            sink.Initialize();

            clock.StepOnce();

            Assert.That(processed, Is.EqualTo(new[] { 1, 2, 3 }));
        }

        [Test]
        public void OnStep_CycleTimingProvider_IsUsedForCycleFields()
        {
            var clock = new SimulationClock(new NullLog());
            var registry = new FakeRegistry();
            registry.Register(new FakeInstance(1, null));

            var recorder = new TelemetryRecorder();
            var live = new LiveTelemetry();
            var sink = new TelemetryStepSink(
                clock, registry, recorder, live,
                options: new TelemetryOptions { SampleEveryNSteps = 4, MaxSamples = 64 },
                cycleTimingProvider: id => (1.25d, id + 10));
            sink.Initialize();

            clock.StepOnce();

            Assert.That(live.TryGetLatest(1, out var latest), Is.True);
            Assert.That(latest.CycleTime, Is.EqualTo(1.25d));
            Assert.That(latest.CycleId, Is.EqualTo(11));
        }

        private sealed class NullLog : ILogSink
        {
            public void Log(LogSeverity severity, string code, string message)
            {
            }
        }

        private sealed class FakeRegistry : IRobotInstanceRegistry
        {
            private readonly List<IRobotInstance> _instances = new List<IRobotInstance>();

            public void Register(IRobotInstance instance) => _instances.Add(instance);

            public bool Unregister(int robotId)
            {
                int index = _instances.FindIndex(i => i.RobotId == robotId);
                if (index < 0) return false;
                _instances.RemoveAt(index);
                return true;
            }

            public IRobotInstance Get(int robotId) => _instances.Find(i => i.RobotId == robotId);

            public IReadOnlyList<IRobotInstance> SnapshotOrdered()
            {
                var copy = new List<IRobotInstance>(_instances);
                copy.Sort((a, b) => a.RobotId.CompareTo(b.RobotId));
                return copy;
            }
        }

        private sealed class FakeInstance : IRobotInstance
        {
            private readonly List<int> _processed;

            public FakeInstance(int robotId, List<int> processed)
            {
                RobotId = robotId;
                _processed = processed;
            }

            public int RobotId { get; }

            // The sink reads Joints once per instance per step; use it to observe processing order.
            public JointVector Joints
            {
                get
                {
                    if (_processed != null) _processed.Add(RobotId);
                    return JointVector.Zero;
                }
            }

            public JointVector PreviousJoints => JointVector.Zero;
            public IReadOnlyList<Pose> LinkPoses => Array.Empty<Pose>();
            public IRobotModel Model => null;
            public IProgramPlayer ProgramPlayer => null;
            public IJogController Jog => null;
            public JointVector JointVelocities => JointVector.Zero;
            public JointVector JointAccelerations => JointVector.Zero;
            public JointVector JointTorques => JointVector.Zero;
            public Pose TcpPose => Pose.Identity;
            public PayloadState Payload => PayloadState.None;
            public bool IsColliding => false;
            public bool IsSelfColliding => false;
            public bool IsNearSingularity => false;
            public bool IsOverloaded => false;
            public bool IsAborted => false;
            public string LastCollisionObjectId => string.Empty;

            public void AdvanceMotion(double fixedDeltaTime) { }
            public void DetectCollision() { }
            public void ComputeDynamics() { }
            public void ResetToInitial() { }
            public void ApplyJointState(JointVector joints, JointVector velocities, JointVector accelerations) { }
            public void SetJoints(JointVector joints) { }
            public void SetPayload(PayloadState payload) { }
        }
    }
}
