using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>P1168 — what a full infection meter does (port-only, <c>games[].zombieMode</c>): the ship ends
/// through the ordinary kill path, and a human pilot then changes to the attacker's side.</summary>
public sealed partial class Server
{
    // The gunner whose carrier is ending through infection, while its own ejection runs.
    private Ship? _ejectingCrew;

    /// <summary>Runs after the mission update of the tick that filled the meter, never inside a loop over
    /// ships or sides: a conversion can end the match.</summary>
    private void EndInfectedShip(InfectionFull full, InfectionMeter meter)
    {
        var ship = full.Victim;
        if (ship.Mission is not { Stage: MissionStage.Started } mission || ship.Sector is not { } sector
            || ship.SideId is not { } oldSide) return;
        var pilot = ConnOf(ship);
        var away = pilot is null ? AwayPilot(ship) : null;   // P1168b: inside the reconnect grace
        string name = away?.Name ?? PeerName(ship) ?? ship.Name ?? $"Ship {ship.Id}";
        bool human = away is not null || pilot is { } peer && !IsComputerPilot(peer, name);
        string? noSeat = NoSeatOnHive(mission, full.HiveSideId);
        bool converts = human && noSeat is null;

        if (converts) meter.Converted++;
        else if (human) meter.NoSeat++;
        else meter.WouldHaveConverted++;
        string outcome = converts ? "converted" : human ? $"ship lost, pilot keeps their side ({noSeat})"
            : "would have converted (computer pilot)" + (noSeat is null ? "" : $", but {noSeat}");
        Console.WriteLine(FormattableString.Invariant(
            $"[infection] ship {ship.Id} side {oldSide} -> side {full.HiveSideId}: {outcome}, {full.Seconds:0.0}s from first hit to full; match so far {meter.Tally}"));

        var (hull, position, velocity) = (ship.HullType, ship.Position, ship.Velocity);
        KillInfectedShip(mission, ship, full.Attacker);
        if (away is not null)
        {
            if (converts && mission.Stage == MissionStage.Started) ConvertAwayPilot(mission, away, oldSide, full.HiveSideId);
            return;
        }
        // The kill can win the match, which moves every peer to the next mission.
        if (!converts || mission.Stage != MissionStage.Started || ConnOf(ship) is not { } conn
            || ship.Dead || !ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod)) return;

