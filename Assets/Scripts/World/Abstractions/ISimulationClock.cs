using System;

namespace RoboSim.World.Simulation.Abstractions
{
    /// <summary>Runtime state of the simulation.</summary>
    public enum SimulationState
    {
        /// <summary>Initial state; time is zero.</summary>
        Stopped,
        /// <summary>Advancing with fixed steps.</summary>
        Running,
        /// <summary>Paused; accumulator cleared.</summary>
        Paused,
        /// <summary>Executing exactly one fixed step.</summary>
        Stepping
    }

    /// <summary>Single authoritative simulation time source.</summary>
    public interface ISimulationClock
    {
        /// <summary>Current state.</summary>
        SimulationState State { get; }
        /// <summary>Monotonic fixed-step index.</summary>
        long FrameIndex { get; }
        /// <summary>Simulation time in seconds; FrameIndex * DeltaTime.</summary>
        double SimulationTime { get; }
        /// <summary>Fixed step duration in seconds.</summary>
        double DeltaTime { get; }
        /// <summary>Interpolation factor in [0,1) for rendering.</summary>
        double RenderAlpha { get; }
        /// <summary>Time scale in [MinTimeScale, MaxTimeScale] (0.25–8); never changes DeltaTime.</summary>
        double TimeScale { get; }
        /// <summary>Sub-steps actually executed in the most recent Tick (0 when not running; 1 for StepOnce).</summary>
        int LastSubSteps { get; }
        /// <summary>Number of frames whose requested sub-steps exceeded the scale-aware cap (dropped, never carried).</summary>
        long DroppedFrames { get; }
        /// <summary>Starts or resumes simulation.</summary>
        void Start();
        /// <summary>Pauses simulation and clears the accumulator.</summary>
        void Pause();
        /// <summary>Resets to Stopped, frame zero and clears dropped-frame counters.</summary>
        void Stop();
        /// <summary>Sets the interactive time scale within [SimConstants.MinTimeScale, SimConstants.MaxTimeScale].</summary>
        /// <param name="scale">Positive time scale; changes how many steps a frame runs, never DeltaTime.</param>
        void SetTimeScale(double scale);
        /// <summary>Executes exactly one fixed step.</summary>
        void StepOnce();
        /// <summary>Advances by real elapsed time.</summary>
        /// <param name="realDeltaTime">Real elapsed seconds since last frame.</param>
        void Tick(double realDeltaTime);
        /// <summary>Registers the callback invoked once per fixed step, replacing any existing callback.</summary>
        void SetStepCallback(Action<double> callback);
        /// <summary>
        /// Appends a step listener invoked once per fixed step, in registration order after the
        /// existing listeners. The scheduler registers motion/collision/dynamics first and the
        /// telemetry sink second, which is the AR-09 phase order.
        /// </summary>
        /// <param name="listener">Listener receiving the fixed step duration.</param>
        void AddStepListener(Action<double> listener);
        /// <summary>Removes a listener previously passed to <see cref="AddStepListener"/>.</summary>
        /// <param name="listener">Listener to remove.</param>
        /// <returns>True when the listener was registered.</returns>
        bool RemoveStepListener(Action<double> listener);
    }
}
