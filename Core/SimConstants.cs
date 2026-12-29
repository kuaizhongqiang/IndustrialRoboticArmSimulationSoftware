using System;

namespace RoboSim.Core
{
    /// <summary>Simulation-wide constants. No magic numbers outside this class.</summary>
    public static class SimConstants
    {
        /// <summary>Fixed simulation steps per second; DeltaTime = 1 / this.</summary>
        public const int StepsPerSecond = 240;

        /// <summary>Fixed simulation step duration in seconds.</summary>
        public static readonly double DeltaTime = 1.0 / StepsPerSecond;

        /// <summary>Maximum sub-steps executed in one render frame at 1x time scale.</summary>
        public const int MaxSubSteps = 8;

        /// <summary>Minimum interactive time scale (slow motion).</summary>
        public const double MinTimeScale = 0.25;

        /// <summary>Maximum interactive time scale (fast-forward 8x).</summary>
        public const double MaxTimeScale = 8.0;

        /// <summary>Maximum real delta accepted in one render frame, in seconds.</summary>
        public const double MaxRealDelta = 0.1;

        /// <summary>
        /// Deterministic frame budget: maximum sub-steps allowed in one render frame at
        /// <paramref name="timeScale"/>. Scales linearly with the rate (8 at 1x, 64 at 8x) so
        /// fast-forward keeps the same delta-t and step sequence while arriving sooner; the
        /// budget is count-based (never wall-clock) so results stay deterministic.
        /// </summary>
        /// <param name="timeScale">Current clock time scale; values below 1 reduce the budget.</param>
        /// <returns>Maximum sub-steps for one frame, at least 1.</returns>
        public static int MaxSubStepsAtScale(double timeScale)
        {
            if (!(timeScale > 0d) || double.IsNaN(timeScale) || double.IsInfinity(timeScale))
            {
                return MaxSubSteps;
            }
            int scaled = (int)Math.Ceiling(MaxSubSteps * timeScale);
            return scaled < 1 ? 1 : scaled;
        }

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
