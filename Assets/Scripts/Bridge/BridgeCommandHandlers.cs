using System;
using System.Collections.Generic;
using RoboSim.Bridge.Generated;
using RoboSim.Core.Diagnostics;

namespace RoboSim.Bridge
{
    /// <summary>
    /// Optional registration helpers for the bridge-only commands (M11 §6.1: the bridge validates and
    /// dispatches, the business lives in M3–M9). Each helper parses the declared payload of
    /// <c>contracts/bridge.json</c> and forwards typed arguments; when a caller never registers one, the
    /// hub answers <c>bridge.no_handler</c> instead of pretending the command applied.
    /// </summary>
    /// <remarks>
    /// Payload validation failures answer <see cref="ErrorCodes.M11MalformedMessage"/> (<c>ERR-M11-001</c>),
    /// the already-enumerated "malformed bridge message" code, so the page can map it to copy without a
    /// new contract entry. Handlers may return <c>CommandResult.Success(null)</c>: the hub fills in the
    /// correlation id from the inbound envelope.
    /// </remarks>
    public static class BridgeCommandHandlers
    {
        /// <summary>Registers the handler of <c>program.step</c> (instruction-level single step, M10 §7).</summary>
        /// <param name="hub">Hub that owns the dispatch table.</param>
        /// <param name="handler">Business callback executed once per accepted command.</param>
        public static void RegisterProgramStepHandler(this BridgeHub hub, Func<CommandResult> handler)
        {
            if (hub == null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            // program.step carries no payload fields; the command id alone drives the reply.
            hub.RegisterCommand(BridgeProtocol.ProgramStepType, envelope => handler());
        }

        /// <summary>Registers the handler of <c>waypoint.rename</c>.</summary>
        /// <param name="hub">Hub that owns the dispatch table.</param>
        /// <param name="handler">Business callback receiving the waypoint id and the new name.</param>
        public static void RegisterWaypointRenameHandler(this BridgeHub hub, Func<int, string, CommandResult> handler)
        {
            if (hub == null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            hub.RegisterCommand(BridgeProtocol.WaypointRenameType, envelope =>
            {
                if (!TryGetReader(envelope, out BridgePayloadReader reader, out CommandResult failure))
                {
                    return failure;
                }

                if (!reader.TryGetInt("id", out int id))
                {
                    return FieldRejected(envelope, "id");
                }

                if (!reader.TryGetString("name", out string name))
                {
                    return FieldRejected(envelope, "name");
                }

                return handler(id, name);
            });
        }

        /// <summary>Registers the handler of <c>waypoint.delete</c>.</summary>
        /// <param name="hub">Hub that owns the dispatch table.</param>
        /// <param name="handler">Business callback receiving the waypoint id.</param>
        public static void RegisterWaypointDeleteHandler(this BridgeHub hub, Func<int, CommandResult> handler)
        {
            if (hub == null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            hub.RegisterCommand(BridgeProtocol.WaypointDeleteType, envelope =>
            {
                if (!TryGetReader(envelope, out BridgePayloadReader reader, out CommandResult failure))
                {
                    return failure;
                }

                if (!reader.TryGetInt("id", out int id))
                {
                    return FieldRejected(envelope, "id");
                }

                return handler(id);
            });
        }

        /// <summary>Registers the handler of <c>waypoint.move</c> (reorder).</summary>
        /// <param name="hub">Hub that owns the dispatch table.</param>
        /// <param name="handler">Business callback receiving the waypoint id and the target index.</param>
        public static void RegisterWaypointMoveHandler(this BridgeHub hub, Func<int, int, CommandResult> handler)
        {
            if (hub == null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            hub.RegisterCommand(BridgeProtocol.WaypointMoveType, envelope =>
            {
                if (!TryGetReader(envelope, out BridgePayloadReader reader, out CommandResult failure))
                {
                    return failure;
                }

                if (!reader.TryGetInt("id", out int id))
                {
                    return FieldRejected(envelope, "id");
                }

                if (!reader.TryGetInt("toIndex", out int toIndex))
                {
                    return FieldRejected(envelope, "toIndex");
                }

                return handler(id, toIndex);
            });
        }

        /// <summary>
        /// Registers the handler of <c>interact.pick</c> (M10 §4). The engine answers with
        /// <see cref="EmitInteractPicked"/>; <paramref name="handler"/> only performs the ray pick.
        /// </summary>
        /// <param name="hub">Hub that owns the dispatch table.</param>
        /// <param name="handler">Business callback receiving NDC coordinates and the optional button.</param>
        public static void RegisterInteractPickHandler(this BridgeHub hub, Func<double, double, int?, CommandResult> handler)
        {
            if (hub == null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            hub.RegisterCommand(BridgeProtocol.InteractPickType, envelope =>
            {
                if (!TryGetReader(envelope, out BridgePayloadReader reader, out CommandResult failure))
                {
                    return failure;
                }

                if (!reader.TryGetDouble("xNdc", out double xNdc))
                {
                    return FieldRejected(envelope, "xNdc");
                }

                if (!reader.TryGetDouble("yNdc", out double yNdc))
                {
                    return FieldRejected(envelope, "yNdc");
                }

                // button is optional; absent stays null so "not provided" never degrades into button 0.
                int? button = reader.TryGetInt("button", out int providedButton) ? providedButton : (int?)null;
                return handler(xNdc, yNdc, button);
            });
        }

        /// <summary>
        /// Emits the <c>interact.picked</c> fact. <paramref name="objectId"/> is <c>null</c> when the ray
        /// missed, which is the contract's "no hit" representation (M11 §3).
        /// </summary>
        /// <param name="emitter">Emitter of the bridge.</param>
        /// <param name="objectId">Picked object id, or <c>null</c> when nothing was hit.</param>
        /// <param name="xNdc">Horizontal normalized device coordinate that was picked.</param>
        /// <param name="yNdc">Vertical normalized device coordinate that was picked.</param>
        public static void EmitInteractPicked(IBridgeEmitter emitter, string objectId, double xNdc, double yNdc)
        {
            if (emitter == null)
            {
                throw new ArgumentNullException(nameof(emitter));
            }

            emitter.Emit(BridgeProtocol.InteractPickedType, new Dictionary<string, object>
            {
                { "objectId", objectId },
                { "xNdc", xNdc },
                { "yNdc", yNdc },
            });
        }

        private static bool TryGetReader(BridgeEnvelope envelope, out BridgePayloadReader reader, out CommandResult failure)
        {
            failure = default;
            if (BridgePayloadReader.TryCreate(envelope.PayloadJson, out reader, out string error))
            {
                return true;
            }

            failure = CommandResult.Failure(
                envelope.Id,
                ErrorCodes.M11MalformedMessage,
                "Payload of '" + envelope.Type + "' rejected: " + error + ".");
            return false;
        }

        private static CommandResult FieldRejected(BridgeEnvelope envelope, string field) =>
            CommandResult.Failure(
                envelope.Id,
                ErrorCodes.M11MalformedMessage,
                "Payload field '" + field + "' of '" + envelope.Type + "' is missing or has the wrong type.");
    }
}
