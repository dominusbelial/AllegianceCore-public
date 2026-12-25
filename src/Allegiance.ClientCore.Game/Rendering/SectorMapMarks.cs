using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>SM1 — the mark to the left of a sector: where my order leads (<c>WinTrek/sectormap.cpp:1101-1108</c>).</summary>
public enum SectorOrderMark : byte { None, Queued, Accepted }

/// <summary>SM1 — the mark below a sector (<c>WinTrek/sectormap.cpp:1110-1172</c>). <see cref="Pickable"/> is a teleport target or a
/// place to build; native draws it with the picture of a ship to ripcord to.</summary>
public enum SectorReachMark : byte { None, Pickable, Ship, Station, ChosenShip, ChosenStation }

/// <summary>SM1 — what the map cannot read from the client's world, handed in by the game.</summary>
/// <param name="TeleportOpen">The teleport pane is open (native <c>ofTeleportPane</c>).</param>
/// <param name="CommandAabm">The rock a builder being ordered needs (native <c>GetCommandAsteroid</c>), 0 for none.</param>
/// <param name="InvestAabm">The rock the station being bought needs (native <c>GetInvestAsteroid</c>), 0 for none.</param>
/// <param name="RipcordSeconds">How long the own ship's ripcord takes (native <c>GetRipcordSpeed</c>).</param>
public readonly record struct SectorMapContext(bool TeleportOpen = false, short CommandAabm = 0, short InvestAabm = 0,
    float RipcordSeconds = 0f);

/// <summary>
/// SM1 — the marks of native's sector map that do not depend on how they are drawn: ships per team, ripcord targets, teleport
/// targets, build sites and orders (<c>WinTrek/sectormap.cpp:51-76,835-938,986-1033,1101-1265</c>).
/// <para>It reads only what this client was told. An enemy counts while its last status is current
/// (<see cref="ShipEntity.StatusIsCurrent"/>); the own scanner does not add to it, because native's count does not ask it.</para>
/// <para>Recounted at most every <see cref="RefreshMs"/>, or at once when a ripcord, an order or a pane changes. Allocates only
/// when the map has more sectors than before.</para>
/// </summary>
public sealed class SectorMapMarks
{
    /// <summary>Native <c>c_cSidesMax</c>.</summary>
    public const int MaxSides = 6;
    /// <summary>Native redraws the map five times a second (<c>WinTrek/sectormap.cpp:713</c>).</summary>
    public const int RefreshMs = 200;
    /// <summary>A count that keeps changing starts a new pulse only this long after the last one began.</summary>
    public const int PulseEveryMs = 1500;
    private const long Never = long.MinValue / 2;

    private readonly Dictionary<short, int> _index = [];
    private int[] _counts = [], _before = [];
    private long[] _changedAt = [];
    private SectorOrderMark[] _orders = [];
    private SectorReachMark[] _reach = [];
    private readonly Color[] _colors = new Color[MaxSides];
    private bool _filled;
    private object? _graph;
    private long _countedAt;
    private Trigger _last;

    private readonly record struct Trigger(bool Ripcording, short Ot, short Oid, SectorMapContext Context,
        QueuedCommandState? Accepted, QueuedCommandState? Queued, short Station, short? Side);

    /// <summary>The viewer's side, or -1.</summary>
    public int OwnSide { get; private set; } = -1;
    /// <summary>Teams in this game.</summary>
    public int Sides { get; private set; }
    /// <summary>The clock of the last <see cref="Update"/>, for the pictures that move.</summary>
    public long NowMs { get; private set; }
    /// <summary>How often the world was counted, for the cost proof.</summary>
    public int Refreshes { get; private set; }

    public int Count(short sector, int side) =>
        (uint)side < MaxSides && _index.TryGetValue(sector, out int i) ? _counts[i * MaxSides + side] : 0;
    public SectorOrderMark Order(short sector) => _index.TryGetValue(sector, out int i) ? _orders[i] : default;
    public SectorReachMark Reach(short sector) => _index.TryGetValue(sector, out int i) ? _reach[i] : default;
    public Color SideColor(int side) => _colors[side];
    /// <summary>Milliseconds since this count last changed; huge when it never did.</summary>
    public long SinceChange(short sector, int side) =>
        _index.TryGetValue(sector, out int i) ? NowMs - _changedAt[i * MaxSides + side] : long.MaxValue / 2;

