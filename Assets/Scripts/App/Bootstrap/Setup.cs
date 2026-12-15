using System.Collections;
using RoboSim.App.Framework;
using RoboSim.App.Scenes;
using UnityEngine;

namespace RoboSim.App.Bootstrap
{
    /// <summary>Boot state exposed by the <see cref="Setup"/> component of 0_Setup.</summary>
    public enum SetupState
    {
        /// <summary>Nothing started yet.</summary>
        Idle,
        /// <summary>Managers are initialized in their explicit order.</summary>
        Booting,
        /// <summary>The persistent content scene is loading.</summary>
        LoadingContent,
        /// <summary>Content scene is active, boot state is ready and the boot scene is unloading.</summary>
        Ready,
        /// <summary>Boot failed before the content scene became usable.</summary>
        Failed,
    }

    /// <summary>
    /// The single boot chain of the runtime, hosted by <c>0_Setup.scene</c> (stage-R W4). It
    /// initializes the managers listed on the persistent <see cref="ManagerRoot"/> in explicit
    /// order, loads and activates the configured content scene (<c>1_MainContent</c>), publishes
    /// the ready state through <see cref="ManagerRoot.State"/> and unloads the boot scene. Any
    /// failure stops the chain in <see cref="SetupState.Failed"/> with a stable code and never
    /// continues with a half-initialized application.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Bootstrap/Setup")]
    public sealed class Setup : MonoBehaviour
    {
        /// <summary>Resources key of the BootConfig asset used when no config is serialized.</summary>
        public const string BootConfigResourceKey = "BootConfig";

        [SerializeField]
        private BootConfig _bootConfig;

        [SerializeField]
        private ManagerRoot _managerRoot;

        [SerializeField]
        private bool _autoBoot = true;

        /// <summary>Current boot state of this setup instance.</summary>
        public SetupState State { get; private set; } = SetupState.Idle;

        /// <summary>Stable failure code when <see cref="State"/> is <see cref="SetupState.Failed"/>.</summary>
        public string FailureCode { get; private set; } = string.Empty;

        /// <summary>Failure detail when <see cref="State"/> is <see cref="SetupState.Failed"/>.</summary>
        public string FailureMessage { get; private set; } = string.Empty;

        /// <summary>Serialized BootConfig used by this setup (null when missing).</summary>
        public BootConfig Config => _bootConfig;

        /// <summary>Persistent manager root this setup initializes (null when missing).</summary>
        public ManagerRoot ManagerRoot => _managerRoot;

        /// <summary>Read-only shared boot state (null before the manager root wakes).</summary>
        public AppState AppState => _managerRoot != null ? _managerRoot.State : null;

        private void Awake()
        {
            if (_bootConfig == null)
            {
                _bootConfig = Resources.Load<BootConfig>(BootConfigResourceKey);
            }
        }

        private void Start()
        {
            if (_autoBoot)
            {
                StartCoroutine(BootRoutine());
            }
        }

        /// <summary>
        /// Explicitly wires a boot setup (scene builder / tests). Auto boot is off so the caller
        /// starts <see cref="BootRoutine"/> itself.
        /// </summary>
        /// <param name="bootConfig">Entry configuration.</param>
        /// <param name="managerRoot">Manager root holding the ordered managers.</param>
        /// <param name="autoBoot">True to let Start() begin the chain (used by the 0_Setup scene).</param>
        public void Configure(BootConfig bootConfig, ManagerRoot managerRoot, bool autoBoot = false)
        {
            _bootConfig = bootConfig;
            _managerRoot = managerRoot;
            _autoBoot = autoBoot;
        }

        /// <summary>Starts the boot coroutine when called manually (no-op after the first start).</summary>
        public void BeginBoot()
        {
            if (State == SetupState.Idle)
            {
                StartCoroutine(BootRoutine());
            }
        }

