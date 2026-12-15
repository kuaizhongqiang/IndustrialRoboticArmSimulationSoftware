using System;
using System.Collections;
using RoboSim.App.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RoboSim.App.Scenes
{
    /// <summary>Outcome of one scene flow operation (additive load / unload / activation).</summary>
    public readonly struct SceneLoadOutcome
    {
        /// <summary>True when the operation completed successfully.</summary>
        public readonly bool IsSuccess;
        /// <summary>Stable failure code; empty on success.</summary>
        public readonly string ErrorCode;
        /// <summary>Human-readable detail; empty on success.</summary>
        public readonly string Message;
        /// <summary>Scene name the operation targeted.</summary>
        public readonly string SceneName;

        private SceneLoadOutcome(bool isSuccess, string errorCode, string message, string sceneName)
        {
            IsSuccess = isSuccess;
            ErrorCode = errorCode ?? string.Empty;
            Message = message ?? string.Empty;
            SceneName = sceneName ?? string.Empty;
        }

        /// <summary>Creates a success outcome.</summary>
        public static SceneLoadOutcome Ok(string sceneName) =>
            new SceneLoadOutcome(true, string.Empty, string.Empty, sceneName);

        /// <summary>Creates a failure outcome.</summary>
        public static SceneLoadOutcome Fail(string errorCode, string message, string sceneName) =>
            new SceneLoadOutcome(false, errorCode, message, sceneName);
    }

    /// <summary>
    /// Scene flow manager (stage-R W4; simplified from the Rehab GlobalSceneMgr): additive load,
    /// activation and unload of content scenes, with a single in-flight operation, a protected
    /// persistent scene and explicit success/failure outcomes. Progress events are plain
    /// instance callbacks/handlers subscribed by Setup only (no static events, AR-07).
    /// </summary>
    [UnityEngine.AddComponentMenu("RoboSim/Managers/Global Scene Manager")]
    public sealed class GlobalSceneMgr : GlobalManagerBase
    {
        private string _persistentSceneName = string.Empty;

        /// <summary>True while a scene operation is in flight.</summary>
        public bool IsBusy { get; private set; }

        /// <summary>Name of the scene activated by the last <see cref="SetActiveScene"/> call.</summary>
        public string ActiveSceneName { get; private set; } = string.Empty;

        /// <summary>Name of the protected persistent content scene; empty until marked.</summary>
        public string PersistentSceneName => _persistentSceneName;

        /// <summary>Number of successful additive loads since startup (diagnostics).</summary>
        public int CompletedLoads { get; private set; }

        /// <summary>Raised after each successful load with (scene name, progress 0..1).</summary>
        public event Action<string, float> LoadProgress;

        /// <summary>Raised after each successful additive load.</summary>
        public event Action<string> SceneLoaded;

        /// <summary>Raised after each completed unload.</summary>
        public event Action<string> SceneUnloaded;

        /// <inheritdoc/>
        protected override IEnumerator OnInitRoutine()
        {
            IsBusy = false;
            yield break;
        }

        /// <summary>Marks the persistent content scene, which unload requests must never target.</summary>
        /// <param name="sceneName">Scene name (not a path).</param>
        public void MarkPersistent(string sceneName)
        {
            _persistentSceneName = sceneName ?? string.Empty;
        }

        /// <summary>Returns true when the scene name is registered in the build settings.</summary>
        public bool CanLoadScene(string sceneName)
        {
            return !string.IsNullOrEmpty(sceneName) && UnityEngine.Application.CanStreamedLevelBeLoaded(sceneName);
        }

        /// <summary>Returns true when a scene with that name is currently loaded.</summary>
        public bool IsSceneLoaded(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName))
            {
                return false;
            }

            Scene scene = SceneManager.GetSceneByName(sceneName);
            return scene.IsValid() && scene.isLoaded;
        }

        /// <summary>Loads a scene additively. Yields until done; completes via <paramref name="onCompleted"/>.</summary>
        /// <param name="sceneName">Scene name registered in the build settings.</param>
        /// <param name="onCompleted">Receives the outcome (never left unset).</param>
        public IEnumerator LoadAdditiveRoutine(string sceneName, Action<SceneLoadOutcome> onCompleted)
        {
            if (IsBusy)
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-002", "A scene operation is already in flight.", sceneName));
                yield break;
            }

            if (string.IsNullOrEmpty(sceneName))
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-003", "Scene name is empty.", sceneName));
                yield break;
            }

            if (!CanLoadScene(sceneName))
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-001", "Scene is not in the build settings: " + sceneName, sceneName));
                yield break;
            }

            IsBusy = true;
            AsyncOperation operation = null;
            try
            {
                operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
            }
            catch (Exception exception)
            {
                IsBusy = false;
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-004", exception.Message, sceneName));
                yield break;
            }

            if (operation == null)
            {
                IsBusy = false;
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-004", "LoadSceneAsync returned null for " + sceneName, sceneName));
                yield break;
            }

            while (!operation.isDone)
            {
                LoadProgress?.Invoke(sceneName, operation.progress);
                yield return null;
            }

            LoadProgress?.Invoke(sceneName, 1f);
            Scene loaded = SceneManager.GetSceneByName(sceneName);
            if (!loaded.IsValid() || !loaded.isLoaded)
            {
                IsBusy = false;
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-005", "Scene failed to load: " + sceneName, sceneName));
                yield break;
            }

            CompletedLoads++;
            IsBusy = false;
            SceneLoaded?.Invoke(sceneName);
            onCompleted?.Invoke(SceneLoadOutcome.Ok(sceneName));
        }

        /// <summary>Unloads a loaded scene. Refuses the persistent scene.</summary>
        /// <param name="sceneName">Name of a loaded scene.</param>
        /// <param name="onCompleted">Receives the outcome.</param>
        public IEnumerator UnloadRoutine(string sceneName, Action<SceneLoadOutcome> onCompleted)
        {
            if (IsBusy)
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-002", "A scene operation is already in flight.", sceneName));
                yield break;
            }

            if (string.IsNullOrEmpty(sceneName))
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-003", "Scene name is empty.", sceneName));
                yield break;
            }

            if (string.Equals(sceneName, _persistentSceneName, StringComparison.Ordinal))
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-006", "The persistent scene cannot be unloaded: " + sceneName, sceneName));
                yield break;
            }

            Scene scene = SceneManager.GetSceneByName(sceneName);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-007", "Scene is not loaded: " + sceneName, sceneName));
                yield break;
            }

            IsBusy = true;
            AsyncOperation operation = SceneManager.UnloadSceneAsync(scene);
            if (operation == null)
            {
                IsBusy = false;
                onCompleted?.Invoke(SceneLoadOutcome.Fail("ERR-R4-008", "UnloadSceneAsync returned null for " + sceneName, sceneName));
                yield break;
            }

            while (!operation.isDone)
            {
                yield return null;
            }

            IsBusy = false;
            SceneUnloaded?.Invoke(sceneName);
            onCompleted?.Invoke(SceneLoadOutcome.Ok(sceneName));
        }

        /// <summary>Makes a loaded scene the active scene (where newly created objects live).</summary>
        /// <param name="sceneName">Name of a loaded scene.</param>
        /// <returns>True when the scene became active.</returns>
        public bool SetActiveScene(string sceneName)
        {
            Scene scene = SceneManager.GetSceneByName(sceneName);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return false;
            }

            if (!SceneManager.SetActiveScene(scene))
            {
                return false;
            }

            ActiveSceneName = scene.name;
            return true;
        }
    }
}
