namespace RoboSim.Bridge.WebGL
{
    /// <summary>
    /// WebGL transport: forwards envelope JSON to the page host through a <c>.jslib</c> function.
    /// On every other platform it degrades to <see cref="NullBridgeTransport"/> (never throws).
    /// </summary>
    public sealed class WebGLBridgeTransport : IBridgeTransport
    {
        private WebGLBridgeTransport()
        {
        }

        /// <summary>Creates the transport for the current platform.</summary>
        /// <returns>WebGL transport in a WebGL player build, otherwise a null transport.</returns>
        public static IBridgeTransport Create()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebGLBridgeTransport();
#else
            return new NullBridgeTransport();
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        /// <inheritdoc/>
        public bool IsAttached => RoboBridgeHasHost() != 0;

        /// <inheritdoc/>
        public void Send(string json) => RoboBridgeSend(json);

        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void RoboBridgeSend(string json);

        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern int RoboBridgeHasHost();
#else
        /// <inheritdoc/>
        public bool IsAttached => false;

        /// <inheritdoc/>
        public void Send(string json)
        {
            // Non-WebGL: the emitter counts the message as unattached; nothing to deliver to.
        }
#endif
    }
}
