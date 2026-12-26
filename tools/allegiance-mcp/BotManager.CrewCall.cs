using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port addition (Domingo 2026-12-26). While a person waits in the hangar in a ship with armed turrets that nobody mans, the nearest
/// fighters of the side fly home, one for each open seat. Before, a turret was manned only by a pilot who came home for another
/// reason. The boarding itself is <see cref="TryCrewPlayer"/>. ALLEGIANCE_GUNNERS=off ends both.</summary>
internal sealed partial class BotManager
{
    private double _crewCallAt = double.NegativeInfinity;

    /// <summary>Once a second: who is called home. A call ends when the person launches or the seats are taken.</summary>
    private void CrewCallTick(double now)
    {
        lock (_gate)
        {
            if (now - _crewCallAt < 1) return;
            _crewCallAt = now;
            foreach (var side in _bots.GroupBy(b => b.Side))
            {
                if (side.FirstOrDefault(b => b.Cs is not null && IsParticipating(b))?.Cs is not { } eyes) continue;
                var open = new List<(short Ship, short Station, int Seats)>();
                lock (eyes.Gate)
                {
                    foreach (var ship in eyes.World.Ships.Values)
                        if (ship.StationId >= 0 && PersonsOpenSeats(eyes.World, ship, side.Key, MissionLeader(side.Key)) is > 0 and var seats)
                            open.Add((ship.ShipId, ship.StationId, seats));
                }
                foreach (var bot in side)
                    if (bot.CrewCall is { } old && (!open.Any(o => o.Ship == old.Ship && o.Station == old.Station) || !AnswersCrewCall(bot))) bot.CrewCall = null;
                if (open.Count == 0) continue;
                var free = side.Where(b => b.CrewCall is null && AnswersCrewCall(b)).ToList();
                if (free.Count <= GunnerPolicy.Effective.MinFreePilots) continue;
                foreach (var (ship, station, seats) in open.OrderBy(o => o.Ship == MissionLeader(side.Key) ? 0 : 1).ThenBy(o => o.Ship))
                {
                    // The bots of a side run in several programs that do not know each other: each calls its share of the seats.
                    int wanted = HeroShare(seats, Partition?.Index ?? 0, Partition?.Count ?? 1) - side.Count(b => b.CrewCall?.Ship == ship);
                    if (wanted <= 0) continue;
                    var near = new List<(ActiveBot Bot, float Distance)>();
                    foreach (var bot in free)
                    {
                        if (bot.CrewCall is not null || bot.Cs is not { } cs) continue;
                        lock (cs.Gate)
                            if (DockableHomes(bot, cs).FirstOrDefault(s => s.StationId == station) is { Position: not null } home)
                                near.Add((bot, (float)FlagDistance(bot, home.ClusterId, Vec3(home.Position))));
                    }
                    foreach (var (bot, distance) in near.OrderBy(n => n.Distance).ThenBy(n => n.Bot.ShipId).Take(wanted))
                    {
                        bot.CrewCall = (ship, station);
                        bot.NextPlayerBoard = 0;
                        Console.WriteLine($"[gunner] {bot.Name} (ship {bot.ShipId}) is called home to man a turret of player ship {ship}, distance {distance:F0}");
                        if (now - bot.CrewToldAt < 60 || !IsPerson(eyes, ship)) continue;
                        bot.CrewToldAt = now;
                        bot.Cs!.SendChat("Wait for me, I am coming to man a turret.", ChatTarget.Individual, oidRecipient: ship);
                    }
                }
            }
        }
    }

    /// <summary>The armed turrets nobody mans on a person's ship of this side, or on that of a mission's leader (BM1). The caller holds the gate.</summary>
    private static int PersonsOpenSeats(ClientWorld world, ShipEntity ship, short side, short leader = -1)
    {
        var core = Catalog.RepresentativeCore();
        if (ship.SideId != side || ship.IsDead || ship.ParentId >= 0 || !HeroPerson(world, ship) && ship.ShipId != leader
            || !core.HullTypes.TryGetValue(ship.HullId, out var hull) || GunnerPolicy.TurretCapacity(hull) == 0) return 0;
        var manned = world.Ships.Values.Where(s => s.ParentId == ship.ShipId).Select(s => s.BoardTurretId).ToHashSet();
        return GunnerPolicy.OpenArmedSeats(core, hull, ship.Loadout, manned);
    }

    private static bool IsPerson(ConnectionSession eyes, short id)
    {
        lock (eyes.Gate) return eyes.World.Ships.TryGetValue(id, out var ship) && HeroPerson(eyes.World, ship);
    }

    /// <summary>In flight, a fighter and on no mission of its own.</summary>
    private static bool AnswersCrewCall(ActiveBot bot) =>
        GunnerTuneFor(bot).CrewPlayers && bot.OrderedCommand is null && bot.Lease is null && !IsSupport(bot) && IsFinaleFighter(bot)
        && GunnerPolicy.CanServeAsGunner(RoleOf(bot)) && HeroServes(bot);

    private bool TryAnswerCrewCall(ActiveBot bot, ConnectionSession cs, double now)
    {
        CrewCallTick(now);
        if (bot.CrewCall is not { } call) return false;
        DataStationIGC home;
        lock (cs.Gate) home = DockableHomes(bot, cs).FirstOrDefault(s => s.StationId == call.Station);
        if (home.Position is null) { bot.CrewCall = null; return false; }
        bot.TargetId = null;
        FlyHomeToDock(bot, cs, home, now);
        return true;
    }

    private sealed partial class ActiveBot
    {
        /// <summary>The person's docked ship whose turret this bot flies home for.</summary>
        public (short Ship, short Station)? CrewCall;
        public double CrewToldAt = double.NegativeInfinity;
    }
}
