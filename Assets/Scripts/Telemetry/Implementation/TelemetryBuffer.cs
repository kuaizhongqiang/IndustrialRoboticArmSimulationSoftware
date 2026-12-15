using System;
using System.Collections;
using System.Collections.Generic;
using RoboSim.Telemetry.Abstractions;

namespace RoboSim.Telemetry.Implementation
{
    /// <summary>
    /// Fixed-capacity telemetry buffer backed by fixed-size chunks. P-17: chunks are allocated
    /// lazily so a default 200 000-sample session does not reserve ~48 MB up front (WebGL starts
    /// with a ~32 MB heap). A chunk is allocated only when the first sample needs it; the steady
    /// state write path is still allocation-free. Once capacity is reached writes are rejected
    /// instead of silently discarding samples (AR-12).
    /// </summary>
    public sealed class TelemetryBuffer
    {
        /// <summary>Number of samples stored in each chunk.</summary>
        public const int ChunkSize = 4096;

        private readonly List<TelemetrySample[]> _chunks = new List<TelemetrySample[]>();
        private readonly ReadOnlyView _readOnlyView;
        private int _maxSamples;
        private int _count;

        /// <summary>Creates a buffer that accepts at most <paramref name="maxSamples"/> samples.</summary>
        /// <param name="maxSamples">Maximum number of samples. Must be greater than zero.</param>
        public TelemetryBuffer(int maxSamples)
        {
            _readOnlyView = new ReadOnlyView(this);
            Reset(maxSamples);
        }

        /// <summary>Discards all samples and applies a new capacity.</summary>
        /// <param name="maxSamples">Maximum number of samples. Must be greater than zero.</param>
        public void Reset(int maxSamples)
        {
            if (maxSamples <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxSamples), "Buffer capacity must be positive.");
            }

            _maxSamples = maxSamples;
            _count = 0;

            int requiredChunks = (maxSamples + ChunkSize - 1) / ChunkSize;
            _chunks.Clear();
            if (_chunks.Capacity < requiredChunks)
            {
                _chunks.Capacity = requiredChunks;
            }

            // P-17: allocate the first chunk eagerly; the rest grow on demand in Add().
            _chunks.Add(new TelemetrySample[ChunkSize]);
        }

        /// <summary>Removes all samples while keeping the allocated chunks.</summary>
        public void Clear() => _count = 0;

        /// <summary>Appends one sample without allocating.</summary>
        /// <param name="sample">Sample to append.</param>
        /// <returns>True when the sample was stored; false when capacity has been reached.</returns>
        public bool Add(in TelemetrySample sample)
        {
            if (_count >= _maxSamples)
            {
                return false;
            }

            int chunkIndex = _count / ChunkSize;
            // Lazy chunk allocation happens once per ChunkSize samples, never every step.
            if (chunkIndex >= _chunks.Count)
            {
                _chunks.Add(new TelemetrySample[ChunkSize]);
            }

            _chunks[chunkIndex][_count % ChunkSize] = sample;
            _count++;
            return true;
        }

        /// <summary>Gets a stored sample by capture order.</summary>
        /// <param name="index">Zero-based index in the range [0, Count).</param>
        /// <returns>The sample at <paramref name="index"/>.</returns>
        public TelemetrySample this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return _chunks[index / ChunkSize][index % ChunkSize];
            }
        }

        /// <summary>Number of samples currently stored.</summary>
        public int Count => _count;

        /// <summary>Returns the cached read-only view over the stored samples.</summary>
        /// <returns>A view that reflects the current buffer contents without allocating.</returns>
        public IReadOnlyList<TelemetrySample> AsReadOnly() => _readOnlyView;

        /// <summary>Non-allocating read-only facade; delegates directly to the owning buffer.</summary>
        private sealed class ReadOnlyView : IReadOnlyList<TelemetrySample>
        {
            private readonly TelemetryBuffer _owner;

            /// <summary>Creates a view over the given buffer.</summary>
            /// <param name="owner">Buffer to expose.</param>
            internal ReadOnlyView(TelemetryBuffer owner) => _owner = owner;

            /// <summary>Gets the sample at the given capture index.</summary>
            /// <param name="index">Zero-based index.</param>
            /// <returns>The stored sample.</returns>
            public TelemetrySample this[int index] => _owner[index];

            /// <summary>Number of stored samples.</summary>
            public int Count => _owner.Count;

            /// <summary>Enumerates the stored samples in capture order.</summary>
            /// <returns>An enumerator over the samples.</returns>
            public IEnumerator<TelemetrySample> GetEnumerator()
            {
                for (int i = 0; i < _owner.Count; i++)
                {
                    yield return _owner[i];
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
