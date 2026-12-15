using System;
using System.Collections;
using System.Collections.Generic;
using RoboSim.App.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace RoboSim.App.Managers.Assets
{
    /// <summary>Outcome of one asset load through <see cref="IAssetService"/> (W6).</summary>
    /// <typeparam name="T">Unity asset type.</typeparam>
    public readonly struct AssetLoadResult<T> where T : UnityEngine.Object
    {
        /// <summary>True when the asset is available.</summary>
        public readonly bool IsSuccess;

        /// <summary>Loaded asset; null on failure.</summary>
        public readonly T Asset;

        /// <summary>Asset key as requested.</summary>
        public readonly string Key;

        /// <summary>Stable error code; empty on success.</summary>
        public readonly string ErrorCode;

        /// <summary>Developer-facing detail; empty on success.</summary>
        public readonly string Message;

        private AssetLoadResult(bool isSuccess, T asset, string key, string errorCode, string message)
        {
            IsSuccess = isSuccess;
            Asset = asset;
            Key = key ?? string.Empty;
            ErrorCode = errorCode ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>Creates a successful result.</summary>
        /// <param name="asset">Loaded asset.</param>
        /// <param name="key">Requested key.</param>
        /// <returns>Success result.</returns>
        public static AssetLoadResult<T> Ok(T asset, string key) => new AssetLoadResult<T>(true, asset, key, string.Empty, string.Empty);

        /// <summary>Creates a failed result.</summary>
        /// <param name="key">Requested key.</param>
        /// <param name="errorCode">Stable error code.</param>
        /// <param name="message">Developer-facing detail.</param>
        /// <returns>Failure result.</returns>
        public static AssetLoadResult<T> Fail(string key, string errorCode, string message) =>
            new AssetLoadResult<T>(false, null, key, errorCode, message);
    }

    /// <summary>Thin asset key service used by controllers (implemented by <see cref="GlobalAssetsMgr"/>).</summary>
    public interface IAssetService
    {
        /// <summary>Loads an asset by Addressables key; concurrent calls for the same key share one operation.</summary>
        /// <typeparam name="T">Asset type.</typeparam>
        /// <param name="key">Addressables key (e.g. <c>robots/irb1200</c>).</param>
        /// <param name="onCompleted">Receives the outcome.</param>
        /// <param name="onProgress">Optional progress callback in 0..1.</param>
        /// <returns>Coroutine waiting for the operation.</returns>
        IEnumerator LoadAsset<T>(string key, Action<AssetLoadResult<T>> onCompleted, Action<float> onProgress = null)
            where T : UnityEngine.Object;

        /// <summary>Instantiates an Addressables prefab and registers its instance handle.</summary>
        /// <param name="key">Addressables key.</param>
        /// <param name="parent">Optional parent transform.</param>
        /// <param name="instantiateInWorldSpace">True to keep world position when parenting.</param>
        /// <param name="onCompleted">Receives the instantiated root.</param>
        /// <param name="onProgress">Optional progress callback in 0..1.</param>
        /// <returns>Coroutine waiting for the operation.</returns>
        IEnumerator Instantiate(string key, Transform parent, bool instantiateInWorldSpace,
            Action<AssetLoadResult<GameObject>> onCompleted, Action<float> onProgress = null);

        /// <summary>Returns an already loaded asset without changing ownership.</summary>
        /// <typeparam name="T">Asset type.</typeparam>
        /// <param name="key">Addressables key.</param>
        /// <param name="asset">Loaded asset on success.</param>
        /// <returns>True when the key is loaded as <typeparamref name="T"/>.</returns>
        bool TryGetLoaded<T>(string key, out T asset) where T : UnityEngine.Object;

        /// <summary>Releases one loaded asset handle (idempotent).</summary>
        /// <param name="key">Addressables key.</param>
        /// <returns>True when a handle was released.</returns>
        bool Release(string key);

        /// <summary>Releases one instantiated Addressables instance.</summary>
        /// <param name="key">Addressables key the instance was created from.</param>
        /// <param name="instance">Instance root created by <see cref="Instantiate"/>.</param>
        /// <returns>True when the instance was released.</returns>
        bool ReleaseInstance(string key, GameObject instance);
    }

    /// <summary>Lower-level operation surface abstracting Addressables for the facade and tests.</summary>
    public interface IAssetOperation
    {
        /// <summary>True when the backend operation finished (successfully or not).</summary>
        bool IsDone { get; }

        /// <summary>Progress in 0..1.</summary>
        float PercentComplete { get; }

        /// <summary>True when the operation succeeded.</summary>
        bool Succeeded { get; }

        /// <summary>Result object (asset or instantiated GameObject); null on failure.</summary>
        UnityEngine.Object Result { get; }

        /// <summary>Failure detail when the operation failed.</summary>
        string Error { get; }
    }

    /// <summary>Backend abstracting the Addressables API so the facade logic is testable in isolation.</summary>
    public interface IAssetBackend
    {
        /// <summary>Starts loading an asset by key.</summary>
        /// <typeparam name="T">Asset type.</typeparam>
        /// <param name="key">Addressables key.</param>
        /// <returns>Operation handle.</returns>
        IAssetOperation LoadAsset<T>(string key) where T : UnityEngine.Object;

        /// <summary>Starts instantiating a prefab by key.</summary>
        /// <param name="key">Addressables key.</param>
        /// <param name="parent">Optional parent.</param>
        /// <param name="instantiateInWorldSpace">True to keep world position.</param>
        /// <returns>Operation handle.</returns>
        IAssetOperation Instantiate(string key, Transform parent, bool instantiateInWorldSpace);

        /// <summary>Releases an asset load operation.</summary>
        /// <param name="operation">Operation returned by this backend.</param>
        void ReleaseLoad(IAssetOperation operation);

        /// <summary>Releases an instantiated object.</summary>
        /// <param name="instance">Instance root.</param>
        /// <returns>True when released.</returns>
        bool ReleaseInstance(GameObject instance);
    }

    /// <summary>
    /// W6 global asset manager: the single Addressables entry for the runtime (local deployment,
    /// no remote catalog). It is a thin facade: loads by address, registers handles per key,
    /// merges duplicate in-flight loads, reports progress, releases handles / instances and
    /// returns explicit failures. It deliberately does not copy the 1000-line reference manager.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Managers/Global Assets Manager")]
    public sealed class GlobalAssetsMgr : GlobalManagerBase, IAssetService
    {
        /// <summary>Error code for an empty key.</summary>
        public const string InvalidKeyCode = "ERR-R6-101";

        /// <summary>Error code for a failed Addressables load.</summary>
        public const string LoadFailedCode = "ERR-R6-102";

        /// <summary>Error code for a key already loaded as another type.</summary>
        public const string TypeMismatchCode = "ERR-R6-103";

        private sealed class LoadEntry
        {
            public string Key;
            public Type AssetType;
            public IAssetOperation Operation;
            public bool Done;
            public bool Succeeded;
            public UnityEngine.Object Asset;
            public string ErrorCode;
            public string Message;
        }

        private readonly Dictionary<string, LoadEntry> _loads = new Dictionary<string, LoadEntry>(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _instances = new Dictionary<int, string>();
        private IAssetBackend _backend;

        /// <summary>Number of registered (loaded or in-flight) asset handles.</summary>
        public int HandleCount => _loads.Count;

        /// <summary>Number of registered instantiated objects.</summary>
        public int InstanceCount => _instances.Count;

        /// <summary>Installs a custom backend (tests); null restores the Addressables backend.</summary>
        /// <param name="backend">Backend implementation or null.</param>
        public void ConfigureBackend(IAssetBackend backend)
        {
            _backend = backend;
        }

        /// <inheritdoc/>
        public bool TryGetLoaded<T>(string key, out T asset) where T : UnityEngine.Object
        {
            asset = null;
            if (string.IsNullOrEmpty(key) || !_loads.TryGetValue(key, out LoadEntry entry) || !entry.Done || !entry.Succeeded)
            {
                return false;
            }

            asset = entry.Asset as T;
            return asset != null;
        }

        /// <inheritdoc/>
        public IEnumerator LoadAsset<T>(string key, Action<AssetLoadResult<T>> onCompleted, Action<float> onProgress = null)
            where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(key))
            {
                onCompleted?.Invoke(AssetLoadResult<T>.Fail(key, InvalidKeyCode, "Asset key is empty."));
                yield break;
            }

            if (_loads.TryGetValue(key, out LoadEntry existing))
            {
                if (existing.AssetType != typeof(T))
                {
                    onCompleted?.Invoke(AssetLoadResult<T>.Fail(key, TypeMismatchCode,
                        "Asset '" + key + "' is already requested as " + existing.AssetType.Name + "."));
                    yield break;
                }

                while (!existing.Done)
                {
                    onProgress?.Invoke(ProgressOf(existing));
                    yield return null;
                }

                onCompleted?.Invoke(ToResult<T>(existing));
                yield break;
            }

            IAssetBackend backend = EnsureBackend();
            IAssetOperation operation;
            try
            {
                operation = backend.LoadAsset<T>(key);
            }
            catch (Exception exception)
            {
                onCompleted?.Invoke(AssetLoadResult<T>.Fail(key, LoadFailedCode, "Addressables load threw: " + exception.Message));
                yield break;
            }

            var entry = new LoadEntry { Key = key, AssetType = typeof(T), Operation = operation };
            _loads[key] = entry;
            yield return WaitForOperation(entry, onProgress);
            onCompleted?.Invoke(ToResult<T>(entry));
        }

        /// <inheritdoc/>
        public IEnumerator Instantiate(string key, Transform parent, bool instantiateInWorldSpace,
            Action<AssetLoadResult<GameObject>> onCompleted, Action<float> onProgress = null)
        {
            if (string.IsNullOrEmpty(key))
            {
                onCompleted?.Invoke(AssetLoadResult<GameObject>.Fail(key, InvalidKeyCode, "Asset key is empty."));
                yield break;
            }

            IAssetBackend backend = EnsureBackend();
            IAssetOperation operation;
            try
            {
                operation = backend.Instantiate(key, parent, instantiateInWorldSpace);
            }
            catch (Exception exception)
            {
                onCompleted?.Invoke(AssetLoadResult<GameObject>.Fail(key, LoadFailedCode, "Addressables instantiate threw: " + exception.Message));
                yield break;
            }

            var entry = new LoadEntry { Key = key, AssetType = typeof(GameObject), Operation = operation };
            yield return WaitForOperation(entry, onProgress);
            if (entry.Succeeded)
            {
                var instance = entry.Asset as GameObject;
                if (instance != null)
                {
                    _instances[instance.GetInstanceID()] = key;
                }
            }

            onCompleted?.Invoke(ToResult<GameObject>(entry));
        }

        private IEnumerator WaitForOperation(LoadEntry entry, Action<float> onProgress)
        {
            IAssetOperation operation = entry.Operation;
            if (operation == null)
            {
                entry.Done = true;
                entry.ErrorCode = LoadFailedCode;
                entry.Message = "Asset backend returned no operation for '" + entry.Key + "'.";
                yield break;
            }

            while (!operation.IsDone)
            {
                onProgress?.Invoke(operation.PercentComplete);
                yield return null;
            }

            onProgress?.Invoke(1f);
            entry.Done = true;
            if (operation.Succeeded && operation.Result != null && entry.AssetType.IsInstanceOfType(operation.Result))
            {
                entry.Succeeded = true;
                entry.Asset = operation.Result;
            }
            else
            {
                entry.ErrorCode = LoadFailedCode;
                entry.Message = operation.Succeeded
                    ? "Addressables key '" + entry.Key + "' returned no " + entry.AssetType.Name + ": " + (operation.Error ?? string.Empty)
                    : "Addressables load failed for '" + entry.Key + "': " + (operation.Error ?? string.Empty);
            }
        }

        private static float ProgressOf(LoadEntry entry)
        {
            IAssetOperation operation = entry.Operation;
            return operation != null && !entry.Done ? operation.PercentComplete : 1f;
        }

        private static AssetLoadResult<T> ToResult<T>(LoadEntry entry) where T : UnityEngine.Object
        {
            if (entry.Succeeded && entry.Asset is T asset)
            {
                return AssetLoadResult<T>.Ok(asset, entry.Key);
            }

            return AssetLoadResult<T>.Fail(entry.Key, string.IsNullOrEmpty(entry.ErrorCode) ? LoadFailedCode : entry.ErrorCode, entry.Message);
        }

        /// <summary>Releases the load handle of a key. The next load starts a fresh operation.</summary>
        /// <param name="key">Addressables key.</param>
        /// <returns>True when a handle existed and was released.</returns>
        public bool Release(string key)
        {
            if (string.IsNullOrEmpty(key) || !_loads.TryGetValue(key, out LoadEntry entry))
            {
                return false;
            }

            _loads.Remove(key);
            if (entry.Operation != null)
            {
                EnsureBackend().ReleaseLoad(entry.Operation);
            }

            return true;
        }

        /// <summary>Releases one Addressables-instantiated object created by <see cref="Instantiate"/>.</summary>
        /// <param name="key">Addressables key the instance was created from.</param>
        /// <param name="instance">Instance root.</param>
        /// <returns>True when released.</returns>
        public bool ReleaseInstance(string key, GameObject instance)
        {
            if (string.IsNullOrEmpty(key) || instance == null)
            {
                return false;
            }

            int instanceId = instance.GetInstanceID();
            if (!_instances.TryGetValue(instanceId, out string registeredKey) ||
                !string.Equals(registeredKey, key, StringComparison.Ordinal))
            {
                return false;
            }

            _instances.Remove(instanceId);
            return EnsureBackend().ReleaseInstance(instance);
        }

        private IAssetBackend EnsureBackend()
        {
            if (_backend == null)
            {
                _backend = new AddressablesAssetBackend();
            }

            return _backend;
        }

        /// <inheritdoc/>
        protected override IEnumerator OnInitRoutine()
        {
            if (_backend == null)
            {
                // Keep the handle alive (autoReleaseHandle = false) so its status can be read
                // after the coroutine resumes; releasing it here is unnecessary for one-time init.
                AsyncOperationHandle<UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator> handle =
                    Addressables.InitializeAsync(false);
                yield return handle;
                if (handle.Status != AsyncOperationStatus.Succeeded)
                {
                    Debug.LogError("[GlobalAssetsMgr] " + LoadFailedCode + ": Addressables initialization failed: " +
                                   (handle.OperationException != null ? handle.OperationException.Message : "unknown"));
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnShutdown()
        {
            var keys = new List<string>(_loads.Keys);
            for (int index = 0; index < keys.Count; index++)
            {
                Release(keys[index]);
            }

            _instances.Clear();
        }

        private sealed class AddressablesLoadOperation<T> : IAssetOperation, IAddressablesHandleProvider where T : UnityEngine.Object
        {
            private readonly AsyncOperationHandle<T> _handle;

            public AddressablesLoadOperation(AsyncOperationHandle<T> handle)
            {
                _handle = handle;
            }

            /// <summary>Underlying non-generic handle for release.</summary>
            public AsyncOperationHandle Handle => _handle;

            public bool IsDone => _handle.IsDone;

            public float PercentComplete => _handle.IsDone ? 1f : _handle.PercentComplete;

            public bool Succeeded => _handle.Status == AsyncOperationStatus.Succeeded;

            public UnityEngine.Object Result => _handle.Status == AsyncOperationStatus.Succeeded ? _handle.Result : null;

            public string Error => _handle.OperationException != null ? _handle.OperationException.Message : string.Empty;
        }

        private sealed class AddressablesAssetBackend : IAssetBackend
        {
            public IAssetOperation LoadAsset<T>(string key) where T : UnityEngine.Object =>
                new AddressablesLoadOperation<T>(Addressables.LoadAssetAsync<T>(key));

            public IAssetOperation Instantiate(string key, Transform parent, bool instantiateInWorldSpace) =>
                new AddressablesLoadOperation<GameObject>(Addressables.InstantiateAsync(key, parent, instantiateInWorldSpace));

            public void ReleaseLoad(IAssetOperation operation)
            {
                if (operation is IAddressablesHandleProvider provider)
                {
                    Addressables.Release(provider.Handle);
                }
            }

            public bool ReleaseInstance(GameObject instance) => Addressables.ReleaseInstance(instance);
        }

        private interface IAddressablesHandleProvider
        {
            AsyncOperationHandle Handle { get; }
        }
    }
}
