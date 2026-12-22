using System;
using System.Diagnostics;
using System.Globalization;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Timing monitor for the fixed step and the render frame (M09 §8, NFR-PERF-02). Keeps a
    /// bounded ring of recent samples, exposes P95/P99/Max, and raises <c>ERR-M9-003</c> when a
    /// sample exceeds the warning line, rate-limited so a sustained overload cannot flood the log.
    /// </summary>
    public sealed class FrameProfiler
    {
        /// <summary>Design budget for one fixed step (NFR-PERF-02), in milliseconds.</summary>
        public const double StepBudgetMs = SimConstants.StepBudgetMs;

        /// <summary>Design budget for one render frame of four sub-steps (NFR-PERF-02), in milliseconds.</summary>
        public const double FrameBudgetMs = SimConstants.FrameBudgetMs;

        /// <summary>Warning line for one fixed step, in milliseconds.</summary>
        public const double StepWarnMs = SimConstants.StepWarningMs;

        /// <summary>Warning line for one render frame, in milliseconds.</summary>
        public const double FrameWarnMs = SimConstants.FrameWarningMs;

        /// <summary>Minimum wall-clock gap between two overload warnings.</summary>
        public const double WarnCooldownSeconds = 5d;

        private const int WindowSize = 1024;

        private readonly double[] _steps = new double[WindowSize];
        private readonly double[] _frames = new double[WindowSize];
        // Reused scratch buffers for percentile sorting (P-16 / #111): steady-state reads allocate none.
        private readonly double[] _stepScratch = new double[WindowSize];
        private readonly double[] _frameScratch = new double[WindowSize];
        private readonly ILogSink _log;
        private int _stepCount;
        private int _stepNext;
        private int _frameCount;
        private int _frameNext;
        private double _lastWarnSeconds = double.NegativeInfinity;

        /// <summary>Creates a profiler with an optional log sink (no sink means no warnings).</summary>
        public FrameProfiler(ILogSink log = null)
        {
            _log = log;
        }

        /// <summary>Most recent fixed-step duration in milliseconds.</summary>
        public double LastStepMs { get; private set; }

        /// <summary>Most recent render-frame duration in milliseconds.</summary>
        public double LastFrameMs { get; private set; }

        /// <summary>Number of buffered fixed-step samples (capped at the 1024-entry window).</summary>
        public int StepSampleCount => Math.Min(_stepCount, WindowSize);

        /// <summary>Number of buffered render-frame samples (capped at the 1024-entry window).</summary>
        public int FrameSampleCount => Math.Min(_frameCount, WindowSize);

        /// <summary>Mean of the buffered fixed-step durations; zero before the first sample.</summary>
        public double StepMeanMs => Mean(_steps, StepSampleCount);

        /// <summary>Mean of the buffered render-frame durations; zero before the first sample.</summary>
        public double FrameMeanMs => Mean(_frames, FrameSampleCount);

        /// <summary>P95 of the buffered fixed-step durations; zero before the first sample.</summary>
        public double StepP95Ms => Percentile(_steps, _stepScratch, StepSampleCount, 0.95d);

        /// <summary>P99 of the buffered fixed-step durations; zero before the first sample.</summary>
        public double StepP99Ms => Percentile(_steps, _stepScratch, StepSampleCount, 0.99d);

        /// <summary>Maximum of the buffered fixed-step durations; zero before the first sample.</summary>
        public double StepMaxMs => Maximum(_steps, StepSampleCount);

        /// <summary>P95 of the buffered render-frame durations; zero before the first sample.</summary>
        public double FrameP95Ms => Percentile(_frames, _frameScratch, FrameSampleCount, 0.95d);

        /// <summary>P99 of the buffered render-frame durations; zero before the first sample.</summary>
        public double FrameP99Ms => Percentile(_frames, _frameScratch, FrameSampleCount, 0.99d);

        /// <summary>Maximum of the buffered render-frame durations; zero before the first sample.</summary>
        public double FrameMaxMs => Maximum(_frames, FrameSampleCount);

        /// <summary>Records one fixed-step duration; warns above <see cref="StepWarnMs"/>.</summary>
        /// <param name="milliseconds">Measured duration in milliseconds.</param>
        public void RecordStep(double milliseconds)
        {
            if (double.IsNaN(milliseconds) || milliseconds < 0d)
            {
                return;
            }

            Record(_steps, ref _stepCount, ref _stepNext, milliseconds);
            LastStepMs = milliseconds;
            if (milliseconds > StepWarnMs && TryBeginWarning())
            {
                _log.Log(
                    LogSeverity.Warning,
                    ErrorCodes.M9Performance,
                    "single step " + milliseconds.ToString("F3", CultureInfo.InvariantCulture)
                    + " ms exceeds " + StepWarnMs.ToString(CultureInfo.InvariantCulture) + " ms");
            }
        }

        /// <summary>Records one render-frame duration; warns above <see cref="FrameWarnMs"/>.</summary>
        /// <param name="milliseconds">Measured duration in milliseconds.</param>
        public void RecordFrame(double milliseconds)
        {
            if (double.IsNaN(milliseconds) || milliseconds < 0d)
            {
                return;
            }

            Record(_frames, ref _frameCount, ref _frameNext, milliseconds);
            LastFrameMs = milliseconds;
            if (milliseconds > FrameWarnMs && TryBeginWarning())
            {
                _log.Log(
                    LogSeverity.Warning,
                    ErrorCodes.M9Performance,
                    "frame " + milliseconds.ToString("F3", CultureInfo.InvariantCulture)
                    + " ms exceeds " + FrameWarnMs.ToString(CultureInfo.InvariantCulture) + " ms");
            }
        }

        private static void Record(double[] window, ref int count, ref int next, double milliseconds)
        {
            window[next] = milliseconds;
            next = (next + 1) % WindowSize;
            count++;
        }

        private static double Percentile(double[] window, double[] scratch, int count, double percentile)
        {
            if (count <= 0)
            {
                return 0d;
            }

            // Copy only the valid prefix into the reused buffer before sorting; no allocation.
            Array.Copy(window, scratch, count);
            Array.Sort(scratch, 0, count);
            int index = (int)Math.Ceiling(count * percentile) - 1;
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;
            return scratch[index];
        }

        private static double Maximum(double[] window, int count)
        {
            if (count <= 0)
            {
                return 0d;
            }

            double maximum = 0d;
            for (int index = 0; index < count; index++)
            {
                if (window[index] > maximum)
                {
                    maximum = window[index];
                }
            }
            return maximum;
        }

        private static double Mean(double[] window, int count)
        {
            if (count <= 0)
            {
                return 0d;
            }

            double sum = 0d;
            for (int index = 0; index < count; index++)
            {
                sum += window[index];
            }
            return sum / count;
        }

        /// <summary>
        /// Checks the cooldown before the caller formats the warning string, so a sustained
        /// overload never allocates a message per slow step (P-16).
        /// </summary>
        private bool TryBeginWarning()
        {
            if (_log == null)
            {
                return false;
            }

            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            if (now - _lastWarnSeconds < WarnCooldownSeconds)
            {
                return false;
            }

            _lastWarnSeconds = now;
            return true;
        }
    }
}
