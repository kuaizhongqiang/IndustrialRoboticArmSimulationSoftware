using System;
using System.Collections;
using System.Collections.Generic;
using RoboSim.App.Framework;
using UnityEngine;
using UnityEngine.Networking;

namespace RoboSim.App.Managers.Data
{
    /// <summary>Outcome of one asynchronous StreamingAssets text read (W6).</summary>
    public readonly struct DataLoadResult
    {
        /// <summary>True when the text was read (from disk or cache).</summary>
        public readonly bool IsSuccess;

        /// <summary>True when the request was cancelled before completion.</summary>
        public readonly bool IsCancelled;

        /// <summary>File text; null on failure.</summary>
        public readonly string Text;

        /// <summary>Stable error code; empty on success.</summary>
        public readonly string ErrorCode;

        /// <summary>Developer-facing failure detail; empty on success.</summary>
        public readonly string Message;

        private DataLoadResult(bool isSuccess, bool isCancelled, string text, string errorCode, string message)
        {
            IsSuccess = isSuccess;
            IsCancelled = isCancelled;
            Text = text ?? string.Empty;
            ErrorCode = errorCode ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>Creates a successful result.</summary>
        /// <param name="text">File text.</param>
        /// <returns>Success result.</returns>
        public static DataLoadResult Ok(string text) => new DataLoadResult(true, false, text, string.Empty, string.Empty);

        /// <summary>Creates a failure result.</summary>
        /// <param name="errorCode">Stable error code.</param>
        /// <param name="message">Developer-facing detail.</param>
        /// <returns>Failure result.</returns>
        public static DataLoadResult Fail(string errorCode, string message) =>
            new DataLoadResult(false, false, null, errorCode, message);

        /// <summary>Creates a cancelled result.</summary>
        /// <param name="message">Developer-facing detail.</param>
        /// <returns>Cancelled result.</returns>
        public static DataLoadResult Cancelled(string message) =>
            new DataLoadResult(false, true, null, "ERR-R6-003", message);
    }

    /// <summary>
    /// Transport used by <see cref="GlobalDataMgr"/> to obtain the text at an absolute URL.
    /// The default implementation uses <see cref="UnityWebRequest"/> on every platform (no
    /// synchronous file reads); tests inject a deterministic fake through
    /// <see cref="GlobalDataMgr.ConfigureFetcher"/>.
    /// </summary>
    public interface ITextFetcher
    {
        /// <summary>
        /// Fetches text asynchronously. Must invoke <paramref name="onCompleted"/> exactly once
        /// and register an abort callback through <paramref name="registerAbort"/> when it can be
        /// cancelled.
        /// </summary>
        /// <param name="url">Absolute or platform-provided URL.</param>
        /// <param name="onCompleted">Receives the raw outcome.</param>
        /// <param name="registerAbort">Receives a callback that aborts the in-flight request.</param>
        /// <returns>Coroutine driven by the data manager.</returns>
        IEnumerator Fetch(string url, Action<DataLoadResult> onCompleted, Action<Action> registerAbort);
    }

    /// <summary>Read-only view of the async StreamingAssets text service used by controllers.</summary>
    public interface ITextDataService
    {
        /// <summary>Reads a StreamingAssets-relative text key asynchronously (cached on success).</summary>
        /// <param name="key">Key relative to StreamingAssets, e.g. <c>Robots/IRB1200/irb1200_5_90.json</c>.</param>
        /// <param name="onCompleted">Receives the outcome when the routine finishes.</param>
        /// <returns>Coroutine that waits for completion.</returns>
        IEnumerator ReadText(string key, Action<DataLoadResult> onCompleted);

        /// <summary>Looks up an already cached text by key.</summary>
        /// <param name="key">StreamingAssets-relative key.</param>
        /// <param name="text">Cached text on success.</param>
        /// <returns>True when the key is cached.</returns>
        bool TryGetCached(string key, out string text);
    }

    /// <summary>
    /// W6 global data manager: the single asynchronous entry for StreamingAssets JSON in the
    /// runtime. Reads go through <see cref="UnityWebRequest"/> on every platform (works in WebGL
    /// without threads or synchronous File IO, AR-13), successful texts are cached per key and
    /// concurrent requests for the same key are merged. Failures carry explicit error codes.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Managers/Global Data Manager")]
    public sealed class GlobalDataMgr : GlobalManagerBase, ITextDataService
    {
        /// <summary>Error code for an empty or unsafe key.</summary>
        public const string InvalidKeyCode = "ERR-R6-001";

        /// <summary>Error code for a failed download/read.</summary>
        public const string ReadFailedCode = "ERR-R6-002";

        private readonly Dictionary<string, string> _cache = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, PendingLoad> _inFlight = new Dictionary<string, PendingLoad>(StringComparer.Ordinal);

        private ITextFetcher _fetcher;

        private sealed class PendingLoad
        {
            public string Key;
            public bool IsDone;
            public bool IsCancelled;
            public DataLoadResult Result;
            public Action Abort;
        }

        /// <summary>Number of cached texts.</summary>
        public int CachedCount => _cache.Count;

        /// <summary>Number of in-flight requests after duplicate merging.</summary>
        public int InFlightCount => _inFlight.Count;

        /// <summary>Installs a custom fetcher (tests / alternative hosts); null restores the default.</summary>
        /// <param name="fetcher">Fetcher implementation or null.</param>
        public void ConfigureFetcher(ITextFetcher fetcher)
        {
            _fetcher = fetcher;
        }

        /// <inheritdoc/>
        public bool TryGetCached(string key, out string text)
        {
            string normalized = NormalizeKey(key);
            if (normalized != null && _cache.TryGetValue(normalized, out text))
            {
                return true;
            }

            text = null;
            return false;
        }

        /// <summary>Removes one cached text (idempotent).</summary>
        /// <param name="key">StreamingAssets-relative key.</param>
        /// <returns>True when an entry was removed.</returns>
        public bool ReleaseCache(string key)
        {
            string normalized = NormalizeKey(key);
            return normalized != null && _cache.Remove(normalized);
        }

        /// <summary>Clears every cached text.</summary>
        public void ClearCache() => _cache.Clear();

        /// <summary>Cancels the in-flight request of a key (merged waiters observe a cancelled result).</summary>
        /// <param name="key">StreamingAssets-relative key.</param>
        /// <returns>True when an in-flight request existed.</returns>
        public bool Cancel(string key)
        {
            string normalized = NormalizeKey(key);
            if (normalized == null || !_inFlight.TryGetValue(normalized, out PendingLoad pending) || pending.IsDone)
            {
                return false;
            }

            pending.IsCancelled = true;
            pending.Abort?.Invoke();
            pending.Result = DataLoadResult.Cancelled("Data read cancelled: " + pending.Key);
            pending.IsDone = true;
            _inFlight.Remove(normalized);
            return true;
        }

        /// <summary>Cancels every in-flight request.</summary>
        public void CancelAll()
        {
            foreach (KeyValuePair<string, PendingLoad> pair in _inFlight)
            {
                PendingLoad pending = pair.Value;
                if (!pending.IsDone)
                {
                    pending.IsCancelled = true;
                    pending.Abort?.Invoke();
                    pending.Result = DataLoadResult.Cancelled("Data read cancelled: " + pending.Key);
                    pending.IsDone = true;
                    _inFlight.Remove(pair.Key);
                }
            }
        }

        /// <inheritdoc/>
        public IEnumerator ReadText(string key, Action<DataLoadResult> onCompleted)
        {
            string normalized = NormalizeKey(key);
            if (normalized == null)
            {
                onCompleted?.Invoke(DataLoadResult.Fail(InvalidKeyCode, "Data key is empty or escapes StreamingAssets: '" + key + "'."));
                yield break;
            }

            if (_cache.TryGetValue(normalized, out string cached))
            {
                onCompleted?.Invoke(DataLoadResult.Ok(cached));
                yield break;
            }

            if (!_inFlight.TryGetValue(normalized, out PendingLoad pending))
            {
                pending = new PendingLoad { Key = normalized };
                _inFlight[normalized] = pending;
                ITextFetcher fetcher = _fetcher ?? (_fetcher = new UnityWebRequestTextFetcher());
                string url = BuildUrl(normalized);
                if (url == null)
                {
                    Complete(normalized, pending, DataLoadResult.Fail(InvalidKeyCode, "Data key cannot be mapped to a URL: '" + normalized + "'."));
                }
                else
                {
                    DataLoadResult result = default;
                    bool completed = false;
                    yield return fetcher.Fetch(
                        url,
                        value =>
                        {
                            result = value;
                            completed = true;
                        },
                        abort => pending.Abort = abort);
                    if (pending.IsDone)
                    {
                        // Cancelled while the fetch was running: Cancel() already completed the
                        // shared state for every waiter, including this owner.
                        onCompleted?.Invoke(pending.Result);
                        yield break;
                    }

                    if (!completed)
                    {
                        result = DataLoadResult.Fail(ReadFailedCode, "Text fetcher produced no result for " + normalized + ".");
                    }

                    Complete(normalized, pending, result);
                }
            }
            else
            {
                while (!pending.IsDone)
                {
                    yield return null;
                }
            }

            onCompleted?.Invoke(pending.IsCancelled ? DataLoadResult.Cancelled("Data read cancelled: " + normalized) : pending.Result);
        }

        private void Complete(string key, PendingLoad pending, DataLoadResult result)
        {
            if (pending.IsCancelled)
            {
                result = DataLoadResult.Cancelled("Data read cancelled: " + key);
            }

            pending.Result = result;
            pending.IsDone = true;
            _inFlight.Remove(key);
            if (!pending.IsCancelled && result.IsSuccess)
            {
                _cache[key] = result.Text;
            }
        }

        private static string BuildUrl(string key)
        {
            string basePath = Application.streamingAssetsPath;
            if (string.IsNullOrEmpty(basePath))
            {
                return null;
            }

            string combined = basePath.Replace('\\', '/').TrimEnd('/') + "/" + key;
#if UNITY_WEBGL && !UNITY_EDITOR
            return combined;
#else
            if (combined.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                return combined;
            }

            try
            {
                return new Uri(combined).AbsoluteUri;
            }
            catch (UriFormatException)
            {
                return null;
            }
#endif
        }

        /// <summary>Normalizes a StreamingAssets-relative key; returns null for empty or unsafe keys.</summary>
        /// <param name="key">Raw key.</param>
        /// <returns>Normalized key or null.</returns>
        public static string NormalizeKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return null;
            }

            string normalized = key.Replace('\\', '/').Trim();
            while (normalized.StartsWith("/", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(1);
            }

            const string streamingPrefix = "Assets/StreamingAssets/";
            const string assetsPrefix = "Assets/";
            if (normalized.StartsWith(streamingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(streamingPrefix.Length);
            }
            else if (normalized.StartsWith(assetsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized.Substring(assetsPrefix.Length);
            }

            if (normalized.Length == 0 || normalized.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return null;
            }

            return normalized;
        }

        /// <inheritdoc/>
        protected override IEnumerator OnInitRoutine()
        {
            yield break;
        }

        /// <inheritdoc/>
        protected override void OnShutdown()
        {
            CancelAll();
            StopAllCoroutines();
        }

        private sealed class UnityWebRequestTextFetcher : ITextFetcher
        {
            public IEnumerator Fetch(string url, Action<DataLoadResult> onCompleted, Action<Action> registerAbort)
            {
                using (UnityWebRequest request = UnityWebRequest.Get(url))
                {
                    UnityWebRequestAsyncOperation operation = request.SendWebRequest();
                    registerAbort?.Invoke(request.Abort);
                    while (!operation.isDone)
                    {
                        yield return null;
                    }

                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        onCompleted(DataLoadResult.Ok(request.downloadHandler.text));
                    }
                    else
                    {
                        onCompleted(DataLoadResult.Fail(ReadFailedCode,
                            "StreamingAssets read failed (" + request.result + "): " + url + " " + request.error));
                    }
                }
            }
        }
    }
}
