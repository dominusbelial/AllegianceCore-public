using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port addition (Domingo 2026-12-26), off by default (<c>hero_teams</c>). Some bombers of each side get a team of bots:
/// fighters that fly around the bomber and shoot what comes near, and nanite pilots that repair nothing else. The bomber a person
/// flies comes first, the others go to the bots' turret bombers. A person's team gathers outside the base while that bomber is still
/// docked. A team follows its bomber through alephs, replaces its losses and parts when the bomber is gone.</summary>
internal sealed partial class BotManager
{
    private const float HeroGuardRadius = 1500f, HeroLeash = 2500f, HeroRepairReach = 1200f, HeroDockRing = 700f;

    private int _heroTeams, _heroAllEscorts, _heroAllNanites, _heroEscorts, _heroNanites;
    private double _heroCheckAt = double.NegativeInfinity;

    internal readonly record struct HeroTeams(int Teams, int Escorts, int Nanites);

    internal static HeroTeams ReadHeroTeams(IDictionary<string, System.Text.Json.JsonElement> args)
    {
        int Read(string name, int standard, int most)
        {
            if (!args.TryGetValue(name, out var value)) return standard;
            if (value.ValueKind != System.Text.Json.JsonValueKind.Number || !value.TryGetInt32(out int n) || n < 0 || n > most)
                throw new ArgumentException($"spawn_scenario: {name} must be a whole number from 0 to {most}");
            return n;
        }
        return new(Read("hero_teams", 0, 20), Read("hero_escorts", 6, 20), Read("hero_nanites", 3, 20));
    }

    /// <summary>The bots of a side run in several programs that do not know each other: each brings its share of all teams.</summary>
    internal void SetHeroTeams(HeroTeams teams)
    {
        int index = Partition?.Index ?? 0, count = Partition?.Count ?? 1;
        _heroTeams = teams.Teams;
        (_heroAllEscorts, _heroAllNanites) = (teams.Teams * teams.Escorts, teams.Teams * teams.Nanites);
        _heroEscorts = HeroShare(_heroAllEscorts, index, count);
        _heroNanites = HeroShare(_heroAllNanites, index, count);
        if (teams.Teams > 0)
            Console.WriteLine($"[hero] {teams.Teams} bomber(s) of each side get {teams.Escorts} escort(s) and {teams.Nanites} nanite pilot(s); from this program {_heroEscorts} and {_heroNanites}");
    }

    internal static int HeroShare(int total, int index, int count) => total / count + (index < total % count ? 1 : 0);

    /// <summary>The team the <paramref name="n"/>th member of program <paramref name="index"/> goes to: counted on over all programs,
    /// so that the teams come out equal.</summary>
    internal static int HeroTeamOf(int total, int index, int count, int n, int teams) =>
        (Enumerable.Range(0, index).Sum(i => HeroShare(total, i, count)) + n) % teams;

    private static bool HeroPerson(ClientWorld world, ShipEntity ship) => ship.Player is { IsHuman: true } && !KnownBot(world, ship);

    /// <summary>Still a bomber that a team can serve: a person's, flying or docked, or a bot's turret bomber in flight.</summary>
    private static bool HeroBomber(ClientWorld world, ShipEntity ship, short side) =>
        ship.SideId == side && !ship.IsDead && ship.ParentId < 0
        && Catalog.RepresentativeCore().HullTypes.TryGetValue(ship.HullId, out var hull) && Showcase.ClassifyHull(hull) == Showcase.HullRole.Bomber
        && (HeroPerson(world, ship) || ship.StationId < 0 && ship.SectorId >= 0 && GunnerPolicy.TurretCapacity(hull) > 0);

    /// <summary>The bombers that get a team, the same in every program: persons first, then by number. The caller holds the gate.</summary>
    private static List<short> HeroBombers(ClientWorld world, short side, int most) =>
        [.. world.Ships.Values.Where(s => HeroBomber(world, s, side)).OrderBy(s => HeroPerson(world, s) ? 0 : 1).ThenBy(s => s.ShipId).Take(most).Select(s => s.ShipId)];

