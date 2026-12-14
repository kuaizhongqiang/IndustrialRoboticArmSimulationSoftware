using System;
using System.Collections.Generic;
using RoboSim.Bridge.Generated;
using RoboSim.Core;

namespace RoboSim.Bridge
{
    /// <summary>
    /// Single inbound funnel for the page (<c>OnBridgeMessage</c> → <see cref="Receive"/>).
    /// Rejects malformed or unknown envelopes as a whole, counts them, and guarantees a
    /// <c>command.result</c> reply for every accepted command (M11 §2/§5).
    /// </summary>
    public sealed class BridgeHub : IBridgeHub
    {
        /// <summary>Stable code returned when a command has no registered handler.</summary>
        public const string NoHandlerCode = "bridge.no_handler";

        /// <summary>Stable code returned when a handler throws.</summary>
        public const string HandlerExceptionCode = "bridge.handler_exception";

        /// <summary>Stable code returned when a command arrives before the handshake completed (M11 §5).</summary>
        public const string HandshakeRequiredCode = "bridge.handshake_required";

        private readonly Dictionary<string, Action<BridgeEnvelope>> _handlers =
            new Dictionary<string, Action<BridgeEnvelope>>(StringComparer.Ordinal);

        private readonly Dictionary<string, Func<BridgeEnvelope, CommandResult>> _commandHandlers =
            new Dictionary<string, Func<BridgeEnvelope, CommandResult>>(StringComparer.Ordinal);

        /// <summary>Creates a hub with fresh counters.</summary>
        public BridgeHub()
            : this(new BridgeStats())
        {
        }

        /// <summary>Creates a hub sharing the given counters with the emitter.</summary>
        /// <param name="stats">Shared counters.</param>
        public BridgeHub(BridgeStats stats)
        {
            Stats = stats ?? new BridgeStats();
        }

        /// <inheritdoc/>
        public BridgeStats Stats { get; }

        /// <summary>Emitter used for automatic command replies; may be null in CLI-only contexts.</summary>
        public IBridgeEmitter Emitter { get; private set; }

        /// <summary>
        /// Opt-in handshake gate (M11 §5). When <c>true</c>, commands received before
        /// <see cref="MarkHandshakeComplete"/> are dropped, counted and answered with
        /// <see cref="HandshakeRequiredCode"/> instead of running their handler.
        /// Defaults to <c>false</c> so callers that never handshake keep the M11 §2 behaviour.
        /// </summary>
        public bool EnforceHandshake { get; set; }

        /// <summary>Whether the session handshake completed for this hub.</summary>
        public bool HandshakeCompleted { get; private set; }

        /// <summary>
        /// Marks the session as handshaken, so commands pass the gate from now on.
        /// <c>bridge.hello</c> / <c>boot.ready</c> also mark it automatically while the gate is on.
        /// </summary>
        public void MarkHandshakeComplete()
        {
            HandshakeCompleted = true;
        }

        /// <summary>Attaches the emitter used to return <c>command.result</c>.</summary>
        /// <param name="emitter">Emitter instance.</param>
        public void AttachEmitter(IBridgeEmitter emitter)
        {
            Emitter = emitter;
        }

        /// <inheritdoc/>
        public void Register(string type, Action<BridgeEnvelope> handler)
        {
            ValidateType(type);
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            _commandHandlers.Remove(type);
            _handlers[type] = handler;
        }

        /// <summary>Registers a handler that reports the outcome carried by <c>command.result</c>.</summary>
        /// <param name="type">Command type from the generated whitelist.</param>
        /// <param name="handler">Handler returning the command outcome.</param>
        public void RegisterCommand(string type, Func<BridgeEnvelope, CommandResult> handler)
        {
            ValidateType(type);
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            _handlers.Remove(type);
            _commandHandlers[type] = handler;
        }

