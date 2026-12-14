namespace Allegiance.Core.Sim;

/// <summary>
/// P1144 — the pure core of native <c>CshipIGC::bShouldUseRipcord</c>'s
/// ripcord-target search (<c>src/Igc/shipIGC.cpp:4231-4390</c>, the
/// <c>while (true)</c> bracket walk at <c>:4300-4388</c>): starting at the
/// target cluster, is there ANY cluster within the search bound that can
/// receive a ripcord — a friendly <c>c_sabmRipcord</c> station
/// (<c>FindTarget(this, c_ttFriendly | c_ttStation, NULL, pcluster, NULL, NULL,
/// c_sabmRipcord)</c>, <c>:4307-4311</c>), or — for a player pilot — a friendly
/// ship whose cluster is a ripcord target (<c>GetRipcordCluster</c>,
/// <c>:4238-4286</c>) or a friendly/allied probe that can ripcord right now
/// (<c>pcluster-&gt;GetProbes()</c>, <c>:4316-4333</c>).
/// <para><b>Bound (native <c>:4236</c>, <c>:4372-4373</c>).</b>
/// <c>dShip = GetDistance(this, pcluster, pclusterShip)</c> — the warp-hop
/// distance from the ship's cluster to the target. The walk starts at the
/// target cluster and only keeps expanding while <c>dShip-- &gt; 1</c>, i.e. the
/// searched set is the target cluster plus <c>dShip−1</c> warp hops around it;
/// it also stops when the frontier is empty (unreachable / disconnected).
/// <c>dShip</c> is <c>int.MaxValue</c> when the two clusters are disconnected
/// (native's <c>0x7fffffff</c>), which simply never trips the bound.</para>
/// <para><b>The three anchor tiers are the VIEW's job.</b> Native wraps the
/// ship/probe tiers in <c>if (m_pilotType &gt;= c_ptPlayer)</c>; a drone
/// (pilotType &lt; c_ptPlayer) only ever considers the station tier. The port's
/// NPC adapter (<see cref="Ship.FindRipcordAnchorCluster"/>) answers
/// <c>false</c> for <see cref="IAnchorView.HasShip"/> /
/// <see cref="IAnchorView.HasProbe"/> exactly for that reason, so NPC behaviour
/// is unchanged; the P1144 client autopilot (a player) answers all three, as
/// native does for the player's own IGC.</para>
/// </summary>
public static class RipcordAnchor
{
    /// <summary>
    /// The cluster predicates and warp graph the search walks. Implementations
    /// are snapshots (a server <c>Sector</c> graph or the client's known warp
    /// table); the search itself never mutates them.
    /// </summary>
    public interface IAnchorView
    {
        /// <summary>A friendly <c>c_sabmRipcord</c>-capable station in
        /// <paramref name="cluster"/> (<c>shipIGC.cpp:4307-4311</c>).</summary>
        bool HasStation(short cluster);

        /// <summary>A same-side/allied ship in <paramref name="cluster"/> whose
        /// hull is a ripcord target (<c>clintlib.h:1050-1072</c> for a player;
        /// a drone pilot never reaches the tier — answer <c>false</c>).</summary>
        bool HasShip(short cluster);

        /// <summary>A same-side/allied probe in <paramref name="cluster"/> for
        /// which <c>CprobeIGC::GetCanRipcord(ripcordSpeed)</c> is true
        /// (<c>shipIGC.cpp:4316-4333</c>; drone-pilot adapter answers
        /// <c>false</c>).</summary>
        bool HasProbe(short cluster);

        /// <summary>The clusters reachable in one warp from
        /// <paramref name="cluster"/> through alephs the ship can see
        /// (native <c>CanSee(w)</c>, <c>:4339-4356</c>).</summary>
        IReadOnlyList<short> Neighbours(short cluster);
    }

    /// <summary>
    /// Walk outward from <paramref name="targetCluster"/> and return the first
    /// cluster holding a usable ripcord anchor, or <c>null</c> when none is
    /// within the native bound. <paramref name="shipDistance"/> is
    /// <c>GetDistance(this, target, shipCluster)</c> (<c>:4236</c>) —
    /// <see cref="int.MaxValue"/> when disconnected.
    /// </summary>
    public static short? Find(short targetCluster, int shipDistance, IAnchorView view)
    {
        var visited = new HashSet<short> { targetCluster };
        var oneAway = new List<short>();          // native pwlOneAway — the CURRENT bracket
        var twoAway = new List<short>();          // native pwlTwoAway — the next bracket
        short cluster = targetCluster;
        int cursor = 0;

        while (true)
        {
            // FindTarget(friendly station) then, for a player, the ship tier and
            // the probe tier (:4307-4333). Any hit is a usable anchor.
            if (view.HasStation(cluster) || view.HasShip(cluster) || view.HasProbe(cluster))
                return cluster;

            // Push the destinations of this cluster's visible warps an extra jump
            // away (:4339-4356), skipping anything already visited.
            foreach (short next in view.Neighbours(cluster))
                if (visited.Add(next)) twoAway.Add(next);

            if (cursor >= oneAway.Count)
            {
                // No clusters left in this distance bracket: stop when the next
                // bracket is empty, or when the search may step no closer than
                // the ship (:4372-4373 — `dShip-- <= 1` tests the OLD value).
                if (twoAway.Count == 0 || shipDistance-- <= 1) return null;
                (oneAway, twoAway) = (twoAway, oneAway);
                twoAway.Clear();
                cursor = 0;
            }
            if (cursor >= oneAway.Count) return null;
            cluster = oneAway[cursor++];
        }
    }
}
