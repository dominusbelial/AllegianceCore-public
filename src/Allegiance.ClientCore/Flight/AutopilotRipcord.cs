using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Flight;

/// <summary>
/// P1144 (A-02) — the <b>player autopilot auto-ripcord</b> decision: native's
/// <c>CshipIGC::ResetWaypoint</c> (<c>src/Igc/shipIGC.cpp:4151-4172</c>) runs,
/// whenever the autopilot's plan target is set/changed, the pair
/// <c>bShouldUseRipcord(pclusterTarget)</c> (<c>:4231-4390</c>) +
/// <c>IsSafeToRipcord()</c> (<c>:4200-4229</c>), and on success asks its IGC site
/// for a ripcord — for a real player that site is
/// <c>CClientIgcSite::RequestRipcord</c> (<c>clintlib/clintlib.h:1089-1113</c>),
/// which sends <c>FM_C_RIPCORD_REQUEST</c> to the server. The port previously
/// had no such path: the desktop/browser autopilots only routed through alephs
/// (<c>Game1.FlightTargets.cs</c> <see cref="Game1.TryResolveAutopilotGoal"/>),
/// and the server runs no navigation for an ordinary player ship. This type is
/// that missing decision, shared by both client heads (it lives in
/// <c>Allegiance.ClientCore</c>, which both compile).
///
/// <para><b>The native conditions, in full.</b></para>
/// <list type="number">
/// <item><b>Autopilot.</b> <c>if (m_bAutopilot)</c> (<c>shipIGC.cpp:4153</c>) —
/// only ever called from an engaged autopilot (both heads call this from their
/// autopilot branch).</item>
/// <item><b>Destination cluster resolvable/visible.</b>
/// <c>pigc-&gt;GetCluster(this, m_commandTargets[c_cmdPlan])</c>
/// (<c>:4156</c>) is <c>pship-&gt;CanSee(pmodel) ? pmodel-&gt;GetCluster() : NULL</c>
/// (<c>igc.h:4909-4913</c>) — an unseen/unknown target has no navigable cluster
/// and nothing happens. Client side: the target object must be known to the
/// world (<see cref="RipcordFacts.TargetVisible"/>).</item>
/// <item><b>Ripcord-capable hull.</b> <c>GetHullType() != NULL &amp;&amp;
/// !HasCapability(c_habmNoRipcord)</c> (<c>:4232-4233</c>).</item>
/// <item><b>Not the same cluster.</b> <c>pcluster == pclusterShip → false</c>
/// (<c>:4234</c>).</item>
/// <item><b>A usable anchor.</b> <see cref="RipcordAnchor"/> — a friendly
/// <c>c_sabmRipcord</c> station in the target cluster or within the native
/// warp-hop bound (<c>:4300-4388</c>), or (players) a friendly/allied ship whose
/// cluster is a ripcord target (<c>:4238-4286</c>) or a friendly/allied probe
/// that <c>GetCanRipcord</c>s right now (<c>:4316-4333</c>).</item>
/// <item><b>Not carrying a flag.</b> The server refuses the whole request for a
/// flag/artifact carrier (<c>FedSrv.CPP:7720</c>) and aborts an active ripcord
/// the moment a flag is picked up (<c>ContinueRipcord</c>, <c>:13385</c>). The
/// client therefore never asks while carrying one — a doomed request that the
/// server's gate silently drops.</item>
/// <item><b>Safety.</b> <c>IsSafeToRipcord()</c> (<c>:4204-4229</c>, the shared
/// <see cref="RipcordSafety"/> core) — an unsafe ship latches a pending request
/// and re-tests every tick with a 5 s pacing (<c>:4162-4166</c>,
/// <c>:2066-2067</c>) instead of firing.</item>
/// </list>
/// <para><b>Refusal / interruption.</b> A request naming a cluster with no
/// server-valid anchor yields <c>RIPCORD_DENIED(186)</c>
/// (<c>FedSrv.CPP:13371-13376</c>); native's client shows nothing and keeps
/// autopiloting the plan, so the aleph route remains the fallback here too
/// (this decision simply returns false on subsequent frames once the latch has
/// fired). An interrupted countdown (flag pickup, anchor gone) aborts
/// server-side (<c>ContinueRipcord</c>); the autopilot's latch re-arms when the
/// ship changes sector or the target changes — native's re-check point is
/// <c>ResetWaypoint</c>, which runs on exactly those transitions.</para>
/// </summary>
public static class AutopilotRipcord
{
    /// <summary>Native's unsafe-deferral cadence: <c>m_timeRequestRipcord =
    /// GetMyLastUpdate() + 5.0f</c> (<c>shipIGC.cpp:4166</c>, re-armed in
    /// <c>PlotShipMove</c> at <c>:2067</c>).</summary>
    public const double RetrySeconds = 5.0;

