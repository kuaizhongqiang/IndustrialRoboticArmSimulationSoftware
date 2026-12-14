using System;
using System.IO;

namespace RoboSim.Cli.Infrastructure
{
    /// <summary>
    /// Locates the repository root and the read-only data directories (Assets/Robots, Assets/Scenarios).
    /// The CLI never writes into Assets; user state goes to <see cref="UserStateDirectory"/>.
    /// </summary>
    public static class RepoLayout
    {
        private const int MaxDepth = 12;

        /// <summary>
        /// Walks up from the current directory until a directory that holds both AGENTS.md and Assets/ is found.
        /// Returns null when the CLI is run outside the repository.
        /// </summary>
        public static string? FindRoot(string? startDirectory = null)
        {
            var directory = new DirectoryInfo(startDirectory ?? Environment.CurrentDirectory);
            for (int depth = 0; depth < MaxDepth && directory != null; depth++)
            {
                if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))
                    && Directory.Exists(Path.Combine(directory.FullName, "Assets")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return null;
        }

        /// <summary>Resolves a path against the given root (absolute paths are returned unchanged).</summary>
        public static string Resolve(string root, string path) =>
            Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(root, path));

        /// <summary>Assets/Robots under the given root, or null when the root is unknown.</summary>
        public static string? RobotsDirectory(string? root) =>
            root == null ? null : Path.Combine(root, "Assets", "Robots");

        /// <summary>Assets/Scenarios under the given root, or null when the root is unknown.</summary>
        public static string? ScenariosDirectory(string? root) =>
            root == null ? null : Path.Combine(root, "Assets", "Scenarios");

        /// <summary>
        /// User-local state directory shared by the control server and its clients (M12 §3: port.json
        /// must not live under Assets). Overridable with <c>--state-dir</c> for tests.
        /// </summary>
        public static string UserStateDirectory()
        {
            string baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(baseDirectory))
            {
                baseDirectory = Path.Combine(Path.GetTempPath(), "robo-cli-state");
                return baseDirectory;
            }

            return Path.Combine(baseDirectory, "RoboSim", "control");
        }
    }
}
