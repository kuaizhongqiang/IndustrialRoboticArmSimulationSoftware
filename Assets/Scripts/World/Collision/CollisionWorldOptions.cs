namespace RoboSim.World.Collision
{
    /// <summary>Collision query tuning. Defaults mirror the data dictionary simulation.json collision block.</summary>
    public sealed class CollisionWorldOptions
    {
        /// <summary>Penetration above this value counts as a collision (m); 0 = any overlap.</summary>
        public double ThresholdMeters { get; }

        /// <summary>True when self-collision queries are allowed.</summary>
        public bool EnableSelfCollision { get; }

        /// <summary>Maximum contacts reported per query (fixed buffers are allocated for this size).</summary>
        public int MaxContacts { get; }

        /// <summary>Constructs options.</summary>
        public CollisionWorldOptions(
            double thresholdMeters = 0d,
            bool enableSelfCollision = true,
            int maxContacts = 64)
        {
            ThresholdMeters = thresholdMeters;
            EnableSelfCollision = enableSelfCollision;
            MaxContacts = maxContacts > 0 ? maxContacts : 64;
        }

        /// <summary>Default options from the data dictionary.</summary>
        public static CollisionWorldOptions Default => new CollisionWorldOptions();
    }
}
