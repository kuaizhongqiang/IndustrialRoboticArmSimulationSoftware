using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace RoboSim.Unity
{
    /// <summary>
    /// Async text resource loader for configuration JSON (P-03 / O-3). In WebGL there is no local
    /// Assets/ directory and StreamingAssets is reached only through UnityWebRequest; this loader
    /// maps a project-relative config path to StreamingAssets and yields a UnityWebRequest. On
    /// editor/standalone it reads the file and yields null. No System.IO write, no threads (AR-13).
    /// Callers feed the returned JSON to the existing *Loader.LoadFromJson methods.
    /// </summary>
    public static class AsyncTextLoader
    {
        /// <summary>
        /// Loads text, reporting the result through <paramref name="onLoaded"/> when the coroutine
        /// finishes. Works uniformly on WebGL and other platforms.
        /// </summary>
        /// <param name="relativePath">Project-relative path (e.g. Assets/Robots/.../model.json).</param>
        /// <param name="onLoaded">Receives the text, or null when missing.</param>
        /// <returns>Coroutine to be started by the caller.</returns>
        public static IEnumerator LoadTextInto(string relativePath, Action<string> onLoaded)
        {
            string text = null;
            if (!string.IsNullOrEmpty(relativePath))
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                string assetName = Normalize(relativePath);
                string url = System.IO.Path.Combine(
                    Application.streamingAssetsPath, assetName).Replace("\\", "/");
                using (UnityWebRequest request = UnityWebRequest.Get(url))
                {
                    yield return request.SendWebRequest();
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        text = request.downloadHandler.text;
                    }
                    else
                    {
                        Debug.LogWarning("[RoboSim] StreamingAssets read failed: " + url);
                    }
                }
#else
                string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                    Application.dataPath, "..", relativePath));
                if (System.IO.File.Exists(full))
                {
                    text = System.IO.File.ReadAllText(full);
                }
                yield return null;
#endif
            }

            onLoaded?.Invoke(text);
        }

        /// <summary>Strips a leading Assets/ so the file mirrors its layout under StreamingAssets.</summary>
        /// <param name="path">Project-relative path.</param>
        /// <returns>Path relative to StreamingAssets.</returns>
        public static string Normalize(string path)
        {
            string normalized = (path ?? string.Empty).Replace("\\", "/");
            const string prefix = "Assets/";
            return normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? normalized.Substring(prefix.Length)
                : normalized;
        }
    }
}
