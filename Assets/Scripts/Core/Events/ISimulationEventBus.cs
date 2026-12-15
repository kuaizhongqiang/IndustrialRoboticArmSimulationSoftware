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

            // P-07: publish over a snapshot so a handler may subscribe/unsubscribe during
            // dispatch without changing which handlers receive this payload.
            private readonly System.Collections.Generic.List<Action<T>> _publishBuffer =
                new System.Collections.Generic.List<Action<T>>();
            private bool _publishing;

            public void Publish(T payload)
            {
                if (_publishing)
                {
                    // Re-entrant publish: iterate a private snapshot to remain deterministic.
                    var snapshot = _handlers.ToArray();
                    for (int i = 0; i < snapshot.Length; i++)
                    {
                        InvokeSafe(snapshot[i], payload);
                    }
                    return;
                }

                _publishing = true;
                try
                {
                    _publishBuffer.Clear();
                    _publishBuffer.AddRange(_handlers);
                    for (int i = 0; i < _publishBuffer.Count; i++)
                    {
                        InvokeSafe(_publishBuffer[i], payload);
                    }
                }
                finally
                {
                    _publishBuffer.Clear();
                    _publishing = false;
                }
            }

            private static void InvokeSafe(Action<T> handler, T payload)
            {
                try
                {
                    handler(payload);
                }
                catch (System.Exception)
                {
                    // P-07: one faulty subscriber must not starve later subscribers or bubble
                    // into the fixed-step callback. Events are advisory; state stays authoritative.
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
