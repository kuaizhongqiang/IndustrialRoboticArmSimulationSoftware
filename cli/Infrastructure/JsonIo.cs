using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;

namespace RoboSim.Cli.Infrastructure
{
    /// <summary>
    /// Single JSON writing policy for the CLI and the control server: compact, invariant, and non-ASCII
    /// characters left readable (Chinese messages stay legible in logs) while HTML-sensitive characters
    /// remain escaped.
    /// </summary>
    public static class JsonIo
    {
        /// <summary>Serializer options shared by every writer.</summary>
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = false,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
            // Explicit resolver: without it, serializing a JsonNode marks the options read-only and throws
            // when reflection-based metadata is disabled (trimmed / AOT hosts).
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };

        /// <summary>Compact JSON text for one node.</summary>
        public static string Text(JsonNode node) => node.ToJsonString(Options);

        /// <summary>Indented JSON text, used for the port.json handshake file humans may open.</summary>
        public static string IndentedText(JsonNode node) =>
            node.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
                TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            });
    }
}
