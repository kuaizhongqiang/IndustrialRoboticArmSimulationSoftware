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

            Emitter.EmitImmediate(BridgeProtocol.CommandResultType, new Dictionary<string, object>
            {
                { "id", reply.Id },
                { "ok", reply.Ok },
                { "code", reply.Code },
                { "message", reply.Message },
            });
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
