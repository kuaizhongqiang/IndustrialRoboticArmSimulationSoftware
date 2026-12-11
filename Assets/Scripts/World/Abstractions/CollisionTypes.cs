using System;
using System.Collections.Generic;
using RoboSim.Core.Numerics;
using CorePose = RoboSim.Core.Numerics.Pose;
using UnityEngine;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>Scene object category, used for default layer assignment and display.</summary>
    public enum SceneObjectCategory
    {
        /// <summary>Part being picked, welded or stacked.</summary>
        Workpiece,
        /// <summary>Fixture or clamp.</summary>
        Fixture,
        /// <summary>Table or conveyor surface.</summary>
        Table,
        /// <summary>Safety fence.</summary>
        Fence,
        /// <summary>Anything else.</summary>
        Other
    }

    /// <summary>Unity layer assignments used by M05 (names are optional).</summary>
    public static class CollisionLayers
    {
        /// <summary>Robot slot 1 link layer.</summary>
        public const int Robot1 = 8;
        /// <summary>Robot slot 2 link layer.</summary>
        public const int Robot2 = 9;
        /// <summary>Robot slot 3 link layer.</summary>
        public const int Robot3 = 10;
        /// <summary>Robot slot 4 link layer.</summary>
        public const int Robot4 = 11;
        /// <summary>Workpiece layer.</summary>
        public const int Workpiece = 16;
        /// <summary>Fixture layer.</summary>
        public const int Fixture = 17;
        /// <summary>Table layer.</summary>
        public const int Table = 18;
        /// <summary>Fence layer.</summary>
        public const int Fence = 19;
        /// <summary>Tool-center-point layer.</summary>
        public const int RobotTcp = 20;

        /// <summary>Number of concurrently supported robots.</summary>
        public const int RobotSlotCount = 4;

        /// <summary>Returns the link layer for a slot in 0..3.</summary>
        public static int RobotLayer(int slot)
        {
            if (slot < 0 || slot >= RobotSlotCount)
            {
                throw new ArgumentOutOfRangeException(nameof(slot));
            }
            return Robot1 + slot;
        }

        /// <summary>Returns the default layer for a scene object category.</summary>
        public static int LayerFor(SceneObjectCategory category)
        {
            switch (category)
            {
                case SceneObjectCategory.Workpiece: return Workpiece;
                case SceneObjectCategory.Fixture: return Fixture;
                case SceneObjectCategory.Table: return Table;
                case SceneObjectCategory.Fence: return Fence;
                default: return Workpiece;
            }
        }
    }

    /// <summary>Immutable descriptor of one non-robot collision object.</summary>
    public readonly struct SceneObjectDescriptor
    {
        /// <summary>Globally unique id, e.g. <c>table_01</c>.</summary>
        public readonly string ObjectId;
        /// <summary>Display name.</summary>
        public readonly string DisplayName;
        /// <summary>Category.</summary>
        public readonly SceneObjectCategory Category;
        /// <summary>Unity collider used by physics queries.</summary>
        public readonly Collider Collider;
        /// <summary>Unity layer (0..31).</summary>
        public readonly int Layer;
        /// <summary>World pose in simulation coordinates (m, rad).</summary>
        public readonly CorePose Pose;
        /// <summary>True when the object never moves.</summary>
        public readonly bool IsStatic;
        /// <summary>Mass in kg.</summary>
        public readonly double Mass;

        /// <summary>Constructs a scene object descriptor.</summary>
        public SceneObjectDescriptor(
            string objectId,
            string displayName,
            SceneObjectCategory category,
            Collider collider,
            int layer,
            CorePose pose,
            bool isStatic,
            double mass)
        {
            ObjectId = objectId;
            DisplayName = displayName;
            Category = category;
            Collider = collider;
            Layer = layer;
            Pose = pose;
            IsStatic = isStatic;
            Mass = mass;
        }
    }

    /// <summary>One collision contact. Point and normal are in simulation world coordinates.</summary>
    public readonly struct ContactInfo
    {
        /// <summary>Robot id.</summary>
        public readonly int RobotId;
        /// <summary>Robot link name, e.g. <c>link3</c>.</summary>
        public readonly string LinkName;
        /// <summary>Other object id, e.g. <c>table_01</c> or <c>robot2/link1</c>.</summary>
        public readonly string OtherObjectId;
        /// <summary>Contact point in the simulation world (m).</summary>
        public readonly Double3 Point;
        /// <summary>Normal from the other object toward the robot (unit, simulation world).</summary>
        public readonly Double3 Normal;
        /// <summary>Penetration depth (m); positive means overlap.</summary>
        public readonly double Penetration;

        /// <summary>Constructs a contact.</summary>
        public ContactInfo(
            int robotId,
            string linkName,
            string otherObjectId,
            Double3 point,
            Double3 normal,
            double penetration)
        {
            RobotId = robotId;
            LinkName = linkName;
            OtherObjectId = otherObjectId;
            Point = point;
            Normal = normal;
            Penetration = penetration;
        }
    }

    /// <summary>Result of one collision query. Contacts are sorted by (link, object id).</summary>
    public readonly struct CollisionQueryResult
    {
        /// <summary>True when at least one contact passed the threshold.</summary>
        public readonly bool HasCollision;
        /// <summary>Stable-sorted contacts; empty when there is no collision.</summary>
        public readonly IReadOnlyList<ContactInfo> Contacts;
        /// <summary>Largest penetration depth among the contacts (m).</summary>
        public readonly double MaxPenetration;

        /// <summary>Constructs a query result.</summary>
        public CollisionQueryResult(bool hasCollision, IReadOnlyList<ContactInfo> contacts, double maxPenetration)
        {
            HasCollision = hasCollision;
            Contacts = contacts ?? Array.Empty<ContactInfo>();
            MaxPenetration = maxPenetration;
        }

        /// <summary>Empty result.</summary>
        public static CollisionQueryResult Empty =>
            new CollisionQueryResult(false, Array.Empty<ContactInfo>(), 0d);
    }

    /// <summary>
    /// Symmetric 32x32 layer detection matrix. Diagonal entries control same-layer detection
    /// (robot slots disable it so a robot does not collide with itself via QueryRobot).
    /// </summary>
    public sealed class CollisionLayerMatrix
    {
        /// <summary>Unity layer count.</summary>
        public const int LayerCount = 32;

        private readonly bool[,] _detect = new bool[LayerCount, LayerCount];

        /// <summary>True when a pair of layers is detected.</summary>
        public bool ShouldDetect(int layerA, int layerB)
        {
            ValidateLayer(layerA);
            ValidateLayer(layerB);
            return _detect[layerA, layerB];
        }

        /// <summary>Sets a symmetric detection pair.</summary>
        public void Set(int layerA, int layerB, bool detect)
        {
            ValidateLayer(layerA);
            ValidateLayer(layerB);
            _detect[layerA, layerB] = detect;
            _detect[layerB, layerA] = detect;
        }

        /// <summary>Layer mask of all layers detected against <paramref name="layer"/>.</summary>
        public int GetMask(int layer)
        {
            ValidateLayer(layer);
            int mask = 0;
            for (int other = 0; other < LayerCount; other++)
            {
                if (_detect[layer, other])
                {
                    mask |= 1 << other;
                }
            }
            return mask;
        }

        /// <summary>Builds the M05 default matrix.</summary>
        public static CollisionLayerMatrix CreateDefault()
        {
            var matrix = new CollisionLayerMatrix();
            int[] robots = { CollisionLayers.Robot1, CollisionLayers.Robot2, CollisionLayers.Robot3, CollisionLayers.Robot4 };
            int[] scenes =
            {
                CollisionLayers.Workpiece, CollisionLayers.Fixture,
                CollisionLayers.Table, CollisionLayers.Fence,
            };

            for (int i = 0; i < robots.Length; i++)
            {
                for (int j = i + 1; j < robots.Length; j++)
                {
                    matrix.Set(robots[i], robots[j], true);
                }
                foreach (int scene in scenes)
                {
                    matrix.Set(robots[i], scene, true);
                }
            }

            matrix.Set(CollisionLayers.Workpiece, CollisionLayers.Fixture, true);
            matrix.Set(CollisionLayers.Workpiece, CollisionLayers.Table, true);
            matrix.Set(CollisionLayers.Workpiece, CollisionLayers.RobotTcp, true);
            matrix.Set(CollisionLayers.Fixture, CollisionLayers.Table, true);
            matrix.Set(CollisionLayers.Fixture, CollisionLayers.RobotTcp, true);
            matrix.Set(CollisionLayers.Table, CollisionLayers.RobotTcp, true);
            return matrix;
        }

        private static void ValidateLayer(int layer)
        {
            if (layer < 0 || layer >= LayerCount)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), "Layer must be in 0..31.");
            }
        }
    }
}