        /// <inheritdoc/>
        public void Receive(string json)
        {
            if (!BridgeEnvelope.TryParse(json, out BridgeEnvelope envelope, out BridgeParseError error))
            {
                if (error == BridgeParseError.UnknownType)
                {
                    Stats.AddUnknown();
                }
                else
                {
                    Stats.AddMalformed();
                }

                Stats.AddDropped();
                return;
            }

            NoteHandshake(envelope);

            if (envelope.IsCommand && EnforceHandshake && !HandshakeCompleted)
            {
                // M11 §5: commands before the handshake are dropped, counted and answered, never executed.
                Stats.AddDropped();
                EmitReplyOrCountUnattached(CommandResult.Failure(
                    envelope.Id,
                    HandshakeRequiredCode,
                    "Command dropped: handshake not completed (M11 §5)."));
                return;
            }

            Result<CommandResult> outcome = Dispatch(envelope);

            if (!envelope.IsCommand)
            {
                // Known type with no handler: nothing ran, so count it as dropped instead of losing it silently (M11 §5).
                if (!outcome.IsSuccess)
                {
                    Stats.AddDropped();
                }

                return;
            }

            CommandResult reply = outcome.IsSuccess
                ? outcome.Value
                : CommandResult.Failure(envelope.Id, outcome.ErrorCode, outcome.Message);

            if (Emitter == null)
            {
                Stats.AddDropped();
                Stats.AddUnattached();
                return;
            }

            EmitReply(reply);
        }

        /// <inheritdoc/>
        public Result<CommandResult> Dispatch(BridgeEnvelope envelope)
        {
            if (string.IsNullOrEmpty(envelope.Type))
            {
                return Result<CommandResult>.Fail("bridge.empty_type", "Envelope has no type.");
            }

            if (_commandHandlers.TryGetValue(envelope.Type, out Func<BridgeEnvelope, CommandResult> commandHandler))
            {
                try
                {
                    CommandResult result = commandHandler(envelope);
                    return Result<CommandResult>.Ok(new CommandResult(
                        string.IsNullOrEmpty(result.Id) ? envelope.Id : result.Id,
                        result.Ok,
                        result.Code,
                        result.Message));
                }
                catch (Exception exception)
                {
                    return Result<CommandResult>.Fail(HandlerExceptionCode, exception.Message);
                }
            }

            if (_handlers.TryGetValue(envelope.Type, out Action<BridgeEnvelope> handler))
            {
                try
                {
                    handler(envelope);
                    return Result<CommandResult>.Ok(CommandResult.Success(envelope.Id));
                }
                catch (Exception exception)
                {
                    return Result<CommandResult>.Fail(HandlerExceptionCode, exception.Message);
                }
            }

            return Result<CommandResult>.Fail(NoHandlerCode, "No handler registered for type '" + envelope.Type + "'.");
        }

        /// <summary>
        /// Auto-completes the session handshake on the two handshake-carrying types. These are facts /
        /// handshakes, never commands, so they stay unaffected by the gate itself (M11 §5).
        /// </summary>
        /// <param name="envelope">Accepted envelope.</param>
        private void NoteHandshake(BridgeEnvelope envelope)
        {
            if (!EnforceHandshake || HandshakeCompleted)
            {
                return;
            }

            if (string.Equals(envelope.Type, BridgeProtocol.BridgeHelloType, StringComparison.Ordinal) ||
                string.Equals(envelope.Type, BridgeProtocol.BootReadyType, StringComparison.Ordinal))
            {
                MarkHandshakeComplete();
            }
        }

        private void EmitReplyOrCountUnattached(CommandResult reply)
        {
            if (Emitter == null)
            {
                Stats.AddUnattached();
                return;
            }

            EmitReply(reply);
        }

        private void EmitReply(CommandResult reply)
        {
            Emitter.EmitImmediate(BridgeProtocol.CommandResultType, new Dictionary<string, object>
            {
                { "id", reply.Id },
                { "ok", reply.Ok },
                { "code", reply.Code },
                { "message", reply.Message },
            });
        }

        private static void ValidateType(string type)
        {
            if (string.IsNullOrEmpty(type))
            {
                throw new ArgumentException("Message type is required.", nameof(type));
            }

            if (!BridgeEnvelope.IsKnownType(type))
            {
                throw new ArgumentException("Type '" + type + "' is not declared in contracts/bridge.json.", nameof(type));
            }
        }
    }
}
