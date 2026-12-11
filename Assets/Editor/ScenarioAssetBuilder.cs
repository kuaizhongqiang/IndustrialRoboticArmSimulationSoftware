using System;
using System.IO;
using System.Text;
using RoboSim.App.Scenarios;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.App.Scenarios.ScenarioPrograms;
using RoboSim.Core;
using RoboSim.Core.Events;
using RoboSim.Robot.Kinematics;
using RoboSim.Robot.Kinematics.Abstractions;
using RoboSim.Robot.Model;
using RoboSim.Robot.Model.Abstractions;
using RoboSim.Robot.Teaching;
using RoboSim.Robot.Teaching.Abstractions;
using UnityEditor;
using UnityEngine;

namespace RoboSim.Editor
{
    /// <summary>Generates the M07 sample programs from the scenario JSON data and models.</summary>
    public static class ScenarioAssetBuilder
    {
        private static readonly string[] ScenarioIds = { "PickAndPlace", "Welding", "Palletizing" };

        /// <summary>Builds all three programs and writes them next to their scenario.json.</summary>
        [MenuItem("Tools/RoboSim/Generate Scenario Programs")]
        public static void GeneratePrograms()
        {
            string summary = BuildPrograms();
            Debug.Log("[M07] " + summary);
        }

        /// <summary>Builds all three programs; returns a summary (also used by MCP execute_code).</summary>
        public static string BuildPrograms()
        {
            var log = NullLogSink.Instance;
            var loader = new RobotModelLoader(log);
            var serializer = new ProgramSerializer();
            var summary = new StringBuilder();

            foreach (string id in ScenarioIds)
            {
                string jsonPath = $"Assets/Scenarios/{id}/scenario.json";
                Result<ScenarioConfig> configResult = new ScenarioConfigLoader().Load(jsonPath);
                if (!configResult.IsSuccess)
                {
                    summary.AppendLine($"{id}: config failed: {configResult.ErrorCode} {configResult.Message}");
                    continue;
                }
                ScenarioConfig config = configResult.Value;

                string modelPath = ResolveProjectPath(config.ModelConfigPath);
                Result<IRobotModel> modelResult = loader.Load(modelPath);
                if (!modelResult.IsSuccess)
                {
                    summary.AppendLine($"{id}: model failed: {modelResult.ErrorCode} {modelResult.Message}");
                    continue;
                }
                IRobotModel model = modelResult.Value;
                Result<IKinematicsSolver> kinematicsResult =
                    KinematicsFactory.Create(model, null, null, log);
                if (!kinematicsResult.IsSuccess)
                {
                    summary.AppendLine($"{id}: kinematics failed: {kinematicsResult.ErrorCode}");
                    continue;
                }

                Result<RobotProgram> program;
                switch (id)
                {
                    case "PickAndPlace":
                        program = ScenarioProgramBuilder.BuildPickAndPlace(model, kinematicsResult.Value, config);
                        break;
                    case "Welding":
                        program = ScenarioProgramBuilder.BuildWelding(model, kinematicsResult.Value, config);
                        break;
                    default:
                        program = ScenarioProgramBuilder.BuildPalletizing(model, kinematicsResult.Value, config);
                        break;
                }

                if (!program.IsSuccess)
                {
                    summary.AppendLine($"{id}: program failed: {program.ErrorCode} {program.Message}");
                    continue;
                }

                string programPath = ResolveProjectPath(config.ProgramPath);
                Result<bool> saved = serializer.Save(program.Value, programPath);
                summary.AppendLine(saved.IsSuccess
                    ? $"{id}: {program.Value.Instructions.Count} instructions -> {programPath}"
                    : $"{id}: save failed: {saved.ErrorCode} {saved.Message}");
            }

            AssetDatabase.Refresh();
            return summary.ToString();
        }

        private static string ResolveProjectPath(string path)
        {
            if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path))
            {
                return path;
            }
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            return Path.GetFullPath(Path.Combine(projectRoot, path));
        }
    }
}
