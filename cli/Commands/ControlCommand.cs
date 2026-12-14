using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using RoboSim.Cli.Control;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Commands
{
    /// <summary>
    /// Implements the control-channel entry points: <c>control serve</c> (authoritative server, M12 §3) and
    /// <c>control status</c> (reads port.json and probes /health, exits 4 when unreachable).
    /// </summary>
    public static class ControlCommand
    {
        /// <summary>Runs the control subcommand.</summary>
        public static async Task<int> RunAsync(IReadOnlyList<string> positionals, CliArgs args, CliOutput output)
        {
            if (positionals.Count < 2)
            {
                output.Error("ERR-M12-023", "control 需要子命令：serve | status。");
                return CliExitCode.Argument;
            }

            switch (positionals[1])
            {
                case "serve":
                    return await ServeAsync(args, output).ConfigureAwait(false);
                case "status":
                    return await StatusAsync(args, output).ConfigureAwait(false);
                default:
                    output.Error("ERR-M12-023", "未知子命令 'control " + positionals[1] + "'；允许 serve / status。");
                    return CliExitCode.Argument;
            }
        }

        private static async Task<int> ServeAsync(CliArgs args, CliOutput output)
        {
            bool portAuto = args.Has("--port-auto");
            int port = CliInfo.DefaultPort;
            if (args.Has("--port"))
            {
                int? parsed = args.GetInt("--port");
                if (!parsed.HasValue)
                {
                    output.Error("ERR-M12-024", "--port 需要整数。");
                    return CliExitCode.Argument;
                }

                port = parsed.Value;
                portAuto = false;
            }

            int maxRuntime = 0;
            if (args.Has("--max-runtime-sec"))
            {
                int? parsed = args.GetInt("--max-runtime-sec");
                if (!parsed.HasValue || parsed.Value < 0)
                {
                    output.Error("ERR-M12-024", "--max-runtime-sec 需要非负整数。");
                    return CliExitCode.Argument;
                }

                maxRuntime = parsed.Value;
            }

            var options = new ControlServerOptions
            {
                Port = port,
                PortAuto = portAuto,
                Token = args.Get("--token"),
                StateDirectory = args.Get("--state-dir") ?? RepoLayout.UserStateDirectory(),
                MaxRuntimeSeconds = maxRuntime,
            };

            return await ControlServer.RunAsync(options, output, CancellationToken.None).ConfigureAwait(false);
        }

        private static async Task<int> StatusAsync(CliArgs args, CliOutput output)
        {
            string stateDirectory = args.Get("--state-dir") ?? RepoLayout.UserStateDirectory();
            PortFileEntry? entry = PortFile.Read(stateDirectory);
            if (entry == null)
            {
                output.Event("control.status",
                    ("ok", CliOutput.Val(false)),
                    ("code", CliOutput.Val("not_started")),
                    ("stateDirectory", CliOutput.Val(stateDirectory)));
                output.Error("unreachable", "未找到 port.json：" + PortFile.PathFor(stateDirectory)
                    + "。控制服务未启动？");
                return CliExitCode.Unreachable;
            }

            JsonNode? health;
            JsonNode? stat;
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                client.DefaultRequestHeaders.Add("X-Cli-Token", entry.Token);
                string baseUrl = "http://127.0.0.1:" + entry.Port.ToString(CultureInfo.InvariantCulture);
                health = JsonNode.Parse(await client.GetStringAsync(baseUrl + "/health").ConfigureAwait(false));
                stat = JsonNode.Parse(await client.GetStringAsync(baseUrl + "/v1/stat").ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException
                                       || ex is System.Text.Json.JsonException || ex is UriFormatException)
            {
                output.Event("control.status",
                    ("ok", CliOutput.Val(false)),
                    ("code", CliOutput.Val("unreachable")),
                    ("port", CliOutput.Val(entry.Port)),
                    ("message", CliOutput.Val(ex.Message)));
                output.Error("unreachable", "127.0.0.1:" + entry.Port.ToString(CultureInfo.InvariantCulture)
                    + " 无响应（" + ex.Message + "）。服务可能已退出，port.json 为残留。");
                return CliExitCode.Unreachable;
            }

            bool ok = health?["ok"]?.GetValue<bool>() ?? false;
            if (output.NdJson)
            {
                output.Event("control.status",
                    ("ok", CliOutput.Val(ok)),
                    ("port", CliOutput.Val(entry.Port)),
                    ("pid", CliOutput.Val(entry.Pid)),
                    ("protocol", CliOutput.Val(health?["protocol"]?.GetValue<string>() ?? entry.Protocol)),
                    ("clientId", CliOutput.Val(health?["clientId"]?.GetValue<string>() ?? entry.ClientId)),
                    ("health", health?.DeepClone()),
                    ("stat", stat?.DeepClone()));
            }
            else
            {
                output.Human("控制通道  " + entry.Url);
                output.Human("  pid        " + entry.Pid.ToString(CultureInfo.InvariantCulture));
                output.Human("  protocol   " + (health?["protocol"]?.GetValue<string>() ?? entry.Protocol));
                output.Human("  clientId   " + (health?["clientId"]?.GetValue<string>() ?? entry.ClientId));
                output.Human("  uptime     " + (health?["uptimeS"]?.ToJsonString() ?? "-") + " s");

                JsonNode? commands = stat?["commands"];
                JsonNode? results = stat?["results"];
                JsonNode? events = stat?["events"];
                output.Human("  commands   total " + (commands?["total"]?.ToJsonString() ?? "0")
                             + "  lastSeq " + (commands?["lastSeq"]?.ToJsonString() ?? "0"));
                output.Human("  results    total " + (results?["total"]?.ToJsonString() ?? "0"));
                output.Human("  events     total " + (events?["total"]?.ToJsonString() ?? "0"));
                output.Human("  port.json  " + entry.Path);
            }

            return ok ? CliExitCode.Success : CliExitCode.Unreachable;
        }
    }
}
