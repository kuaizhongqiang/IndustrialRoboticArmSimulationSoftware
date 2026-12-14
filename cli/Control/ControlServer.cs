using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Control
{
    /// <summary>Options for <c>robo-cli control serve</c>.</summary>
    public sealed class ControlServerOptions
    {
        /// <summary>Port to bind; ignored when <see cref="PortAuto"/> is set.</summary>
        public int Port { get; set; } = CliInfo.DefaultPort;

        /// <summary>Scan 8766..8799 for the first free port (M12 §3).</summary>
        public bool PortAuto { get; set; }

        /// <summary>Fixed shared secret; random when null.</summary>
        public string? Token { get; set; }

        /// <summary>State directory holding port.json (user local state, never Assets).</summary>
        public string StateDirectory { get; set; } = RepoLayout.UserStateDirectory();

        /// <summary>Stop automatically after this many seconds; 0 means run until Ctrl+C (used by smoke tests).</summary>
        public int MaxRuntimeSeconds { get; set; }
    }

    /// <summary>
    /// Loopback control service (M12 §3/§4). The server is authoritative: it owns the command queue,
    /// result / event rings, the instance table and the state snapshots. The engine is a client that pulls.
    /// </summary>
    public static class ControlServer
    {
        /// <summary>Starts the server and blocks until shutdown; returns a CLI exit code.</summary>
        public static async Task<int> RunAsync(
            ControlServerOptions options,
            CliOutput output,
            CancellationToken cancellationToken)
        {
            if (options.PortAuto)
            {
                if (options.Port > 0 && options.Port < CliInfo.DefaultPort)
                {
                    output.Error("ERR-M12-001", "--port 与 --port-auto 不能同时指定。");
                    return CliExitCode.Argument;
                }
            }
            else if (options.Port <= 0 || options.Port > 65535)
            {
                output.Error("ERR-M12-001", "端口非法：" + options.Port.ToString(CultureInfo.InvariantCulture));
                return CliExitCode.Argument;
            }

            string token = string.IsNullOrEmpty(options.Token) ? GenerateToken() : options.Token!;
            string clientId = Guid.NewGuid().ToString("N").Substring(0, 8);
            var state = new ControlState(token, clientId);

            IReadOnlyList<int> candidates = options.PortAuto
                ? BuildPortRange(CliInfo.DefaultPort, CliInfo.MaxPort)
                : new[] { options.Port };

            foreach (int port in candidates)
            {
                WebApplication app = Build(state, port);
                try
                {
                    await app.StartAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidOperationException)
                {
                    await app.DisposeAsync().ConfigureAwait(false);
                    if (!options.PortAuto)
                    {
                        output.Error("ERR-M12-002", "无法监听 127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture)
                            + "：" + ex.Message);
                        return CliExitCode.Unclassified;
                    }

                    continue;
                }

                string portFilePath = PortFile.Write(
                    options.StateDirectory, port, token, Environment.ProcessId, clientId,
                    CliInfo.Protocol, state.StartedAtUtc);

                Announce(options, output, port, clientId, portFilePath);

                await WaitForShutdownAsync(app, options, cancellationToken).ConfigureAwait(false);
                await app.StopAsync(cancellationToken).ConfigureAwait(false);
                await app.DisposeAsync().ConfigureAwait(false);
                PortFile.Delete(options.StateDirectory, Environment.ProcessId);

                output.Event("control.stopped",
                    ("port", CliOutput.Val(port)),
                    ("uptimeS", CliOutput.Val(Math.Round(state.UptimeSeconds, 3))));
                if (!output.NdJson)
                {
                    output.Note("控制通道已停止。");
                }

                return CliExitCode.Success;
            }

            output.Error("ERR-M12-003",
                "端口区间 " + CliInfo.DefaultPort.ToString(CultureInfo.InvariantCulture) + ".."
                + CliInfo.MaxPort.ToString(CultureInfo.InvariantCulture) + " 全部被占用。");
            return CliExitCode.Unclassified;
        }

        private static void Announce(ControlServerOptions options, CliOutput output, int port, string clientId, string portFilePath)
        {
            string url = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/";
            if (output.NdJson)
            {
                output.Event("control.listening",
                    ("port", CliOutput.Val(port)),
                    ("url", CliOutput.Val(url)),
                    ("pid", CliOutput.Val(Environment.ProcessId)),
                    ("clientId", CliOutput.Val(clientId)),
                    ("protocol", CliOutput.Val(CliInfo.Protocol)),
                    ("portFile", CliOutput.Val(portFilePath)));
                return;
            }

            output.HumanAlways("控制通道监听 " + url);
            output.Note("  pid " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
                        + "  protocol " + CliInfo.Protocol);
            output.Note("  令牌与端口写入 " + portFilePath + "（X-Cli-Token，仅本机可读）");
            output.Note("  仅监听 127.0.0.1；WebGL 构建不支持控制通道（FR-M12-07）。Ctrl+C 停止。");
        }

        private static async Task WaitForShutdownAsync(WebApplication app, ControlServerOptions options, CancellationToken cancellationToken)
        {
            Task shutdown = app.WaitForShutdownAsync(cancellationToken);
            if (options.MaxRuntimeSeconds <= 0)
            {
                await shutdown.ConfigureAwait(false);
                return;
            }

            Task timer = Task.Delay(TimeSpan.FromSeconds(options.MaxRuntimeSeconds), cancellationToken);
            await Task.WhenAny(shutdown, timer).ConfigureAwait(false);
        }

        private static IReadOnlyList<int> BuildPortRange(int first, int last)
        {
            var ports = new List<int>(last - first + 1);
            for (int port = first; port <= last; port++)
            {
                ports.Add(port);
            }

            return ports;
        }

        private static string GenerateToken()
        {
            var bytes = new byte[24];
            using (var random = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                random.GetBytes(bytes);
            }

            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        private static WebApplication Build(ControlState state, int port)
        {
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                Args = Array.Empty<string>(),
                EnvironmentName = "Production",
            });

            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.AddServerHeader = false;
                kestrel.Listen(IPAddress.Loopback, port, listen =>
                {
                    listen.Protocols = HttpProtocols.Http1;
                });
            });

            WebApplication app = builder.Build();

            // Kestrel's default 500 body is empty and logging providers are cleared to keep stdout parseable,
            // so handler failures are reported here as one structured line on stderr.
            app.Use(async (context, next) =>
            {
                try
                {
                    await next().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("error [ERR-M12-500] " + context.Request.Method + " "
                                            + context.Request.Path + " — " + ex.GetType().Name + ": " + ex.Message);
                    if (!context.Response.HasStarted)
                    {
                        context.Response.Clear();
                        await WriteJsonAsync(context, StatusCodes.Status500InternalServerError,
                            Fail("internal_error", ex.Message)).ConfigureAwait(false);
                    }
                }
            });

            app.Use(async (context, next) =>
            {
                if (!IsHostAllowed(context, port))
                {
                    await WriteJsonAsync(context, StatusCodes.Status403Forbidden,
                        Fail("invalid_host", "Host 头不被允许；仅接受 127.0.0.1 或 localhost。")).ConfigureAwait(false);
                    return;
                }

                if (!IsOriginAllowed(context, port))
                {
                    await WriteJsonAsync(context, StatusCodes.Status403Forbidden,
                        Fail("invalid_origin", "Origin 头不被允许；仅接受 http://127.0.0.1 或 http://localhost。")).ConfigureAwait(false);
                    return;
                }

                string path = context.Request.Path.Value ?? "/";
                if (!string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase)
                    && !IsTokenValid(context, state.Token))
                {
                    await WriteJsonAsync(context, StatusCodes.Status401Unauthorized,
                        Fail("unauthorized", "缺少或错误的 X-Cli-Token。")).ConfigureAwait(false);
                    return;
                }

                await next().ConfigureAwait(false);
            });

            app.MapGet("/health", (RequestDelegate)(context => HealthAsync(context, state, port)));
            app.MapPost("/v1/instance", (RequestDelegate)(context => RegisterInstanceAsync(context, state)));
            app.MapGet("/v1/instances", (RequestDelegate)(context => ListInstancesAsync(context, state)));
            app.MapPost("/v1/state", (RequestDelegate)(context => PostStateAsync(context, state)));
            app.MapGet("/v1/state", (RequestDelegate)(context => GetStateAsync(context, state)));
            app.MapPost("/v1/command", (RequestDelegate)(context => PostCommandAsync(context, state)));
            app.MapGet("/v1/commands", (RequestDelegate)(context => GetCommandsAsync(context, state)));
            app.MapPost("/v1/result", (RequestDelegate)(context => PostResultAsync(context, state)));
            app.MapGet("/v1/results", (RequestDelegate)(context => GetResultsAsync(context, state)));
            app.MapPost("/v1/event", (RequestDelegate)(context => PostEventAsync(context, state)));
            app.MapGet("/v1/events", (RequestDelegate)(context => GetEventsAsync(context, state)));
            app.MapGet("/v1/stat", (RequestDelegate)(context => StatAsync(context, state)));

            return app;
        }

        // ---------------------------------------------------------------- guards

        private static bool IsHostAllowed(HttpContext context, int port)
        {
            string host = context.Request.Host.Value ?? string.Empty;
            string withPort = port.ToString(CultureInfo.InvariantCulture);
            return string.Equals(host, "127.0.0.1:" + withPort, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(host, "localhost:" + withPort, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOriginAllowed(HttpContext context, int port)
        {
            string origin = context.Request.Headers["Origin"].ToString();
            if (string.IsNullOrEmpty(origin))
            {
                return true;
            }

            string withPort = port.ToString(CultureInfo.InvariantCulture);
            return string.Equals(origin, "http://127.0.0.1:" + withPort, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(origin, "http://localhost:" + withPort, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTokenValid(HttpContext context, string token)
        {
            string supplied = context.Request.Headers["X-Cli-Token"].ToString();
            return supplied.Length > 0 && string.Equals(supplied, token, StringComparison.Ordinal);
        }

        // ------------------------------------------------------------ endpoints

        private static async Task HealthAsync(HttpContext context, ControlState state, int port)
        {
            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["pid"] = Environment.ProcessId,
                ["port"] = port,
                ["protocol"] = CliInfo.Protocol,
                ["clientId"] = state.ClientId,
                ["version"] = CliInfo.Version,
                ["uptimeS"] = Math.Round(state.UptimeSeconds, 3),
            }).ConfigureAwait(false);
        }

        private static async Task RegisterInstanceAsync(HttpContext context, ControlState state)
        {
            JsonObject? body = await ReadBodyAsync(context).ConfigureAwait(false);
            if (body == null)
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("malformed_json", "请求体不是 JSON 对象。")).ConfigureAwait(false);
                return;
            }

            string clientId = ReadString(body, "clientId") ?? ReadString(body, "instanceId")
                              ?? Guid.NewGuid().ToString("N").Substring(0, 8);
            string role = ReadString(body, "role") ?? "engine";
            string? label = ReadString(body, "label");

            if (!string.Equals(role, "engine", StringComparison.Ordinal)
                && !string.Equals(role, "editor", StringComparison.Ordinal)
                && !string.Equals(role, "cli", StringComparison.Ordinal))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest,
                    Fail("invalid_role", "role 必须是 engine / editor / cli。")).ConfigureAwait(false);
                return;
            }

            if (!state.TryRegister(clientId, role, label, out InstanceEntry entry, out string errorCode))
            {
                await WriteJsonAsync(context, StatusCodes.Status409Conflict, new JsonObject
                {
                    ["ok"] = false,
                    ["code"] = errorCode,
                    ["message"] = "已有编辑器实例 " + entry.ClientId + " 接入；同工程只允许一个编辑器。",
                    ["existing"] = entry.ToJson(DateTime.UtcNow),
                }).ConfigureAwait(false);
                return;
            }

            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["clientId"] = entry.ClientId,
                ["role"] = entry.Role,
                ["protocol"] = CliInfo.Protocol,
                ["heartbeatPeriodMs"] = CliInfo.EnginePullPeriodMs,
                ["staleAfterS"] = CliInfo.InstanceStaleSeconds,
            }).ConfigureAwait(false);
        }

        private static async Task ListInstancesAsync(HttpContext context, ControlState state)
        {
            DateTime now = DateTime.UtcNow;
            var array = new JsonArray();
            foreach (InstanceEntry instance in state.ListInstances())
            {
                array.Add(instance.ToJson(now));
            }

            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["instances"] = array,
            }).ConfigureAwait(false);
        }

        private static async Task PostStateAsync(HttpContext context, ControlState state)
        {
            JsonObject? body = await ReadBodyAsync(context).ConfigureAwait(false);
            if (body == null)
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("malformed_json", "请求体不是 JSON 对象。")).ConfigureAwait(false);
                return;
            }

            string clientId = ReadString(body, "clientId") ?? ReadString(body, "instanceId") ?? "engine";
            JsonNode? snapshot = body["snapshot"];
            if (snapshot == null)
            {
                var copy = new JsonObject();
                foreach (KeyValuePair<string, JsonNode?> pair in body)
                {
                    if (string.Equals(pair.Key, "clientId", StringComparison.Ordinal)
                        || string.Equals(pair.Key, "instanceId", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    copy[pair.Key] = pair.Value?.DeepClone();
                }

                snapshot = copy;
            }

            state.SetSnapshot(clientId, snapshot.DeepClone());
            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["clientId"] = clientId,
                ["updatedAtUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            }).ConfigureAwait(false);
        }

        private static async Task GetStateAsync(HttpContext context, ControlState state)
        {
            string? instance = context.Request.Query["instance"];
            if (string.IsNullOrEmpty(instance))
            {
                instance = "engine";
            }

            JsonNode? snapshot = state.GetSnapshot(instance!);
            if (snapshot == null)
            {
                await WriteJsonAsync(context, StatusCodes.Status404NotFound, new JsonObject
                {
                    ["ok"] = false,
                    ["code"] = "not_ready",
                    ["message"] = "实例 " + instance + " 尚无状态快照（未进 Play / 未加载）。",
                }).ConfigureAwait(false);
                return;
            }

            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["instance"] = instance,
                ["state"] = snapshot.DeepClone(),
            }).ConfigureAwait(false);
        }

        private static async Task PostCommandAsync(HttpContext context, ControlState state)
        {
            JsonObject? body = await ReadBodyAsync(context).ConfigureAwait(false);
            if (body == null)
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("malformed_json", "请求体不是 JSON 对象。")).ConfigureAwait(false);
                return;
            }

            string? id = ReadString(body, "id");
            if (string.IsNullOrEmpty(id))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("missing_id", "命令必须带非空 id（M12 §5 幂等键）。")).ConfigureAwait(false);
                return;
            }

            string? type = ReadString(body, "type");
            if (string.IsNullOrEmpty(type) || !CommandCatalog.IsKnown(type!))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, new JsonObject
                {
                    ["ok"] = false,
                    ["code"] = "unknown_type",
                    ["message"] = "未知命令类型 '" + (type ?? "<missing>") + "'。",
                    ["types"] = ToJsonArray(CommandCatalog.Types),
                }).ConfigureAwait(false);
                return;
            }

            JsonNode? payload = body["payload"];
            if (!CommandCatalog.TryValidatePayload(type!, payload, out string message))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, new JsonObject
                {
                    ["ok"] = false,
                    ["code"] = "invalid_payload",
                    ["message"] = message,
                }).ConfigureAwait(false);
                return;
            }

            EnqueueResult result = state.Enqueue(id!, type!, payload?.DeepClone());
            var response = new JsonObject
            {
                ["ok"] = true,
                ["id"] = id,
                ["seq"] = result.Seq,
                ["duplicate"] = result.Duplicate,
                ["status"] = result.Pending ? "queued" : "completed",
            };

            if (result.Result != null)
            {
                response["result"] = result.Result.DeepClone();
            }

            await WriteJsonAsync(context, StatusCodes.Status200OK, response).ConfigureAwait(false);
        }

        private static async Task GetCommandsAsync(HttpContext context, ControlState state)
        {
            if (!TryReadCursor(context, out long since))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("invalid_cursor", "since 必须是非负整数。")).ConfigureAwait(false);
                return;
            }

            string? client = context.Request.Query["client"];
            if (!string.IsNullOrEmpty(client))
            {
                state.Touch(client!);
            }

            RingSlice<QueuedCommand> slice = state.Commands.Since(since);
            await WriteNdJsonAsync(context, slice, entry => entry.Item.ToJson(entry.Seq)).ConfigureAwait(false);
        }

        private static async Task PostResultAsync(HttpContext context, ControlState state)
        {
            JsonObject? body = await ReadBodyAsync(context).ConfigureAwait(false);
            if (body == null)
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("malformed_json", "请求体不是 JSON 对象。")).ConfigureAwait(false);
                return;
            }

            string? id = ReadString(body, "id");
            if (string.IsNullOrEmpty(id))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("missing_id", "结果必须带 id。")).ConfigureAwait(false);
                return;
            }

            var result = new JsonObject
            {
                ["id"] = id,
                ["ok"] = ReadBool(body, "ok") ?? false,
                ["code"] = ReadString(body, "code") ?? string.Empty,
                ["message"] = ReadString(body, "message") ?? string.Empty,
            };

            long seq = state.RecordResult(id!, result);
            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["seq"] = seq,
                ["id"] = id,
            }).ConfigureAwait(false);
        }

        private static async Task GetResultsAsync(HttpContext context, ControlState state)
        {
            if (!TryReadCursor(context, out long since))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("invalid_cursor", "since 必须是非负整数。")).ConfigureAwait(false);
                return;
            }

            RingSlice<JsonObject> slice = state.Results.Since(since);
            await WriteNdJsonAsync(context, slice, entry => WithSeq(entry.Item, entry.Seq)).ConfigureAwait(false);
        }

        private static async Task PostEventAsync(HttpContext context, ControlState state)
        {
            JsonObject? body = await ReadBodyAsync(context).ConfigureAwait(false);
            if (body == null)
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("malformed_json", "请求体不是 JSON 对象。")).ConfigureAwait(false);
                return;
            }

            long seq = state.AddEvent((JsonObject)body.DeepClone());
            await WriteJsonAsync(context, StatusCodes.Status200OK, new JsonObject
            {
                ["ok"] = true,
                ["seq"] = seq,
            }).ConfigureAwait(false);
        }

        private static async Task GetEventsAsync(HttpContext context, ControlState state)
        {
            if (!TryReadCursor(context, out long since))
            {
                await WriteJsonAsync(context, StatusCodes.Status400BadRequest, Fail("invalid_cursor", "since 必须是非负整数。")).ConfigureAwait(false);
                return;
            }

            RingSlice<JsonObject> slice = state.Events.Since(since);
            await WriteNdJsonAsync(context, slice, entry => WithSeq(entry.Item, entry.Seq)).ConfigureAwait(false);
        }

        private static async Task StatAsync(HttpContext context, ControlState state)
        {
            JsonNode stats = state.StatJson();
            await WriteJsonAsync(context, StatusCodes.Status200OK, stats).ConfigureAwait(false);
        }

        // -------------------------------------------------------------- helpers

        private static JsonArray ToJsonArray(IReadOnlyList<string> values)
        {
            var array = new JsonArray();
            foreach (string value in values)
            {
                array.Add(value);
            }

            return array;
        }

        private static JsonObject Fail(string code, string message) => new JsonObject
        {
            ["ok"] = false,
            ["code"] = code,
            ["message"] = message,
        };

        private static JsonObject WithSeq(JsonObject payload, long seq)
        {
            var json = new JsonObject { ["seq"] = seq };
            foreach (KeyValuePair<string, JsonNode?> pair in payload)
            {
                json[pair.Key] = pair.Value?.DeepClone();
            }

            return json;
        }

        private static bool TryReadCursor(HttpContext context, out long since)
        {
            string raw = context.Request.Query["since"].ToString();
            if (string.IsNullOrEmpty(raw))
            {
                since = 0;
                return true;
            }

            return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out since) && since >= 0;
        }

        private static async Task<JsonObject?> ReadBodyAsync(HttpContext context)
        {
            if (context.Request.ContentLength == 0)
            {
                return new JsonObject();
            }

            try
            {
                JsonNode? node = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
                return node as JsonObject ?? (node == null ? new JsonObject() : null);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? ReadString(JsonObject body, string name)
        {
            JsonNode? node = body[name];
            if (node == null)
            {
                return null;
            }

            try
            {
                return node.GetValue<string>();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException)
            {
                return null;
            }
        }

        private static bool? ReadBool(JsonObject body, string name)
        {
            JsonNode? node = body[name];
            if (node == null)
            {
                return null;
            }

            try
            {
                return node.GetValue<bool>();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException)
            {
                return null;
            }
        }

        private static async Task WriteJsonAsync(HttpContext context, int status, JsonNode payload)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonIo.Text(payload), context.RequestAborted).ConfigureAwait(false);
        }

        private static async Task WriteNdJsonAsync<T>(
            HttpContext context,
            RingSlice<T> slice,
            Func<RingEntry<T>, JsonObject> selector)
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = CliInfo.NdJsonContentType;
            context.Response.Headers["X-Cursor"] = slice.Cursor.ToString(CultureInfo.InvariantCulture);
            context.Response.Headers["X-Overflow"] = slice.Overflow ? "1" : "0";

            foreach (RingEntry<T> entry in slice.Items)
            {
                await context.Response.WriteAsync(JsonIo.Text(selector(entry)) + "\n", context.RequestAborted)
                    .ConfigureAwait(false);
            }
        }
    }
}
