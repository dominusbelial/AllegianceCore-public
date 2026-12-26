using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>FS2 — the events that can end a match: how each is described, and where one is possible now. Only reads.</summary>
public sealed partial class Server
{
    /// <summary>A ship that was lost, as it was before it became a pod or left its sector.</summary>
    private readonly record struct ShipLoss(Ship Ship, Allegiance.Core.Sim.Model? By, short Sector, Vector3 Position, Vector3 Velocity, DataHullTypeIGC Hull);
    /// <summary>The base that fell, changed hands or was built last: what <see cref="OnSideLostRestartStation"/> is called about.</summary>
    private StationVictory? _lastBaseEvent;
    /// <summary>What <see cref="OnFlagsKillsComputed"/> is told about the kill that is being counted.</summary>
    private FinalEvent? _countedKill;

    private ShipLoss LossOf(Ship ship, IModelIgc? by) => new(ship, by as Allegiance.Core.Sim.Model, ship.Sector?.Id ?? -1, ship.Position, ship.Velocity, ship.HullType);

    private FinalEvent EventOf(in ShipLoss loss, bool ejected)
    {
        var (actor, name, side) = ActorOf(loss.By);
        return new()
        {
            Kind = FinalEventKind.ShipDestroyed, Subject = loss.Ship.Id, SubjectName = NameOf(loss.Ship), Actor = actor, ActorName = name, Side = side,
            Sector = loss.Sector, Position = loss.Position, Velocity = loss.Velocity, Radius = loss.Hull.Length * 0.5f, Ejected = ejected,
            // As the death of the ship is sent (BroadcastKillShip).
            Blast = (byte)(loss.Hull.HasCapability(DataHullTypeIGC.HabmFighter) ? ExplosionType.SmallShip : ExplosionType.BigShip),
        };
    }

    private FinalEvent EventOf(FinalEventKind kind, Station station, IModelIgc? by)
    {
        var (actor, name, side) = ActorOf(by);
        return new()
        {
            Kind = kind, Subject = station.StationId, SubjectName = station.Data.Name ?? "", Actor = actor, ActorName = name, Side = side,
            Sector = station.Data.ClusterId, Position = station.Center, Radius = station.Type.Radius,
        };
    }

    private FinalEvent EventOf(StationVictory victory) => EventOf(victory.Built ? FinalEventKind.BaseBuilt
        : victory.Captured ? FinalEventKind.BaseCaptured : FinalEventKind.BaseDestroyed, victory.Station, victory.Launcher);

    private FinalEvent CarrierHome(Ship ship, short flag)
    {
        var kind = flag == Side.ArtifactSentinelFlag ? FinalEventKind.ArtifactHome : FinalEventKind.FlagHome;
        return ship.Mission?.Sectors.SelectMany(s => s.StationRuntimes).FirstOrDefault(s => s.StationId == ship.StationId) is { } station
            ? EventOf(kind, station, ship)
            : new() { Kind = kind, Actor = ship.Id, ActorName = NameOf(ship), Side = ship.SideId ?? -1, Sector = ship.Sector?.Id ?? -1, Position = ship.Position };
    }

    /// <summary>The base of this event as it was before it; one that was built as it is; null for a ship.</summary>
    private ExportStation? HomeOf(Mission mission, FinalEvent what)
    {
        if (what.OfBase && _lastBaseEvent is { } lost && lost.Station.StationId == what.Subject)
            return ExportStation.FromStation(lost.Captured && lost.OldSide >= 0 ? lost.Station.Data with { SideId = lost.OldSide } : lost.Station.Data);
        return what.Kind != FinalEventKind.ShipDestroyed && mission.Sectors.SelectMany(s => s.StationRuntimes).FirstOrDefault(s => s.StationId == what.Subject) is { } station
            ? ExportStation.FromStation(station.Data) : null;
    }

    /// <summary>A gunner counts as the ship they sit in, with their own name.</summary>
    private (short Id, string Name, short Side) ActorOf(IModelIgc? by) => by switch
    {
        Ship ship => ((ship.ParentShip ?? ship).Id, NameOf(ship), ship.SideId ?? -1),
        Station station => (-1, station.Data.Name ?? "", station.SideId),
        Mine { Launcher: Ship layer } => (-1, NameOf(layer), layer.SideId ?? -1),
        _ => (-1, "", -1),
    };

    private string NameOf(Ship ship) => PeerName(ship) ?? ship.Name ?? ship.HullType.Name ?? "";

    // ---- where a deciding event is possible now ----

    /// <summary>A side this close to its number of kills, or closer than it came in the last seconds, may win with the next ones.</summary>
    private const int KillsNear = 3;
    private const int LastPilots = 3;

