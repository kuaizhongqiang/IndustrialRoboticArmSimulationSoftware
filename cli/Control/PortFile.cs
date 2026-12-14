using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Control
{
    /// <summary>
    /// <c>port.json</c> handshake file (M12 §3): the server writes it, the engine client and the CLI read it.
    /// It lives in the user-local state directory, never under Assets.
    /// </summary>
    public static class PortFile
    {
        /// <summary>File name inside the state directory.</summary>
        public const string FileName = "port.json";

        /// <summary>Full path of port.json for a state directory.</summary>
        public static string PathFor(string stateDirectory) => Path.Combine(stateDirectory, FileName);

        /// <summary>Writes the handshake file atomically and returns its path.</summary>
        public static string Write(
            string stateDirectory,
            int port,
            string token,
            int pid,
            string clientId,
            string protocol,
            DateTime startedAtUtc)
        {
            Directory.CreateDirectory(stateDirectory);
            string path = PathFor(stateDirectory);
            var payload = new JsonObject
            {
                ["port"] = port,
                ["token"] = token,
                ["pid"] = pid,
                ["protocol"] = protocol,
                ["clientId"] = clientId,
                ["url"] = "http://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/",
                ["startedAtUtc"] = startedAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            };

            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonIo.IndentedText(payload));
            File.Move(temporary, path, true);
            return path;
        }

        /// <summary>Deletes the handshake file if it belongs to the given pid; missing file is not an error.</summary>
        public static void Delete(string stateDirectory, int pid)
        {
            string path = PathFor(stateDirectory);
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                JsonNode? node = JsonNode.Parse(File.ReadAllText(path));
                int owner = node?["pid"]?.GetValue<int>() ?? -1;
                if (owner == pid || owner < 0)
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is InvalidOperationException)
            {
                // Best effort: a stale port.json is harmless because clients also check /health.
            }
        }

        /// <summary>Reads the handshake file; returns null when missing or malformed.</summary>
        public static PortFileEntry? Read(string stateDirectory)
        {
            string path = PathFor(stateDirectory);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                JsonNode? node = JsonNode.Parse(File.ReadAllText(path));
                if (node == null)
                {
                    return null;
                }

                return new PortFileEntry(
                    node["port"]?.GetValue<int>() ?? 0,
                    node["token"]?.GetValue<string>() ?? string.Empty,
                    node["pid"]?.GetValue<int>() ?? 0,
                    node["protocol"]?.GetValue<string>() ?? string.Empty,
                    node["clientId"]?.GetValue<string?>() ?? string.Empty,
                    path);
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is InvalidOperationException || ex is FormatException)
            {
                return null;
            }
        }
    }

    /// <summary>Contents of a <c>port.json</c> handshake file.</summary>
    public sealed class PortFileEntry
    {
        /// <summary>Creates an entry.</summary>
        public PortFileEntry(int port, string token, int pid, string protocol, string clientId, string path)
        {
            Port = port;
            Token = token;
            Pid = pid;
            Protocol = protocol;
            ClientId = clientId;
            Path = path;
        }

        /// <summary>TCP port the control server listens on.</summary>
        public int Port { get; }

        /// <summary>Shared secret expected in the X-Cli-Token header.</summary>
        public string Token { get; }

        /// <summary>Server process id.</summary>
        public int Pid { get; }

        /// <summary>Protocol tag, e.g. robo-control/1.</summary>
        public string Protocol { get; }

        /// <summary>Server instance id, echoed by /health.</summary>
        public string ClientId { get; }

        /// <summary>Absolute path of the file it was read from.</summary>
        public string Path { get; }

        /// <summary>Loopback URL derived from the port.</summary>
        public string Url => "http://127.0.0.1:" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/";
    }
}