    /// <summary>
    /// The static-table lookups the decision needs, resolved by the caller from
    /// its <c>ShopCatalog</c> (both heads have one). Hull capability bits gate
    /// the ripper's own hull and the friendly-ship anchor tier; station bits gate
    /// the station anchor tier; the probe table gates the probe anchor tier.
    /// </summary>
    public readonly record struct Tables(
        Func<short, short?> HullHabm,        // hull id → HabmCapabilities (null = unknown hull)
        Func<short, short> StationSabm,      // station type id → SabmCapabilities (0 = unknown)
        Func<short, DataProbeTypeIGC?> ProbeType,
        Func<short, float?> StationRadius,   // station type id → collision Radius (safety scan)
        Func<short, float?> HullLength)      // hull id → Length (safety scan radius)
    {
        public static Tables Empty { get; } = new(_ => null, _ => 0, _ => null, _ => null, _ => null);

        /// <summary>The tables both client heads resolve from their parsed
        /// <c>PCore001.igc</c> (<see cref="StaticCore"/>) — the same core the
        /// server boots, so the client's capability view matches the authority
        /// the request will be validated against.</summary>
        public static Tables From(StaticCore core) => new(
            id => core.HullTypes.TryGetValue(id, out var h) ? h.HabmCapabilities : null,
            id => core.StationTypes.TryGetValue(id, out var st) ? st.SabmCapabilities : (short)0,
            id => core.ProbeTypes.TryGetValue(id, out var pt) ? pt : null,
            id => core.StationTypes.TryGetValue(id, out var sd) ? sd.Radius : null,
            id => core.HullTypes.TryGetValue(id, out var hl) ? hl.Length : null);
    }

    /// <summary>The decision inputs — exactly native's condition set, so each
    /// one is unit-testable in isolation (<see cref="ShouldRequest(RipcordFacts)"/>).</summary>
    public readonly record struct RipcordFacts(
        short OwnCluster,
        short TargetCluster,
        bool TargetVisible,
        bool HullRipcordCapable,
        bool CarryingFlag,
        bool AnchorReachable,
        bool SafeToRipcord);

    /// <summary>
    /// Everything native checks BEFORE the dynamic safety test — the latch needs
    /// these separately so an unsafe-but-reachable target defers at the 5 s pace
    /// (native <c>:4162-4166</c>) instead of counting as "no ripcord here".
    /// <c>bShouldUseRipcord</c> legs + the server's hull/flag gates.
    /// </summary>
    public static bool EligibleIgnoringSafety(in RipcordFacts f) =>
        f.TargetVisible &&
        f.TargetCluster != f.OwnCluster &&
        f.HullRipcordCapable &&
        !f.CarryingFlag &&
        f.AnchorReachable;

