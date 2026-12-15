using System.Collections.Generic;
using UnityEngine;

namespace RoboSim.App.Framework
{
    /// <summary>
    /// The persistent "Manager" root hosted by <c>Assets/Resources/Manager.prefab</c> and placed
    /// in <c>0_Setup.scene</c>. It carries the explicit ordered list of global managers and the
    /// read-only <see cref="AppState"/>; it never creates managers lazily and never discovers
    /// them via reflection.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Framework/Manager Root")]
    public sealed class ManagerRoot : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Global managers in explicit initialization order (Set by Manager.prefab).")]
        private GlobalManagerBase[] _managers = new GlobalManagerBase[0];

        [SerializeField]
        [Tooltip("Keeps the Manager root (and its managers) alive across scene unloads.")]
        private bool _persistAcrossScenes = true;

        /// <summary>Boot state shared across scenes; created in Awake.</summary>
        public AppState State { get; private set; }

        /// <summary>Global managers in explicit initialization order.</summary>
        public IReadOnlyList<GlobalManagerBase> Managers => _managers;

        /// <summary>True when the root was moved to DontDestroyOnLoad.</summary>
        public bool IsPersistent { get; private set; }

        private void Awake()
        {
            State = new AppState();
            if (_persistAcrossScenes && !IsPersistent)
            {
                DontDestroyOnLoad(gameObject);
                IsPersistent = true;
            }
        }

        /// <summary>Replaces the ordered manager list (called by the prefab builder / tests).</summary>
        /// <param name="managers">Managers in initialization order.</param>
        public void Configure(GlobalManagerBase[] managers)
        {
            _managers = managers ?? new GlobalManagerBase[0];
        }

        /// <summary>Disables persistence (tests that create a transient root).</summary>
        public void ConfigurePersistence(bool persist)
        {
            _persistAcrossScenes = persist;
        }

        private void OnDestroy()
        {
            if (_managers != null)
            {
                for (int index = _managers.Length - 1; index >= 0; index--)
                {
                    _managers[index]?.Shutdown();
                }
            }

            State?.Dispose();
        }
    }
}
