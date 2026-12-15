using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using RoboSim.Bridge.Generated;
using RoboSim.Bridge.WebGL;
using RoboSim.Core.Diagnostics;

namespace RoboSim.Bridge
{
    /// <summary>
    /// Scene entry point of the bridge. The GameObject must be named <c>Bridge</c> and the only inbound
    /// method is <see cref="OnBridgeMessage"/> (M11 §1: the three names change together).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("RoboSim/Bridge")]
    public sealed class BridgeBehaviour : MonoBehaviour
    {
        /// <summary>Required GameObject name for <c>SendMessage</c> lookup.</summary>
        public const string BridgeObjectName = "Bridge";

        /// <summary>Required entry method name for <c>SendMessage</c> lookup.</summary>
        public const string EntryMethodName = "OnBridgeMessage";

        [SerializeField]
        [Tooltip("Build id reported in bridge.hello so the page can detect a stale build.")]
        private string _buildId = "dev";

        private BridgeStats _stats;
        private BridgeHub _hub;
        private BridgeEmitter _emitter;
        private IBridgeTransport _transport;
        private Func<int, RobotLimitsPayload?> _robotLimitsProvider;
        private Coroutine _flushRoutine;

#if UNITY_WEBGL && !UNITY_EDITOR
        private bool _bridgeMissingReported;
#endif

        /// <summary>Hub used by higher layers to register command handlers.</summary>
        public BridgeHub Hub
        {
            get
            {
                EnsureInitialized();
                return _hub;
            }
        }

        /// <summary>Emitter used by higher layers to push facts and streams.</summary>
        public IBridgeEmitter Emitter
        {
            get
            {
                EnsureInitialized();
                return _emitter;
            }
        }

        /// <summary>Shared self-check counters (reported through state.snapshot.bridge).</summary>
        public BridgeStats Stats
        {
            get
            {
                EnsureInitialized();
                return _stats;
            }
        }

        /// <summary>
        /// Robot instance id carried by <c>robot.limits</c>; <c>-1</c> until the composition root sets it
        /// (the bridge never invents an id — AR-10).
        /// </summary>
        public int RobotId { get; private set; } = -1;

        /// <summary>Sets the robot instance id reported by <c>robot.limits</c>.</summary>
        /// <param name="robotId">Robot instance id from the scenario load (0-based registry id).</param>
        public void SetRobotId(int robotId)
        {
            RobotId = robotId;
        }

        /// <summary>
        /// Installs the supplier of <c>robot.limits</c>. The bridge is L2 and must not read robot
        /// configuration itself (M11 §6.1 / AR-10), so the composition root reads the model (for example
        /// through <c>App.Bootstrap.RobotLimitsFactory.FromModel</c>) and hands the payload over here.
        /// </summary>
        /// <param name="provider">Supplier receiving the robot id; <c>null</c> removes the provider.</param>
        public void SetRobotLimitsProvider(Func<int, RobotLimitsPayload?> provider)
        {
            _robotLimitsProvider = provider;
        }

        /// <summary>
        /// Emits <c>robot.limits</c> once (contract note: after <c>boot.ready</c> and after every
        /// <c>scenario.loaded</c>). Silently does nothing when no provider is installed, when the robot id is
        /// still unknown, or when the provider has no payload for that id — a missing limits table must not
        /// spam the log.
        /// </summary>
        public void PublishRobotLimits()
        {
            Func<int, RobotLimitsPayload?> provider = _robotLimitsProvider;
            if (provider == null || RobotId < 0)
            {
                return;
            }

            RobotLimitsPayload? payload = provider(RobotId);
            if (!payload.HasValue)
            {
                return;
            }

            EnsureInitialized();
            payload.Value.EmitTo(_emitter);
        }

        /// <summary>
        /// Replaces the downstream transport and rebuilds the emitter on the same counters. Used by
        /// non-WebGL hosts (CLI / standalone) and by tests; a WebGL player keeps the jslib transport.
        /// </summary>
        /// <param name="transport">Transport to use; must not be null.</param>
        public void SetTransport(IBridgeTransport transport)
        {
            if (transport == null)
            {
                throw new ArgumentNullException(nameof(transport));
            }

            EnsureInitialized();
            _transport = transport;
            DetachEmitter();
            _emitter = new BridgeEmitter(_transport, _stats);
            AttachEmitter();
        }

        /// <summary>
        /// The single inbound entry point of the bridge; everything else is dispatched by <c>type</c>.
        /// </summary>
        /// <param name="json">Raw envelope JSON produced by the page host.</param>
        public void OnBridgeMessage(string json)
        {
            EnsureInitialized();
            _hub.Receive(json);
        }

