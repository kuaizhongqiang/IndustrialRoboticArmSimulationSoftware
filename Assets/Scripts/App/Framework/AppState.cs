using System;

namespace RoboSim.App.Framework
{
    /// <summary>Application boot phases owned by <see cref="Setup"/> and readable by everyone.</summary>
    public enum AppPhase
    {
        /// <summary>No boot started yet.</summary>
        Created,
        /// <summary>Managers are being initialized in the explicit order.</summary>
        Booting,
        /// <summary>Managers are ready; the persistent content scene is being loaded.</summary>
        LoadingContent,
        /// <summary>Content scene is active and the boot scene was unloaded.</summary>
        Ready,
        /// <summary>Boot failed; <see cref="AppState.FailureCode"/> and <see cref="AppState.FailureMessage"/> explain why.</summary>
        Failed,
        /// <summary>The manager root was destroyed.</summary>
        Disposed,
    }

    /// <summary>
    /// Read-only boot state shared through the persistent Manager root (the "App" read-only
    /// global entry of DOC-REV-005 §3). Only <see cref="Setup"/> writes it; no static state.
    /// </summary>
    public sealed class AppState : IDisposable
    {
        /// <summary>Current boot phase.</summary>
        public AppPhase Phase { get; private set; } = AppPhase.Created;

        /// <summary>True when boot completed and the content scene is active.</summary>
        public bool IsReady => Phase == AppPhase.Ready;

        /// <summary>Stable failure code when <see cref="Phase"/> is <see cref="AppPhase.Failed"/>; empty otherwise.</summary>
        public string FailureCode { get; private set; } = string.Empty;

        /// <summary>Human-readable failure description; empty unless failed.</summary>
        public string FailureMessage { get; private set; } = string.Empty;

        /// <summary>Wall-clock seconds spent in the boot chain when it became ready (ms-free, real time).</summary>
        public double BootSeconds { get; private set; }

        /// <summary>Marks the explicit manager initialization phase.</summary>
        public void MarkBooting()
        {
            Phase = AppPhase.Booting;
        }

        /// <summary>Marks the content scene loading phase.</summary>
        public void MarkLoadingContent()
        {
            Phase = AppPhase.LoadingContent;
        }

        /// <summary>Marks boot as ready.</summary>
        /// <param name="bootSeconds">Wall-clock boot duration in seconds.</param>
        public void MarkReady(double bootSeconds)
        {
            BootSeconds = bootSeconds;
            FailureCode = string.Empty;
            FailureMessage = string.Empty;
            Phase = AppPhase.Ready;
        }

        /// <summary>Marks boot as failed with a stable code and a message.</summary>
        public void MarkFailed(string code, string message)
        {
            FailureCode = code ?? string.Empty;
            FailureMessage = message ?? string.Empty;
            Phase = AppPhase.Failed;
        }

        /// <summary>Marks the runtime disposed; idempotent.</summary>
        public void Dispose()
        {
            if (Phase == AppPhase.Disposed)
            {
                return;
            }

            Phase = AppPhase.Disposed;
        }
    }
}
