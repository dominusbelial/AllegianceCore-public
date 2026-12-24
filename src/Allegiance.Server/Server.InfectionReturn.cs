using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;

namespace Allegiance.Server;

/// <summary>P1168b — zombie games remember who was infected or converted until the match ends, so that leaving is no
/// cure (port-only, <c>games[].zombieMode</c>). A pilot is recognised by verified account, or by name without one.</summary>
public sealed partial class Server
{
    private sealed class InfectionReturn
    {
        public string? Account;
        public required string Name;
        /// <summary>The side this pilot was converted to, and the one they start the next match on.</summary>
        public short? HiveSide;
        public short HomeSide;
        /// <summary>The infection they left with. The clock stands still while they are away.</summary>
        public double Level;
        public short LevelHive;
        /// <summary>P1189 — that level is a cure's, on a hive ship, and <see cref="LevelHive"/> the side it leads to.</summary>
        public bool Cure;
        /// <summary>The ship that has or had it. Resuming that same ship is no return: its meter never stopped.</summary>
        public Ship? Ship;
        /// <summary>It is on a newer ship than the one they left. Docking no longer cures it.</summary>
        public bool Carried;
    }

    private readonly Dictionary<Mission, List<InfectionReturn>> _infectionReturns = new();

    private static InfectionReturn? FindReturn(List<InfectionReturn>? all, string? account, string? name) =>
        all?.Find(r => account is not null && r.Account == account)
        ?? all?.Find(r => (account is null || r.Account is null) && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    private InfectionReturn? FindReturn(Mission mission, ConnectionId? peer, string? name)
    {
        if (peer is not { } conn || !_infectionReturns.TryGetValue(mission, out var all) || _botAuthenticated.Contains(conn)) return null;
        return FindReturn(all, AccountId(conn), name ?? _peerNames.GetValueOrDefault(conn));
    }

    private InfectionReturn ReturnFor(Mission mission, string? account, string name)
    {
        if (!_infectionReturns.TryGetValue(mission, out var all)) _infectionReturns[mission] = all = [];
        if (FindReturn(all, account, name) is not { } known) all.Add(known = new InfectionReturn { Name = name });
        known.Account ??= account;
        return known;
    }

    /// <summary>The hive a converted pilot belongs to, while it still has a station; otherwise null.</summary>
    private short? HiveSeatOf(Mission mission, ConnectionId? peer, string? name) =>
        FindReturn(mission, peer, name)?.HiveSide is { } hive
        && mission.Sides.Any(s => s.Id == hive && s.Active)
        && mission.Sectors.Any(s => s.Stations.Any(st => st.SideId == hive)) ? hive : null;

    // ── leaving ──────────────────────────────────────────────────────────────

    /// <summary>A pilot is leaving their ship: a drop, a quit, a boot or a step back to the team lobby. Returns
    /// whether it is a computer pilot; those are not remembered.</summary>
    private bool NoteInfectedDeparture(ConnectionId conn)
    {
        string name = _peerNames.GetValueOrDefault(conn) ?? "";
        if (IsComputerPilot(conn, name)) return true;
        if (_peerShips.TryGetValue(conn, out var live)) NoteInfection(live.Ship, AccountId(conn), name);
        return false;
    }

    private void NoteInfection(Ship ship, string? account, string name)
    {
        if (name.Length == 0 || ship.Mission is not { } mission || InfectionOf(ship) is not { Level: > 0 } state) return;
        var pilot = ReturnFor(mission, account, name);
        (pilot.Level, pilot.LevelHive, pilot.Cure, pilot.Ship) = (state.Level, state.HiveSideId, state.Cure, ship);
        Console.WriteLine(FormattableString.Invariant(
            $"[infection] '{ConsoleText(name)}' left ship {ship.Id} at {state.Level:P0}; it waits for them until the match ends"));
    }

    /// <summary>The ship was in space for the whole grace period, so its level now is the one that counts, unless
    /// the pilot is already back in another ship.</summary>
    private void NoteGraceEnded(ParkedPeer parked)
    {
        if (parked.ComputerPilot || parked.Live.Ship.Mission is not { } mission
            || PeerOf(mission, parked.Identity?.Sub, parked.Name) is not null) return;
        NoteInfection(parked.Live.Ship, parked.Identity?.Sub, parked.Name);
    }

    private LiveShip? PeerOf(Mission mission, string? account, string name)
    {
        foreach (var (conn, live) in _peerShips)
            if (ReferenceEquals(live.Ship.Mission, mission) && (account is not null && AccountId(conn) is { } own
                    ? own == account : string.Equals(_peerNames.GetValueOrDefault(conn), name, StringComparison.OrdinalIgnoreCase)))
                return live;
        return null;
    }

    // ── coming back infected ─────────────────────────────────────────────────

    /// <summary>Once a tick: a returned pilot's infection goes on the ship they fly, and follows them from ship to
    /// ship until it fades, that ship is lost, or they join the hive.</summary>
    private void CarryInfections(Mission mission, InfectionMeter meter, double now)
    {
        if (!_infectionReturns.TryGetValue(mission, out var all)) return;
        foreach (var pilot in all)
        {
            if (pilot.Level <= 0 || PeerOf(mission, pilot.Account, pilot.Name)?.Ship is not { } ship) continue;
            // P1189 — the hive is gone and they were seated at home: nothing left to cure.
            if (ship.SideId is >= 0 && pilot.Cure != (pilot.HiveSide == ship.SideId)) { pilot.Level = 0; continue; }
            if (!pilot.Carried && ReferenceEquals(ship, pilot.Ship) && meter.Of(ship, now).Level > 0)
            {
                pilot.Level = 0;                                  // resumed in time: the meter goes on as before
                continue;
            }
            pilot.Carried = true;
            if (meter.Of(ship, now) is { Level: > 0 } state) (pilot.Level, pilot.LevelHive, pilot.Cure) = (state.Level, state.HiveSideId, state.Cure);
            else if (!ship.Dead && ship.Sector is not null && ship.StationId is null && ship.SideId is >= 0
                && !GameSettingsSafe(mission).ZombieMode!.IsImmune(ship))
            {
                meter.Restore(ship, pilot.Level, pilot.LevelHive, pilot.Cure, now);
                Console.WriteLine(FormattableString.Invariant(
                    $"[infection] '{ConsoleText(pilot.Name)}' flies again, ship {ship.Id}: {(pilot.Cure ? "the cure is still at work" : "still infected")}, {pilot.Level:P0}"));
            }
            else continue;
            pilot.Ship = ship;
        }
    }

    private InfectionReturn? CarriedOn(Ship ship) =>
        ship.Mission is { } mission && _infectionReturns.TryGetValue(mission, out var all)
            ? all.Find(r => r.Level > 0 && ReferenceEquals(r.Ship, ship)) : null;

    private bool IsCarrying(Ship ship) => CarriedOn(ship) is { Carried: true };

    /// <summary>A meter ended. Losing the ship or fading ends a remembered infection too; a dock or a new hull does
    /// not, and the pilot must not read "cured".</summary>
    private InfectionEnd EndCarriedInfection(Ship ship, InfectionEnd why)
    {
        if (CarriedOn(ship) is not { } pilot) return why;
        if (pilot.Carried && why is InfectionEnd.Docked) return InfectionEnd.ShipChanged;
        // A parked ship that drifts into its own dock is cured, as with the pilot aboard.
        if (why is not InfectionEnd.ShipChanged) (pilot.Level, pilot.Carried) = (0, false);
        return why;
    }

    // ── converted ────────────────────────────────────────────────────────────

    private void RememberConversion(Mission mission, string? account, string name, short oldSide, short hiveSide)
    {
        var pilot = ReturnFor(mission, account, name);
        if (pilot.HiveSide is null) pilot.HomeSide = GameSettingsSafe(mission).HumansVsAi?.HumanSide ?? oldSide;
        (pilot.HiveSide, pilot.Level, pilot.Carried) = (hiveSide, 0, false);
    }

    /// <summary>P1189 — cured: nothing holds them in the hive any more, and they can be infected again.</summary>
    private void RememberCure(Mission mission, string? account, string name)
    {
        var pilot = ReturnFor(mission, account, name);
        (pilot.HiveSide, pilot.Level, pilot.Carried) = (null, 0, false);
    }

    /// <summary>The human whose ship waits out the reconnect grace, unless they are already back in another one.</summary>
    private ParkedPeer? AwayPilot(Ship ship)
    {
        foreach (var parked in _parkedShips.Values)
            if (ReferenceEquals(parked.Live.Ship, ship))
                return !parked.ComputerPilot && ship.Mission is { } mission
                    && PeerOf(mission, parked.Identity?.Sub, parked.Name) is null ? parked : null;
        return null;
    }

    /// <summary>The meter filled while the pilot was away. Their ship is gone, so their seat ends now, as at the end
    /// of the grace period, and they come back to the hive, or home if it was a cure.</summary>
    private void ConvertAwayPilot(Mission mission, ParkedPeer away, short oldSide, short newSide, bool cure)
    {
        if (cure) RememberCure(mission, away.Identity?.Sub, away.Name);
        else RememberConversion(mission, away.Identity?.Sub, away.Name, oldSide, newSide);
        away.Live.LastSideId = newSide;   // P1189: the join check goes by it once a pilot is no longer remembered as converted
        AnnounceConversion(mission, away.Name, newSide, cure);
        _parkedShips.Remove(ParkedKey(mission.Cookie, away.Name));
        Interlocked.Increment(ref _reconnectExpiredTotal);
        RetireDepartedPeer(away.Live, away.Reason, away.Name);
    }

    /// <summary>The next match: converted pilots go back to the side they came from, and in Humans vs AI every human
    /// starts on the human side.</summary>
    private short SideAfterInfection(PendingRotationTail tail, ConnectionId conn, short side)
    {
        if (!GameSettingsSafe(tail.Fresh).ZombieEnabled) return side;
        string name = _peerNames.GetValueOrDefault(conn) ?? "";
        if (IsComputerPilot(conn, name)) return side;
        short home = FindReturn(tail.InfectionReturns, AccountId(conn), name) is { HiveSide: not null } pilot ? pilot.HomeSide
            : GameSettingsSafe(tail.Fresh).HumansVsAi?.HumanSide ?? side;
        return tail.FreshSideIds.Contains(home) ? home : side;
    }
}