    /// <summary>
    /// Native's answer at <c>shipIGC.cpp:4153-4172</c>: request a ripcord iff
    /// the autopilot target's cluster is reachable AND <c>bShouldUseRipcord</c>
    /// AND <c>IsSafeToRipcord</c>. The flag/Hull legs come from the server's own
    /// gate so an unavoidable denial is never sent.
    /// </summary>
    public static bool ShouldRequest(in RipcordFacts f) =>
        EligibleIgnoringSafety(f) && f.SafeToRipcord;

    /// <summary>A one-line reason for the console/telemetry (why not, or which
    /// native leg allowed it) — the ports' usual transition-log discipline.</summary>
    public static string Explain(in RipcordFacts f)
    {
        if (!f.TargetVisible) return "target cluster unknown/unseen (GetCluster NULL, igc.h:4909-4913)";
        if (f.TargetCluster == f.OwnCluster) return "already in the target cluster (shipIGC.cpp:4234)";
        if (!f.HullRipcordCapable) return "hull cannot ripcord (c_habmNoRipcord, :4232-4233)";
        if (f.CarryingFlag) return "carrying a flag/artifact (FedSrv.CPP:7720, :13385)";
        if (!f.AnchorReachable) return "no ripcord anchor within the warp-hop bound (:4231-4390)";
        if (!f.SafeToRipcord) return "unsafe to ripcord right now (drift-path hazard, :4204-4229)";
        return "eligible: anchor reachable and safe (shipIGC.cpp:4154-4170)";
    }

    /// <summary>
    /// Assemble <see cref="RipcordFacts"/> from the live client world + the
    /// caller's freshest own pose. <paramref name="ownPosition"/>/
    /// <paramref name="ownVelocity"/> are the LOCAL prediction (the heads have
    /// it; native's client checks its own IGC ship state), and
    /// <paramref name="gaThrust"/>/<paramref name="gaMaxSpeed"/> are the side's
    /// GA factors (native's <c>GetThrust</c>/<c>GetMaxSpeed</c> are GA-scaled).
    /// Call under the world gate.
    /// </summary>
    public static bool Observe(ClientWorld world, short myShipId,
        in Vector3 ownPosition, in Vector3 ownVelocity,
        short targetCluster, bool targetVisible,
        in DataHullTypeIGC ownHull, float gaThrust, float gaMaxSpeed,
        in Tables tables, double nowSeconds, out RipcordFacts facts)
    {
        facts = default;
        if (!world.Ships.TryGetValue(myShipId, out var me)) return false;
        short ownCluster = me.SectorId;
        float ripcordSpeed = ownHull.RipcordSpeed;
        bool canRipcord = !ownHull.HasCapability(DataHullTypeIGC.HabmNoRipcord);

        facts = new RipcordFacts(
            ownCluster,
            targetCluster,
            targetVisible,
            canRipcord,
            me.CarriedFlagSideId >= 0,   // -1 = none; -2 = artifact (ShipEntity doc)
            AnchorReachable: canRipcord && ownCluster != targetCluster
                && HasAnchor(world, myShipId, me, ownCluster, targetCluster, ownHull, ripcordSpeed, tables, nowSeconds),
            SafeToRipcord: canRipcord && IsSafeToRipcord(world, me, ownPosition, ownVelocity, ownHull, gaThrust, gaMaxSpeed, tables, ripcordSpeed));
        return true;
    }

