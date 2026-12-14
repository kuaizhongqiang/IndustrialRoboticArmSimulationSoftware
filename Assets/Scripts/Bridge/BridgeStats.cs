namespace RoboSim.Bridge
{
    /// <summary>
    /// Bridge self-check counters (M11 §5). Reported through <c>state.snapshot.bridge</c> by the App layer;
    /// the bridge never logs per message, so these counters are the only evidence of silent drops.
    /// </summary>
    public sealed class BridgeStats
    {
        /// <summary>Downstream messages successfully handed to the page host.</summary>
        public long Sent { get; private set; }

        /// <summary>Inbound messages dropped before any handler ran (malformed, unknown, unhandled).</summary>
        public long Dropped { get; private set; }

        /// <summary>Inbound messages rejected by the strict envelope parse (seven malformed classes).</summary>
        public long Malformed { get; private set; }

        /// <summary>Inbound messages whose <c>type</c> is not in the generated whitelist.</summary>
        public long Unknown { get; private set; }

        /// <summary>Downstream messages lost because no page host (<c>window.__roboBridge</c>) was attached.</summary>
        public long Unattached { get; private set; }

        internal void AddSent() => Sent++;

        internal void AddDropped() => Dropped++;

        internal void AddMalformed() => Malformed++;

        internal void AddUnknown() => Unknown++;

        internal void AddUnattached() => Unattached++;

        /// <summary>Returns a compact single-line summary for logs and HUD.</summary>
        /// <returns>Counter summary.</returns>
        public override string ToString() =>
            "sent=" + Sent + " dropped=" + Dropped + " malformed=" + Malformed +
            " unknown=" + Unknown + " unattached=" + Unattached;
    }
}
