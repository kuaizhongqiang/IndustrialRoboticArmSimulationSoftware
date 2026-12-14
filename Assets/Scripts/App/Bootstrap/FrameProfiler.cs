using System;
using System.Diagnostics;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;

namespace RoboSim.App.Bootstrap
{
    /// <summary>
    /// Timing monitor for the fixed step and the render frame (M09 §8, NFR-PERF-02). Keeps a
    /// bounded ring of recent samples, exposes P95, and raises <c>ERR-M9-003</c> when a sample
    /// exceeds the warning line, rate-limited so a sustained overload cannot flood the log.
    /// </summary>
    public sealed class FrameProfiler
    {
        /// <summary>Design budget for one fixed step (NFR-PERF-02), in milliseconds.</summary>
        public const double StepBudgetMs = 1.1d;

        /// <summary>Design budget for one render frame of four sub-steps (NFR-PERF-02), in milliseconds.</summary>
        public const double FrameBudgetMs = 4.3d;

        /// <summary>Warning line for one fixed step, in milliseconds.</summary>
        public const double StepWarnMs = 2d;

        /// <summary>Warning line for one render frame, in milliseconds.</summary>
        public const double FrameWarnMs = 8d;

        /// <summary>Minimum wall-clock gap between two overload warnings.</summary>
        public const double WarnCooldownSeconds = 5d;

        private const int WindowSize = 1024;

        private readonly double[] _steps = new double[WindowSize];
        private readonly double[] _frames = new double[WindowSize];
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

        /// <summary>P95 of the buffered fixed-step durations; zero before the first sample.</summary>
        public double StepP95Ms => Percentile95(_steps, Math.Min(_stepCount, WindowSize));

        /// <summary>P95 of the buffered render-frame durations; zero before the first sample.</summary>
        public double FrameP95Ms => Percentile95(_frames, Math.Min(_frameCount, WindowSize));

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
            if (milliseconds > StepWarnMs)
            {
                Warn("single step " + milliseconds.ToString("F3") + " ms exceeds " + StepWarnMs + " ms");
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
            if (milliseconds > FrameWarnMs)
            {
                Warn("frame " + milliseconds.ToString("F3") + " ms exceeds " + FrameWarnMs + " ms");
            }
        }

        private static void Record(double[] window, ref int count, ref int next, double milliseconds)
        {
            if (double.IsNaN(milliseconds) || milliseconds < 0d)
            {
                return;
            }

            window[next] = milliseconds;
            next = (next + 1) % WindowSize;
            count++;
        }

        private static double Percentile95(double[] window, int count)
        {
            if (count <= 0)
            {
                return 0d;
            }

            var copy = new double[count];
            Array.Copy(window, copy, count);
            Array.Sort(copy);
            int index = (int)Math.Ceiling(count * 0.95d) - 1;
            if (index < 0) index = 0;
            if (index >= count) index = count - 1;
            return copy[index];
        }

        private void Warn(string message)
        {
            if (_log == null)
            {
                return;
            }

            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            if (now - _lastWarnSeconds < WarnCooldownSeconds)
            {
                return;
            }

            _lastWarnSeconds = now;
            _log.Log(LogSeverity.Warning, ErrorCodes.M9Performance, message);
        }
    }
}