    /// <summary>
    /// <c>bShouldUseRipcord</c>'s player search (<c>shipIGC.cpp:4231-4390</c>)
    /// over the client's known warp graph and models, through the shared
    /// <see cref="RipcordAnchor"/> walk. The client is a PLAYER mission, so all
    /// three tiers apply — the station tier, the friendly-ship
    /// <c>GetRipcordCluster</c> tier (<c>clintlib.h:1050-1072</c>: the ship's
    /// last-seen cluster when its hull is a ripcord target) and the
    /// friendly/allied probe tier.
    /// </summary>
    public static bool HasAnchor(ClientWorld world, short myShipId, ShipEntity me,
        short ownCluster, short targetCluster, in DataHullTypeIGC ownHull,
        float ripcordSpeed, in Tables tables, double nowSeconds)
    {
        // bShouldUseRipcord's first leg (shipIGC.cpp:4232-4233): no hull or
        // c_habmNoRipcord → false. Kept inside the anchor test so a direct call
        // cannot bypass the native gate.
        if (ownHull.HasCapability(DataHullTypeIGC.HabmNoRipcord)) return false;
        int distance = WarpHopDistance(world, ownCluster, targetCluster);  // GetDistance(this, target, shipCluster), :4236
        if (distance == 0) return false;                                  // same cluster — nothing to cross (:4234)
        var view = new WorldAnchorView(world, myShipId, me, ownHull, ripcordSpeed, tables, nowSeconds);
        return RipcordAnchor.Find(targetCluster, distance, view) is not null;
    }

    /// <summary>Warp-hop distance over the client's known warp table (native
    /// <c>GetDistance(this, pcluster, pclusterShip)</c>, <c>shipIGC.cpp:4236</c>
    /// / <c>common.cpp:2720-2775</c>): 0 for the same cluster, the shortest
    /// number of warps otherwise, <see cref="int.MaxValue"/> when the two are
    /// disconnected (native's <c>0x7fffffff</c>).</summary>
    public static int WarpHopDistance(ClientWorld world, short from, short to)
    {
        if (from == to) return 0;
        var visited = new HashSet<short> { from };
        var frontier = new Queue<(short Cluster, int Hops)>();
        foreach (var w in world.Warps.Values)
        {
            if (w.ClusterId != from) continue;
            if (!world.Warps.TryGetValue(w.DestinationId, out var dest)) continue;
            if (visited.Add(dest.ClusterId)) frontier.Enqueue((dest.ClusterId, 1));
        }
        while (frontier.TryDequeue(out var cur))
        {
            if (cur.Cluster == to) return cur.Hops;
            foreach (var w in world.Warps.Values)
            {
                if (w.ClusterId != cur.Cluster) continue;
                if (!world.Warps.TryGetValue(w.DestinationId, out var dest)) continue;
                if (visited.Add(dest.ClusterId)) frontier.Enqueue((dest.ClusterId, cur.Hops + 1));
            }
        }
        return int.MaxValue;
    }

