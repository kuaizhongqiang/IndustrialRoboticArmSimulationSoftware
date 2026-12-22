using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RoboSim.Tests.EditMode.Integration.Support;

namespace RoboSim.Tests.EditMode.Golden
{
    /// <summary>
    /// P-27 / #129: golden CSV hash regression for the three scenarios across 30/60/120/144 FPS
    /// and continuous / pause-resume / step-once advance. The manifest records one SHA-256 per
    /// combination; any trajectory or telemetry change makes the test name the exact entry.
    /// Update flow: set <c>ROBOSIM_UPDATE_GOLDEN=1</c> (or call <see cref="RegenerateManifest"/>),
    /// rerun, commit <c>csv-hashes.json</c> and explain the change in the PR.
    /// </summary>
    public sealed class GoldenCsvTests
    {
        /// <summary>Project-relative path of the golden hash manifest.</summary>
        public const string ManifestRelativePath = "Assets/Tests/EditMode/Golden/csv-hashes.json";

        /// <summary>Environment variable that switches this fixture into controlled regeneration.</summary>
        public const string UpdateEnvironmentVariable = "ROBOSIM_UPDATE_GOLDEN";

        private const string ManifestSchema = "golden-csv-v1";

        [Test]
        public void GoldenCsv_AllScenarioFpsAdvanceCombinations_MatchManifest()
        {
            string manifestPath = IntegrationTestSupport.ProjectPath(ManifestRelativePath);
            List<GoldenEntry> entries = ComputeEntries();

            if (string.Equals(
                Environment.GetEnvironmentVariable(UpdateEnvironmentVariable), "1", StringComparison.Ordinal))
            {
                File.WriteAllText(manifestPath, BuildManifest(entries), new UTF8Encoding(false));
                TestContext.Out.WriteLine(
                    "Regenerated golden manifest: " + ManifestRelativePath + " (" + entries.Count + " entries)");
            }

            Assert.That(File.Exists(manifestPath), Is.True,
                "Golden manifest missing: " + ManifestRelativePath + ". Set " + UpdateEnvironmentVariable
                + "=1 and rerun GoldenCsvTests, then commit the manifest and explain the change in the PR.");

            JObject manifest = JObject.Parse(File.ReadAllText(manifestPath));
            Assert.That((string)manifest["schema"], Is.EqualTo(ManifestSchema),
                "unexpected golden manifest schema");
            Assert.That(manifest["entries"], Is.Not.Null, "golden manifest has no entries");

            var expectedByKey = new Dictionary<string, JObject>(StringComparer.Ordinal);
            foreach (JObject entry in manifest["entries"])
            {
                expectedByKey[KeyOf(entry)] = entry;
            }

            var mismatches = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (GoldenEntry actual in entries)
            {
                seen.Add(actual.Key);
                if (!expectedByKey.TryGetValue(actual.Key, out JObject expected))
                {
                    mismatches.Add(actual.Key + ": missing from manifest (actual=" + actual.Sha256 + ")");
                    continue;
                }

                string expectedHash = (string)expected["sha256"];
                if (!string.Equals(expectedHash, actual.Sha256, StringComparison.Ordinal))
                {
                    mismatches.Add(actual.Key + ": expected=" + expectedHash + " actual=" + actual.Sha256);
                }
            }

            foreach (string key in expectedByKey.Keys)
            {
                if (!seen.Contains(key))
                {
                    mismatches.Add(key + ": manifest entry no longer produced by the runner");
                }
            }

            Assert.That(mismatches, Is.Empty,
                "Golden CSV hashes changed (" + mismatches.Count + " mismatches). If the change is intentional, "
                + "set " + UpdateEnvironmentVariable + "=1, rerun GoldenCsvTests, commit " + ManifestRelativePath
                + " and explain the behaviour change in the PR. Details:\n" + string.Join("\n", mismatches));
        }