    /// <summary>Call under the session gate, once a frame.</summary>
    public void Update(ClientWorld world, StaticCore? core, in SectorMapContext context, long nowMs)
    {
        bool backwards = nowMs < NowMs;
        NowMs = nowMs;
        ShipEntity? own = null;
        if (world.MyShipId is { } me) world.Ships.TryGetValue(me, out own);
        var anchor = world.OwnRipcordAnchor;
        // A build site and a ripcord depend on the pane or the answer of this moment; they do not wait for the next count.
        var trigger = new Trigger(anchor is not null, anchor?.Ot ?? 0, anchor?.Oid ?? 0, context, world.MyAcceptedCommand,
            world.MyQueuedCommand, own?.StationId ?? -1, world.MySideId);
        if (backwards || !ReferenceEquals(_graph, world.Graph)) { _filled = false; _graph = world.Graph; }
        if (_filled && nowMs - _countedAt < RefreshMs && trigger == _last) return;
        if (_last.Side != trigger.Side) _filled = false;   // another team: another view, nothing "changed"
        _last = trigger;
        _countedAt = nowMs;
        Refreshes++;
        Fill(world, core, context, own, anchor, nowMs);
    }

    private void Fill(ClientWorld world, StaticCore? core, in SectorMapContext context, ShipEntity? own,
        (short Ot, short Oid)? anchor, long nowMs)
    {
        _index.Clear();
        if (world.Graph is not { } graph) { _filled = false; return; }
        int sectors = graph.Clusters.Count;
        if (_orders.Length < sectors)
        {
            _counts = new int[sectors * MaxSides]; _before = new int[sectors * MaxSides]; _changedAt = new long[sectors * MaxSides];
            _orders = new SectorOrderMark[sectors]; _reach = new SectorReachMark[sectors];
            _filled = false;
        }
        for (int i = 0; i < sectors; i++) _index[graph.Clusters[i].Id] = i;
        (_counts, _before) = (_before, _counts);
        Array.Clear(_counts); Array.Clear(_orders); Array.Clear(_reach);
        Sides = 0;
        for (short side = 0; side < MaxSides; side++)
        {
            bool known = world.TryGetSideColor(side, out float r, out float g, out float b);
            _colors[side] = known ? new(r, g, b) : Color.Gray;
            if (known) Sides = side + 1;
        }
        OwnSide = world.MySideId is >= 0 and < MaxSides ? world.MySideId.Value : -1;

        if (core is not null) CountShips(world, core);
        MarkOrder(world, world.MyQueuedCommand, SectorOrderMark.Queued);
        if (MarkedOrder(world, world.MyAcceptedCommand) is { } accepted) _orders[accepted] = SectorOrderMark.Accepted;
        if (core is not null && own is not null)
        {
            if (anchor is { } target) MarkRipcord(world, core, own, target, context.RipcordSeconds);
            else if (context.TeleportOpen) MarkTeleport(world, core, own);
            else MarkBuildSites(world, context.CommandAabm != 0 ? context.CommandAabm : context.InvestAabm);
        }

        for (int i = 0; i < sectors * MaxSides; i++)
            if (!_filled) _changedAt[i] = Never;
            else if (_counts[i] != _before[i] && nowMs - _changedAt[i] >= PulseEveryMs) _changedAt[i] = nowMs;
        _filled = true;
    }

    // GetClusterPopulation, WinTrek/sectormap.cpp:51-76. Miners and builders count too. So do docked ships: native asks for neither.
    private void CountShips(ClientWorld world, StaticCore core)
    {
        foreach (var ship in new HudWorldValues<ShipEntity>(world.Ships))
        {
            // A side of 0 may only mean that nobody has said yet whose ship it is.
            if (!ship.StatusIsCurrent || !(ship.HasRealIdentity || ship.IsMine || ship.Player is not null)) continue;
            if ((uint)ship.SideId >= MaxSides || !_index.TryGetValue(ship.LastSeenSectorId, out int i)) continue;
            if (ship.State is ShipStatusMessage.StateObserver or ShipStatusMessage.StateTurret) continue;
            if (!core.HullTypes.TryGetValue(ship.HullId, out var hull) || hull.HasCapability(DataHullTypeIGC.HabmLifepod)) continue;
            _counts[i * MaxSides + ship.SideId]++;
        }
    }

    private void MarkOrder(ClientWorld world, QueuedCommandState? command, SectorOrderMark mark)
    {
        if (MarkedOrder(world, command) is { } i) _orders[i] = mark;
    }

    // HasCommandTarget, WinTrek/sectormap.cpp:919-938. A target ship is where it was last seen, also when that is no longer current.
    private int? MarkedOrder(ClientWorld world, QueuedCommandState? command)
    {
        if (command is not { } order || !world.TryCommandTarget(order, out short sector, out _)) return null;
        if (order.TargetType == IgcObjectType.Ship)
            sector = world.Ships[order.TargetId] is var ship && ship.Visible && ship.PoseSectorId is { } here ? here : ship.LastSeenSectorId;
        return _index.TryGetValue(sector, out int i) ? i : null;
    }

