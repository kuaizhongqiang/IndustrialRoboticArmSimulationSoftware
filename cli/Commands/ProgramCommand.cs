using System;
using System.Collections.Generic;
using System.IO;
using RoboSim.Cli.Infrastructure;
using RoboSim.Cli.Validation;

namespace RoboSim.Cli.Commands
{
    /// <summary>
    /// Implements <c>program validate</c> (M12 §2). Structural checks only: limit checking against a machine
    /// model requires the M2/M6 algorithms and is blocked by issue #75.
    /// </summary>
    public static class ProgramCommand
    {
        /// <summary>Runs the program subcommand.</summary>
        public static int Run(IReadOnlyList<string> positionals, CliArgs args, CliOutput output)
        {
            if (positionals.Count < 2)
            {
                output.Error("ERR-M12-020", "program 需要子命令：validate <path>。");
                return CliExitCode.Argument;
            }

            string subcommand = positionals[1];
            if (!string.Equals(subcommand, "validate", StringComparison.Ordinal))
            {
                output.Error("ERR-M12-020", "未知子命令 'program " + subcommand + "'；允许 validate。");
                return CliExitCode.Argument;
            }

            if (positionals.Count < 3)
            {
                output.Error("ERR-M12-021", "program validate 需要程序文件路径。");
                return CliExitCode.Argument;
            }

            string path = ResolvePath(positionals[2]);
            RobotProgramValidator.ProgramValidationResult result = RobotProgramValidator.Validate(path);

            if (output.NdJson)
            {
                output.Event("program.validate",
                    ("ok", CliOutput.Val(result.Ok)),
                    ("path", CliOutput.Val(path)),
                    ("programId", CliOutput.Val(result.ProgramId)),
                    ("instructionCount", CliOutput.Val(result.InstructionCount)),
                    ("errorCount", CliOutput.Val(result.Report.Count(FindingSeverity.Error))),
                    ("warningCount", CliOutput.Val(result.Report.Count(FindingSeverity.Warning))),
                    ("scope", CliOutput.Val("structural-only")),
                    ("limitCheckPending", CliOutput.Val("issue #75")),
                    ("findings", result.Report.ToJson()));
            }
            else
            {
                output.Human("机器人程序  " + path);
                output.Human("  program_id " + (result.ProgramId ?? "<missing>"));
                output.Human("  指令数     " + result.InstructionCount);
                output.Section("结论");
                output.Human(result.Ok
                    ? "  结构合法。注意：点位越限与可达性检查依赖 M2/M6 算法，待 issue #75 拍板后补齐。"
                    : "  结构非法：" + result.Report.Count(FindingSeverity.Error) + " 个错误。");
            }

            foreach (ValidationFinding finding in result.Report.Findings)
            {
                switch (finding.Severity)
                {
                    case FindingSeverity.Error:
                        output.Error(finding.Code, finding.Location + " — " + finding.Message);
                        break;
                    case FindingSeverity.Warning:
                        output.Warn(finding.Code, finding.Location + " — " + finding.Message);
                        break;
                }
            }

            return result.Ok ? CliExitCode.Success : CliExitCode.Validation;
        }

        private static string ResolvePath(string path)
        {
            if (File.Exists(path))
            {
                return path;
            }

            string? root = RepoLayout.FindRoot();
            if (root != null)
            {
                string candidate = RepoLayout.Resolve(root, path);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return path;
        }
    }
}