    /// <summary>
    /// The client <see cref="RipcordAnchor.IAnchorView"/>: station tier from the
    /// known station table + shop station capabilities; ship tier from
    /// <c>Ships</c> (friendly/allied, flying, ripcord-target hull — the client's
    /// stand-in for <c>GetRipcordCluster</c>); probe tier from <c>Probes</c>
    /// (friendly/allied, <c>Probe.CanRipcord</c>'s three legs re-stated here
    /// against the wire's deploy instant/lifespan); neighbours from the known
    /// warp table.
    /// </summary>
    private sealed class WorldAnchorView(ClientWorld world, short myShipId, ShipEntity me,
        DataHullTypeIGC ownHull, float ripcordSpeed, Tables tables, double nowSeconds)
        : RipcordAnchor.IAnchorView
    {
        private short MySide => me.SideId;
        private bool Friendly(short side) => side == MySide || world.AreAllied(MySide, side);

        public bool HasStation(short cluster)
        {
            foreach (var st in world.Stations.Values)
            {
                if (st.ClusterId != cluster || !Friendly(st.SideId)) continue;
                if ((tables.StationSabm(st.StationTypeId) & DataStationTypeIGC.SabmRipcord) != 0) return true;
            }
            return false;
        }

        public bool HasShip(short cluster)
        {
            // shipIGC.cpp:4238-4286 + clintlib.h:1050-1072: the friendly ship's
            // hull must carry the ripcord-target ability, and the cluster is its
            // last-seen flying cluster.
            short mask = ownHull.HasCapability(DataHullTypeIGC.HabmCanLtRipcord)
                ? (short)(DataHullTypeIGC.HabmIsRipcordTarget | DataHullTypeIGC.HabmIsLtRipcordTarget)
                : DataHullTypeIGC.HabmIsRipcordTarget;
            foreach (var (id, ship) in world.Ships)
            {
                if (id == myShipId || ship.SectorId != cluster) continue;
                if (!Friendly(ship.SideId) || ship.IsNotVisible || ship.StationId >= 0) continue;
                if (tables.HullHabm(ship.HullId) is { } habm && (habm & mask) == mask) return true;
            }
            return false;
        }

        public bool HasProbe(short cluster)
        {
            foreach (var probe in world.Probes.Values)
            {
                if (probe.ClusterId != cluster || !Friendly(probe.SideId)) continue;
                if (tables.ProbeType(probe.ProbetypeId) is not { } type) continue;
                // CprobeIGC::GetCanRipcord (probeigc.h:248-254 / Sim/Probe.cs)
                float delay = type.DtRipcord;
                double deployed = probe.Time0ServerSeconds;
                if (delay >= 0f && nowSeconds - deployed >= delay &&
                    nowSeconds + (ripcordSpeed + 1.0f) <= deployed + type.Lifespan) return true;
            }
            return false;
        }

        public IReadOnlyList<short> Neighbours(short cluster)
        {
            var into = new List<short>(4);
            foreach (var w in world.Warps.Values)
            {
                if (w.ClusterId != cluster) continue;
                if (world.Warps.TryGetValue(w.DestinationId, out var dest) && dest.ClusterId != cluster)
                    into.Add(dest.ClusterId);
            }
            return into;
        }
    }

    /// <summary>
    /// The client-side feed for <see cref="RipcordSafety.IsSafe"/> — native's
    /// <c>Dodge(this, NULL, &amp;state, false, tMax)</c> over the ship's own
    /// cluster (<c>common.cpp:1692-1790</c>), filtered by <c>Ignore()</c>
    /// (<c>:1642-1690</c>) as the port's NPC predicate does
    /// (<see cref="Ship.IsSafeToRipcord"/>): friendly ships in a
    /// lifepod/rescue or carrier/land-on-carrier pair are ignored; every other
    /// ship, every rock, station and probe is a candidate. Native also scans
    /// mines; the client has no mine model (the same limitation the shared
    /// client dodge feed documents), so mines are not part of this snapshot.
    /// </summary>
    public static bool IsSafeToRipcord(ClientWorld world, ShipEntity me,
        in Vector3 ownPosition, in Vector3 ownVelocity,
        in DataHullTypeIGC ownHull, float gaThrust, float gaMaxSpeed,
        in Tables tables, float ripcordSpeed)
    {
        short ownCluster = me.SectorId;
        short mySide = me.SideId;
        var hullTable = tables;
        short myHull = ownHull.HabmCapabilities;
        bool couldCollide(short hullId) =>
            hullTable.HullHabm(hullId) is { } habm &&
            ((myHull & DataHullTypeIGC.HabmLifepod) != 0 && (habm & DataHullTypeIGC.HabmRescue) != 0 ||
             (myHull & DataHullTypeIGC.HabmRescue) != 0 && (habm & DataHullTypeIGC.HabmLifepod) != 0 ||
             (myHull & DataHullTypeIGC.HabmCarrier) != 0 && (habm & DataHullTypeIGC.HabmLandOnCarrier) != 0);

        var hazards = new List<ShipDodgeLaw.Obstacle>(16);
        foreach (var (id, ship) in world.Ships)
        {
            if (id == me.ShipId || ship.SectorId != ownCluster || ship.Latest is not { } pose) continue;
            bool friendly = ship.SideId == mySide || world.AreAllied(mySide, ship.SideId);
            world.CurrentMotion(ship, pose, out var at, out var moving);
            hazards.Add(new(at, moving,
                0.5f * (tables.HullLength(ship.HullId) ?? 30f),   // 30 u ≈ a small fighter when unresolvable
                friendly && couldCollide(ship.HullId)));
        }
        foreach (var rock in world.Asteroids.Values)
        {
            if (rock.ClusterId != ownCluster || rock.Position is not { Length: 3 } p) continue;
            hazards.Add(new(new Vector3(p[0], p[1], p[2]), Vector3.Zero, rock.Radius, false));
        }
        foreach (var st in world.Stations.Values)
        {
            if (st.ClusterId != ownCluster || st.Position is not { Length: 3 } p) continue;
            hazards.Add(new(new Vector3(p[0], p[1], p[2]), Vector3.Zero,
                tables.StationRadius(st.StationTypeId) ?? 150f, false));
        }
        foreach (var probe in world.Probes.Values)
        {
            if (probe.ClusterId != ownCluster) continue;
            float radius = tables.ProbeType(probe.ProbetypeId)?.Radius ?? 0f;
            if (radius <= 0f) continue;
            hazards.Add(new(probe.Position, Vector3.Zero, radius, false));
        }

        return RipcordSafety.IsSafe(ownPosition, ownVelocity, 0.5f * ownHull.Length + 1.0f,
            ripcordSpeed, ownHull.Speed * gaMaxSpeed, ownHull.Thrust * gaThrust, ownHull.Mass,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hazards));
    }
}

