using System;
using RoboSim.Core.Numerics;
using CorePose = RoboSim.Core.Numerics.Pose;

namespace RoboSim.World.Collision.Abstractions
{
    /// <summary>Pure collision primitive kinds (M05). No engine types are referenced.</summary>
    public enum CollisionShapeKind
    {
        /// <summary>Oriented box defined by full extents along its local axes.</summary>
        Box = 0,
        /// <summary>Capsule defined by radius, total height and local axis.</summary>
        Capsule = 1,
        /// <summary>Sphere defined by radius.</summary>
        Sphere = 2
    }

    /// <summary>
    /// Engine-independent collision primitive in the local frame of its link or scene object
    /// (simulation axes: Z-up, right-handed, meters, AR-11). Both the Unity Physics backend and
    /// the pure CPU backend consume the same descriptors, so robot and scenario geometry has a
    /// single source of truth (stage D / #128).
    /// </summary>
    public readonly struct CollisionShape
    {
        /// <summary>Primitive kind.</summary>
        public readonly CollisionShapeKind Kind;
        /// <summary>Primitive center in the owning link/object local frame (m).</summary>
        public readonly Double3 Center;
        /// <summary>Box full extents along local X/Y/Z (m); zero for other kinds.</summary>
        public readonly Double3 Size;
        /// <summary>Capsule/Sphere radius (m); zero for boxes.</summary>
        public readonly double Radius;
        /// <summary>Capsule total height including both caps (m); zero for other kinds.</summary>
        public readonly double Height;
        /// <summary>Capsule axis in the local frame: 0 = X, 1 = Y, 2 = Z.</summary>
        public readonly int Axis;

        /// <summary>Constructs a shape; prefer the <see cref="Box"/>/<see cref="Capsule"/>/<see cref="Sphere"/> factories.</summary>
        public CollisionShape(
            CollisionShapeKind kind,
            Double3 center,
            Double3 size,
            double radius,
            double height,
            int axis)
        {
            Kind = kind;
            Center = center;
            Size = size;
            Radius = radius;
            Height = height;
            Axis = axis;
        }

        /// <summary>Creates an oriented box with full extents <paramref name="size"/> (m).</summary>
        /// <param name="size">Full box extents along local X/Y/Z (m), each positive.</param>
        /// <param name="center">Box center in the local frame (m); defaults to the origin.</param>
        /// <returns>Box shape.</returns>
        public static CollisionShape Box(Double3 size, Double3 center = default) =>
            new CollisionShape(CollisionShapeKind.Box, center, size, 0d, 0d, 0);

        /// <summary>Creates a capsule aligned to a local axis.</summary>
        /// <param name="radius">Radius (m), positive.</param>
        /// <param name="height">Total height including caps (m), positive and at least <c>2 * radius</c>.</param>
        /// <param name="axis">Local axis: 0 = X, 1 = Y, 2 = Z.</param>
        /// <param name="center">Capsule center in the local frame (m); defaults to the origin.</param>
        /// <returns>Capsule shape.</returns>
        public static CollisionShape Capsule(double radius, double height, int axis, Double3 center = default) =>
            new CollisionShape(CollisionShapeKind.Capsule, center, Double3.Zero, radius, height, axis);

        /// <summary>Creates a sphere.</summary>
        /// <param name="radius">Radius (m), positive.</param>
        /// <param name="center">Sphere center in the local frame (m); defaults to the origin.</param>
        /// <returns>Sphere shape.</returns>
        public static CollisionShape Sphere(double radius, Double3 center = default) =>
            new CollisionShape(CollisionShapeKind.Sphere, center, Double3.Zero, radius, 0d, 0);

        /// <summary>Validates finiteness and positive dimensions (V-09 configuration check).</summary>
        /// <param name="error">Reason when invalid; empty when valid.</param>
        /// <returns>True when the shape is well-formed.</returns>
        public bool Validate(out string error)
        {
            error = string.Empty;
            if (!IsFinite(Center))
            {
                error = "Collision shape center must be finite.";
                return false;
            }

            switch (Kind)
            {
                case CollisionShapeKind.Box:
                    if (!IsPositive(Size.X) || !IsPositive(Size.Y) || !IsPositive(Size.Z))
                    {
                        error = "Box collision shape requires positive X/Y/Z size.";
                        return false;
                    }
                    return true;
                case CollisionShapeKind.Capsule:
                    if (!IsPositive(Radius))
                    {
                        error = "Capsule collision shape requires a positive radius.";
                        return false;
                    }
                    if (!IsFinite(Height) || Height <= 0d || Height < 2d * Radius - 1e-12d)
                    {
                        error = "Capsule collision shape requires height >= 2 * radius.";
                        return false;
                    }
                    if (Axis < 0 || Axis > 2)
                    {
                        error = "Capsule collision shape axis must be 0, 1 or 2.";
                        return false;
                    }
                    return true;
                case CollisionShapeKind.Sphere:
                    if (!IsPositive(Radius))
                    {
                        error = "Sphere collision shape requires a positive radius.";
                        return false;
                    }
                    return true;
                default:
                    error = "Unknown collision shape kind.";
                    return false;
            }
        }

        /// <summary>Distance from the shape center to its farthest point (m); used for broad-phase bounds.</summary>
        /// <returns>Bounding radius in meters.</returns>
        public double BoundingRadius()
        {
            switch (Kind)
            {
                case CollisionShapeKind.Box:
                    return 0.5d * Math.Sqrt(Size.X * Size.X + Size.Y * Size.Y + Size.Z * Size.Z);
                case CollisionShapeKind.Capsule:
                    return 0.5d * Height > Radius ? 0.5d * Height : Radius;
                case CollisionShapeKind.Sphere:
                    return Radius;
                default:
                    return 0d;
            }
        }

        private static bool IsFinite(Double3 value) =>
            IsFinite(value.X) && IsFinite(value.Y) && IsFinite(value.Z);

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsPositive(double value) => IsFinite(value) && value > 0d;
    }