        /// <summary>
        /// Runs the boot chain: explicit ordered manager initialization → additive load of the
        /// content scene → activation → ready state → unload of the boot scene. Safe to start
        /// only once; later calls are ignored.
        /// </summary>
        public IEnumerator BootRoutine()
        {
            if (State != SetupState.Idle)
            {
                yield break;
            }

            State = SetupState.Booting;
            double startSeconds = Time.realtimeSinceStartupAsDouble;

            if (_bootConfig == null)
            {
                Fail("ERR-R4-010", "BootConfig is missing.");
                yield break;
            }

            if (_managerRoot == null)
            {
                Fail("ERR-R4-011", "ManagerRoot is missing; 0_Setup must reference Resources/Manager.prefab.");
                yield break;
            }

            AppState appState = _managerRoot.State;
            if (appState == null)
            {
                Fail("ERR-R4-012", "ManagerRoot has not been awakened (no AppState).");
                yield break;
            }

            appState.MarkBooting();

            GlobalSceneMgr sceneManager = null;
            var managers = _managerRoot.Managers;
            for (int index = 0; index < managers.Count; index++)
            {
                GlobalManagerBase manager = managers[index];
                if (manager == null)
                {
                    Fail("ERR-R4-013", "Manager slot " + index + " is empty; the explicit manager list is incomplete.");
                    yield break;
                }

                // Run the routine on the (persistent) manager itself so it is not aborted if
                // the boot scene object running Setup is destroyed mid-way.
                yield return manager.StartCoroutine(manager.InitRoutine());
                if (!manager.IsInitialized)
                {
                    Fail("ERR-R4-014", "Manager failed to initialize: " + manager.GetType().Name);
                    yield break;
                }

                if (manager is GlobalSceneMgr scene)
                {
                    sceneManager = scene;
                }
            }

            if (sceneManager == null)
            {
                Fail("ERR-R4-015", "GlobalSceneMgr is not listed on the Manager root.");
                yield break;
            }

            State = SetupState.LoadingContent;
            appState.MarkLoadingContent();

            string contentScene = _bootConfig.ContentSceneKey;
            sceneManager.MarkPersistent(contentScene);
            SceneLoadOutcome outcome = default;
            bool completed = false;
            yield return sceneManager.StartCoroutine(sceneManager.LoadAdditiveRoutine(contentScene, result =>
            {
                outcome = result;
                completed = true;
            }));

            if (!completed || !outcome.IsSuccess)
            {
                Fail(
                    string.IsNullOrEmpty(outcome.ErrorCode) ? "ERR-R4-016" : outcome.ErrorCode,
                    string.IsNullOrEmpty(outcome.Message) ? "Content scene failed to load: " + contentScene : outcome.Message);
                yield break;
            }

            if (!sceneManager.SetActiveScene(contentScene))
            {
                Fail("ERR-R4-017", "Content scene could not be activated: " + contentScene);
                yield break;
            }

            double elapsedSeconds = Time.realtimeSinceStartupAsDouble - startSeconds;
            appState.MarkReady(elapsedSeconds);
            State = SetupState.Ready;

            string bootSceneName = gameObject.scene.name;
            if (!string.IsNullOrEmpty(bootSceneName) && sceneManager.IsSceneLoaded(bootSceneName))
            {
                bool unloaded = false;
                SceneLoadOutcome unloadOutcome = default;
                // The unload destroys this Setup object (it lives in the boot scene), so the
                // unload coroutine runs on the persistent scene manager; Setup only waits for it.
                yield return sceneManager.StartCoroutine(sceneManager.UnloadRoutine(bootSceneName, result =>
                {
                    unloadOutcome = result;
                    unloaded = true;
                }));

                if (!unloaded || !unloadOutcome.IsSuccess)
                {
                    Debug.LogWarning("[Setup] Boot scene could not be unloaded: " + unloadOutcome.Message);
                }
            }
        }

        private void Fail(string code, string message)
        {
            State = SetupState.Failed;
            FailureCode = code;
            FailureMessage = message;
            _managerRoot?.State?.MarkFailed(code, message);
            Debug.LogError("[Setup] " + code + ": " + message);
        }
    }
}