/// <summary>
/// P1144 — the pacing latch behind the auto-ripcord request, the port of
/// native's <c>m_pclusterRequestRipcord</c> / <c>m_timeRequestRipcord</c>
/// (<c>shipIGC.cpp:4151-4172</c> set them; <c>:2059-2080</c> re-tests) plus the
/// once-per-waypoint cadence of <c>ResetWaypoint</c>:
/// <list type="bullet">
/// <item>the request fires <b>once</b> per (own cluster, target cluster) key —
/// native calls <c>RequestRipcord</c> once when the waypoint is set; repeating
/// it every frame would re-seed the server's countdown
/// (<c>SetRipcordModel</c> + <c>ResetRipcordTimeLeft</c>, <c>FedSrv.CPP:13346-13359</c>);</item>
/// <item>while unsafe it defers and re-tests every <see cref="AutopilotRipcord.RetrySeconds"/>
/// seconds instead of firing (<c>:4166</c>, <c>:2067</c>);</item>
/// <item>the latch re-arms when the ship warps (native re-checks at each new
/// waypoint / <c>ResetWaypoint</c>) or the target changes.</item>
/// </list>
/// </summary>
public sealed class AutopilotRipcordLatch
{
    private long _key = long.MinValue;
    private bool _sent;
    private double _retryAt = double.NegativeInfinity;

    /// <summary>True iff the caller should send <c>RIPCORD_REQUEST(target)</c>
    /// this frame. Call with the current decision; side-effect free when false.</summary>
    public bool ShouldSend(short ownCluster, short targetCluster, bool eligible, bool safe, double nowSeconds)
    {
        long key = ((long)ownCluster << 16) | (ushort)targetCluster;
        if (key != _key)
        {
            _key = key;
            _sent = false;
            _retryAt = double.NegativeInfinity;
        }
        if (_sent || !eligible) return false;
        if (!safe)
        {
            // Deferred: pace the re-test at native's 5 s (shipIGC.cpp:4166,2067).
            if (nowSeconds >= _retryAt) _retryAt = nowSeconds + AutopilotRipcord.RetrySeconds;
            return false;
        }
        _sent = true;
        return true;
    }

    /// <summary>Forget everything (a new order/engage resets native's waypoint
    /// state; also used on disengage).</summary>
    public void Reset()
    {
        _key = long.MinValue;
        _sent = false;
        _retryAt = double.NegativeInfinity;
    }
}
