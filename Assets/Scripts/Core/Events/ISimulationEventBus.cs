using System;

namespace RoboSim.Core.Events
{
    /// <summary>Strongly-typed event bus. No static events.</summary>
    public interface ISimulationEventBus
    {
        /// <summary>Subscribes to an event type.</summary>
        IDisposable Subscribe<T>(Action<T> handler) where T : struct;

        /// <summary>Publishes an event to all subscribers in registration order.</summary>
        void Publish<T>(T payload) where T : struct;
    }

    /// <summary>Default in-memory event bus. Deterministic registration order.</summary>
    public sealed class SimulationEventBus : ISimulationEventBus
    {
        private readonly System.Collections.Generic.Dictionary<Type, object> _buckets =
            new System.Collections.Generic.Dictionary<Type, object>();

        /// <inheritdoc/>
        public IDisposable Subscribe<T>(Action<T> handler) where T : struct
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Type key = typeof(T);
            if (!_buckets.TryGetValue(key, out object bucket))
            {
                bucket = new SubscriptionList<T>();
                _buckets.Add(key, bucket);
            }
            var list = (SubscriptionList<T>)bucket;
            return list.Add(handler);
        }

        /// <inheritdoc/>
        public void Publish<T>(T payload) where T : struct
        {
            if (_buckets.TryGetValue(typeof(T), out object bucket))
            {
                ((SubscriptionList<T>)bucket).Publish(payload);
            }
        }

        private sealed class SubscriptionList<T> where T : struct
        {
            private readonly System.Collections.Generic.List<Action<T>> _handlers =
                new System.Collections.Generic.List<Action<T>>();

            public IDisposable Add(Action<T> handler)
            {
                _handlers.Add(handler);
                return new Subscription(this, handler);
            }

            public void Publish(T payload)
            {
                for (int i = 0; i < _handlers.Count; i++)
                {
                    _handlers[i](payload);
                }
            }

            private void Remove(Action<T> handler) => _handlers.Remove(handler);

            private sealed class Subscription : IDisposable
            {
                private readonly SubscriptionList<T> _owner;
                private Action<T> _handler;

                public Subscription(SubscriptionList<T> owner, Action<T> handler)
                {
                    _owner = owner;
                    _handler = handler;
                }

                public void Dispose()
                {
                    if (_handler != null)
                    {
                        _owner.Remove(_handler);
                        _handler = null;
                    }
                }
            }
        }
    }
}
