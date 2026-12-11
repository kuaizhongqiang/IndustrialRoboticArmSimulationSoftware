namespace RoboSim.Core.Numerics
{
    /// <summary>Engine-independent rigid pose. Position in meters, rotation as a unit quaternion.</summary>
    public readonly struct Pose
    {
        /// <summary>Position.</summary>
        public readonly Double3 Position;
        /// <summary>Rotation.</summary>
        public readonly QuaternionD Rotation;

        /// <summary>Constructs a pose.</summary>
        public Pose(Double3 position, QuaternionD rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        /// <summary>Identity pose at the origin.</summary>
        public static Pose Identity => new Pose(Double3.Zero, QuaternionD.Identity);
    }
}