    /// <summary>The sectors in which the match can end soon. Costs one look at every model; asked twice a second.</summary>
    /// <param name="killsLately">How many kills this side made in the last seconds.</param>
    internal HashSet<short> WhereTheMatchCanEnd(Mission mission, Func<Side, int> killsLately)
    {
        var where = new HashSet<short>();
        foreach (var station in mission.LastRestartBases()) where.Add(station.Data.ClusterId);
        if (mission.ConquestEnabled || mission.TerritoryEnabled) NearStationGoal(mission, where);
        var hunting = mission.KillsEnabled
            ? mission.Sides.Where(s => s.Active && mission.KillsWinGoal - s.Kills <= Math.Max(KillsNear, killsLately(s) * 3 / 2)).Select(s => s.Id).ToArray() : [];
        bool flags = mission.FlagsEnabled || mission.ArtifactEnabled;
        if (hunting.Length > 0 || flags)
            foreach (var sector in mission.Sectors)
            {
                if (hunting.Any(side => Fights(sector, side))) where.Add(sector.Id);
                else if (flags && sector.Models.Any(m => m is Ship { Flag: { } flag, SideId: { } side } && MayWinWith(mission, side, flag))) where.Add(sector.Id);
            }
        if (_zombieMode || mission.Lives != MissionDef.UnlimitedLives) LastOnes(mission, where);
        return where;
    }

    private static bool Fights(Sector sector, short side)
    {
        bool prey = false, hunter = sector.StationRuntimes.Any(s => s.SideId == side && !s.Dead);
        foreach (var model in sector.Models)
        {
            if (model is Ship { StationId: null } ship)
                if (ship.SideId == side) hunter = true;
                else prey |= ship.SideId is not null && !ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod);
            else if (model is Mine mine && mine.SideId == side || model is Probe probe && probe.SideId == side) hunter = true;
            if (prey && hunter) return true;
        }
        return false;
    }

    private static bool MayWinWith(Mission mission, short carrier, short flag)
    {
        if (mission.Sides.FirstOrDefault(s => s.Id == carrier) is not { } side) return false;
        if (flag == Side.ArtifactSentinelFlag) return mission.ArtifactEnabled && side.Artifacts + 1 >= mission.ArtifactWinGoal;
        // Without a pedestal left for that flag any delivery wins (RespawnCarriedFlag).
        return mission.FlagsEnabled && (side.Flags + 1 >= mission.FlagsWinGoal || !mission.Sectors.SelectMany(s => s.StationRuntimes)
            .Any(s => s.SideId == flag && s.Type.HasCapability(DataStationTypeIGC.SabmPedestal)));
    }

    /// <summary>One base more or less gives a side the conquest or the territory it needs (<see cref="Mission.RecomputeConquestAndTerritory"/>).</summary>
    private static void NearStationGoal(Mission mission, HashSet<short> where)
    {
        var stations = mission.Sectors.SelectMany(s => s.StationRuntimes.Where(b => !b.Dead)).ToArray();
        var counted = stations.Where(s => s.Type.HasCapability(DataStationTypeIGC.SabmFlag)).ToArray();
        int need = (50 + mission.Sectors.Count * mission.TerritoryWinThresholdPercent) / 100;
        foreach (var side in mission.Sides)
        {
            int own = counted.Count(s => s.SideId == side.Id), all = counted.Length;
            bool Wins(int mine, int total) => total > 0 && 100 * mine / total >= mission.ConquestWinThreshold;
            bool territory = mission.TerritoryEnabled && side.TerritoryCount + 1 >= need;
            if (territory || mission.ConquestEnabled && (Wins(own + 1, all) || Wins(own, all - 1)))
                foreach (var sector in mission.Sectors)
                    if (sector.StationRuntimes.Any(s => s.SideId != side.Id && !s.Dead) && sector.Models.Any(m => m is Ship { StationId: null } ship && ship.SideId == side.Id))
                        where.Add(sector.Id);
            if (territory || mission.ConquestEnabled && Wins(own + 1, all + 1))
                foreach (var sector in mission.Sectors)
                    if (sector.BuildingEffects.Any(b => b.SideId == side.Id)) where.Add(sector.Id);
        }
    }

    /// <summary>A side whose last pilots are on their last life, or are the last who are not infected.</summary>
    private void LastOnes(Mission mission, HashSet<short> where)
    {
        foreach (var side in mission.Sides)
        {
            if (!side.Active) continue;
            var pilots = _peerShips.Values.Where(p => ReferenceEquals(p.Ship.Mission, mission) && p.Ship.SideId == side.Id && !IsGhost(p)).ToArray();
            if (pilots.Length is 0 or > LastPilots || !_zombieMode && pilots.Any(p => p.PlayerScore.Deaths < mission.Lives)) continue;
            foreach (var pilot in pilots)
                if (pilot.Ship is { StationId: null, Sector: { } sector }) where.Add(sector.Id);
        }
    }
}
