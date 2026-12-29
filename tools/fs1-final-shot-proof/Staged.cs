using System.Reflection;
using Allegiance.Core.Collision;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;

/// <summary>FS2 — plays one deciding event of each kind in a running skirmish. The actors have no computer pilot, so they fly where they are sent;
/// the missile, its hit, the explosion, the building and the result are the server's own.</summary>
/// <param name="kind">clock (the time runs out, nothing to show), kill, death (the player is hit), lastlife (the player is hit and has no life left), capture, built, flag, artifact.</param>
/// <param name="elsewhere">In the enemy's sector, while the player is at home.</param>
internal sealed class Staged(string kind, bool elsewhere)
{
    private const double Fire = 9;
    private Ship? _actor, _prey;
    private Station? _goal;
    private Vector3 _way;
    private double _from;
    private Missile? _missile;
    private bool _done, _said;
    private float _last;

    /// <returns>True when the match is decided.</returns>
    public bool Step(Server server, short me)
    {
        if (Over(server)) return true;
        var own = server.Ships.First(s => s.Ship.Id == me).Ship;
        var mission = own.Mission!;
        double now = mission.LastUpdate;
        if (_actor is null) { Begin(mission, own); _from = now; return false; }
        double t = now - _from;
        if (_goal is { } goal && kind != "built")
        {
            var to = goal.Center - _actor.Position;
            Fly(_actor, to, 140);
            // Its own dock may have taken it already; a base of the enemy has none for it.
            if (!_done && to.Length() < goal.Type.Radius + _actor.HullType.Length + 10) { _done = true; Arrive(mission, _actor, goal); }
        }
        else if (_prey is { } prey && kind != "built")
        {
            if (prey != own) Fly(prey, _way, 70);
            if (_actor != own) Fly(_actor, prey.Position - _actor.Position, prey != own ? 3 : (prey.Position - _actor.Position).Length() > 500 ? 150 : 5);
            if (_missile is not null) { if (_missile.OwnerSector.Models.Contains(_missile)) _last = (_missile.Position - prey.Position).Length(); else if (!_said) { _said = true; Console.WriteLine($"FS2 the missile ended {_last:0} m from its target ({prey.Fraction:0.00} left, dead {prey.Dead}, {(_missile.Position - _actor.Position).Length():0} m from its launcher)"); } }
            if (t > Fire && (_missile is null || !_missile.OwnerSector.Models.Contains(_missile))) Launch(mission, _actor, prey);
            // The other pilots of the match must not get there first.
            if (_missile is null || (_missile.Position - prey.Position).Length() > 300) prey.SetFraction(1f);
            else Weaken(mission, _actor, prey);
            if (kind == "lastlife" && t > Fire)
            {
                mission.Lives = 0;                                            // the player is the last of their side
                foreach (var mate in server.Ships.Where(s => s.Ship.SideId == own.SideId && s.Ship != own)) mate.PlayerScore.Deaths = 1;
            }
        }
        return Over(server);
    }

