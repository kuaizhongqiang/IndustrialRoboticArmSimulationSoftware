using System.Collections.Generic;
using RoboSim.Cli.Infrastructure;

namespace RoboSim.Cli.Commands
{
    /// <summary>Prints the command word list, exit codes and platform limits (M12 §2, §5, §6).</summary>
    public static class HelpCommand
    {
        /// <summary>Runs <c>help [topic]</c>.</summary>
        public static int Run(IReadOnlyList<string> positionals, CliOutput output)
        {
            output.HumanAlways("robo-cli " + CliInfo.Version + " — 工业机械臂仿真 CLI（M12 内核 CLI + 本地控制通道）");
            output.HumanAlways(string.Empty);
            output.HumanAlways("用法：robo-cli <command> [options]");
            output.HumanAlways(string.Empty);
            output.HumanAlways("内核 CLI（无头，不依赖引擎）：");
            output.HumanAlways("  model validate <path>           机型配置校验（V-01..V-12 / DV-xx）");
            output.HumanAlways("  model inspect <path>            打印 DH、限位、质量、惯量摘要");
            output.HumanAlways("  program validate <path>         程序文件结构校验（越限检查待后续）");
            output.HumanAlways("  sim run --model <path> [--duration <s>] [--out <csv>] [--json]");
            output.HumanAlways("                                  定步无头运行（Δt=1/240 s）并导出引擎同格式 CSV");
            output.HumanAlways("  doctor                          环境自检（运行时、Core、算法复用、数据目录、平台限制）");
            output.HumanAlways("  help [topic]                    本帮助");
            output.HumanAlways(string.Empty);
            output.HumanAlways("本地控制通道（仅 127.0.0.1）：");
            output.HumanAlways("  control serve [--port <n>|--port-auto] [--token <s>] [--state-dir <dir>]");
            output.HumanAlways("                                  启动控制服务（权威端：队列 / 结果 / 事件 / 实例表）");
            output.HumanAlways("  control status [--state-dir <dir>]");
            output.HumanAlways("                                  读取 port.json 并探测 /health（不可达 exit 4）");
            output.HumanAlways(string.Empty);
            output.HumanAlways("本期未实现（调用返回 exit 1 与 not_implemented）：");
            output.HumanAlways("  sim replay <csv-or-json>");
            output.HumanAlways("  report <run-dir>");
            output.HumanAlways(string.Empty);
            output.HumanAlways("全局选项：");
            output.HumanAlways("  --ndjson        结果走 stdout 每条一行 JSON，进度与日志走 stderr");
            output.HumanAlways("  --no-color      关闭颜色（管道输出时自动关闭）");
            output.HumanAlways("  --quiet         抑制人类可读输出");
            output.HumanAlways(string.Empty);
            output.HumanAlways("退出码（M12 §5）：0 成功 / 1 未分类错误 / 2 参数错误 / 3 校验失败 / 4 不可达");
            output.HumanAlways(string.Empty);
            output.HumanAlways("平台限制（M12 §6 / FR-M12-07）：");
            output.HumanAlways("  浏览器 WebGL 构建不支持控制通道（无法监听本地端口），帮助信息必须明示，不提供点了无反应的入口。");
            output.HumanAlways("  Windows Standalone 与 Editor(Play) 受支持；控制服务由人工或启动器拉起。");
            output.HumanAlways(string.Empty);
            output.HumanAlways("说明：内核 CLI 引用 RoboSim.Core（cli/Core 编译同一份 Core 源码，零引擎引用），");
            output.HumanAlways("      Δt = 1/240 s、同一 RobotModelLoader / 运动学 / 动力学 / CsvExporter、InvariantCulture。");
            output.HumanAlways("      碰撞查询未启用：结论可能与引擎存在差异（M12 §2），doctor 与 sim run 均会声明。");
            return CliExitCode.Success;
        }
    }
}
