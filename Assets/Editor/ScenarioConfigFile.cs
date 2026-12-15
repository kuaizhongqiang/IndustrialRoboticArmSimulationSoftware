using System;
using System.IO;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;

namespace RoboSim.Editor
{
    /// <summary>
    /// Editor-only synchronous reader for <c>scenario.json</c> files (stage-R W12). Runtime code
    /// must read scenario text asynchronously through <c>GlobalDataMgr</c> and parse it with
    /// <see cref="ScenarioConfigLoader.LoadFromJson(string, string)"/>; the old synchronous
    /// <c>ScenarioConfigLoader.Load(string)</c> was removed from the runtime assembly so it cannot
    /// be called on the WebGL path by accident.
    /// </summary>
    internal static class ScenarioConfigFile
    {
        /// <summary>Reads and parses a scenario JSON file, resolving relative paths against its folder.</summary>
        /// <param name="path">Project-relative or absolute path of <c>scenario.json</c>.</param>
        /// <returns>Parsed configuration or the same validation failure codes as the runtime loader.</returns>
        internal static Result<ScenarioConfig> Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return Result<ScenarioConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"Scenario file not found: {path}");
            }

            try
            {
                string json = File.ReadAllText(path);
                return new ScenarioConfigLoader().LoadFromJson(json, Path.GetDirectoryName(path));
            }
            catch (Exception exception)
            {
                return Result<ScenarioConfig>.Fail(ErrorCodes.M1ConfigInvalid,
                    $"Scenario file cannot be read: {exception.Message}");
            }
        }
    }
}
