using RoboSim.Core;

namespace RoboSim.Bridge
{
    /// <summary>Outcome of a dispatched command (payload of <c>command.result</c>, M11 §3).</summary>
    public readonly struct CommandResult
    {
        /// <summary>Correlation id copied from the inbound envelope.</summary>
        public string Id { get; }

        /// <summary>Whether the command was accepted and applied.</summary>
        public bool Ok { get; }

        /// <summary>Stable error code; empty when <see cref="Ok"/>.</summary>
        public string Code { get; }

        /// <summary>Developer-facing message; empty when <see cref="Ok"/>.</summary>
        public string Message { get; }

        /// <summary>Creates a command result.</summary>
        /// <param name="id">Correlation id.</param>
        /// <param name="ok">Success flag.</param>
        /// <param name="code">Stable error code.</param>
        /// <param name="message">Developer-facing message.</param>
        public CommandResult(string id, bool ok, string code, string message)
        {
            Id = id ?? string.Empty;
            Ok = ok;
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
        }

        /// <summary>Creates a successful result for the given id.</summary>
        /// <param name="id">Correlation id.</param>
        /// <returns>Successful result.</returns>
        public static CommandResult Success(string id) => new CommandResult(id, true, string.Empty, string.Empty);

        /// <summary>Creates a failed result for the given id.</summary>
        /// <param name="id">Correlation id.</param>
        /// <param name="code">Stable error code.</param>
        /// <param name="message">Developer-facing message.</param>
        /// <returns>Failed result.</returns>
        public static CommandResult Failure(string id, string code, string message) =>
            new CommandResult(id, false, code, message);
    }

    /// <summary>
    /// Inbound side of the bridge (M11 §6). <c>Receive</c> is the only entry point wired to
    /// <c>OnBridgeMessage</c>; handlers only validate payloads and dispatch (business logic lives in M3–M9).
    /// </summary>
    public interface IBridgeHub
    {
        /// <summary>Parses, validates and dispatches one raw JSON envelope; never throws on bad input.</summary>
        /// <param name="json">Raw envelope text received from the page.</param>
        void Receive(string json);

        /// <summary>Registers a handler for one message type (replaces any previous handler).</summary>
        /// <param name="type">Message type from the generated whitelist.</param>
        /// <param name="handler">Handler invoked with the parsed envelope.</param>
        void Register(string type, System.Action<BridgeEnvelope> handler);

        /// <summary>Routes a parsed envelope to its handler without emitting anything.</summary>
        /// <param name="envelope">Parsed envelope.</param>
        /// <returns>Command result, or a failure with a stable code when no handler exists.</returns>
        Result<CommandResult> Dispatch(BridgeEnvelope envelope);

        /// <summary>Self-check counters.</summary>
        BridgeStats Stats { get; }
    }

    /// <summary>Outbound side of the bridge (M11 §6).</summary>
    public interface IBridgeEmitter
    {
        /// <summary>
        /// Emits a fact or stream message. Consecutive calls for the same type inside the 50 ms
        /// window are merged so only the latest payload leaves the engine (M11 §2).
        /// </summary>
        /// <param name="type">Message type from the generated whitelist.</param>
        /// <param name="payload">Payload object; <c>null</c> becomes an empty object.</param>
        void Emit(string type, object payload);

        /// <summary>Emits handshake or reply messages without throttling.</summary>
        /// <param name="type">Message type from the generated whitelist.</param>
        /// <param name="payload">Payload object; <c>null</c> becomes an empty object.</param>
        void EmitImmediate(string type, object payload);
    }

    /// <summary>Transport used by the emitter; the WebGL implementation forwards to <c>window.__roboBridge</c>.</summary>
    public interface IBridgeTransport
    {
        /// <summary>Whether a page host is currently reachable.</summary>
        bool IsAttached { get; }

        /// <summary>Sends one envelope JSON string downstream. Must not throw.</summary>
        /// <param name="json">Complete envelope JSON.</param>
        void Send(string json);
    }

    /// <summary>Transport for platforms without a page host (editor, standalone, tests).</summary>
    public sealed class NullBridgeTransport : IBridgeTransport
    {
        /// <inheritdoc/>
        public bool IsAttached => false;

        /// <inheritdoc/>
        public void Send(string json)
        {
            // Intentionally empty: never throw, the emitter counts the message as unattached.
        }
    }
}
