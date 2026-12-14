using System;
using System.Collections.Generic;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Commands
{
    /// <summary>
    /// Commands that exist in the M12 §2 word list but cannot be implemented yet because issue #75 has not been
    /// decided: reusing the kinematics / dynamics algorithms requires referencing RoboSim.Robot, which drags in
    /// RoboSim.World.Abstractions and therefore UnityEngine.Collider.
    /// </summary>
    public static class PendingCommands
    {
        /// <summary>Reason text shown to the caller.</summary>
        public const string Reason =
            "待 issue #75 拍板：内核 CLI「只引用 Robo.Core」与「复用运动学/动力学算法」冲突"
            + "（RoboSim.Robot 依赖 RoboSim.World.Abstractions → UnityEngine.Collider）。";

        /// <summary>Runs a pending command, always returning exit code 1 with a stable code.</summary>
        public static int Run(string commandName, CliArgs args, CliOutput output)
        {
            output.Event("error",
                ("code", CliOutput.Val("not_implemented")),
                ("command", CliOutput.Val(commandName)),
                ("blockedBy", CliOutput.Val("issue #75")),
                ("message", CliOutput.Val(Reason)));
            output.Error("not_implemented", commandName + " 尚未实现。" + Reason);
            return CliExitCode.Unclassified;
        }

        /// <summary>Runs <c>sim &lt;sub&gt;</c>; unknown subcommands are argument errors.</summary>
        public static int RunSim(IReadOnlyList<string> positionals, CliArgs args, CliOutput output)
        {
            if (positionals.Count < 2)
            {
                output.Error("ERR-M12-022", "sim 需要子命令：run | replay（均待 issue #75）。");
                return CliExitCode.Argument;
            }

            string subcommand = positionals[1];
            if (string.Equals(subcommand, "run", StringComparison.Ordinal)
                || string.Equals(subcommand, "replay", StringComparison.Ordinal))
            {
                return Run("sim " + subcommand, args, output);
            }

            output.Error("ERR-M12-022", "未知子命令 'sim " + subcommand + "'；允许 run / replay。");
            return CliExitCode.Argument;
        }

        /// <summary>Runs <c>report</c>.</summary>
        public static int RunReport(CliArgs args, CliOutput output) => Run("report", args, output);
    }
}
