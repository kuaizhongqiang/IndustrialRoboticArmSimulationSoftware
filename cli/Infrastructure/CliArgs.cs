using System;
using System.Collections.Generic;

namespace RoboSim.Cli.Infrastructure
{
    /// <summary>
    /// Minimal argument parser: collects positionals and "--name value" / "--name=value" / boolean switches.
    /// Deliberately tiny and dependency free; the CLI word list is closed (M12 §2).
    /// </summary>
    public sealed class CliArgs
    {
        private static readonly HashSet<string> BooleanSwitches = new HashSet<string>(StringComparer.Ordinal)
        {
            "--ndjson",
            "--no-color",
            "--quiet",
            "--help",
            "-h",
            "--version",
            "--port-auto",
            "--verbose",
            "--force",
        };

        private readonly Dictionary<string, string?> _options = new Dictionary<string, string?>(StringComparer.Ordinal);
        private readonly List<string> _positionals = new List<string>();

        private CliArgs()
        {
        }

        /// <summary>Non-switch tokens, in order.</summary>
        public IReadOnlyList<string> Positionals => _positionals;

        /// <summary>Parses raw process arguments.</summary>
        public static CliArgs Parse(string[] args)
        {
            var parsed = new CliArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                bool looksLikeSwitch = arg.Length > 1 && (arg[0] == '-' && !IsNegativeNumber(arg));
                if (!looksLikeSwitch)
                {
                    parsed._positionals.Add(arg);
                    continue;
                }

                int equals = arg.IndexOf('=');
                if (equals > 0)
                {
                    parsed._options[arg.Substring(0, equals)] = arg.Substring(equals + 1);
                    continue;
                }

                if (BooleanSwitches.Contains(arg))
                {
                    parsed._options[arg] = "true";
                    continue;
                }

                bool hasValue = i + 1 < args.Length && !(args[i + 1].StartsWith("-", StringComparison.Ordinal) && !IsNegativeNumber(args[i + 1]));
                parsed._options[arg] = hasValue ? args[++i] : null;
            }

            return parsed;
        }

        private static bool IsNegativeNumber(string token)
        {
            if (token.Length < 2 || token[0] != '-')
            {
                return false;
            }

            for (int i = 1; i < token.Length; i++)
            {
                if (!char.IsDigit(token[i]) && token[i] != '.')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>True when the switch is present.</summary>
        public bool Has(string name) => _options.ContainsKey(name);

        /// <summary>Raw switch value, or null when absent or valueless.</summary>
        public string? Get(string name) => _options.TryGetValue(name, out string? value) ? value : null;

        /// <summary>Integer switch value; null when absent or unparsable.</summary>
        public int? GetInt(string name)
        {
            string? raw = Get(name);
            if (raw != null && int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int value))
            {
                return value;
            }

            return null;
        }
    }
}