    // WinTrek/sectormap.cpp:986-1033 (ship targets and the chosen sector), 835-870 (stations and probes), 1110-1155 (which mark).
    private void MarkRipcord(ClientWorld world, StaticCore core, ShipEntity own, (short Ot, short Oid) anchor, float ripcordSeconds)
    {
        short mine = own.SideId;
        bool alliedRip = world.Mission?.Params?[MissionParamsMsg.BitAllowAlliedRip] ?? false;
        bool Friendly(short side) => side == mine || alliedRip && world.AreAllied(mine, side);

        short wanted = core.HullTypes.TryGetValue(own.HullId, out var hull) && hull.HasCapability(DataHullTypeIGC.HabmCanLtRipcord)
            ? (short)(DataHullTypeIGC.HabmIsRipcordTarget | DataHullTypeIGC.HabmIsLtRipcordTarget)
            : DataHullTypeIGC.HabmIsRipcordTarget;
        foreach (var ship in new HudWorldValues<ShipEntity>(world.Ships))
        {
            // GetRipcordCluster, clintlib/clintlib.h:1050-1072.
            if (ship.ShipId == own.ShipId || !ship.HasRealIdentity || !Friendly(ship.SideId)) continue;
            if (!ship.StatusIsCurrent || ship.State != ShipStatusMessage.StateFlying) continue;
            if (core.HullTypes.TryGetValue(ship.HullId, out var type) && type.HasCapability(wanted)
                && _index.TryGetValue(ship.LastSeenSectorId, out int i)) _reach[i] = SectorReachMark.Ship;
        }
        foreach (var station in new HudWorldValues<DataStationIGC>(world.Stations))
            if (Friendly(station.SideId) && core.StationTypes.TryGetValue(station.StationTypeId, out var type)
                && type.HasCapability(DataStationTypeIGC.SabmRipcord)
                && _index.TryGetValue(station.ClusterId, out int i)) _reach[i] = SectorReachMark.Station;
        // CprobeIGC::GetCanRipcord, Igc/probeigc.h:248-254: open long enough, and still there when I arrive.
        double now = world.ServerClockSeeded ? world.ClientSimulationTimeSeconds : double.NaN;
        foreach (var probe in new HudWorldValues<ProbeEntity>(world.Probes))
            if (Friendly(probe.SideId) && core.ProbeTypes.TryGetValue(probe.ProbetypeId, out var type) && type.DtRipcord >= 0f
                && now - probe.Time0ClientSeconds >= type.DtRipcord
                && now + ripcordSeconds + 1.0 <= probe.Time0ClientSeconds + type.Lifespan
                && _index.TryGetValue(probe.ClusterId, out int i)) _reach[i] = SectorReachMark.Station;

        // The chosen sector is where the target is, which need not be the sector the pilot clicked.
        short chosen = -1;
        switch ((IgcObjectType)anchor.Ot)
        {
            case IgcObjectType.Ship when world.Ships.TryGetValue(anchor.Oid, out var ship) && ship.StatusIsCurrent: chosen = ship.LastSeenSectorId; break;
            case IgcObjectType.Station when world.Stations.TryGetValue(anchor.Oid, out var station): chosen = station.ClusterId; break;
            case IgcObjectType.Probe when world.Probes.TryGetValue(anchor.Oid, out var probe): chosen = probe.ClusterId; break;
        }
        if (_index.TryGetValue(chosen, out int c))
            _reach[c] = (IgcObjectType)anchor.Ot == IgcObjectType.Ship ? SectorReachMark.ChosenShip : SectorReachMark.ChosenStation;
    }

    // WinTrek/sectormap.cpp:1156-1164 with FindFriendlyStation (:872-891): own stations only, never an ally's.
    private void MarkTeleport(ClientWorld world, StaticCore core, ShipEntity own)
    {
        if (own.StationId < 0 || !world.Stations.TryGetValue(own.StationId, out var docked)) return;
        foreach (var station in new HudWorldValues<DataStationIGC>(world.Stations))
            if (station.SideId == own.SideId && station.ClusterId != docked.ClusterId
                && core.StationTypes.TryGetValue(station.StationTypeId, out var type) && type.HasCapability(DataStationTypeIGC.SabmRestart)
                && _index.TryGetValue(station.ClusterId, out int i)) _reach[i] = SectorReachMark.Pickable;
    }

    // HasBuildableAsteroid, WinTrek/sectormap.cpp:893-917: a special rock is asked for by its speciality alone. A rock that is
    // already being built on has no abilities (Igc/asteroidigc.h:259-262).
    private void MarkBuildSites(ClientWorld world, short aabm)
    {
        if ((aabm & ~DataAsteroidIGC.AabmBuildable) != 0) aabm = (short)(aabm & ~DataAsteroidIGC.AabmBuildable);
        if (aabm == 0) return;
        foreach (var rock in new HudWorldValues<DataAsteroidIGC>(world.Asteroids))
            if (rock.HasCapability(aabm) && _index.TryGetValue(rock.ClusterId, out int i) && _reach[i] == SectorReachMark.None
                && !world.BuildingEffects.ContainsKey(rock.AsteroidId)) _reach[i] = SectorReachMark.Pickable;
    }
}
