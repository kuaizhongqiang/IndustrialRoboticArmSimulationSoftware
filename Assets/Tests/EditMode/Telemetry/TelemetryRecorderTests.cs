using System;
using NUnit.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Telemetry.Abstractions;
using RoboSim.Telemetry.Implementation;

namespace RoboSim.Tests.EditMode.Telemetry
{
    /// <summary>U-05 / U-06 / U-07 acceptance tests for the telemetry recorder.</summary>
    public sealed class TelemetryRecorderTests
    {
        /// <summary>U-05: reaching MaxSamples stops recording and raises BufferFull once.</summary>
        [Test]
        public void Record_AtMaxSamples_StopsAndRaisesBufferFullOnce()
        {
            var recorder = new TelemetryRecorder();
            int fullCount = 0;
            recorder.BufferFull += () => fullCount++;
            recorder.Start(1, new TelemetryOptions { MaxSamples = 8, SampleEveryNSteps = 1 });

            for (int i = 0; i < 10; i++)
            {
                recorder.Record(Sample(i));
            }

            Assert.That(recorder.SampleCount, Is.EqualTo(8L));
            Assert.That(recorder.IsRecording, Is.False);
            Assert.That(fullCount, Is.EqualTo(1));
            Assert.That(recorder.Buffer.Count, Is.EqualTo(8));
        }

        /// <summary>U-06: Clear resets count and latest sample.</summary>
        [Test]
        public void Clear_AfterRecord_ResetsCountAndLatest()
        {
            var recorder = new TelemetryRecorder();
            recorder.Start(1, new TelemetryOptions());
            recorder.Record(Sample(0));
            recorder.Clear();

            Assert.That(recorder.SampleCount, Is.Zero);
            Assert.That(recorder.Latest, Is.Null);
            Assert.That(recorder.Buffer.Count, Is.Zero);
        }

        /// <summary>U-07: ten thousand Record calls perform no managed allocation.</summary>
        [Test]
        public void Record_TenThousandCalls_DoesNotAllocate()
        {
            var recorder = new TelemetryRecorder();
            recorder.Start(1, new TelemetryOptions { MaxSamples = 20000, SampleEveryNSteps = 1 });

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                recorder.Record(Sample(i));
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero, "Record() must not allocate on the sample path.");
            Assert.That(recorder.SampleCount, Is.EqualTo(10000L));
        }

        /// <summary>Builds a sample from value types only, so the helper itself never allocates.</summary>
        private static TelemetrySample Sample(int index) => new TelemetrySample(
            index * 0.0041666667d,
            index,
            1,
            new JointVector(index, index + 1, index + 2, index + 3, index + 4, index + 5),
            JointVector.Zero,
            JointVector.Zero,
            Pose.Identity,
            0d,
            index,
            SampleFlags.None);
    }
}
