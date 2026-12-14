using System;
using System.Text;
using System.Threading.Tasks;
using RoboSim.Cli.Commands;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli
{
    /// <summary>
    /// Entry point. Dispatches the closed M12 §2 word list and maps every outcome onto the fixed exit codes
    /// of M12 §5. Anything unhandled becomes exit code 1 rather than a stack trace dump.
    /// </summary>
    public static class Program
    {
        /// <summary>Process entry point.</summary>
        public static async Task<int> Main(string[] args)
        {
            try
            {
                // No BOM: --ndjson consumers (M12 §4.1) must be able to JSON.parse line 1 as-is.
                Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            }
            catch (Exception)
            {
                // Console encoding is cosmetic; a non-UTF8 console must not fail the command.
            }

            CliArgs parsed;
            CliOutput output;
            try
            {
                parsed = CliArgs.Parse(args);
                output = new CliOutput(parsed.Has("--ndjson"), parsed.Has("--no-color"), parsed.Has("--quiet"));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("error: 参数解析失败：" + ex.Message);
                return CliExitCode.Argument;
            }

            try
            {
                return await DispatchAsync(parsed, output).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                output.Error("ERR-M12-999", ex.GetType().Name + ": " + ex.Message);
                if (!output.NdJson)
                {
                    Console.Error.WriteLine(ex.StackTrace);
                }

                return CliExitCode.Unclassified;
            }
        }

        private static async Task<int> DispatchAsync(CliArgs parsed, CliOutput output)
        {
            if (parsed.Has("--version"))
            {
                output.HumanAlways("robo-cli " + CliInfo.Version);
                return CliExitCode.Success;
            }

            if (parsed.Has("--help") || parsed.Has("-h"))
            {
                return HelpCommand.Run(parsed.Positionals, output);
            }

            if (parsed.Positionals.Count == 0)
            {
                Console.Error.WriteLine("error: 缺少命令。");
                HelpCommand.Run(parsed.Positionals, output);
                return CliExitCode.Argument;
            }

            string command = parsed.Positionals[0];
            switch (command)
            {
                case "help":
                    return HelpCommand.Run(parsed.Positionals, output);

                case "doctor":
                    return DoctorCommand.Run(parsed, output);

                case "model":
                    return ModelCommand.Run(parsed.Positionals, parsed, output);

                case "program":
                    return ProgramCommand.Run(parsed.Positionals, parsed, output);

                case "sim":
                    return SimCommand.Run(parsed.Positionals, parsed, output);

                case "report":
                    return PendingCommands.RunReport(parsed, output);

                case "control":
                    return await ControlCommand.RunAsync(parsed.Positionals, parsed, output).ConfigureAwait(false);

                default:
                    output.Error("ERR-M12-001", "未知命令 '" + command + "'。运行 robo-cli help 查看命令表。");
                    return CliExitCode.Argument;
            }
        }
    }
}
