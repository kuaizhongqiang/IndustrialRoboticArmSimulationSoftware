namespace RoboSim.Cli.Infrastructure
{
    /// <summary>
    /// Process exit codes, fixed by M12 §5. Do not add codes: scripts and CI depend on these five.
    /// </summary>
    public static class CliExitCode
    {
        /// <summary>Success.</summary>
        public const int Success = 0;

        /// <summary>Unclassified error, including unhandled exceptions and not-implemented commands.</summary>
        public const int Unclassified = 1;

        /// <summary>Argument error: missing argument, unknown subcommand, illegal value.</summary>
        public const int Argument = 2;

        /// <summary>Validation failed: model or program is not legal, or an assertion did not hold.</summary>
        public const int Validation = 3;

        /// <summary>Unreachable: the control service is not started, or the engine is not running.</summary>
        public const int Unreachable = 4;
    }
}
