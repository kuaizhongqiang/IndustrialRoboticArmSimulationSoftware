using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;

namespace RoboSim.Cli.Infrastructure
{
    /// <summary>
    /// Output split required by M12 §5: results on stdout, progress and diagnostics on stderr,
    /// and an optional NDJSON event stream on stdout. Colors turn off automatically when piped.
    /// </summary>
    public sealed class CliOutput
    {
        private const string Reset = "\u001b[0m";
        private const string Dim = "\u001b[2m";
        private const string Red = "\u001b[31m";
        private const string Yellow = "\u001b[33m";
        private const string Green = "\u001b[32m";
        private const string Cyan = "\u001b[36m";

        /// <summary>Creates an output sink from global switches.</summary>
        public CliOutput(bool ndjson, bool noColor, bool quiet)
        {
            NdJson = ndjson;
            Quiet = quiet;
            UseColor = !ndjson && !noColor && !quiet
                       && Environment.GetEnvironmentVariable("NO_COLOR") == null
                       && !Console.IsOutputRedirected;
        }

        /// <summary>True when stdout must carry machine readable JSON lines only.</summary>
        public bool NdJson { get; }

        /// <summary>True when human readable output is suppressed.</summary>
        public bool Quiet { get; }

        /// <summary>True when ANSI colors may be emitted.</summary>
        public bool UseColor { get; }

        /// <summary>Writes one human readable result line to stdout (suppressed in NDJSON / quiet mode).</summary>
        public void Human(string line)
        {
            if (!NdJson && !Quiet)
            {
                Console.Out.WriteLine(line);
            }
        }

        /// <summary>Writes a human readable line even in quiet mode (stdout).</summary>
        public void HumanAlways(string line)
        {
            if (!NdJson)
            {
                Console.Out.WriteLine(line);
            }
        }

        /// <summary>Writes a section heading (stdout, human readable only).</summary>
        public void Section(string title)
        {
            if (NdJson || Quiet)
            {
                return;
            }

            Console.Out.WriteLine();
            Console.Out.WriteLine(Color(Cyan, title));
        }

        /// <summary>Table header row (stdout, human readable only).</summary>
        public void Header(string row)
        {
            if (!NdJson && !Quiet)
            {
                Console.Out.WriteLine(Color(Dim, row));
            }
        }

        /// <summary>Progress note or informational diagnostic (stderr, so stdout stays parseable).</summary>
        public void Note(string message)
        {
            Console.Error.WriteLine(message);
        }

        /// <summary>Warning with a stable error code (stderr).</summary>
        public void Warn(string code, string message)
        {
            Console.Error.WriteLine(Color(Yellow, "warn") + " [" + code + "] " + message);
        }

        /// <summary>Error with a stable error code (stderr).</summary>
        public void Error(string code, string message)
        {
            Console.Error.WriteLine(Color(Red, "error") + " [" + code + "] " + message);
        }

        /// <summary>Writes a machine readable event line to stdout when NDJSON is enabled.</summary>
        public void Event(string name, params (string Key, JsonNode? Value)[] fields)
        {
            if (!NdJson)
            {
                return;
            }

            var payload = new JsonObject { ["event"] = name };
            foreach ((string key, JsonNode? value) in fields)
            {
                payload[key] = value;
            }

            Console.Out.WriteLine(JsonIo.Text(payload));
        }

        /// <summary>Wraps text in an ANSI color when colors are allowed.</summary>
        public string Color(string color, string text) => UseColor ? color + text + Reset : text;

        /// <summary>Formats a double with invariant culture and fixed decimals.</summary>
        public static string Num(double value, int decimals = 6) =>
            value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        /// <summary>Converts a CLR value to a JSON node for event payloads.</summary>
        public static JsonNode? Val(object? value)
        {
            switch (value)
            {
                case null:
                    return null;
                case JsonNode node:
                    return node;
                case string text:
                    return JsonValue.Create(text);
                case bool flag:
                    return JsonValue.Create(flag);
                case int i:
                    return JsonValue.Create(i);
                case long l:
                    return JsonValue.Create(l);
                case double d:
                    return JsonValue.Create(d);
                default:
                    return JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Builds a JSON array from a sequence of strings.</summary>
        public static JsonArray Array(IEnumerable<string> values)
        {
            var array = new JsonArray();
            foreach (string value in values)
            {
                array.Add(value);
            }

            return array;
        }
    }
}
