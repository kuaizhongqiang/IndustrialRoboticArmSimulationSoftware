using System;

namespace RoboSim.Core.Events
{
    /// <summary>A command executed at a simulation step boundary.</summary>
    public readonly struct SimulationCommand
    {
        /// <summary>Stable command id.</summary>
        public readonly string Id;
        /// <summary>Command type name.</summary>
        public readonly string Type;
        /// <summary>Step index at which the command was enqueued.</summary>
        public readonly long FrameIndex;
        /// <summary>JSON payload (engine boundary only).</summary>
        public readonly string Payload;

        /// <summary>Constructs a command.</summary>
        public SimulationCommand(string id, string type, long frameIndex, string payload)
        {
            Id = id;
            Type = type;
            FrameIndex = frameIndex;
            Payload = payload;
        }
    }

    /// <summary>Deterministic FIFO command queue consumed at step boundaries.</summary>
    public interface ISimulationCommandQueue
    {
        /// <summary>Enqueues a command; returns its sequence number.</summary>
        long Enqueue(SimulationCommand command);
        /// <summary>Dequeues all commands due at or before the given frame, in FIFO order.</summary>
        SimulationCommand[] DequeueDue(long frameIndex);
    }

    /// <summary>Default FIFO implementation.</summary>
    public sealed class SimulationCommandQueue : ISimulationCommandQueue
    {
        private readonly System.Collections.Generic.Queue<SimulationCommand> _queue =
            new System.Collections.Generic.Queue<SimulationCommand>();
        private long _sequence;

        /// <inheritdoc/>
        public long Enqueue(SimulationCommand command)
        {
            _queue.Enqueue(command);
            return ++_sequence;
        }

        /// <inheritdoc/>
        public SimulationCommand[] DequeueDue(long frameIndex)
        {
            var due = new System.Collections.Generic.List<SimulationCommand>();
            while (_queue.Count > 0 && _queue.Peek().FrameIndex <= frameIndex)
            {
                due.Add(_queue.Dequeue());
            }
            return due.ToArray();
        }
    }
}