        // Clients draw an ejection's blast from the ship they still see on the next frame (EjectBlastCues).
        // This pod leaves the sector at once, so the server sends the blast, as for a real death.
        SendExplosionEvent(_peerShips.Where(kv => ReferenceEquals(kv.Value.Ship.Sector, sector)).Select(kv => kv.Key).ToArray(),
            hull.HasCapability(DataHullTypeIGC.HabmFighter) ? ExplosionType.SmallShip : ExplosionType.BigShip,
            sector.Id, position, velocity, hull.Length);
        ConvertPilot(mission, ship, conn, oldSide, full.HiveSideId, name);
    }

    /// <summary>The ordinary kill event. Native ends everybody aboard first (FedSrv/FedSrv.CPP:11678-11684)
    /// and a gunner always gets a pod (:11776-11779). The port's ordinary kill leaves the crew attached;
    /// changing that would change stock games, so only this path does it.</summary>
    private void KillInfectedShip(Mission mission, Ship ship, Ship attacker)
    {
        double now = mission.LastUpdate;
        // Native credits the top damage dealer, also for the crew (FedSrv.CPP:11645-11654,11683).
        var credit = ship.DamageTrack?.TopDealer is Ship top && ReferenceEquals(top.Mission, mission) ? top : attacker;
        foreach (var crew in ship.ChildShips.ToArray())
        {
            _ejectingCrew = crew;
            try { mission.Site.KillShipEvent(now, crew, credit, 1f, ship.Position, credit.Position); }
            finally { _ejectingCrew = null; }
            if (ReferenceEquals(crew.ParentShip, ship)) DetachCrew(crew, ship);   // no connection: died, not ejected
            if (mission.Stage != MissionStage.Started) return;
        }
        mission.Site.KillShipEvent(now, ship, credit, 1f, ship.Position, credit.Position);
    }

    // SetParentShip(NULL), Igc/shipIGC.cpp:3652,3681.
    private static void DetachCrew(Ship crew, Ship carrier)
    {
        carrier.Weapons.FirstOrDefault(w => ReferenceEquals(w.Gunner, crew))?.SetGunner(null);
        carrier.RemoveChildShip(crew);
        crew.ParentShip = null;
        crew.TurretId = null;
    }

    private void ConvertPilot(Mission mission, Ship ship, ConnectionId conn, short oldSide, short hiveSide, string name)
    {
        RememberConversion(mission, _peerIdentities.GetValueOrDefault(conn)?.Sub, name, oldSide, hiveSide);   // P1168b
        _podTrips.End(ship, mission.LastUpdate, "converted");
        // The old side "saw" this ship because it was its own. The status sweep of this same tick would
        // otherwise tell it which hive station the pilot is in.
        foreach (var side in mission.Sides)
        {
            ship.SideVisibility.SetSideVisibility(side.Id, false);
            _crossSideShipStatusSeen.Remove((side.Id, ship.Id));
        }
        // The client drops its map when it leaves a side, so nothing counts as already sent. Without this
        // an aleph the old side knew would stay missing when the hive finds it.
        _crossSideDiscoverySent.RemovePeer(conn);
        _stationIdentitySent.RemoveWhere(e => e.Recipient == conn);
        _crossSideMineExportSent.RemoveWhere(e => e.Recipient == conn);
        _buildingEffectExportSent.RemoveWhere(e => e.Recipient == conn);

        TryJoinSideCore(ship, hiveSide, announce: true, converting: true);

        string hive = mission.Sides.First(s => s.Id == hiveSide).Name ?? "the hive";
        TellEveryPilot(mission, $"{name} was infected and has joined {hive}.");

        // The switch skipped this check: judged before the pilot has a seat on the hive, a match against
        // computer pilots alone would end as a draw.
        if (!SideHasNonGhostPlayers(mission, oldSide))
            DeactivateSideForPeerDeparture(mission, mission.Sides.FirstOrDefault(s => s.Id == oldSide));
    }

    /// <summary>One addressed line each, as native's server notices (FedSrv/FedSrv.CPP:2525-2526). By default
    /// the port's client hides CHAT_EVERYONE in flight, also from the server.</summary>
    private void TellEveryPilot(Mission mission, string text)
    {
        foreach (var (conn, live) in _peerShips.Where(kv => ReferenceEquals(kv.Value.Ship.Mission, mission)).ToArray())
            SendBallotReply(conn, live.Ship.Id, text);
    }

    /// <summary>Why nobody can join this side now, or null. The full-team count is native's
    /// (FedSrv/fsmission.cpp:4626-4635); team balance does not stop an infection.</summary>
    private string? NoSeatOnHive(Mission mission, short hiveSide)
    {
        if (mission.Sides.FirstOrDefault(s => s.Id == hiveSide) is not { Active: true }
            || RestartStation(mission, hiveSide) is null) return "the hive has no station left";
        int seated = _peerShips.Values.Count(l => ReferenceEquals(l.Ship.Mission, mission)
            && l.Ship.SideId == hiveSide && l.PlayerScore.Deaths <= mission.Lives);
        return seated >= GameSettingsSafe(mission).MaxPlayersPerTeam ? "the hive is full" : null;
    }

    /// <summary>Bots are connections too. With a bot secret configured only that login counts (P1156); without one
    /// the names are all there is.</summary>
    private bool IsComputerPilot(ConnectionId conn, string name) =>
        string.IsNullOrEmpty(_config.BotAuthenticationSecret)
            ? IsHarnessPeer(conn, name) || _config.PlayLog.IsBot(name)
            : _botAuthenticated.Contains(conn);

    private void EndInfectionMatch(Mission mission)
    {
        if (_infection.Remove(mission, out var meter)) Console.WriteLine($"[infection] match over: {meter.Tally}");
    }
}
