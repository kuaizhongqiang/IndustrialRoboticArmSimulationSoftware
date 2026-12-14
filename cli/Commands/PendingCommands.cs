using System;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Commands
{
    /// <summary>
    /// Commands in the M12 §2 word list that are still not implemented in this release.
    /// <c>sim run</c> is implemented by <see cref="SimCommand"/> since issue #75 was decided as option B
    /// (algorithms and the model loader live in <c>RoboSim.Core</c>, which the CLI references).
    /// </summary>
    public static class PendingCommands
    {
        /// <summary>Reason text shown to the caller.</summary>
        public const string Reason =
            "本期未实现：遥测回放与报告生成需要 CSV 读回与报告模板（M12 §2），"
            + "不属于 issue #75 的 Core 复用范围；sim run 已可用。";

        /// <summary>Runs a pending command, always returning exit code 1 with a stable code.</summary>
        public static int Run(string commandName, CliArgs args, CliOutput output)
        {
            output.Event("error",
                ("code", CliOutput.Val("not_implemented")),
                ("command", CliOutput.Val(commandName)),
                ("message", CliOutput.Val(Reason)));
            output.Error("not_implemented", commandName + " 尚未实现。" + Reason);
            return CliExitCode.Unclassified;
        }

        /// <summary>Runs <c>report</c>.</summary>
        public static int RunReport(CliArgs args, CliOutput output) => Run("report", args, output);
    }
}
