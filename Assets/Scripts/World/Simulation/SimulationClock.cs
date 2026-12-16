using System;
using RoboSim.Core;
using RoboSim.Core.Diagnostics;
using RoboSim.Core.Events;
using RoboSim.World.Simulation.Abstractions;

namespace RoboSim.World.Simulation
{
    /// <summary>Fixed-step deterministic simulation clock. Single source of simulation time.</summary>
    public sealed class SimulationClock : ISimulationClock
    {
        private readonly ILogSink _log;
        private readonly System.Collections.Generic.List<Action<double>> _listeners =
            new System.Collections.Generic.List<Action<double>>();
        private SimulationState _state = SimulationState.Stopped;
        private long _frameIndex;
        private double _accumulator;
        private double _timeScale = 1d;
        private Action<double> _stepCallback;

        /// <summary>Constructs a clock with an injected log sink.</summary>
        public SimulationClock(ILogSink log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <inheritdoc/>
        public SimulationState State => _state;
        /// <inheritdoc/>
        public long FrameIndex => _frameIndex;
        /// <inheritdoc/>
        public double SimulationTime => _frameIndex * SimConstants.DeltaTime;
        /// <inheritdoc/>
        public double DeltaTime => SimConstants.DeltaTime;
        /// <inheritdoc/>
        public double RenderAlpha => _accumulator / SimConstants.DeltaTime;
        /// <inheritdoc/>
        public double TimeScale => _timeScale;

        /// <inheritdoc/>
        public void SetStepCallback(Action<double> callback)
        {
            // P-19: never clear AddStepListener registrations here. The scheduler and the
            // telemetry sink are installed via AddStepListener; clearing them would silently
            // stop the simulation. Keep the legacy callback in a dedicated slot instead.
            _stepCallback = callback;
        }

        /// <inheritdoc/>
        public void AddStepListener(Action<double> listener)
        {
            if (listener == null)
            {
                throw new ArgumentNullException(nameof(listener));
            }

            _listeners.Add(listener);
        }

        /// <inheritdoc/>
        public bool RemoveStepListener(Action<double> listener) =>
            listener != null && _listeners.Remove(listener);

        /// <inheritdoc/>
        public void Start()
        {
            if (_state == SimulationState.Stopped || _state == SimulationState.Paused)
            {
                _state = SimulationState.Running;
            }
        }

        /// <inheritdoc/>
        public void Pause()
        {
            if (_state == SimulationState.Running || _state == SimulationState.Stepping)
            {
                _state = SimulationState.Paused;
                _accumulator = 0d;
            }
        }

        /// <inheritdoc/>
        public void Stop()
        {
            _state = SimulationState.Stopped;
            _frameIndex = 0;
            _accumulator = 0d;
        }

        /// <inheritdoc/>
        public void SetTimeScale(double scale)
        {
            if (scale <= 0d || scale > 1d)
            {
                throw new ArgumentOutOfRangeException(nameof(scale), "TimeScale must be in (0,1].");
            }
            _timeScale = scale;
        }

        /// <inheritdoc/>
        public void StepOnce()
        {
            if (_state == SimulationState.Running)
            {
                _state = SimulationState.Paused;
                _accumulator = 0d;
            }
            if (_state == SimulationState.Stopped || _state == SimulationState.Paused)
            {
                _state = SimulationState.Stepping;
                ExecuteOneStep();
                _state = SimulationState.Paused;
            }
        }

        /// <inheritdoc/>
        public void Tick(double realDeltaTime)
        {
            if (_state == SimulationState.Stepping)
            {
                ExecuteOneStep();
                _state = SimulationState.Paused;
                return;
            }
            if (_state != SimulationState.Running)
            {
                return;
            }

            double capped = Math.Min(realDeltaTime, SimConstants.MaxRealDelta);
            _accumulator += capped * _timeScale;

            int steps = (int)(_accumulator / SimConstants.DeltaTime);
            bool clamped = steps > SimConstants.MaxSubSteps;
            if (clamped)
            {
                steps = SimConstants.MaxSubSteps;
                _log.Log(LogSeverity.Warning, ErrorCodes.M9Performance,
                    "Sub-step budget exceeded; excess real time discarded.");
            }

            for (int i = 0; i < steps; i++)
            {
                ExecuteOneStep();
            }

            _accumulator -= steps * SimConstants.DeltaTime;
            if (clamped)
            {
                _accumulator = 0d;
            }
            if (_accumulator < 0d)
            {
                _accumulator = 0d;
            }
        }

        private void ExecuteOneStep()
        {
            _frameIndex++;
            InvokeSafe(_stepCallback);
            for (int index = 0; index < _listeners.Count; index++)
            {
                InvokeSafe(_listeners[index]);
            }
        }

        /// <summary>
        /// P-19: isolate listener exceptions so one faulty subscriber cannot abort the step,
        /// corrupt the accumulator or prevent later listeners (telemetry) from observing state.
        /// </summary>
        /// <param name="listener">Callback invoked with the fixed step duration.</param>
        private void InvokeSafe(Action<double> listener)
        {
            if (listener == null)
            {
                return;
            }

            try
            {
                listener(SimConstants.DeltaTime);
            }
            catch (System.Exception exception)
            {
                // Issue #165: keep the full exception (type + stack) so a failing listener can be
                // identified in the WebGL player, where the console only shows the log text.
                _log.Log(
                    LogSeverity.Error,
                    ErrorCodes.M9Performance,
                    "Step listener threw; step state preserved: " + exception);
            }
        }
    }
}
