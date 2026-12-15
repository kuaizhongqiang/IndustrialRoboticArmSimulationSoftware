using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoboSim.Bridge.Generated;

namespace RoboSim.Bridge
{
    /// <summary>
    /// Outbound funnel for the engine. Facts and streams are merged inside a 50 ms window per type so
    /// no code path can emit per frame (M11 §2/§6); handshake and replies bypass the window.
    /// </summary>
    public sealed class BridgeEmitter : IBridgeEmitter
    {
        /// <summary>Merge window for <see cref="Emit"/>; aligned with M11 §2 (≥ 50 ms).</summary>
        public const double ThrottleWindowSeconds = 0.05;

        /// <summary>
        /// P-21: only continuous streams may be merged. Facts, events and command results
        /// must be delivered verbatim or the window would swallow e.g. two simultaneous alerts.
        /// </summary>
        private static readonly string[] MergeableTypes =
        {
            BridgeProtocol.StateSnapshotType,
            BridgeProtocol.TelemetryDataType,
            BridgeProtocol.LogEntriesType,
        };

        private readonly IBridgeTransport _transport;
        private readonly BridgeStats _stats;
        private readonly Func<double> _nowSeconds;

        private readonly Dictionary<string, PendingMessage> _pending =
            new Dictionary<string, PendingMessage>(StringComparer.Ordinal);

        private readonly List<string> _pendingOrder = new List<string>();

        private readonly Dictionary<string, double> _lastSentSeconds =
            new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Creates an emitter producing envelopes for the given transport.</summary>
        /// <param name="transport">Transport; null becomes <see cref="NullBridgeTransport"/>.</param>
        /// <param name="stats">Shared counters; null creates a private set.</param>
        /// <param name="nowSeconds">Monotonic seconds supplier used by the merge window (injected for deterministic tests).</param>
        public BridgeEmitter(IBridgeTransport transport, BridgeStats stats, Func<double> nowSeconds = null)
        {
            _transport = transport ?? new NullBridgeTransport();
            _stats = stats ?? new BridgeStats();
            _nowSeconds = nowSeconds ?? StopwatchSeconds;
        }

        /// <summary>Number of message types currently holding a merged (not yet sent) payload.</summary>
        public int PendingTypeCount => _pending.Count;

        /// <summary>
        /// Raised when a merged payload is queued for a future due time. The host (W8) uses it to
        /// schedule a coroutine that wakes exactly when the window elapses instead of polling
        /// from an Update loop.
        /// </summary>
        public event Action PendingScheduled;

        /// <summary>
        /// Seconds until the earliest queued merged payload becomes due; <c>null</c> when nothing
        /// is pending. Never negative.
        /// </summary>
        /// <returns>Delay in seconds or null.</returns>
        public double? SecondsUntilNextDue()
        {
            if (_pendingOrder.Count == 0)
            {
                return null;
            }

            double now = _nowSeconds();
            double earliest = double.PositiveInfinity;
            for (int index = 0; index < _pendingOrder.Count; index++)
            {
                PendingMessage pending = _pending[_pendingOrder[index]];
                if (pending.DueSeconds < earliest)
                {
                    earliest = pending.DueSeconds;
                }
            }

            double delay = earliest - now;
            return delay > 0d ? delay : 0d;
        }

        /// <inheritdoc/>
        public void Emit(string type, object payload)
        {
            ValidateType(type);

            // P-21: discrete facts/events bypass the merge window so none is lost.
            if (!IsMergeable(type))
            {
                EmitImmediate(type, payload);
                return;
            }

            double now = _nowSeconds();
            if (!_lastSentSeconds.TryGetValue(type, out double lastSent) || now - lastSent >= ThrottleWindowSeconds)
            {
                RemovePending(type);
                SendNow(type, payload);
                _lastSentSeconds[type] = now;
                return;
            }

            // Inside the window: keep only the newest payload, replace the pending entry in place.
            if (_pending.TryGetValue(type, out PendingMessage pending))
            {
                pending.Payload = payload;
                return;
            }

            _pending[type] = new PendingMessage(payload, lastSent + ThrottleWindowSeconds);
            _pendingOrder.Add(type);
            PendingScheduled?.Invoke();
        }

        /// <inheritdoc/>
        public void EmitImmediate(string type, object payload)
        {
            ValidateType(type);
            RemovePending(type);
            SendNow(type, payload);
            _lastSentSeconds[type] = _nowSeconds();
        }

        /// <summary>
        /// Sends the merged payload of every type whose window elapsed. Call once per rendered frame;
        /// it sends nothing while the window is still open, so it is not an unthrottled path.
        /// </summary>
        /// <returns>Number of envelopes sent by this call.</returns>
        public int FlushDue()
        {
            if (_pendingOrder.Count == 0)
            {
                return 0;
            }

            double now = _nowSeconds();
            int sent = 0;
            for (int index = 0; index < _pendingOrder.Count;)
            {
                string type = _pendingOrder[index];
                PendingMessage pending = _pending[type];
                if (now >= pending.DueSeconds)
                {
                    _pending.Remove(type);
                    _pendingOrder.RemoveAt(index);
                    SendNow(type, pending.Payload);
                    _lastSentSeconds[type] = now;
                    sent++;
                    continue;
                }

                index++;
            }

            return sent;
        }

        /// <summary>Builds the envelope JSON actually handed to the transport.</summary>
        /// <param name="type">Message type.</param>
        /// <param name="id">Correlation id; omitted when null or empty.</param>
        /// <param name="payload">Payload object.</param>
        /// <returns>Compact envelope JSON.</returns>
        public static string BuildEnvelopeJson(string type, string id, object payload)
        {
            var root = new JObject
            {
                ["v"] = BridgeProtocol.ProtocolVersion,
                ["type"] = type,
            };

            if (!string.IsNullOrEmpty(id))
            {
                root["id"] = id;
            }

            root["payload"] = ToToken(payload);
            return root.ToString(Formatting.None);
        }

        private static JToken ToToken(object payload)
        {
            if (payload == null)
            {
                return new JObject();
            }

            if (payload is JToken token)
            {
                return token;
            }

            if (payload is string text)
            {
                return new JValue(text);
            }

            return JToken.FromObject(payload);
        }

        private static double StopwatchSeconds()
        {
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            return ticks / (double)System.Diagnostics.Stopwatch.Frequency;
        }

        private static bool IsMergeable(string type)
        {
            for (int i = 0; i < MergeableTypes.Length; i++)
            {
                if (string.Equals(type, MergeableTypes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ValidateType(string type)
        {
            if (string.IsNullOrEmpty(type))
            {
                throw new ArgumentException("Message type is required.", nameof(type));
            }

            if (!BridgeEnvelope.IsKnownType(type))
            {
                throw new ArgumentException("Type '" + type + "' is not declared in contracts/bridge.json.", nameof(type));
            }
        }

        private void SendNow(string type, object payload)
        {
            if (!_transport.IsAttached)
            {
                _stats.AddUnattached();
                _stats.AddDropped();
                return;
            }

            _transport.Send(BuildEnvelopeJson(type, null, payload));
            _stats.AddSent();
        }

        private void RemovePending(string type)
        {
            if (_pending.Remove(type))
            {
                _pendingOrder.Remove(type);
            }
        }

        private sealed class PendingMessage
        {
            public PendingMessage(object payload, double dueSeconds)
            {
                Payload = payload;
                DueSeconds = dueSeconds;
            }

            public object Payload { get; set; }

            public double DueSeconds { get; }
        }
    }
}
