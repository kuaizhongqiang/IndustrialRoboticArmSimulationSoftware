using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Control
{
    /// <summary>An enqueued command, without its sequence number (assigned by the ring).</summary>
    public sealed class QueuedCommand
    {
        /// <summary>Caller supplied command id (idempotency key).</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Command type from the closed word list.</summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>Payload object; empty object when the command takes no arguments.</summary>
        public JsonNode? Payload { get; set; }

        /// <summary>Serializes the command with its sequence number, as served over NDJSON.</summary>
        public JsonObject ToJson(long seq)
        {
            var json = new JsonObject
            {
                ["seq"] = seq,
                ["id"] = Id,
                ["type"] = Type,
            };

            if (Payload != null)
            {
                json["payload"] = Payload.DeepClone();
            }

            return json;
        }
    }

    /// <summary>A registered engine / editor / CLI client.</summary>
    public sealed class InstanceEntry
    {
        /// <summary>Client supplied id, unique per process.</summary>
        public string ClientId { get; set; } = string.Empty;

        /// <summary>Role: engine, editor or cli.</summary>
        public string Role { get; set; } = string.Empty;

        /// <summary>Free-form label, e.g. the Unity project path.</summary>
        public string? Label { get; set; }

        /// <summary>Registration timestamp (UTC).</summary>
        public DateTime RegisteredAtUtc { get; set; }

        /// <summary>Last heartbeat timestamp (UTC).</summary>
        public DateTime HeartbeatAtUtc { get; set; }

        /// <summary>True when no heartbeat arrived within the stale window.</summary>
        public bool IsStale(DateTime utcNow) =>
            (utcNow - HeartbeatAtUtc).TotalSeconds > CliInfo.InstanceStaleSeconds;

        /// <summary>Serializes the instance for /v1/instances.</summary>
        public JsonObject ToJson(DateTime utcNow) => new JsonObject
        {
            ["clientId"] = ClientId,
            ["role"] = Role,
            ["label"] = Label,
            ["registeredAtUtc"] = RegisteredAtUtc.ToString("O", CultureInfo.InvariantCulture),
            ["heartbeatAtUtc"] = HeartbeatAtUtc.ToString("O", CultureInfo.InvariantCulture),
            ["stale"] = IsStale(utcNow),
        };
    }

    /// <summary>Idempotency record for one command id.</summary>
    public sealed class IdempotencyEntry
    {
        /// <summary>Sequence number assigned on first enqueue.</summary>
        public long Seq { get; set; }

        /// <summary>Cached result payload once the engine reported it.</summary>
        public JsonNode? Result { get; set; }

        /// <summary>Expiry timestamp (UTC); the entry is purged after this instant.</summary>
        public DateTime ExpiresAtUtc { get; set; }
    }

    /// <summary>Ordered-by-construction state of the control service (M12 §3: the server is authoritative).</summary>
    public sealed class ControlState
    {
        private readonly object _instanceGate = new object();
        private readonly object _idempotencyGate = new object();
        private readonly Dictionary<string, InstanceEntry> _instances =
            new Dictionary<string, InstanceEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, IdempotencyEntry> _idempotency =
            new Dictionary<string, IdempotencyEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, JsonNode> _snapshots =
            new Dictionary<string, JsonNode>(StringComparer.Ordinal);

        private long _totalCommands;
        private long _totalResults;
        private long _totalEvents;
        private long _duplicateCommands;

        /// <summary>Creates the state for one server process.</summary>
        public ControlState(string token, string clientId, int ringCapacity = CliInfo.RingCapacity)
        {
            Token = token;
            ClientId = clientId;
            StartedAtUtc = DateTime.UtcNow;
            Commands = new BoundedRing<QueuedCommand>(ringCapacity);
            Results = new BoundedRing<JsonObject>(ringCapacity);
            Events = new BoundedRing<JsonObject>(ringCapacity);
        }

        /// <summary>Shared secret expected in X-Cli-Token.</summary>
        public string Token { get; }

        /// <summary>Server instance id, echoed by /health.</summary>
        public string ClientId { get; }

        /// <summary>Server start timestamp (UTC).</summary>
        public DateTime StartedAtUtc { get; }

        /// <summary>Command queue ring.</summary>
        public BoundedRing<QueuedCommand> Commands { get; }

        /// <summary>Command result ring.</summary>
        public BoundedRing<JsonObject> Results { get; }

        /// <summary>Event ring.</summary>
        public BoundedRing<JsonObject> Events { get; }

        /// <summary>Seconds since start.</summary>
        public double UptimeSeconds => (DateTime.UtcNow - StartedAtUtc).TotalSeconds;

        /// <summary>
        /// Registers or refreshes a client. A second editor against the same server is rejected
        /// (<c>duplicate_editor</c>, M12 §3 single-instance rule).
        /// </summary>
        public bool TryRegister(string clientId, string role, string? label, out InstanceEntry entry, out string errorCode)
        {
            errorCode = string.Empty;
            DateTime now = DateTime.UtcNow;
            lock (_instanceGate)
            {
                if (string.Equals(role, "editor", StringComparison.Ordinal))
                {
                    foreach (InstanceEntry existing in _instances.Values)
                    {
                        bool other = !string.Equals(existing.ClientId, clientId, StringComparison.Ordinal);
                        if (other
                            && string.Equals(existing.Role, "editor", StringComparison.Ordinal)
                            && !existing.IsStale(now))
                        {
                            entry = existing;
                            errorCode = "duplicate_editor";
                            return false;
                        }
                    }
                }

                if (!_instances.TryGetValue(clientId, out InstanceEntry? instance))
                {
                    instance = new InstanceEntry
                    {
                        ClientId = clientId,
                        Role = role,
                        Label = label,
                        RegisteredAtUtc = now,
                        HeartbeatAtUtc = now,
                    };
                    _instances[clientId] = instance;
                }
                else
                {
                    instance.Role = role;
                    instance.Label = label ?? instance.Label;
                    instance.HeartbeatAtUtc = now;
                }

                entry = instance;
                return true;
            }
        }

        /// <summary>Refreshes the heartbeat of a client; returns false when it is not registered.</summary>
        public bool Touch(string clientId)
        {
            lock (_instanceGate)
            {
                if (!_instances.TryGetValue(clientId, out InstanceEntry? instance))
                {
                    return false;
                }

                instance.HeartbeatAtUtc = DateTime.UtcNow;
                return true;
            }
        }

        /// <summary>Snapshot of the instance table.</summary>
        public List<InstanceEntry> ListInstances()
        {
            lock (_instanceGate)
            {
                return new List<InstanceEntry>(_instances.Values);
            }
        }

        /// <summary>Stores the latest state snapshot for an instance.</summary>
        public void SetSnapshot(string clientId, JsonNode snapshot)
        {
            lock (_instanceGate)
            {
                _snapshots[clientId] = snapshot;
                if (_instances.TryGetValue(clientId, out InstanceEntry? instance))
                {
                    instance.HeartbeatAtUtc = DateTime.UtcNow;
                }
            }
        }

        /// <summary>Reads the latest state snapshot.</summary>
        public JsonNode? GetSnapshot(string clientId)
        {
            lock (_instanceGate)
            {
                return _snapshots.TryGetValue(clientId, out JsonNode? snapshot) ? snapshot : null;
            }
        }

        /// <summary>
        /// Enqueues a command with 300 s idempotency (M12 §5). A repeated id inside the window returns the
        /// original sequence number and, when available, the cached result, without queueing a second command.
        /// </summary>
        public EnqueueResult Enqueue(string id, string type, JsonNode? payload)
        {
            DateTime now = DateTime.UtcNow;
            PurgeIdempotency(now);

            lock (_idempotencyGate)
            {
                if (_idempotency.TryGetValue(id, out IdempotencyEntry? existing))
                {
                    Interlocked.Increment(ref _duplicateCommands);
                    return new EnqueueResult
                    {
                        Seq = existing.Seq,
                        Duplicate = true,
                        Result = existing.Result,
                        Pending = existing.Result == null,
                    };
                }

                long seq = Commands.Append(new QueuedCommand { Id = id, Type = type, Payload = payload });
                Interlocked.Increment(ref _totalCommands);
                _idempotency[id] = new IdempotencyEntry
                {
                    Seq = seq,
                    Result = null,
                    ExpiresAtUtc = now.AddSeconds(CliInfo.IdempotencyWindowSeconds),
                };

                return new EnqueueResult { Seq = seq, Duplicate = false, Pending = true };
            }
        }

        /// <summary>Records a command result and binds it to the idempotency window.</summary>
        public long RecordResult(string id, JsonObject result)
        {
            long seq = Results.Append(result);
            Interlocked.Increment(ref _totalResults);

            DateTime now = DateTime.UtcNow;
            lock (_idempotencyGate)
            {
                if (_idempotency.TryGetValue(id, out IdempotencyEntry? entry))
                {
                    entry.Result = result.DeepClone();
                    entry.ExpiresAtUtc = now.AddSeconds(CliInfo.IdempotencyWindowSeconds);
                }
                else
                {
                    _idempotency[id] = new IdempotencyEntry
                    {
                        Seq = seq,
                        Result = result.DeepClone(),
                        ExpiresAtUtc = now.AddSeconds(CliInfo.IdempotencyWindowSeconds),
                    };
                }
            }

            return seq;
        }

        /// <summary>Appends an engine reported event.</summary>
        public long AddEvent(JsonObject payload)
        {
            long seq = Events.Append(payload);
            Interlocked.Increment(ref _totalEvents);
            return seq;
        }

        /// <summary>Drops expired idempotency entries.</summary>
        public void PurgeIdempotency(DateTime utcNow)
        {
            lock (_idempotencyGate)
            {
                List<string> expired = null!;
                foreach (KeyValuePair<string, IdempotencyEntry> pair in _idempotency)
                {
                    if (pair.Value.ExpiresAtUtc <= utcNow)
                    {
                        expired ??= new List<string>();
                        expired.Add(pair.Key);
                    }
                }

                if (expired == null)
                {
                    return;
                }

                foreach (string key in expired)
                {
                    _idempotency.Remove(key);
                }
            }
        }

        /// <summary>Running counters for /v1/stat.</summary>
        public JsonObject StatJson()
        {
            DateTime now = DateTime.UtcNow;
            int total = 0;
            int engine = 0;
            int editor = 0;
            int stale = 0;
            foreach (InstanceEntry instance in ListInstances())
            {
                total++;
                if (string.Equals(instance.Role, "engine", StringComparison.Ordinal))
                {
                    engine++;
                }
                else if (string.Equals(instance.Role, "editor", StringComparison.Ordinal))
                {
                    editor++;
                }

                if (instance.IsStale(now))
                {
                    stale++;
                }
            }

            int idempotencyCount;
            lock (_idempotencyGate)
            {
                idempotencyCount = _idempotency.Count;
            }

            return new JsonObject
            {
                ["protocol"] = CliInfo.Protocol,
                ["pid"] = Environment.ProcessId,
                ["clientId"] = ClientId,
                ["uptimeS"] = Math.Round(UptimeSeconds, 3),
                ["ringCapacity"] = Commands.Capacity,
                ["instances"] = new JsonObject
                {
                    ["total"] = total,
                    ["engine"] = engine,
                    ["editor"] = editor,
                    ["stale"] = stale,
                },
                ["commands"] = new JsonObject
                {
                    ["total"] = Interlocked.Read(ref _totalCommands),
                    ["duplicates"] = Interlocked.Read(ref _duplicateCommands),
                    ["inRing"] = Commands.Count,
                    ["dropped"] = Commands.Dropped,
                    ["lastSeq"] = Commands.LastSeq,
                },
                ["results"] = new JsonObject
                {
                    ["total"] = Interlocked.Read(ref _totalResults),
                    ["inRing"] = Results.Count,
                    ["dropped"] = Results.Dropped,
                    ["lastSeq"] = Results.LastSeq,
                },
                ["events"] = new JsonObject
                {
                    ["total"] = Interlocked.Read(ref _totalEvents),
                    ["inRing"] = Events.Count,
                    ["dropped"] = Events.Dropped,
                    ["lastSeq"] = Events.LastSeq,
                },
                ["idempotency"] = new JsonObject
                {
                    ["entries"] = idempotencyCount,
                    ["windowS"] = CliInfo.IdempotencyWindowSeconds,
                },
                ["enginePullPeriodMs"] = CliInfo.EnginePullPeriodMs,
            };
        }
    }

    /// <summary>Outcome of <see cref="ControlState.Enqueue"/>.</summary>
    public sealed class EnqueueResult
    {
        /// <summary>Sequence number of the (original) command.</summary>
        public long Seq { get; set; }

        /// <summary>True when the id was already known inside the window.</summary>
        public bool Duplicate { get; set; }

        /// <summary>Cached result payload, when the original already completed.</summary>
        public JsonNode? Result { get; set; }

        /// <summary>True when the command is still waiting for a result.</summary>
        public bool Pending { get; set; }
    }
}