    private static bool Over(Server server) =>
        ((System.Collections.ICollection)typeof(Server).GetField("_decidedBy", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!).Count > 0
        || server.Missions.All(m => m.Stage != MissionStage.Started);

    private void Begin(Mission mission, Ship own)
    {
        short us = own.SideId!.Value, them = mission.Sides.First(s => s.Id != us).Id;
        var home = own.Sector!;
        var sector = elsewhere ? mission.Sectors.First(s => s != home && s.StationRuntimes.Any(b => b.SideId == them)) : home;
        // At home the player looks on: what happens is in front of their ship.
        var at = elsewhere ? Clear(sector) : own.Position;
        Vector3 ahead = elsewhere ? new(0, 0, -1) : own.Orientation.GetForward(), right = elsewhere ? new(1, 0, 0) : own.Orientation.GetRight();
        switch (kind)
        {
            case "clock":   // nobody does anything that could be shown
                _actor = own;
                mission.CountdownStart = mission.LastUpdate;
                mission.CountdownDuration = 5;
                break;
            case "kill":
                _way = right;
                _prey = Put(mission, sector, them, "Bob", at + ahead * 900 - right * 650);
                _actor = elsewhere ? Put(mission, sector, us, "Ann", at - right * 700) : own;
                break;
            case "death": case "lastlife":
                _prey = own;
                // Their hull is their pod, so nothing is left to eject in.
                if (kind == "lastlife") own.ChangeHull(mission.Core.HullTypes[mission.Sides.First(s => s.Id == us).Civilization.Lifepod]);
                _actor = Put(mission, sector, them, "Bob", at + ahead * 700 + right * 500);
                break;
            case "capture":
                _goal = sector.StationRuntimes.First(b => b.SideId == (elsewhere ? them : us) && b.Type.HasCapability(DataStationTypeIGC.SabmRestart));
                foreach (var other in mission.Sectors)
                    foreach (var spare in other.StationRuntimes.Where(b => b != _goal && b.SideId == _goal.SideId).ToArray()) other.RemoveStation(spare);
                _actor = Put(mission, sector, elsewhere ? us : them, "Ann", _goal.Center + Away(own, _goal) * (_goal.Type.Radius + 1450));
                break;
            case "flag": case "artifact":
                _goal = sector.StationRuntimes.First(b => b.SideId == (elsewhere ? them : us) && b.Type.HasCapability(DataStationTypeIGC.SabmRestart));
                _actor = Put(mission, sector, _goal.SideId, "Ann", _goal.Center + Away(own, _goal) * (_goal.Type.Radius + 1450));
                if (kind == "flag") mission.Goals.Flags = 1; else mission.Goals.Artifacts = 1;
                _actor.Flag = kind == "flag" ? (elsewhere ? us : them) : Side.ArtifactSentinelFlag;
                break;
            case "built":
                var type = mission.Core.StationTypes.Values.First(s => s.HasCapability(DataStationTypeIGC.SabmRestart) && s.HasCapability(DataStationTypeIGC.SabmFlag));
                var rock = sector.Mineable.Where(a => a.Data.HasCapability(type.AabmBuild)).MinBy(a => (At(a) - at).Length())!;
                short side = elsewhere ? them : us;
                var hull = mission.Core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmBuilder));
                _actor = _prey = Put(mission, sector, side, "Ann", At(rock) + new Vector3(0, 0, rock.Radius + 60), hull);
                var all = mission.Sectors.SelectMany(s => s.StationRuntimes).Where(s => s.Type.HasCapability(DataStationTypeIGC.SabmFlag)).ToArray();
                mission.Goals.ConquestPercentage = (short)(100 * (all.Count(s => s.SideId == side) + 1) / (all.Length + 1));
                sector.StartBuildingEffect(_actor, rock, type, mission.LastUpdate);
                break;
            default: throw new ArgumentException("--kind " + kind);
        }
        Console.WriteLine($"FS2 {kind} in sector {sector.Id}, the player is in {home.Id}");
    }

    private Vector3 Away(Ship own, Station goal) => elsewhere ? new Vector3(0.6f, 0.35f, 0.72f).Normalize() : (own.Position - goal.Center).Normalize();

    private static Ship Put(Mission mission, Sector sector, short side, string name, Vector3 at, DataHullTypeIGC? hull = null)
    {
        var type = hull ?? mission.Core.HullTypes.Values.Where(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && !h.HasCapability(DataHullTypeIGC.HabmLifepod)).MaxBy(h => h.Length)!;
        var ship = new Ship(mission.NextObjectId(), type, at, Vector3.Zero, Orientation.Identity) { SideId = side, Name = name, IsNpc = true };
        mission.PlaceShip(ship, sector);
        return ship;
    }

    /// <summary>A place with nothing near it.</summary>
    private static Vector3 Clear(Sector sector)
    {
        var random = new Random(7);
        return Enumerable.Range(0, 300).Select(_ => new Vector3(random.Next(-3000, 3000), random.Next(-1500, 1500), random.Next(-3000, 3000)))
            .MaxBy(p => Math.Min(sector.StationRuntimes.Min(s => (s.Center - p).Length() - s.Type.Radius), sector.Mineable.Select(r => (At(r) - p).Length() - r.Radius).DefaultIfEmpty(1e6f).Min()));
    }

    private static Vector3 At(Asteroid rock) => new(rock.Data.Position[0], rock.Data.Position[1], rock.Data.Position[2]);

    private static void Fly(Ship ship, Vector3 way, float speed)
    {
        if (ship.Dead || way.Length() < 1) return;
        var turned = ship.Orientation.Copy();
        turned.Set(way.Normalize());
        ship.SetOrientation(turned);
        ship.Velocity = way.Normalize() * speed;
    }

    private void Launch(Mission mission, Ship by, Ship at)
    {
        var type = mission.Core.MissileTypes.Values.Where(m => m is { Lifespan: > 6, Power: > 0 } && !m.HasCaptureCapability && !m.HasWarpBombCapability).MaxBy(m => m.TurnRate)!;
        var way = (at.Position - by.Position).Normalize();
        _missile = new Missile(mission.NextObjectId(), by.Sector!, type, by.Position + way * (by.HullType.Length + 20), way * type.InitialSpeed + by.Velocity, way, mission.LastUpdate, by, at);
        by.Sector!.Add(_missile);
        mission.Site.MissileCreatedEvent(_missile);
        Console.WriteLine($"FS2 {by.Name} fires missile type {type.ExpendableTypeId} at {(at.Position - by.Position).Length():0} m");
    }

    /// <summary>What the missile hits now goes down, and that decides the match.</summary>
    private void Weaken(Mission mission, Ship by, Ship at)
    {
        if (kind != "lastlife") mission.Goals.TeamKills = (short)(mission.Sides.First(s => s.Id == by.SideId).Kills + 1);
        at.SetFraction(0.0001f);
    }

    private void Arrive(Mission mission, Ship ship, Station goal)
    {
        if (kind != "capture")
        {
            if (ship.Flag is not null) mission.Site.DockWithStationEvent(ship, new DockStation(goal.Data));
            return;
        }
        // The steps of Sector's own when a boarding ship is at an enemy base (Sector.cs, SIM-0666).
        short old = goal.SideId;
        mission.Site.CaptureStationEvent(ship, goal);
        goal.Capture(ship.SideId!.Value);
        mission.NotifyStationVictory(goal, ship, captured: true, oldSide: old);
        mission.Site.SideLostRestartStation(mission, old);
        mission.Site.DockWithStationEvent(ship, new DockStation(goal.Data));
    }
}
