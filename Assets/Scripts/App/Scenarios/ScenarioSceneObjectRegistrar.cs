using System;
using System.Collections.Generic;
using RoboSim.App.Scenarios.Abstractions;
using RoboSim.World.Collision.Abstractions;

namespace RoboSim.App.Scenarios
{
    /// <summary>
    /// Registers <c>scenario.json</c> objects (boxes with their configured pose/size/category/
    /// layer) in the shared collision world and releases them when the scenario changes. Shared
    /// by the Unity runtime controller and the CLI headless kernel so both backends see the same
    /// scene geometry (stage D / #128).
    /// </summary>
    public sealed class ScenarioSceneObjectRegistrar
    {
        private readonly ICollisionWorld _world;
        private readonly List<string> _registered = new List<string>();

        /// <summary>Constructs a registrar bound to a collision world.</summary>
        /// <param name="world">Collision world receiving the scenario objects.</param>
        public ScenarioSceneObjectRegistrar(ICollisionWorld world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
        }

        /// <summary>Number of scenario objects currently registered by this instance.</summary>
        public int Count => _registered.Count;

        /// <summary>Registers every valid object of <paramref name="config"/> in configuration order.</summary>
        /// <param name="config">Parsed scenario configuration.</param>
        public void Register(ScenarioConfig config)
        {
            if (config == null)
            {
                return;
            }

            for (int index = 0; index < config.Objects.Count; index++)
            {
                ScenarioObjectConfig item = config.Objects[index];
                if (string.IsNullOrEmpty(item.ObjectId) || !item.Size.IsFinite)
                {
                    continue;
                }
                var shape = CollisionShape.Box(item.Size);
                if (!shape.Validate(out _))
                {
                    continue;
                }
                if (Contains(item.ObjectId))
                {
                    continue;
                }

                var descriptor = new SceneObjectDescriptor(
                    item.ObjectId,
                    string.IsNullOrEmpty(item.DisplayName) ? item.ObjectId : item.DisplayName,
                    item.Category,
                    shape,
                    CollisionLayers.LayerFor(item.Category),
                    item.Pose,
                    item.IsStatic,
                    item.Mass);
                _world.RegisterSceneObject(descriptor);
                _registered.Add(item.ObjectId);
            }
        }

        /// <summary>Unregisters all objects registered by this instance.</summary>
        public void ReleaseAll()
        {
            for (int index = 0; index < _registered.Count; index++)
            {
                _world.UnregisterSceneObject(_registered[index]);
            }
            _registered.Clear();
        }

        private bool Contains(string objectId)
        {
            for (int index = 0; index < _registered.Count; index++)
            {
                if (string.Equals(_registered[index], objectId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
