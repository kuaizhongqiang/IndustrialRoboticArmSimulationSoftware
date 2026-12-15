using System;
using System.Collections;
using System.Collections.Generic;
using Cinemachine;
using RoboSim.App.Camera;
using RoboSim.App.Framework;
using RoboSim.Core.Numerics;
using RoboSim.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.App.Managers.Camera
{
    /// <summary>
    /// W5 camera service: owns the single persistent main camera (<c>Resources/MainCamera.prefab</c>
    /// with <see cref="CinemachineBrain"/>) and a registry of Cinemachine virtual camera rigs with
    /// stable ids, mutually exclusive activation and Cut/Blend switching. Loaded scenes are swept
    /// so duplicate scene cameras are disabled. <c>camera.set</c> orbit intents are mapped onto the
    /// built-in <c>orbit</c> virtual camera through <see cref="OrbitCameraModel"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Managers/Global Camera Manager")]
    public sealed class GlobalCameraMgr : GlobalManagerBase, ICameraOrbitTarget
    {
        /// <summary>Stable id of the built-in orbit camera rig driven by <c>camera.set</c>.</summary>
        public const string OrbitCameraId = "orbit";

        /// <summary>Resources key of the main camera prefab.</summary>
        public const string MainCameraResourceKey = "MainCamera";

        /// <summary>Error code: main camera prefab missing.</summary>
        public const string MainCameraMissingCode = "ERR-R5-001";

        /// <summary>Error code: orbit intent rejected.</summary>
        public const string InvalidOrbitCode = "ERR-R5-002";

        private const int ActivePriority = 100;
        private const int InactivePriority = 0;
        private const float DefaultFieldOfView = 60f;

        [SerializeField]
        [Tooltip("Main camera prefab (Camera + CinemachineBrain + AudioListener); defaults to Resources/MainCamera.")]
        private GameObject _mainCameraPrefab;

        private readonly Dictionary<string, CinemachineVirtualCamera> _rigs =
            new Dictionary<string, CinemachineVirtualCamera>(StringComparer.Ordinal);
        private readonly List<string> _rigOrder = new List<string>();

        private UnityEngine.Camera _mainCamera;
        private CinemachineBrain _brain;
        private CinemachineVirtualCamera _orbitCamera;
        private OrbitCameraState _orbitState = OrbitCameraModel.Default;
        private string _activeCameraId = string.Empty;
        private bool _sceneHookRegistered;

        /// <summary>The single persistent main camera; null before initialization.</summary>
        public UnityEngine.Camera MainCamera => _mainCamera;

        /// <summary>Cinemachine brain on the main camera; null before initialization.</summary>
        public CinemachineBrain Brain => _brain;

        /// <summary>Stable id of the active virtual camera rig; empty before initialization.</summary>
        public string ActiveCameraId => _activeCameraId;

        /// <summary>Registered virtual camera ids in registration order (first is the built-in orbit rig).</summary>
        public IReadOnlyList<string> CameraIds => _rigOrder;

        /// <summary>Current orbit state applied to the orbit rig.</summary>
        public OrbitCameraState OrbitState => _orbitState;

        /// <summary>True when the main camera and orbit rig exist.</summary>
        public bool IsReady => _mainCamera != null && _orbitCamera != null;

        /// <summary>Stable failure code when initialization could not create the camera; empty otherwise.</summary>
        public string FailureCode { get; private set; } = string.Empty;

        /// <summary>Raised after the active rig changed.</summary>
        public event Action<string> CameraActivated;

        /// <summary>Returns the virtual camera registered under a stable id, or null.</summary>
        /// <param name="id">Stable camera id.</param>
        /// <returns>Virtual camera or null.</returns>
        public CinemachineVirtualCamera GetCamera(string id)
        {
            return !string.IsNullOrEmpty(id) && _rigs.TryGetValue(id, out CinemachineVirtualCamera rig) ? rig : null;
        }

        /// <summary>Sets the serialized main camera prefab (asset builder / tests).</summary>
        /// <param name="prefab">Prefab containing a Camera and optionally a CinemachineBrain.</param>
        public void Configure(GameObject prefab)
        {
            _mainCameraPrefab = prefab;
        }

        /// <inheritdoc/>
        protected override IEnumerator OnInitRoutine()
        {
            GameObject prefab = _mainCameraPrefab != null
                ? _mainCameraPrefab
                : Resources.Load<GameObject>(MainCameraResourceKey);
            if (prefab == null)
            {
                FailureCode = MainCameraMissingCode;
                Debug.LogError("[GlobalCameraMgr] " + MainCameraMissingCode + ": Resources/" + MainCameraResourceKey + " is missing.");
                yield break;
            }

            GameObject instance = Instantiate(prefab, transform);
            instance.name = "MainCamera";
            instance.tag = "MainCamera";
            _mainCamera = instance.GetComponent<UnityEngine.Camera>() ?? instance.AddComponent<UnityEngine.Camera>();
            _brain = instance.GetComponent<CinemachineBrain>() ?? instance.AddComponent<CinemachineBrain>();
            if (instance.GetComponent<AudioListener>() == null)
            {
                instance.AddComponent<AudioListener>();
            }

            _mainCamera.enabled = true;
            var rigObject = new GameObject("CameraRig_" + OrbitCameraId);
            rigObject.transform.SetParent(transform, false);
            _orbitCamera = rigObject.AddComponent<CinemachineVirtualCamera>();
            _orbitCamera.m_Lens.FieldOfView = DefaultFieldOfView;
            _rigs[OrbitCameraId] = _orbitCamera;
            _rigOrder.Add(OrbitCameraId);

            _orbitState = OrbitCameraModel.Default;
            ApplyOrbitStateToRig();
            SetActiveInternal(OrbitCameraId, 0f);

            if (!_sceneHookRegistered)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                _sceneHookRegistered = true;
            }

            ConvergeDuplicateCameras();
            yield break;
        }

        /// <inheritdoc/>
        public bool ApplyOrbit(double yawRadians, double pitchRadians, double distanceMetres, Double3 targetMetres)
        {
            if (!IsReady)
            {
                return false;
            }

            if (!OrbitCameraModel.TryCreate(yawRadians, pitchRadians, distanceMetres, targetMetres,
                    out OrbitCameraState state, out _))
            {
                return false;
            }

            _orbitState = state;
            ApplyOrbitStateToRig();
            if (!string.Equals(_activeCameraId, OrbitCameraId, StringComparison.Ordinal))
            {
                SetActiveInternal(OrbitCameraId, 0f);
            }

            return true;
        }

        private void ApplyOrbitStateToRig()
        {
            if (_orbitCamera == null)
            {
                return;
            }

            Double3 eye = OrbitCameraModel.ComputeEyeSimulation(_orbitState);
            Vector3 eyeUnity = SimulationCoordinateMapper.ToUnityPosition(eye);
            Vector3 targetUnity = SimulationCoordinateMapper.ToUnityPosition(_orbitState.TargetMetres);
            Vector3 direction = targetUnity - eyeUnity;
            Quaternion rotation = direction.sqrMagnitude > 1e-12f
                ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                : Quaternion.identity;
            // AR-04: double precision until this engine Transform boundary.
            _orbitCamera.transform.SetPositionAndRotation(eyeUnity, rotation);
        }

        /// <summary>
        /// Registers a virtual camera rig under a stable id. Re-registering the same rig under the
        /// same id is idempotent. Rigs are mutually exclusive: only the active id keeps the high
        /// priority, so the brain never mixes two rigs.
        /// </summary>
        /// <param name="id">Stable camera id (not empty).</param>
        /// <param name="rig">Virtual camera to register.</param>
        /// <param name="activate">True to switch to this rig immediately (Cut).</param>
        /// <returns>True when registered (or already registered with the same rig).</returns>
        public bool RegisterCameraRig(string id, CinemachineVirtualCamera rig, bool activate = false)
        {
            if (string.IsNullOrEmpty(id) || rig == null)
            {
                return false;
            }

            if (_rigs.TryGetValue(id, out CinemachineVirtualCamera existing))
            {
                if (!ReferenceEquals(existing, rig))
                {
                    return false;
                }

                if (activate)
                {
                    SetActiveInternal(id, 0f);
                }

                return true;
            }

            _rigs[id] = rig;
            _rigOrder.Add(id);
            rig.Priority = InactivePriority;
            if (activate || string.IsNullOrEmpty(_activeCameraId))
            {
                SetActiveInternal(id, 0f);
            }

            return true;
        }

        /// <summary>Removes a rig from the registry (the built-in orbit rig cannot be removed).</summary>
        /// <param name="id">Stable camera id.</param>
        /// <returns>True when removed.</returns>
        public bool UnregisterCameraRig(string id)
        {
            if (string.IsNullOrEmpty(id) || string.Equals(id, OrbitCameraId, StringComparison.Ordinal) ||
                !_rigs.TryGetValue(id, out CinemachineVirtualCamera rig))
            {
                return false;
            }

            _rigs.Remove(id);
            _rigOrder.Remove(id);
            if (rig != null)
            {
                rig.Priority = InactivePriority;
            }

            if (string.Equals(_activeCameraId, id, StringComparison.Ordinal))
            {
                SetActiveInternal(OrbitCameraId, 0f);
            }

            return true;
        }

        /// <summary>Switches the active rig; CinemachineBrain cuts (0 s) or blends between the two rigs.</summary>
        /// <param name="id">Stable id of a registered rig.</param>
        /// <param name="blendSeconds">Blend duration in seconds; 0 or less cuts.</param>
        /// <returns>True when the rig exists and became active.</returns>
        public bool SwitchCamera(string id, float blendSeconds = 0f)
        {
            if (string.IsNullOrEmpty(id) || !IsReady || !_rigs.ContainsKey(id))
            {
                return false;
            }

            SetActiveInternal(id, blendSeconds > 0f ? blendSeconds : 0f);
            return true;
        }

        /// <summary>
        /// Sweeps all currently loaded scenes and disables every camera except the managed main
        /// camera (also disabling duplicate AudioListeners) so exactly one camera remains active.
        /// </summary>
        /// <returns>Number of duplicate cameras disabled.</returns>
        public int ConvergeDuplicateCameras()
        {
            if (_mainCamera == null)
            {
                return 0;
            }

            UnityEngine.Camera[] cameras = FindObjectsOfType<UnityEngine.Camera>(true);
            int disabled = 0;
            for (int index = 0; index < cameras.Length; index++)
            {
                UnityEngine.Camera candidate = cameras[index];
                if (candidate == null || ReferenceEquals(candidate, _mainCamera))
                {
                    continue;
                }

                if (candidate.enabled)
                {
                    candidate.enabled = false;
                    disabled++;
                }

                AudioListener listener = candidate.GetComponent<AudioListener>();
                if (listener != null && listener.enabled)
                {
                    listener.enabled = false;
                }
            }

            return disabled;
        }

        private int ConvergeSceneCameras(Scene scene)
        {
            if (_mainCamera == null || !scene.IsValid() || !scene.isLoaded)
            {
                return 0;
            }

            GameObject[] roots = scene.GetRootGameObjects();
            int disabled = 0;
            for (int rootIndex = 0; rootIndex < roots.Length; rootIndex++)
            {
                UnityEngine.Camera[] cameras = roots[rootIndex].GetComponentsInChildren<UnityEngine.Camera>(true);
                for (int index = 0; index < cameras.Length; index++)
                {
                    UnityEngine.Camera candidate = cameras[index];
                    if (candidate == null || ReferenceEquals(candidate, _mainCamera))
                    {
                        continue;
                    }

                    if (candidate.enabled)
                    {
                        candidate.enabled = false;
                        disabled++;
                    }

                    AudioListener listener = candidate.GetComponent<AudioListener>();
                    if (listener != null && listener.enabled)
                    {
                        listener.enabled = false;
                    }
                }
            }

            return disabled;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ConvergeSceneCameras(scene);
        }

        private void SetActiveInternal(string id, float blendSeconds)
        {
            foreach (KeyValuePair<string, CinemachineVirtualCamera> pair in _rigs)
            {
                if (pair.Value != null)
                {
                    pair.Value.Priority = string.Equals(pair.Key, id, StringComparison.Ordinal) ? ActivePriority : InactivePriority;
                }
            }

            _activeCameraId = id;
            if (_brain != null)
            {
                _brain.m_DefaultBlend = blendSeconds > 0f
                    ? new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.EaseInOut, blendSeconds)
                    : new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut, 0f);
            }

            CameraActivated?.Invoke(id);
        }

        /// <inheritdoc/>
        protected override void OnShutdown()
        {
            if (_sceneHookRegistered)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                _sceneHookRegistered = false;
            }

            _rigs.Clear();
            _rigOrder.Clear();
            _orbitCamera = null;
            _mainCamera = null;
            _brain = null;
            _activeCameraId = string.Empty;
        }
    }
}