        private void Awake()
        {
            EnsureInitialized();
            if (!string.Equals(gameObject.name, BridgeObjectName, System.StringComparison.Ordinal))
            {
                Debug.LogWarning(
                    "[RoboSim.Bridge] GameObject is named '" + gameObject.name + "' but SendMessage requires '" +
                    BridgeObjectName + "'; inbound messages will be lost.");
            }

            if (string.IsNullOrEmpty(_buildId) || _buildId == "dev")
            {
                _buildId = Application.version;
            }
        }

        private void Start()
        {
            EnsureInitialized();
            VerifyPageHost();

            _emitter.EmitImmediate(BridgeProtocol.BridgeHelloType, new Dictionary<string, object>
            {
                { "protocol", BridgeProtocol.ProtocolVersion },
                { "buildId", _buildId },
                { "capabilities", BridgeProtocol.AllTypes },
            });

            // The contract wants robot.limits right after the page is declared ready. The bridge does not own
            // "ready" (boot.ready is emitted by the App layer once the scenario is live), so it publishes here
            // and the composition root calls PublishRobotLimits() again after boot.ready / scenario.loaded.
            // Without an injected provider this is a silent no-op.
            PublishRobotLimits();
        }

        private void OnEnable()
        {
            // W8: merged streams are flushed by a coroutine scheduled from BridgeEmitter's
            // PendingScheduled event; there is no Update polling on the bridge at all.
            if (_emitter != null && _emitter.PendingTypeCount > 0)
            {
                EnsureFlushScheduled();
            }
        }

        private void OnDisable()
        {
            if (_flushRoutine != null)
            {
                StopCoroutine(_flushRoutine);
                _flushRoutine = null;
            }
        }

        private void OnDestroy()
        {
            DetachEmitter();
        }

        private void AttachEmitter()
        {
            if (_emitter == null)
            {
                return;
            }

            _emitter.PendingScheduled += EnsureFlushScheduled;
            _hub.AttachEmitter(_emitter);
        }

        private void DetachEmitter()
        {
            if (_emitter == null)
            {
                return;
            }

            _emitter.PendingScheduled -= EnsureFlushScheduled;
            if (_flushRoutine != null)
            {
                StopCoroutine(_flushRoutine);
                _flushRoutine = null;
            }
        }

        private void EnsureFlushScheduled()
        {
            if (_flushRoutine != null || _emitter == null || !isActiveAndEnabled)
            {
                return;
            }

            _flushRoutine = StartCoroutine(FlushDueRoutine());
        }

        /// <summary>
        /// Sends queued merged streams once their ≥ 50 ms window elapses. The coroutine sleeps on
        /// <see cref="WaitForSecondsRealtime"/> (unscaled: pausing the simulation never drops
        /// events) and exits as soon as nothing is pending.
        /// </summary>
        private IEnumerator FlushDueRoutine()
        {
            while (true)
            {
                double? delay = _emitter != null ? _emitter.SecondsUntilNextDue() : null;
                if (!delay.HasValue)
                {
                    break;
                }

                if (delay.Value > 0d)
                {
                    yield return new WaitForSecondsRealtime((float)delay.Value);
                }
                else
                {
                    yield return null;
                }

                if (_emitter == null)
                {
                    break;
                }

                _emitter.FlushDue();
            }

            _flushRoutine = null;
        }

        /// <summary>
        /// M11 §5 startup self-check. A missing page host in a WebGL player build is a build-configuration
        /// error (ERR-M11-002), so it is logged once and the handshake gate is switched on: nothing can be
        /// trusted to arrive from the page until a hello / boot.ready shows up. Other platforms run with
        /// <see cref="NullBridgeTransport"/>, which is a normal state and must not report a fatal.
        /// The handshake itself is completed by the hub (see <see cref="BridgeHub"/>): inbound
        /// <c>bridge.hello</c> / <c>boot.ready</c> call <see cref="BridgeHub.MarkHandshakeComplete"/>.
        /// </summary>
        private void VerifyPageHost()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (_bridgeMissingReported || (_transport != null && _transport.IsAttached))
            {
                return;
            }

            _bridgeMissingReported = true;
            _hub.EnforceHandshake = true;
            Debug.LogError(
                "[" + ErrorCodes.M11BridgeMissing + "] Page host window.__roboBridge is missing in this WebGL build: " +
                "RoboBridge.jslib is not linked or the page did not install the host. Commands are gated until " +
                "a handshake arrives; downstream messages are dropped.");
#endif
        }

        private void EnsureInitialized()
        {
            if (_hub != null)
            {
                return;
            }

            _stats = new BridgeStats();
            _hub = new BridgeHub(_stats);
            _transport = WebGLBridgeTransport.Create();
            _emitter = new BridgeEmitter(_transport, _stats);
            AttachEmitter();
        }
    }
}
