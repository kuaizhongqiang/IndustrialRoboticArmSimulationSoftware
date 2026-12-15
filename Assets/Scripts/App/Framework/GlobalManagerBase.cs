using System.Collections;

namespace RoboSim.App.Framework
{
    /// <summary>
    /// Base class for global managers hosted on the persistent Manager prefab (stage-R W4).
    /// Managers are created as components of <c>Resources/Manager.prefab</c> (never lazily via a
    /// static <c>Instance</c>) and initialized by <see cref="Setup"/> in the explicit order
    /// stored on <see cref="ManagerRoot"/>.
    /// </summary>
    public abstract class GlobalManagerBase : UnityEngine.MonoBehaviour
    {
        /// <summary>True once <see cref="InitRoutine"/> finished successfully.</summary>
        public bool IsInitialized { get; private set; }

        /// <summary>True once <see cref="Shutdown"/> ran.</summary>
        public bool IsDisposed { get; private set; }

        /// <summary>
        /// Runs the manager's initialization coroutine once. Subsequent calls are no-ops.
        /// The manager only performs Unity loading work in coroutines; it never advances the
        /// simulation clock (AR-01/AR-02).
        /// </summary>
        public IEnumerator InitRoutine()
        {
            if (IsInitialized || IsDisposed)
            {
                yield break;
            }

            yield return OnInitRoutine();
            IsInitialized = true;
        }

        /// <summary>Releases the manager; idempotent. Called by <see cref="ManagerRoot"/> on destroy.</summary>
        public void Shutdown()
        {
            if (IsDisposed)
            {
                return;
            }

            if (IsInitialized)
            {
                OnShutdown();
                IsInitialized = false;
            }

            IsDisposed = true;
        }

        /// <summary>Manager-specific initialization; runs inside <see cref="InitRoutine"/>.</summary>
        protected abstract IEnumerator OnInitRoutine();

        /// <summary>Manager-specific cleanup; called at most once.</summary>
        protected virtual void OnShutdown()
        {
        }
    }
}
