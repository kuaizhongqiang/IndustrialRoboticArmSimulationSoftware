using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Commands
{
    /// <summary>
    /// Environment self-check (M12 §2, <c>doctor</c>). Reports the runtime, the Core assembly situation,
    /// data directory reachability, the control-channel prerequisites and the WebGL limitation.
    /// </summary>
    public static class DoctorCommand
    {
        /// <summary>Runs <c>doctor</c>.</summary>
        public static int Run(CliArgs args, CliOutput output)
        {
            string? root = RepoLayout.FindRoot();
            string robotsDirectory = RepoLayout.RobotsDirectory(root) ?? string.Empty;
            string scenariosDirectory = RepoLayout.ScenariosDirectory(root) ?? string.Empty;
            string stateDirectory = args.Get("--state-dir") ?? RepoLayout.UserStateDirectory();

            int robotConfigs = CountFiles(robotsDirectory, "*.json", true);
            int scenarios = CountFiles(scenariosDirectory, "*.json", true);
            string? coreDirectory = root == null ? null : Path.Combine(root, "Assets", "Scripts", "Core");
            int coreFiles = CountFiles(coreDirectory ?? string.Empty, "*.cs", true);
            bool coreNoEngine = true;
            string coreAsmdef = coreDirectory == null ? string.Empty : Path.Combine(coreDirectory, "RoboSim.Core.asmdef");
            if (File.Exists(coreAsmdef))
            {
                coreNoEngine = File.ReadAllText(coreAsmdef).Contains("\"noEngineReferences\": true", StringComparison.Ordinal);
            }

            bool rootOk = root != null;
            bool robotsOk = robotConfigs > 0;
            bool scenariosOk = scenarios > 0;

            var report = new JsonObject
            {
                ["event"] = "doctor",
                ["ok"] = rootOk && robotsOk && scenariosOk,
                ["cli"] = new JsonObject
                {
                    ["version"] = CliInfo.Version,
                    ["protocol"] = CliInfo.Protocol,
                    ["runtime"] = RuntimeInformation.FrameworkDescription,
                    ["os"] = RuntimeInformation.OSDescription,
                    ["arch"] = RuntimeInformation.ProcessArchitecture.ToString(),
                    ["invariantCulture"] = CultureInfo.InvariantCulture.Name,
                },
                ["core"] = new JsonObject
                {
                    ["referenced"] = false,
                    ["sourcesPresent"] = coreFiles > 0,
                    ["sourceFileCount"] = coreFiles,
                    ["noEngineReferences"] = coreNoEngine,
                    ["note"] = "CLI 不引用 RoboSim.Core 程序集（Core 无 csproj，且 sim run 的算法复用待 issue #75）；"
                               + "model validate 为 System.Text.Json 最小实现。",
                    ["deltaTimeSeconds"] = 1.0 / 240.0,
                },
                ["data"] = new JsonObject
                {
                    ["repoRoot"] = root,
                    ["robots"] = robotsDirectory,
                    ["robotsReachable"] = robotsOk,
                    ["modelConfigCount"] = robotConfigs,
                    ["scenarios"] = scenariosDirectory,
                    ["scenariosReachable"] = scenariosOk,
                    ["scenarioCount"] = scenarios,
                },
                ["control"] = new JsonObject
                {
                    ["bindAddress"] = "127.0.0.1",
                    ["defaultPort"] = CliInfo.DefaultPort,
                    ["portRange"] = CliInfo.DefaultPort + ".." + CliInfo.MaxPort,
                    ["portFile"] = RoboSim.Cli.Control.PortFile.PathFor(stateDirectory),
                    ["stateDirectoryWritable"] = IsDirectoryWritable(stateDirectory),
                    ["ringCapacity"] = CliInfo.RingCapacity,
                    ["idempotencyWindowS"] = CliInfo.IdempotencyWindowSeconds,
                    ["auth"] = "X-Cli-Token + Host/Origin 校验",
                    ["webglSupported"] = false,
                    ["webglNote"] = "WebGL 构建不支持控制通道（无法监听本地端口，FR-M12-07）。",
                },
                ["limitations"] = new JsonArray
                {
                    "sim run / sim replay / report 待 issue #75 拍板（算法复用 vs Core 剥离 Unity 依赖）。",
                    "碰撞几何使用 Core 解析几何而非 Unity Collider，结论可能与引擎存在差异（M12 §2）。",
                    "Prefab 与配置一致性（ERR-M1-007）需要 Unity 资产，CLI 不校验。",
                },
            };

            if (output.NdJson)
            {
                Console.Out.WriteLine(report.ToJsonString());
            }
            else
            {
                PrintHuman(output, report, robotsOk, scenariosOk, rootOk);
            }

            if (!rootOk)
            {
                output.Error("ERR-M12-010", "未找到仓库根目录（需同时存在 AGENTS.md 与 Assets/）。请从仓库内运行。");
                return CliExitCode.Unclassified;
            }

            if (!robotsOk)
            {
                output.Error("ERR-M12-011", "数据目录不可达或没有机型配置：" + robotsDirectory);
                return CliExitCode.Unclassified;
            }

            if (!scenariosOk)
            {
                output.Warn("ERR-M12-012", "工况目录不可达：" + scenariosDirectory);
            }

            return CliExitCode.Success;
        }

        private static void PrintHuman(CliOutput output, JsonObject report, bool robotsOk, bool scenariosOk, bool rootOk)
        {
            output.Section("运行时");
            output.Human("  CLI 版本    " + CliInfo.Version + "   协议 " + CliInfo.Protocol);
            output.Human("  .NET        " + RuntimeInformation.FrameworkDescription);
            output.Human("  OS          " + RuntimeInformation.OSDescription + " / " + RuntimeInformation.ProcessArchitecture);

            JsonObject core = (JsonObject)report["core"]!;
            output.Section("Core");
            output.Human("  程序集引用  否（issue #75 待拍板）");
            output.Human("  源码        " + ((bool)core["sourcesPresent"]! ? "存在" : "缺失"));
            output.Human("  .cs 文件数  " + core["sourceFileCount"]);
            output.Human("  noEngineReferences " + ((bool)core["noEngineReferences"]! ? "true" : "false"));
            output.Human("  Δt          1/240 s（SimConstants.StepsPerSecond = 240）");

            JsonObject data = (JsonObject)report["data"]!;
            output.Section("数据目录");
            output.Human("  仓库根      " + (data["repoRoot"]?.GetValue<string>() ?? "<未找到>"));
            output.Human("  机型配置    " + (robotsOk ? "可达" : "不可达") + "（"
                + data["modelConfigCount"] + " 个）：" + data["robots"]);
            output.Human("  工况配置    " + (scenariosOk ? "可达" : "不可达") + "（"
                + data["scenarioCount"] + " 个）：" + data["scenarios"]);

            JsonObject control = (JsonObject)report["control"]!;
            output.Section("控制通道");
            output.Human("  绑定        127.0.0.1，端口 " + control["portRange"] + "（默认 " + CliInfo.DefaultPort + "）");
            output.Human("  port.json   " + control["portFile"]);
            output.Human("  鉴权        " + control["auth"]);
            output.Human("  有界环      " + CliInfo.RingCapacity + " 条，幂等窗口 " + CliInfo.IdempotencyWindowSeconds + " s");
            output.Human("  WebGL       不支持（FR-M12-07），帮助信息已明示");

            output.Section("已知限制");
            foreach (JsonNode? item in (JsonArray)report["limitations"]!)
            {
                output.Human("  - " + item);
            }

            output.Section("结论");
            if (rootOk && robotsOk)
            {
                output.Human("  环境可用。");
            }
            else if (!rootOk)
            {
                output.Human("  环境不完整：未找到仓库根目录（需同时存在 AGENTS.md 与 Assets/）。");
            }
            else
            {
                output.Human("  环境不完整：机型配置目录不可达。");
            }
        }

        private static int CountFiles(string directory, string pattern, bool recursive = false)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return 0;
            }

            return Directory.GetFiles(directory, pattern,
                recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).Length;
        }

        private static bool IsDirectoryWritable(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, ".write-probe");
                File.WriteAllText(probe, "probe");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