        [Test]
        public void GoldenCsv_FpsAndAdvanceModes_ShareOneHashPerScenario()
        {
            string manifestPath = IntegrationTestSupport.ProjectPath(ManifestRelativePath);
            Assert.That(File.Exists(manifestPath), Is.True,
                "Golden manifest missing: " + ManifestRelativePath + ".");

            JObject manifest = JObject.Parse(File.ReadAllText(manifestPath));
            foreach (string scenarioId in GoldenCsvRunner.ScenarioIds)
            {
                var hashes = new HashSet<string>(StringComparer.Ordinal);
                int count = 0;
                foreach (JObject entry in manifest["entries"])
                {
                    if (!string.Equals((string)entry["scenario"], scenarioId, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    count++;
                    hashes.Add((string)entry["sha256"]);
                }

                Assert.That(count, Is.EqualTo(GoldenCsvRunner.Fps.Length * GoldenCsvRunner.AdvanceModes.Length),
                    scenarioId + ": manifest entry count");
                Assert.That(hashes.Count, Is.EqualTo(1),
                    scenarioId + ": 30/60/120/144 FPS with continuous, pause-resume and step-once must "
                    + "reach the same fixed-step sequence and hash; found " + hashes.Count + " distinct hashes");
            }
        }

        /// <summary>
        /// Controlled regeneration entry point used by tooling: recomputes every combination and
        /// writes the manifest. The resulting JSON must be reviewed and committed in a PR.
        /// </summary>
        public static void RegenerateManifest()
        {
            string manifestPath = IntegrationTestSupport.ProjectPath(ManifestRelativePath);
            List<GoldenEntry> entries = ComputeEntries();
            File.WriteAllText(manifestPath, BuildManifest(entries), new UTF8Encoding(false));
        }

        private static List<GoldenEntry> ComputeEntries()
        {
            var entries = new List<GoldenEntry>();
            foreach (string scenarioId in GoldenCsvRunner.ScenarioIds)
            {
                foreach (int fps in GoldenCsvRunner.Fps)
                {
                    foreach (string advanceMode in GoldenCsvRunner.AdvanceModes)
                    {
                        byte[] csv = GoldenCsvRunner.RunAndExport(scenarioId, fps, advanceMode);
                        entries.Add(new GoldenEntry(
                            scenarioId,
                            GoldenCsvRunner.ModelIdFor(scenarioId),
                            fps,
                            advanceMode,
                            IntegrationTestSupport.Sha256(csv)));
                    }
                }
            }

            return entries;
        }

        private static string BuildManifest(List<GoldenEntry> entries)
        {
            var builder = new StringBuilder(entries.Count * 160 + 512);
            builder.Append("{\n");
            builder.Append("  \"schema\": \"").Append(ManifestSchema).Append("\",\n");
            builder.Append("  \"generated\": \"")
                .Append(DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Append("\",\n");
            builder.Append("  \"command\": \"set ").Append(UpdateEnvironmentVariable)
                .Append("=1 and run RoboSim.Tests.EditMode.Golden.GoldenCsvTests (or call GoldenCsvTests.RegenerateManifest())\",\n");
            builder.Append("  \"limitFrame\": ")
                .Append(GoldenCsvRunner.LimitFrame.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            builder.Append("  \"sampleEveryNSteps\": ")
                .Append(GoldenCsvRunner.SampleEveryNSteps.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            builder.Append("  \"entries\": [\n");
            for (int index = 0; index < entries.Count; index++)
            {
                GoldenEntry entry = entries[index];
                builder.Append("    { \"scenario\": \"").Append(entry.Scenario)
                    .Append("\", \"model\": \"").Append(entry.Model)
                    .Append("\", \"fps\": ").Append(entry.Fps.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"advance\": \"").Append(entry.Advance)
                    .Append("\", \"sha256\": \"").Append(entry.Sha256).Append("\" }");
                builder.Append(index + 1 < entries.Count ? ",\n" : "\n");
            }
            builder.Append("  ]\n}\n");
            return builder.ToString();
        }

        private static string KeyOf(JObject entry) =>
            (string)entry["scenario"] + "/" + (int)entry["fps"] + "/" + (string)entry["advance"];

        private sealed class GoldenEntry
        {
            public GoldenEntry(string scenario, string model, int fps, string advance, string sha256)
            {
                Scenario = scenario;
                Model = model;
                Fps = fps;
                Advance = advance;
                Sha256 = sha256;
            }

            public string Scenario { get; }
            public string Model { get; }
            public int Fps { get; }
            public string Advance { get; }
            public string Sha256 { get; }
            public string Key => Scenario + "/" + Fps.ToString(CultureInfo.InvariantCulture) + "/" + Advance;
        }
    }
}
