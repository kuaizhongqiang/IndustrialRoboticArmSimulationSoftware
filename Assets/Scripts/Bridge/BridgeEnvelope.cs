using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RoboSim.Bridge.Generated;

namespace RoboSim.Bridge
{
    /// <summary>Rejection reason for an inbound bridge envelope (M11 §2, eight malformed classes).</summary>
    public enum BridgeParseError
    {
        /// <summary>Envelope accepted.</summary>
        None = 0,
        /// <summary>Null, empty or whitespace-only string.</summary>
        Empty,
        /// <summary>Not a JSON object (parse failure or non-object root).</summary>
        NotJson,
        /// <summary>Missing or empty <c>type</c>.</summary>
        MissingType,
        /// <summary><c>type</c> is not in the generated whitelist (counted as unknown, not malformed).</summary>
        UnknownType,
        /// <summary><c>v</c> present but not equal to the protocol version.</summary>
        VersionMismatch,
        /// <summary>A required field (<c>v</c>, <c>payload</c>) is absent.</summary>
        MissingRequiredField,
        /// <summary>A command type arrived without <c>id</c>.</summary>
        MissingCommandId,
        /// <summary>A field exists but has the wrong JSON type.</summary>
        FieldTypeMismatch,
        /// <summary><c>payload</c> is null, an array or a scalar instead of an object.</summary>
        PayloadNotObject,
    }

    /// <summary>
    /// Immutable parsed bridge envelope (M11 §2). Holds the payload as raw JSON text so that
    /// "field absent" and "field defaulted" stay distinguishable for downstream readers.
    /// </summary>
    public readonly struct BridgeEnvelope
    {
        /// <summary>Protocol version taken from the envelope (<c>v</c>); always 1 when parsed successfully.</summary>
        public int V { get; }

        /// <summary>Message type from the generated whitelist.</summary>
        public string Type { get; }

        /// <summary>Command correlation id, or <c>null</c> when the envelope carried none.</summary>
        public string Id { get; }

        /// <summary>Payload serialized as compact JSON object text; never null for a parsed envelope.</summary>
        public string PayloadJson { get; }

        /// <summary>Whether <see cref="Type"/> is a command that must produce a <c>command.result</c>.</summary>
        public bool IsCommand { get; }

        /// <summary>Whether the envelope carried a usable correlation id.</summary>
        public bool HasId => !string.IsNullOrEmpty(Id);

        private BridgeEnvelope(int v, string type, string id, string payloadJson, bool isCommand)
        {
            V = v;
            Type = type;
            Id = id;
            PayloadJson = payloadJson;
            IsCommand = isCommand;
        }

        /// <summary>Whether the type is declared in the generated message whitelist.</summary>
        /// <param name="type">Candidate message type.</param>
        /// <returns>True when the type is known.</returns>
        public static bool IsKnownType(string type) =>
            !string.IsNullOrEmpty(type) && Array.BinarySearch(BridgeProtocol.AllTypes, type) >= 0;

        /// <summary>Whether the type is declared as a command that requires an id and a result envelope.</summary>
        /// <param name="type">Candidate message type.</param>
        /// <returns>True when the type is a command.</returns>
        public static bool IsCommandType(string type) =>
            !string.IsNullOrEmpty(type) && Array.BinarySearch(BridgeProtocol.CommandTypes, type) >= 0;

        /// <summary>
        /// Strictly parses an envelope. Any deviation is rejected as a whole (no partial acceptance),
        /// because JsonUtility cannot distinguish "field absent" from "field defaulted" (M11 §2).
        /// </summary>
        /// <param name="json">Raw JSON string received from the page.</param>
        /// <param name="envelope">Parsed envelope on success; default otherwise.</param>
        /// <param name="error">Rejection reason on failure; <see cref="BridgeParseError.None"/> on success.</param>
        /// <returns>True when the envelope is acceptable.</returns>
        public static bool TryParse(string json, out BridgeEnvelope envelope, out BridgeParseError error)
        {
            envelope = default;

            if (json == null || json.Trim().Length == 0)
            {
                error = BridgeParseError.Empty;
                return false;
            }

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException)
            {
                error = BridgeParseError.NotJson;
                return false;
            }

            JToken versionToken = root.Property("v", StringComparison.Ordinal)?.Value;
            if (versionToken == null)
            {
                error = BridgeParseError.MissingRequiredField;
                return false;
            }

            if (versionToken.Type != JTokenType.Integer)
            {
                error = BridgeParseError.FieldTypeMismatch;
                return false;
            }

            long version;
            try
            {
                version = versionToken.Value<long>();
            }
            catch (Exception)
            {
                error = BridgeParseError.FieldTypeMismatch;
                return false;
            }

            if (version != BridgeProtocol.ProtocolVersion)
            {
                error = BridgeParseError.VersionMismatch;
                return false;
            }

            JToken typeToken = root.Property("type", StringComparison.Ordinal)?.Value;
            if (typeToken == null || typeToken.Type == JTokenType.Null)
            {
                error = BridgeParseError.MissingType;
                return false;
            }

            if (typeToken.Type != JTokenType.String)
            {
                error = BridgeParseError.FieldTypeMismatch;
                return false;
            }

            string type = typeToken.Value<string>();
            if (string.IsNullOrEmpty(type))
            {
                error = BridgeParseError.MissingType;
                return false;
            }

            if (!IsKnownType(type))
            {
                error = BridgeParseError.UnknownType;
                return false;
            }

            string id = null;
            JToken idToken = root.Property("id", StringComparison.Ordinal)?.Value;
            if (idToken != null)
            {
                if (idToken.Type != JTokenType.String)
                {
                    error = BridgeParseError.FieldTypeMismatch;
                    return false;
                }

                id = idToken.Value<string>();
                if (string.IsNullOrWhiteSpace(id))
                {
                    id = null;
                }
            }

            JToken payloadToken = root.Property("payload", StringComparison.Ordinal)?.Value;
            if (payloadToken == null)
            {
                error = BridgeParseError.MissingRequiredField;
                return false;
            }

            if (payloadToken.Type != JTokenType.Object)
            {
                error = BridgeParseError.PayloadNotObject;
                return false;
            }

            bool isCommand = IsCommandType(type);
            if (isCommand && id == null)
            {
                error = BridgeParseError.MissingCommandId;
                return false;
            }

            envelope = new BridgeEnvelope(
                BridgeProtocol.ProtocolVersion,
                type,
                id,
                payloadToken.ToString(Formatting.None),
                isCommand);
            error = BridgeParseError.None;
            return true;
        }

        /// <summary>Returns a compact JSON envelope rebuilt from this instance (used by tests and回执 builders).</summary>
        /// <returns>Envelope JSON text.</returns>
        public string ToJson()
        {
            var root = new JObject
            {
                ["v"] = V == 0 ? BridgeProtocol.ProtocolVersion : V,
                ["type"] = Type,
            };
            if (!string.IsNullOrEmpty(Id))
            {
                root["id"] = Id;
            }

            root["payload"] = string.IsNullOrEmpty(PayloadJson) ? new JObject() : JToken.Parse(PayloadJson);
            return root.ToString(Formatting.None);
        }
    }
}
