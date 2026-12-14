using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RoboSim.Bridge
{
    /// <summary>
    /// Typed reader over an envelope payload object. Every accessor reports "absent or wrong type"
    /// separately from a zero/default value, which is the trap of <c>JsonUtility</c> described in M11 §2.
    /// </summary>
    public readonly struct BridgePayloadReader
    {
        private readonly JObject _payload;

        private BridgePayloadReader(JObject payload)
        {
            _payload = payload;
        }

        /// <summary>Whether the reader wraps a payload object.</summary>
        public bool IsValid => _payload != null;

        /// <summary>Parses payload JSON text into a reader.</summary>
        /// <param name="payloadJson">Compact or formatted JSON object text.</param>
        /// <param name="reader">Reader on success; default otherwise.</param>
        /// <param name="error">Stable error code on failure; empty on success.</param>
        /// <returns>True when the text is a JSON object.</returns>
        public static bool TryCreate(string payloadJson, out BridgePayloadReader reader, out string error)
        {
            reader = default;
            if (string.IsNullOrWhiteSpace(payloadJson))
            {
                error = "payload.empty";
                return false;
            }

            try
            {
                if (!(JToken.Parse(payloadJson) is JObject payload))
                {
                    error = "payload.not_object";
                    return false;
                }

                reader = new BridgePayloadReader(payload);
                error = string.Empty;
                return true;
            }
            catch (JsonException)
            {
                error = "payload.not_json";
                return false;
            }
        }

        /// <summary>Whether the payload carries the named field (presence check, independent of its value).</summary>
        /// <param name="field">Field name.</param>
        /// <returns>True when the field exists.</returns>
        public bool Has(string field) =>
            _payload != null && !string.IsNullOrEmpty(field) && _payload.Property(field, System.StringComparison.Ordinal) != null;

        /// <summary>Reads a string field.</summary>
        /// <param name="field">Field name.</param>
        /// <param name="value">Field value when present and a string.</param>
        /// <returns>False when absent or of another JSON type.</returns>
        public bool TryGetString(string field, out string value)
        {
            value = null;
            if (!TryGetToken(field, out JToken token) || token.Type != JTokenType.String)
            {
                return false;
            }

            value = token.Value<string>();
            return true;
        }

        /// <summary>Reads an integer field.</summary>
        /// <param name="field">Field name.</param>
        /// <param name="value">Field value when present and integral.</param>
        /// <returns>False when absent or of another JSON type.</returns>
        public bool TryGetInt(string field, out int value)
        {
            value = 0;
            if (!TryGetToken(field, out JToken token) || token.Type != JTokenType.Integer)
            {
                return false;
            }

            value = token.Value<int>();
            return true;
        }

        /// <summary>Reads a long field.</summary>
        /// <param name="field">Field name.</param>
        /// <param name="value">Field value when present and integral.</param>
        /// <returns>False when absent or of another JSON type.</returns>
        public bool TryGetLong(string field, out long value)
        {
            value = 0L;
            if (!TryGetToken(field, out JToken token) || token.Type != JTokenType.Integer)
            {
                return false;
            }

            value = token.Value<long>();
            return true;
        }

        /// <summary>Reads a double field; integral tokens are accepted and widened.</summary>
        /// <param name="field">Field name.</param>
        /// <param name="value">Field value when present and numeric.</param>
        /// <returns>False when absent or of another JSON type.</returns>
        public bool TryGetDouble(string field, out double value)
        {
            value = 0d;
            if (!TryGetToken(field, out JToken token))
            {
                return false;
            }

            if (token.Type != JTokenType.Float && token.Type != JTokenType.Integer)
            {
                return false;
            }

            value = token.Value<double>();
            return true;
        }

        /// <summary>Reads a boolean field (presence is distinguishable from <c>false</c> via <see cref="Has"/>).</summary>
        /// <param name="field">Field name.</param>
        /// <param name="value">Field value when present and boolean.</param>
        /// <returns>False when absent or of another JSON type.</returns>
        public bool TryGetBool(string field, out bool value)
        {
            value = false;
            if (!TryGetToken(field, out JToken token) || token.Type != JTokenType.Boolean)
            {
                return false;
            }

            value = token.Value<bool>();
            return true;
        }

        /// <summary>Reads an array of doubles.</summary>
        /// <param name="field">Field name.</param>
        /// <param name="values">Array values when present and fully numeric.</param>
        /// <returns>False when absent, not an array, or containing non-numeric entries.</returns>
        public bool TryGetDoubleArray(string field, out double[] values)
        {
            values = null;
            if (!TryGetToken(field, out JToken token) || token.Type != JTokenType.Array)
            {
                return false;
            }

            var array = (JArray)token;
            var result = new double[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                JTokenType entryType = array[i].Type;
                if (entryType != JTokenType.Float && entryType != JTokenType.Integer)
                {
                    return false;
                }

                result[i] = array[i].Value<double>();
            }

            values = result;
            return true;
        }

        /// <summary>Reads an array of strings.</summary>
        /// <param name="field">Field name.</param>
        /// <param name="values">Array values when present and fully textual.</param>
        /// <returns>False when absent, not an array, or containing non-string entries.</returns>
        public bool TryGetStringArray(string field, out string[] values)
        {
            values = null;
            if (!TryGetToken(field, out JToken token) || token.Type != JTokenType.Array)
            {
                return false;
            }

            var array = (JArray)token;
            var result = new string[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i].Type != JTokenType.String)
                {
                    return false;
                }

                result[i] = array[i].Value<string>();
            }

            values = result;
            return true;
        }

        private bool TryGetToken(string field, out JToken token)
        {
            token = null;
            if (_payload == null || string.IsNullOrEmpty(field))
            {
                return false;
            }

            JProperty property = _payload.Property(field, System.StringComparison.Ordinal);
            if (property == null)
            {
                return false;
            }

            token = property.Value;
            return token != null && token.Type != JTokenType.Null;
        }
    }
}