    /// <summary>Once a second: who belongs to which team. A member stays while it lives and its bomber does; only a person's bomber
    /// takes members away from a bot's.</summary>
    private void HeroTeamTick(double now)
    {
        if (_heroTeams == 0) return;
        lock (_gate)
        {
            if (now - _heroCheckAt < 1) return;
            _heroCheckAt = now;
            foreach (var side in _bots.GroupBy(b => b.Side))
            {
                if (side.FirstOrDefault(b => b.Cs is not null && IsParticipating(b))?.Cs is not { } eyes) continue;
                List<short> heroes;
                var sectors = new Dictionary<short, short>();
                bool Lives(short id) { lock (eyes.Gate) return eyes.World.Ships.TryGetValue(id, out var ship) && HeroBomber(eyes.World, ship, side.Key); }
                short? person = null;
                lock (eyes.Gate)
                {
                    heroes = HeroBombers(eyes.World, side.Key, _heroTeams);
                    foreach (short id in heroes) sectors[id] = HeroSector(eyes.World, eyes.World.Ships[id]);
                    if (heroes.Count > 0 && HeroPerson(eyes.World, eyes.World.Ships[heroes[0]])) person = heroes[0];
                }
                foreach (var bot in side)
                    if (bot.HeroShip is { } old && (!HeroServes(bot) || !Lives(old))) bot.HeroShip = null;
                if (heroes.Count == 0) continue;
                foreach (bool nanite in new[] { true, false })
                {
                    int total = nanite ? _heroNanites : _heroEscorts;
                    var free = side.Where(b => HeroServes(b) && (nanite ? IsSupport(b) && HasNanite(b) : !IsSupport(b) && IsFinaleFighter(b))).ToList();
                    int all = HeroAll(nanite), index = Partition?.Index ?? 0, count = Partition?.Count ?? 1;
                    var wanted = Enumerable.Range(0, total).Select(n => HeroTeamOf(all, index, count, n, _heroTeams))
                        .Where(team => team < heroes.Count).Select(team => heroes[team]).ToList();   // the other places stay open for the next bombers
                    foreach (var bot in free) if (bot.HeroShip is { } has) wanted.Remove(has);
                    int members = free.Count(b => b.HeroShip is not null);
                    foreach (short hero in wanted.OrderBy(h => h == person ? 0 : 1))
                    {
                        if (members >= total && hero != person) break;
                        var pick = free.Where(b => b.HeroShip is null || members >= total && b.HeroShip != person)
                            .OrderBy(b => b.HeroShip is null ? 0 : 1).ThenBy(b => CsSector(b.Cs!) == sectors[hero] ? 0 : 1).ThenBy(b => b.ShipId).FirstOrDefault();
                        if (pick is null) break;
                        if (pick.HeroShip is null) members++;
                        pick.HeroShip = hero; pick.HeroNanite = nanite; pick.TargetId = null;
                        Console.WriteLine($"[hero] {pick.Name} (ship {pick.ShipId}) side={side.Key} joins {(hero == person ? "a person's bomber" : "bomber")} {hero} as {(nanite ? "nanite pilot" : "escort")}");
                    }
                }
            }
        }
    }

    private int HeroAll(bool nanite) => nanite ? _heroAllNanites : _heroAllEscorts;

    private static bool HeroServes(ActiveBot bot)
    {
        if (bot.Cs is not { } cs || bot.IsPod || !IsParticipating(bot) || bot.FinaleBomberReserved || bot.FinaleBomberActive || bot.SupportRefitting) return false;
        lock (cs.Gate) return cs.World.Ships.TryGetValue(bot.ShipId, out var own) && own is { IsDead: false, StationId: < 0, ParentId: < 0 };
    }

    private static short HeroSector(ClientWorld world, ShipEntity hero) =>
        hero.StationId >= 0 && world.Stations.TryGetValue(hero.StationId, out var home) ? home.ClusterId : hero.SectorId;

    /// <summary>A member's place, seen from the bomber: the nanite pilots to its sides and a little behind, where the camera behind
    /// the ship shows them and their beams; the escorts on a wide ring ahead. Nobody flies between the camera and the ship.</summary>
    internal static Vector3 HeroPlace(short ship, bool nanite, float radius)
    {
        float turn = (ushort)ship * 2.3999632f;   // the golden angle: neighbours in number are far apart on the ring
        if (nanite) return new((ship & 1) == 0 ? radius + 110f : -radius - 110f, MathF.Sin(turn) * 70f, 60f + 40f * MathF.Cos(turn));
        return new(MathF.Cos(turn) * (radius + 260f), MathF.Sin(turn) * (radius + 160f), -120f - 40f * ((ushort)ship % 5));
    }

    private bool TryDriveHeroTeam(ActiveBot bot, ConnectionSession cs, double now)
    {
        HeroTeamTick(now);
        if (bot.HeroShip is not { } id || !TryCsPose(cs, bot.ShipId, out var pos, out _)) return false;
        short sector = CsSector(cs), goal;
        Vector3 at, velocity = Vector3.Zero, place;
        float radius, whole = 1f;
        List<short>? path = null;
        var enemies = new List<ShowcaseFinale.EscortEnemy>();
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(id, out var hero) || hero.IsDead) return false;
            goal = HeroSector(cs.World, hero);
            if (sector < 0 || goal < 0) return false;
            radius = HullRadius(hero.HullId);
            if (goal != sector) { path = cs.World.Graph?.FindShortestPath(sector, goal); at = place = pos; }
            else if (hero.StationId >= 0)
            {
                if (!cs.World.Stations.TryGetValue(hero.StationId, out var home) || home.Position is not { Length: 3 }) return false;
                at = Vec3(home.Position);
                var spot = HeroPlace(bot.ShipId, bot.HeroNanite, radius);
                float size = Catalog.RepresentativeCore().StationTypes.TryGetValue(home.StationTypeId, out var type) ? type.Radius : 100f;
                place = at + spot * ((size + HeroDockRing) / MathF.Max(spot.Length(), 1f));
            }
            else
            {
                if (hero.Latest is not { } pose) return false;
                at = pose.Position; velocity = pose.Velocity; whole = pose.HullFraction;
                var spot = HeroPlace(bot.ShipId, bot.HeroNanite, radius);
                place = at + pose.Orientation.GetRight() * spot.X + pose.Orientation.GetUp() * spot.Y + pose.Orientation.GetBackward() * spot.Z + velocity;
            }
            if (goal == sector && !bot.HeroNanite)
                foreach (var enemy in cs.World.Ships.Values)
                    if (enemy.SideId >= 0 && enemy.SideId != bot.Side && !cs.World.AreAllied(bot.Side, enemy.SideId) && !enemy.IsNotVisible && !enemy.IsDead && !enemy.IsGone
                        && enemy.SectorId == sector && enemy.Latest is { } e && !Catalog.IsLifepodHull(enemy.HullId))
                        enemies.Add(new(enemy.ShipId, e.Position, e.Velocity, (e.Position - at).Length() < 700f));
        }
        bot.LastCluster = sector;
        if (goal != sector)
        {
            bot.TargetId = null;
            return path is { Count: >= 2 } && TransitWarp(cs, bot, sector, path[1]);
        }
        if (bot.HeroNanite)
        {
            bot.TargetId = whole < 1f ? id : null;
            if (whole is > 0f and < 1f && (at - pos).Length() < HeroRepairReach)
                FlyRepairTarget(bot, cs, new(id, false, sector, at, velocity, radius, HullFraction: whole));
            else CombatFlyTo(bot, place, 15f, 120f, 0);
            return true;
        }
        bot.TargetId = ShowcaseFinale.EscortTarget(pos, at, enemies, HeroGuardRadius, HeroLeash);
        if (bot.TargetId is { } target) EngageShipAt(bot, cs, target, now, 0, 0);
        else CombatFlyTo(bot, place, 15f, 150f, 0);
        return true;
    }
}
