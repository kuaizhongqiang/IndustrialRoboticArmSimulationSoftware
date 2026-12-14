using System;
using System.Collections.Generic;

namespace RoboSim.Cli.Control
{
    /// <summary>One sequenced entry in a ring.</summary>
    /// <typeparam name="T">Entry payload type.</typeparam>
    public readonly struct RingEntry<T>
    {
        /// <summary>Creates an entry.</summary>
        public RingEntry(long seq, T item)
        {
            Seq = seq;
            Item = item;
        }

        /// <summary>Monotonically increasing sequence number, starting at 1.</summary>
        public long Seq { get; }

        /// <summary>Payload.</summary>
        public T Item { get; }
    }

    /// <summary>Result of a cursor based read.</summary>
    /// <typeparam name="T">Entry payload type.</typeparam>
    public sealed class RingSlice<T>
    {
        /// <summary>Creates a slice.</summary>
        public RingSlice(List<RingEntry<T>> items, long cursor, bool overflow)
        {
            Items = items;
            Cursor = cursor;
            Overflow = overflow;
        }

        /// <summary>Entries strictly after the requested cursor.</summary>
        public List<RingEntry<T>> Items { get; }

        /// <summary>Last sequence number handed out so far (the next X-Cursor).</summary>
        public long Cursor { get; }

        /// <summary>True when the requested cursor predates the oldest retained entry (X-Overflow: 1).</summary>
        public bool Overflow { get; }
    }

    /// <summary>
    /// Fixed-capacity, sequenced ring (M12 §4.1: capacity 2000, cursor based reads, overflow marker).
    /// Old entries are dropped silently from the front; consumers detect the gap via <c>X-Overflow</c>.
    /// </summary>
    /// <typeparam name="T">Entry payload type.</typeparam>
    public sealed class BoundedRing<T>
    {
        private readonly object _gate = new object();
        private readonly Queue<RingEntry<T>> _entries;
        private readonly int _capacity;
        private long _lastSeq;
        private long _dropped;

        /// <summary>Creates a ring with the given capacity.</summary>
        public BoundedRing(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "Ring capacity must be positive.");
            }

            _capacity = capacity;
            _entries = new Queue<RingEntry<T>>(Math.Min(capacity, 256));
        }

        /// <summary>Ring capacity.</summary>
        public int Capacity => _capacity;

        /// <summary>Last sequence number handed out; 0 when empty.</summary>
        public long LastSeq
        {
            get
            {
                lock (_gate)
                {
                    return _lastSeq;
                }
            }
        }

        /// <summary>Sequence number of the oldest retained entry; LastSeq + 1 when empty.</summary>
        public long OldestSeq
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count == 0 ? _lastSeq + 1 : _entries.Peek().Seq;
                }
            }
        }

        /// <summary>Number of entries currently retained.</summary>
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count;
                }
            }
        }

        /// <summary>Number of entries dropped because of capacity, since start.</summary>
        public long Dropped
        {
            get
            {
                lock (_gate)
                {
                    return _dropped;
                }
            }
        }

        /// <summary>Appends an entry and returns its sequence number.</summary>
        public long Append(T item)
        {
            lock (_gate)
            {
                long seq = ++_lastSeq;
                _entries.Enqueue(new RingEntry<T>(seq, item));
                while (_entries.Count > _capacity)
                {
                    _entries.Dequeue();
                    _dropped++;
                }

                return seq;
            }
        }

        /// <summary>Reads every entry with a sequence number strictly greater than <paramref name="since"/>.</summary>
        public RingSlice<T> Since(long since)
        {
            lock (_gate)
            {
                var items = new List<RingEntry<T>>();
                bool overflow = false;
                if (_entries.Count > 0 && since < _entries.Peek().Seq - 1)
                {
                    overflow = true;
                }

                foreach (RingEntry<T> entry in _entries)
                {
                    if (entry.Seq > since)
                    {
                        items.Add(entry);
                    }
                }

                return new RingSlice<T>(items, _lastSeq, overflow);
            }
        }
    }
}
