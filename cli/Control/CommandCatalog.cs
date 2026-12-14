using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace RoboSim.Cli.Control
{
    /// <summary>
    /// Closed command word list for the control channel (M12 §4.2, mirroring contracts/bridge.json).
    /// The server validates before enqueueing so a typo fails fast instead of waiting for a never-coming result.
    /// </summary>
    public static class CommandCatalog
    {
        /// <summary>Accepted command types, in specification order.</summary>
        public static readonly IReadOnlyList<string> Types = new[]
        {
            "state.query",
            "sim.resume",
            "sim.pause",
            "sim.step",
            "sim.reset",
            "scenario.load",
            "step.jump",
            "log.query",
        };

        /// <summary>True when the type is in the table.</summary>
        public static bool IsKnown(string type)
        {
            foreach (string known in Types)
            {
                if (string.Equals(known, type, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Validates the payload for a known command type.</summary>
        /// <param name="type">Command type.</param>
        /// <param name="payload">Payload object, or null when the command takes no arguments.</param>
        /// <param name="message">Failure explanation.</param>
        /// <returns>True when the payload is acceptable.</returns>
        public static bool TryValidatePayload(string type, JsonNode? payload, out string message)
        {
            message = string.Empty;
            JsonObject? body = payload as JsonObject;
            if (payload != null && body == null)
            {
                message = "payload 必须是 JSON 对象。";
                return false;
            }

            switch (type)
            {
                case "state.query":
                case "sim.resume":
                case "sim.pause":
                    return true;

                case "sim.step":
                {
                    int? count = ReadInt(body, "count");
                    if (!count.HasValue || count.Value < 0)
                    {
                        message = "sim.step 需要整数 count >= 0。";
                        return false;
                    }

                    return true;
                }

                case "sim.reset":
                {
                    if (body != null && body.ContainsKey("keepProgram"))
                    {
                        JsonNode? keep = body["keepProgram"];
                        if (keep == null || (keep.GetValueKind() != System.Text.Json.JsonValueKind.True
                                            && keep.GetValueKind() != System.Text.Json.JsonValueKind.False))
                        {
                            message = "sim.reset.keepProgram 必须是布尔值。";
                            return false;
                        }
                    }

                    return true;
                }

                case "scenario.load":
                {
                    string? scenarioId = ReadString(body, "scenarioId");
                    if (string.IsNullOrEmpty(scenarioId))
                    {
                        message = "scenario.load 需要非空 scenarioId。";
                        return false;
                    }

                    return true;
                }

                case "step.jump":
                {
                    string? process = ReadString(body, "process");
                    int? step = ReadInt(body, "step");
                    if (string.IsNullOrEmpty(process) || !step.HasValue || step.Value < 0)
                    {
                        message = "step.jump 需要 process 与非负整数 step（0 基，越界由引擎拒绝，不钳制）。";
                        return false;
                    }

                    return true;
                }

                case "log.query":
                {
                    int? since = ReadInt(body, "since");
                    string? level = ReadString(body, "level");
                    if (!since.HasValue || since.Value < 0 || string.IsNullOrEmpty(level))
                    {
                        message = "log.query 需要非负整数 since 与 level。";
                        return false;
                    }

                    return true;
                }

                default:
                    message = "未知命令类型 '" + type + "'。";
                    return false;
            }
        }

        private static int? ReadInt(JsonObject? body, string name)
        {
            JsonNode? node = body?[name];
            if (node == null)
            {
                return null;
            }

            try
            {
                return node.GetValue<int>();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException)
            {
                return null;
            }
        }

        private static string? ReadString(JsonObject? body, string name)
        {
            JsonNode? node = body?[name];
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
    }
}
