namespace RoboSim.Core
{
    /// <summary>Simulation-wide constants. No magic numbers outside this class.</summary>
    public static class SimConstants
    {
        /// <summary>Fixed simulation steps per second; DeltaTime = 1 / this.</summary>
        public const int StepsPerSecond = 240;

        /// <summary>Fixed simulation step duration in seconds.</summary>
        public static readonly double DeltaTime = 1.0 / StepsPerSecond;

        /// <summary>Maximum sub-steps executed in one render frame.</summary>
        public const int MaxSubSteps = 8;

        /// <summary>Maximum real delta accepted in one render frame, in seconds.</summary>
        public const double MaxRealDelta = 0.1;

        /// <summary>Default gravity magnitude in m/s^2, along negative Z.</summary>
        public const double Gravity = 9.81;

        /// <summary>Single-step CPU budget in milliseconds (design target).</summary>
        public const double StepBudgetMs = 1.1;

        /// <summary>Single-frame CPU budget in milliseconds (design target).</summary>
        public const double FrameBudgetMs = 4.3;

        /// <summary>Single-step warning threshold in milliseconds.</summary>
        public const double StepWarningMs = 2.0;

        /// <summary>Single-frame warning threshold in milliseconds.</summary>
        public const double FrameWarningMs = 8.0;

        /// <summary>Default telemetry buffer capacity in samples.</summary>
        public const int DefaultMaxSamples = 200000;

        /// <summary>Maximum number of robots simultaneously alive (collision layer slots).</summary>
        public const int MaxConcurrentRobots = 4;
    }
}