    /// <summary>
    /// Collision primitive of one robot link (or the fixed base) in that link's frame.
    /// Link index 0 is the base, 1..6 are J1..J6 (link1..link6).
    /// </summary>
    public readonly struct RobotColliderDescriptor
    {
        /// <summary>Link index: 0 = base, 1..6 = links in J1..J6 order.</summary>
        public readonly int LinkIndex;
        /// <summary>Shape in the link frame (simulation axes, meters).</summary>
        public readonly CollisionShape Shape;

        /// <summary>Constructs a link collider descriptor.</summary>
        /// <param name="linkIndex">Link index; must be in 0..6.</param>
        /// <param name="shape">Shape in the link frame.</param>
        public RobotColliderDescriptor(int linkIndex, CollisionShape shape)
        {
            if (linkIndex < 0 || linkIndex > 6)
            {
                throw new ArgumentOutOfRangeException(nameof(linkIndex), "Link index must be in 0..6.");
            }
            LinkIndex = linkIndex;
            Shape = shape;
        }

        /// <summary>Link display name used by contacts: <c>base</c> or <c>linkN</c>.</summary>
        public string LinkName => LinkIndex == 0 ? "base" : "link" + LinkIndex;
    }

    /// <summary>
    /// Pure descriptor of one non-robot collision object. Replaces the former Unity collider
    /// carrying struct so the CPU backend can consume the same geometry (stage D / #128).
    /// </summary>
    public readonly struct SceneObjectDescriptor
    {
        /// <summary>Globally unique id, e.g. <c>table_01</c>.</summary>
        public readonly string ObjectId;
        /// <summary>Display name.</summary>
        public readonly string DisplayName;
        /// <summary>Category.</summary>
        public readonly SceneObjectCategory Category;
        /// <summary>Collision shape in the object's local frame (simulation axes, meters).</summary>
        public readonly CollisionShape Shape;
        /// <summary>Layer (0..31).</summary>
        public readonly int Layer;
        /// <summary>World pose in simulation coordinates (m, rad).</summary>
        public readonly CorePose Pose;
        /// <summary>True when the object never moves.</summary>
        public readonly bool IsStatic;
        /// <summary>Mass in kg.</summary>
        public readonly double Mass;

        /// <summary>Constructs a scene object descriptor.</summary>
        /// <param name="objectId">Unique id.</param>
        /// <param name="displayName">Display name.</param>
        /// <param name="category">Object category.</param>
        /// <param name="shape">Collision shape in the object's local frame.</param>
        /// <param name="layer">Unity-compatible layer number (0..31).</param>
        /// <param name="pose">World pose in simulation coordinates.</param>
        /// <param name="isStatic">True when the object never moves.</param>
        /// <param name="mass">Mass in kg.</param>
        public SceneObjectDescriptor(
            string objectId,
            string displayName,
            SceneObjectCategory category,
            CollisionShape shape,
            int layer,
            CorePose pose,
            bool isStatic,
            double mass)
        {
            ObjectId = objectId;
            DisplayName = displayName;
            Category = category;
            Shape = shape;
            Layer = layer;
            Pose = pose;
            IsStatic = isStatic;
            Mass = mass;
        }

        /// <summary>Returns a copy at a different world pose.</summary>
        /// <param name="pose">New world pose in simulation coordinates.</param>
        /// <returns>Updated descriptor.</returns>
        public SceneObjectDescriptor WithPose(CorePose pose) =>
            new SceneObjectDescriptor(ObjectId, DisplayName, Category, Shape, Layer, pose, IsStatic, Mass);
    }
}
