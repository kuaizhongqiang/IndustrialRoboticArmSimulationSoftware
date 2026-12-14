using System.Collections.Generic;
using UnityEngine;
using RoboSim.Bridge.Generated;
using RoboSim.Bridge.WebGL;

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
            _emitter.EmitImmediate(BridgeProtocol.BridgeHelloType, new Dictionary<string, object>
            {
                { "protocol", BridgeProtocol.ProtocolVersion },
                { "buildId", _buildId },
                { "capabilities", BridgeProtocol.AllTypes },
            });
        }

        private void Update()
        {
            // Sends only envelopes whose merge window elapsed; no per-frame unconditional emission.
            _emitter.FlushDue();
        }

        private void EnsureInitialized()
        {
            if (_hub != null)
            {
                return;
            }

            _stats = new BridgeStats();
            _hub = new BridgeHub(_stats);
            _emitter = new BridgeEmitter(WebGLBridgeTransport.Create(), _stats);
            _hub.AttachEmitter(_emitter);
        }
    }
}
