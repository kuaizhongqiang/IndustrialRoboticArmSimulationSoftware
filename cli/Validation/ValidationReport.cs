using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace RoboSim.Cli.Validation
{
    /// <summary>Finding severity. Errors fail the command (exit 3); warnings never do.</summary>
    public enum FindingSeverity
    {
        /// <summary>Informational note.</summary>
        Info = 0,

        /// <summary>Legal but suspicious; recorded, does not change the exit code.</summary>
        Warning = 1,

        /// <summary>Illegal configuration; the command exits with code 3.</summary>
        Error = 2,
    }

    /// <summary>One validation finding, always carrying a stable ERR-code from the data dictionary.</summary>
    public sealed class ValidationFinding
    {
        /// <summary>Creates a finding.</summary>
        public ValidationFinding(FindingSeverity severity, string code, string location, string message)
        {
            Severity = severity;
            Code = code;
            Location = location;
            Message = message;
        }

        /// <summary>Severity level.</summary>
        public FindingSeverity Severity { get; }

        /// <summary>Stable error code, e.g. ERR-M1-004.</summary>
        public string Code { get; }

        /// <summary>JSON path or field that produced the finding, e.g. joints[2].min_deg.</summary>
        public string Location { get; }

        /// <summary>Human readable explanation.</summary>
        public string Message { get; }

        /// <summary>Serializes the finding for NDJSON output.</summary>
        public JsonObject ToJson() => new JsonObject
        {
            ["code"] = Code,
            ["severity"] = Severity.ToString().ToLowerInvariant(),
            ["location"] = Location,
            ["message"] = Message,
        };
    }

    /// <summary>Accumulates findings for one validated artifact.</summary>
    public sealed class ValidationReport
    {
        private readonly List<ValidationFinding> _findings = new List<ValidationFinding>();

        /// <summary>All findings in the order they were found.</summary>
        public IReadOnlyList<ValidationFinding> Findings => _findings;

        /// <summary>Findings with error severity.</summary>
        public IEnumerable<ValidationFinding> Errors => _findings.Where(f => f.Severity == FindingSeverity.Error);

        /// <summary>Findings with warning severity.</summary>
        public IEnumerable<ValidationFinding> Warnings => _findings.Where(f => f.Severity == FindingSeverity.Warning);

        /// <summary>Infos, warnings and errors count.</summary>
        public int Count(FindingSeverity severity) => _findings.Count(f => f.Severity == severity);

        /// <summary>True when at least one error was recorded.</summary>
        public bool HasErrors => _findings.Exists(f => f.Severity == FindingSeverity.Error);

        /// <summary>Records an error.</summary>
        public void AddError(string code, string location, string message) =>
            _findings.Add(new ValidationFinding(FindingSeverity.Error, code, location, message));

        /// <summary>Records a warning.</summary>
        public void AddWarning(string code, string location, string message) =>
            _findings.Add(new ValidationFinding(FindingSeverity.Warning, code, location, message));

        /// <summary>Records an informational note.</summary>
        public void AddInfo(string code, string location, string message) =>
            _findings.Add(new ValidationFinding(FindingSeverity.Info, code, location, message));

        /// <summary>Serializes all findings into a JSON array.</summary>
        public JsonArray ToJson()
        {
            var array = new JsonArray();
            foreach (ValidationFinding finding in _findings)
            {
                array.Add(finding.ToJson());
            }

            return array;
        }
    }
}
