using System;

namespace RoboSim.App.Framework
{
    /// <summary>
    /// Base class for non-MonoBehaviour application services with an explicit, idempotent
    /// initialization/disposal lifecycle (stage-R W4). Derived services are constructed and
    /// initialized by their owner (Setup / a manager); there is no lazy <c>Instance</c>.
    /// </summary>
    public abstract class SingletonBase : IDisposable
    {
        /// <summary>True once <see cref="Init"/> completed and before disposal.</summary>
        public bool IsInitialized { get; private set; }

        /// <summary>True once <see cref="Dispose"/> completed (further Init calls throw).</summary>
        public bool IsDisposed { get; private set; }

        /// <summary>Initializes the service. Repeated calls while initialized are no-ops.</summary>
        /// <exception cref="ObjectDisposedException">The service was already disposed.</exception>
        public void Init()
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(GetType().Name);
            }

            if (IsInitialized)
            {
                return;
            }

            OnInit();
            IsInitialized = true;
        }

        /// <summary>Disposes the service. Repeated calls are no-ops.</summary>
        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            if (IsInitialized)
            {
                OnDispose();
                IsInitialized = false;
            }

            IsDisposed = true;
            GC.SuppressFinalize(this);
        }

        /// <summary>Service-specific initialization.</summary>
        protected virtual void OnInit()
        {
        }

        /// <summary>Service-specific disposal; called at most once.</summary>
        protected virtual void OnDispose()
        {
        }
    }
}
