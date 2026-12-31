using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port addition (Domingo 2026-12-26), off by default (<c>hero_teams</c>). Some bombers of each side get a team of bots:
/// fighters that fly around the bomber and shoot what comes near, and nanite pilots that repair nothing else. The bomber a person
/// flies comes first, the others go to the bots' turret bombers. A person's team gathers outside the base while that bomber is still
/// docked. A team follows its bomber through alephs, replaces its losses from the sectors next to it and parts when the bomber is gone.
/// With <c>hero_wing</c> the bots' bombers fly with the bomber of a person: they wait on its way, fly around it and attack the enemy base
/// in the sector it leads them to, to the end even when it is shot down.</summary>
internal sealed partial class BotManager
{
    private const float HeroGuardRadius = 1500f, HeroLeash = 2500f, HeroRepairReach = 1200f, HeroDockRing = 700f, HeroWingAhead = 1500f, HeroWingLead = 200f, HeroWingEnters = 1200f, HeroWingSees = 6000f, HeroDangerRadius = 2500f;
    private const double HeroWingPatience = 45;

    /// <summary>Below this a repair of a bomber counts as one: smaller damage comes and goes with every bump.</summary>
    private const float BomberRepairStart = 0.97f;

    private int _heroTeams, _heroAllEscorts, _heroNanites, _heroWing;
    private readonly Dictionary<short, (double Since, bool Few, bool Most)> _heroWingAsked = [];   // since when a person's bomber is docked, and what it was told
    private double _heroCheckAt = double.NegativeInfinity;

    /// <param name="Wing">Bombers that fly together, the person's included.</param>
    internal readonly record struct HeroTeams(int Teams, int Escorts, int Nanites, int Wing = 0);

    internal static HeroTeams ReadHeroTeams(IDictionary<string, System.Text.Json.JsonElement> args)
    {
        int Read(string name, int standard, int most)
        {
            if (!args.TryGetValue(name, out var value)) return standard;
            if (value.ValueKind != System.Text.Json.JsonValueKind.Number || !value.TryGetInt32(out int n) || n < 0 || n > most)
                throw new ArgumentException($"spawn_scenario: {name} must be a whole number from 0 to {most}");
            return n;
        }
        var teams = new HeroTeams(Read("hero_teams", 0, 20), Read("hero_escorts", 6, 20), Read("hero_nanites", 3, 20), Read("hero_wing", 0, 40));
        return teams is { Wing: > 0, Teams: 0 } ? throw new ArgumentException("spawn_scenario: hero_wing needs hero_teams") : teams;
    }

    /// <summary>The bots of a side run in several programs that do not know each other: each brings its share of all teams.</summary>
    internal void SetHeroTeams(HeroTeams teams)
    {
        int index = Partition?.Index ?? 0, count = Partition?.Count ?? 1;
        _heroTeams = teams.Teams;
        _heroWing = teams.Wing;
        (_heroAllEscorts, _heroNanites) = (teams.Teams * teams.Escorts, teams.Nanites);
        if (teams.Teams > 0)
            Console.WriteLine($"[hero] {teams.Teams} bomber(s) of each side get {teams.Escorts} escort(s), from this program {HeroShare(_heroAllEscorts, index, count)}; every bomber on a run gets {teams.Nanites} nanite pilot(s), a person's one more");
    }

    internal static int HeroShare(int total, int index, int count) => total / count + (index < total % count ? 1 : 0);

    /// <summary>The team the <paramref name="n"/>th member of program <paramref name="index"/> goes to: counted on over all programs,
    /// so that the teams come out equal.</summary>
    internal static int HeroTeamOf(int total, int index, int count, int n, int teams) =>
        (Enumerable.Range(0, index).Sum(i => HeroShare(total, i, count)) + n) % teams;

    /// <summary>The nanite pilots program <paramref name="index"/> brings: <paramref name="each"/> for every bomber and one more for a person's.
    /// The first pilots of all bombers come before the second ones, and the first bomber before the others. A place belongs to the same program
    /// for as long as its bomber lives.</summary>
    internal static List<short> HeroNanitePlaces(IReadOnlyList<short> bombers, short? person, int each, int index, int count)
    {
        var places = new List<short>();
        if (each > 0)
            for (int n = 0; n <= each; n++)
                foreach (short id in bombers)
                    if ((n < each || id == person) && ((ushort)id + n) % count == index) places.Add(id);
        return places;
    }

    private static bool HeroPerson(ClientWorld world, ShipEntity ship) => ship.Player is { IsHuman: true } && !KnownBot(world, ship);

    /// <summary>Still a bomber that a team can serve: a person's, flying or docked, or a bot's turret bomber in flight.</summary>
    /// <param name="leader">BM1 — the leader of the side's bomb mission, who counts in the hangar too; -1 without one.</param>
    private static bool HeroBomber(ClientWorld world, ShipEntity ship, short side, short leader = -1) =>
        ship.SideId == side && !ship.IsDead && ship.ParentId < 0
        && Catalog.RepresentativeCore().HullTypes.TryGetValue(ship.HullId, out var hull) && Showcase.ClassifyHull(hull) == Showcase.HullRole.Bomber
        && (HeroPerson(world, ship) || ship.ShipId == leader || ship.StationId < 0 && ship.SectorId >= 0 && GunnerPolicy.TurretCapacity(hull) > 0);

    /// <summary>The bombers that get a team, the same in every program: a mission's leader, then persons, then by number. The caller holds the gate.</summary>
    internal static List<short> HeroBombers(ClientWorld world, short side, int most, short leader = -1) =>
        [.. world.Ships.Values.Where(s => HeroBomber(world, s, side, leader)).OrderBy(s => s.ShipId == leader ? 0 : HeroPerson(world, s) ? 1 : 2).ThenBy(s => s.ShipId).Take(most).Select(s => s.ShipId)];

    /// <summary>Once a second: who belongs to which team. A member stays while it lives and its bomber does; only a person's bomber
    /// takes members away from a bot's.</summary>
    private void HeroTeamTick(double now)
    {
        if (_heroTeams == 0 && !_bombMissions) return;
        lock (_gate)
        {
            if (now - _heroCheckAt < 1) return;
            _heroCheckAt = now;
            foreach (var side in _bots.GroupBy(b => b.Side))
            {
                if (side.FirstOrDefault(b => b.Cs is not null && IsParticipating(b))?.Cs is not { } eyes) continue;
                short leader = MissionLeader(side.Key);   // BM1
                int teams = _heroTeams > 0 ? _heroTeams : leader >= 0 ? 1 : 0;
                if (teams == 0 && !side.Any(b => b.HeroShip is not null)) continue;
                List<short> heroes, bombers;
                bool flown;   // the first is a person's
                var sectors = new Dictionary<short, short>();
                bool Lives(short id) { lock (eyes.Gate) return eyes.World.Ships.TryGetValue(id, out var ship) && HeroBomber(eyes.World, ship, side.Key, leader); }
                short? person = null;   // a mission's leader, or else a person: it comes before all others
                lock (eyes.Gate)
                {
                    heroes = HeroBombers(eyes.World, side.Key, teams, leader);
                    bombers = HeroBombers(eyes.World, side.Key, Math.Max(teams, HeroWingSize(side.Key, heroes.Count > 0 ? heroes[0] : (short)-1)), leader);
                    foreach (short id in bombers) sectors[id] = HeroSector(eyes.World, eyes.World.Ships[id]);
                    flown = heroes.Count > 0 && HeroPerson(eyes.World, eyes.World.Ships[heroes[0]]);
                    if (heroes.Count > 0 && (heroes[0] == leader || HeroPerson(eyes.World, eyes.World.Ships[heroes[0]]))) person = heroes[0];
                }
                foreach (var bot in side)
                    if (bot.HeroShip is { } old && (bot.HeroWing ? !HeroWingServes(bot) || old != person && bot.HeroWingBase is null : !HeroServes(bot) || !Lives(old) || _heroTeams == 0 && (leader < 0 || !bot.HeroNanite && old != leader)))
                        (bot.HeroShip, bot.HeroWing, bot.HeroWingBase) = (null, false, null);
                float Way(ActiveBot bot, short hero)   // the closest pilot goes
                {
                    if (!TryCsPose(bot.Cs!, bot.ShipId, out var here, out _)) return float.MaxValue;
                    lock (eyes.Gate) return eyes.World.Ships.TryGetValue(hero, out var ship) && ship.StationId < 0 && ship.Latest is { } pose ? (pose.Position - here).LengthSquared() : 0f;
                }
                bool Near(ActiveBot bot, short hero)
                {
                    lock (eyes.Gate)
                        return eyes.World.Ships.TryGetValue(hero, out var ship) && HeroInReach(ship.StationId >= 0,
                            eyes.World.Graph?.FindShortestPath(CsSector(bot.Cs!), sectors[hero])?.Count);
                }
                if (person is { } lead) HeroWingTick(side.Key, [.. side], eyes, lead, Near, now);
                if (heroes.Count == 0) continue;
                foreach (bool nanite in new[] { true, false })
                {
                    int all = _heroTeams == 0 ? _missionTeam.Escorts : _heroAllEscorts, index = Partition?.Index ?? 0, count = Partition?.Count ?? 1;
                    var free = side.Where(b => HeroServes(b) && (nanite ? IsSupport(b) && HasNanite(b) : !IsSupport(b) && IsFinaleFighter(b))).ToList();
                    var places = nanite ? HeroNanitePlaces(bombers, flown ? heroes[0] : null, _heroTeams == 0 ? _missionTeam.Nanites : _heroNanites, index, count) : [];
                    int total = nanite ? places.Count : HeroShare(all, index, count);
                    var wanted = nanite ? places : Enumerable.Range(0, total).Select(n => HeroTeamOf(all, index, count, n, teams))
                        .Where(team => team < heroes.Count).Select(team => heroes[team]).ToList();   // the other places stay open for the next bombers
                    foreach (var bot in free) if (bot.HeroShip is { } has) wanted.Remove(has);
                    int members = free.Count(b => b.HeroShip is not null);
                    foreach (short hero in wanted.OrderBy(h => h == person ? 0 : 1))
                    {
                        if (members >= total && hero != person) break;
                        var pick = free.Where(b => b.HeroShip is null || members >= total && b.HeroShip != person).Where(b => Near(b, hero))
                            .OrderBy(b => b.HeroShip is null ? 0 : 1).ThenBy(b => CsSector(b.Cs!) == sectors[hero] ? 0 : 1)
                            .ThenBy(b => CsSector(b.Cs!) == sectors[hero] ? Way(b, hero) : 0f).ThenBy(b => b.ShipId).FirstOrDefault();
                        if (pick is null) continue;
                        if (pick.HeroShip is null) members++;
                        pick.HeroShip = hero; pick.HeroNanite = nanite; pick.TargetId = null;
                        Console.WriteLine($"[hero] {pick.Name} (ship {pick.ShipId}) side={side.Key} joins {(hero == leader ? "the mission's bomber" : hero == person ? "a person's bomber" : "bomber")} {hero} as {(nanite ? "nanite pilot" : "escort")}");
                    }
                }
            }
        }
    }

    /// <summary>Who may still join: anybody while the bomber is docked, later only pilots of its sector and the next ones. A pilot from farther
    /// away came too late and the team flew without them (skirmish of 2026-12-26).</summary>
    /// <param name="sectors">The sectors on the way, both ends included; null when no way is known.</param>
    internal static bool HeroInReach(bool docked, int? sectors) => sectors is { } n && (docked || n <= 2);

    /// <summary>The bots' bombers join the bomber of a person, and one of them tells the person when most of them wait outside.</summary>
    private void HeroWingTick(short side, ActiveBot[] bots, ConnectionSession eyes, short lead, Func<ActiveBot, short, bool> near, double now)
    {
        int size = HeroWingSize(side, lead);
        if (size < 2) return;
        int room = HeroShare(size - 1, Partition?.Index ?? 0, Partition?.Count ?? 1) - bots.Count(b => b.HeroWing);
        foreach (var bot in bots.Where(b => b.HeroShip is null && HeroWingServes(b) && near(b, lead)).OrderBy(b => b.ShipId).Take(Math.Max(0, room)))
        {
            (bot.HeroShip, bot.HeroWing, bot.HeroNanite, bot.TargetId) = (lead, true, false, null);
            Console.WriteLine($"[hero] {bot.Name} (ship {bot.ShipId}) side={side} joins the wing of {(lead == MissionLeader(side) ? "the mission's" : "a person's")} bomber {lead}");
        }
        int here;
        short speaker;
        lock (eyes.Gate)
        {
            if (!eyes.World.Ships.TryGetValue(lead, out var ship)) return;
            if (ship.StationId < 0) { _heroWingAsked.Remove(lead); return; }
            short home = HeroSector(eyes.World, ship);
            if (!HeroPerson(eyes.World, ship)) return;   // nobody there to read it
            var wing = HeroWingShips(eyes.World, side, lead).Where(id => eyes.World.Ships[id].SectorId == home).ToList();
            here = wing.Count;
            speaker = here > 0 ? wing[0] : (short)-1;
        }
        // Each program sees the same ships; only the one whose bot speaks sends the line.
        if (!_heroWingAsked.TryGetValue(lead, out var told)) _heroWingAsked[lead] = told = (now, false, false);
        bool most = here >= size - 1 - (size - 1) / 4;
        if (here == 0 || !HeroWingSpeaks(most, now - told.Since, told.Few, told.Most) || bots.FirstOrDefault(b => b.ShipId == speaker)?.Cs is not { } cs) return;
        _heroWingAsked[lead] = (told.Since, true, most);
        cs.SendChat($"{here} bomber{(here == 1 ? " waits" : "s wait")} outside for you.", ChatTarget.Individual, oidRecipient: lead);
    }

    /// <summary>Once when most of them are there; before that once for those who came in time, so the rest is told when it comes.</summary>
    internal static bool HeroWingSpeaks(bool most, double waited, bool toldFew, bool toldMost) => !toldMost && (most || !toldFew && waited >= HeroWingPatience);

    /// <summary>The bots' bombers in flight, by number: the same order in every program. The caller holds the gate.</summary>
    private static List<short> HeroWingShips(ClientWorld world, short side, short lead) =>
        [.. world.Ships.Values.Where(s => s.ShipId != lead && s.StationId < 0 && HeroBomber(world, s, side) && !HeroPerson(world, s)).OrderBy(s => s.ShipId).Select(s => s.ShipId)];

    private int HeroWingSize(short side, short lead) => lead == MissionLeader(side) ? Math.Max(_heroWing, _missionTeam.Wing) : _heroWing;

    /// <summary>A turret bomber in flight without an order of its own. It leaves the final attack for the person's. While a mission is open the bot
    /// commander's orders to single bombers wait: the mission is its order too (BM1).</summary>
    private bool HeroWingServes(ActiveBot bot)
    {
        short leader = MissionLeader(bot.Side);
        if (bot.Cs is not { } cs || bot.IsPod || !IsParticipating(bot) || bot.ShipId == leader
            || bot.OrderedCommand is { } order && (leader < 0 || bot.PlayerOrder == order)) return false;
        lock (cs.Gate) return cs.World.Ships.TryGetValue(bot.ShipId, out var own) && own.StationId < 0 && HeroBomber(cs.World, own, bot.Side);
    }

    private static bool HeroServes(ActiveBot bot)
    {
        if (bot.Cs is not { } cs || bot.IsPod || LeadsMission(bot) || !IsParticipating(bot) || bot.FinaleBomberReserved || bot.FinaleBomberActive || bot.SupportRefitting) return false;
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

    /// <summary>The place of the <paramref name="slot"/>th bomber of a wing, seen from the first: pairs to its left and right, by turns ahead
    /// above, ahead below and beside, each wider than the one before, and all a little ahead, so that they are first through an aleph. Every turret has a free line of fire, and the first pairs are in the picture.</summary>
    internal static Vector3 HeroWingPlace(int slot, float radius)
    {
        int pair = slot / 2;
        float space = 2f * radius + 90f, side = (slot & 1) == 0 ? 1f : -1f;
        return new(side * space * (1 + pair), (pair % 3) switch { 0 => space * 0.4f, 1 => space * -0.5f, _ => 0f }, (pair % 3) switch { 0 => -space, 1 => -space * 0.3f, _ => space * 0.4f } - HeroWingLead);
    }

    /// <summary>How fast a bomber of the wing flies to be in its place without turning back: one that is <paramref name="ahead"/> of its place lets
    /// the others come, one behind it hurries. All bombers have about the same top speed, so nobody catches up with a leader who flies away.</summary>
    internal static float HeroWingSpeed(float leader, float ahead, float top) =>
        Math.Clamp(ahead > 0f ? leader - Math.Min(ahead * 0.08f, leader * 0.7f) : leader - ahead * 0.2f, 0f, top);

    private bool DriveHeroWing(ActiveBot bot, ConnectionSession cs, short lead, Vector3 pos, double now)
    {
        short sector = CsSector(cs), goal = -1;
        if (sector < 0) return false;
        short? enemyBase = null;
        Vector3 at = default, ahead = default, velocity = default, place = default;
        bool docked = false, through = false;
        List<short>? path = null;
        lock (cs.Gate)
        {
            short? Base(short where) => PickEnemyStation(cs.World.Stations.Values.Where(s => !cs.World.AreAllied(bot.Side, s.SideId)), bot.Side, where, pos);
            var hero = cs.World.Ships.TryGetValue(lead, out var found) && HeroBomber(cs.World, found, bot.Side, MissionLeader(bot.Side)) ? found : null;
            // The sector the leader took them to. From there on they need nobody: they attack until no enemy base is left in it.
            if (hero is { StationId: < 0 } && Base(hero.SectorId) is not null) bot.HeroWingBase = hero.SectorId;
            if (bot.HeroWingBase is { } old && Base(old) is null) bot.HeroWingBase = null;
            if (bot.HeroWingBase is { } attacked) goal = attacked;
            else if (hero is not null) goal = HeroNextSector(cs, hero, HeroWingSees) ?? HeroSector(cs.World, hero);
            if (goal < 0) return false;
            if (goal != sector) path = cs.World.Graph?.FindShortestPath(sector, goal);
            else if (bot.HeroWingBase is not null) enemyBase = Base(sector);
            else if (HeroSector(cs.World, hero!) != sector) through = true;
            else
            {
                int slot = Math.Max(0, HeroWingShips(cs.World, bot.Side, lead).IndexOf(bot.ShipId));
                var spot = HeroWingPlace(slot, HullRadius(hero!.HullId));
                docked = hero.StationId >= 0;
                if (docked)
                {
                    if (!cs.World.Stations.TryGetValue(hero.StationId, out var home) || home.Position is not { Length: 3 }) return false;
                    at = Vec3(home.Position);
                    ahead = HeroWingWay(cs, bot.Side, sector, at);
                    var right = (MathF.Abs(ahead.Y) < 0.9f ? new Vector3(ahead.Z, 0, -ahead.X) : new Vector3(0, -ahead.Z, ahead.Y)).Normalize();
                    var up = new Vector3(ahead.Y * right.Z - ahead.Z * right.Y, ahead.Z * right.X - ahead.X * right.Z, ahead.X * right.Y - ahead.Y * right.X);
                    float size = Catalog.RepresentativeCore().StationTypes.TryGetValue(home.StationTypeId, out var type) ? type.Radius : 100f;
                    place = at + ahead * (size + HeroWingAhead - spot.Z) + right * spot.X + up * spot.Y;
                }
                else
                {
                    if (hero.Latest is not { } pose) return false;
                    (at, velocity) = (pose.Position, pose.Velocity);
                    ahead = -pose.Orientation.GetBackward();
                    place = at + pose.Orientation.GetRight() * spot.X + pose.Orientation.GetUp() * spot.Y - ahead * spot.Z;
                }
            }
        }
        bot.LastCluster = sector;
        bot.TargetId = enemyBase;
        if (goal != sector) return path is { Count: >= 2 } && TransitWarp(cs, bot, sector, path[1]);
        if (through)   // first out of the aleph: on at half speed until the leader is out too
        {
            cs.CommandControls(new ControlData(0f, 0f, 0f, 0f), 0);
            return true;
        }
        if (enemyBase is { } target)
        {
            bot.TruceHolds = false;   // the truce keeps bots from ending a match alone; here a person led them
            EngageShipAt(bot, cs, target, now, 0, 0, stationTarget: true);
            return true;
        }
        float along = (pos - place) * ahead;
        if (docked || velocity.Length() < 10f || along < -400f || !TryCsPose(cs, bot.ShipId, out _, out var orient) || TryDodgeGoal(cs, bot, pos, out _))
        {
            CombatFlyTo(bot, docked ? place : place + velocity, 15f, 120f, 0);
            return true;
        }
        float top = Catalog.RepresentativeCore().HullTypes.TryGetValue(ActualHullId(bot), out var hull) && hull.Speed > 1f ? hull.Speed : 75f;
        var controls = AutopilotSteering.Pursue(pos, orient, place + ahead * (Math.Max(along, 0f) + 600f));
        cs.CommandControls(controls with { Throttle = 2f * HeroWingSpeed(velocity.Length(), along, top) / top - 1f }, 0);
        return true;
    }

    /// <summary>Whom the guards may go for: only ships their side sees. The server also tells the position of the others, and the AI pilot
    /// fired at a ship that was not on the player's screen (Domingo 2026-12-31).</summary>
    internal static List<ShowcaseFinale.EscortEnemy> HeroEnemies(ClientWorld world, short side, short sector, Vector3 bomber) =>
        [.. world.Ships.Values.Where(s => s.SideId >= 0 && s.SideId != side && !world.AreAllied(side, s.SideId) && s.Visible
                && s.SectorId == sector && s.Latest is not null && !Catalog.IsLifepodHull(s.HullId))
            .Select(s => new ShowcaseFinale.EscortEnemy(s.ShipId, s.Latest!.Position, s.Latest.Velocity, (s.Latest.Position - bomber).Length() < 700f))];

    /// <summary>The nearest enemy ship with people in its turrets that can reach the bomber: it does more harm than any fighter. The caller holds the gate.</summary>
    private static short? HeroDanger(ClientWorld world, List<ShowcaseFinale.EscortEnemy> enemies, Vector3 bomber)
    {
        var manned = world.Ships.Values.Where(s => s.ParentId >= 0).Select(s => s.ParentId).ToHashSet();
        return enemies.Where(e => manned.Contains(e.Id) && (e.Position - bomber).Length() < HeroDangerRadius)
            .OrderBy(e => (e.Position - bomber).LengthSquared()).Select(e => (short?)e.Id).FirstOrDefault();
    }

    /// <summary>The sector behind the aleph the leader is about to fly into, or null. The caller holds the gate.</summary>
    private static short? HeroNextSector(ConnectionSession cs, ShipEntity hero, float within)
    {
        if (hero.StationId >= 0 || hero.Latest is not { } pose || !TryBuildWarpDestMap(cs, out var exits)) return null;
        foreach (short to in exits.Values.Distinct())
            if (TryFindWarpTo(cs, hero.SectorId, to, exits, out var at, out _) && HeadsInto(pose.Position, pose.Velocity, at, within)) return to;
        return null;
    }

    /// <summary>Is a ship flying at an aleph no further away than <paramref name="within"/>? The further it is, the straighter it must fly.</summary>
    internal static bool HeadsInto(Vector3 ship, Vector3 velocity, Vector3 aleph, float within = HeroWingEnters)
    {
        var way = aleph - ship;
        float distance = way.Length(), speed = velocity.Length();
        return distance < within && speed > 20f && way * velocity > (distance < HeroWingEnters ? 0.94f : 0.995f) * distance * speed;
    }

    /// <summary>From a docked leader's base towards the aleph on the way to the nearest known enemy base, or else to the nearest aleph:
    /// there the wing waits, so that the leader flies into it. The caller holds the gate.</summary>
    private static Vector3 HeroWingWay(ConnectionSession cs, short side, short sector, Vector3 home)
    {
        var world = cs.World;
        short? next = world.Stations.Values.Where(s => s.SideId >= 0 && s.SideId != side && !world.AreAllied(side, s.SideId))
            .Select(s => world.Graph?.FindShortestPath(sector, s.ClusterId)).Where(p => p is { Count: >= 2 }).MinBy(p => p!.Count)?[1];
        Vector3? mouth = null;
        if (TryBuildWarpDestMap(cs, out var exits))
            foreach (short to in exits.Values.Distinct().Where(d => next is { } n ? d == n : d != sector).Order())
                if (TryFindWarpTo(cs, sector, to, exits, out var at, out _) && (mouth is not { } best || (at - home).Length() < (best - home).Length())) mouth = at;
        return mouth is { } m && (m - home).Length() > 1f ? (m - home).Normalize() : new Vector3(0, 0, -1);
    }

    /// <summary>The repairs of a bomber's own nanite pilots, counted and written down like all others.</summary>
    private void NoteBomberRepair(ActiveBot bot, short bomber, short sector, float hull, bool near, double now)
    {
        bot.SupportHoldSeen = now;
        if (bot.SupportHoldTarget is { } held && (held != bomber || hull >= 1f))
        {
            if (held == bomber)
            {
                SupportCompleted(bot, now - bot.SupportHoldSince);
                Console.WriteLine(FormattableString.Invariant($"[support] {bot.Name} ship={bot.ShipId} side={bot.Side} repaired=team-bomber target={bomber} seconds={now - bot.SupportHoldSince:F0} from={bot.SupportHoldLast:F3}"));
            }
            bot.SupportHoldTarget = null;
        }
        if (bot.SupportHoldTarget is not null || !near || hull is <= 0f or >= BomberRepairStart) return;
        (bot.SupportHoldTarget, bot.SupportHoldSince, bot.SupportHoldLast) = (bomber, now, hull);
        SupportStarted(bot);
        Console.WriteLine(FormattableString.Invariant($"[support] {bot.Name} ship={bot.ShipId} side={bot.Side} repair=team-bomber target={bomber} sector={sector} hull={hull:F3}"));
    }

    private bool TryDriveHeroTeam(ActiveBot bot, ConnectionSession cs, double now)
    {
        HeroTeamTick(now);
        if (bot.HeroShip is not { } id || !TryCsPose(cs, bot.ShipId, out var pos, out _)) return false;
        if (bot.HeroWing) return DriveHeroWing(bot, cs, id, pos, now);
        short sector = CsSector(cs), goal;
        Vector3 at, velocity = Vector3.Zero, place;
        float radius, whole = 1f;
        List<short>? path = null;
        var enemies = new List<ShowcaseFinale.EscortEnemy>();
        short? danger = null;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(id, out var hero) || hero.IsDead) return false;
            goal = HeroSector(cs.World, hero);
            if (sector < 0 || goal < 0) return false;
            bool waits = goal != sector && !bot.HeroNanite && HeroNextSector(cs, hero, HeroWingEnters) == sector;
            radius = HullRadius(hero.HullId);
            // The guards go in just before the bomber: whoever only follows comes out ten seconds behind it.
            if (goal == sector && !bot.HeroNanite && HeroNextSector(cs, hero, HeroWingEnters) is { } next) goal = next;
            if (waits) { goal = sector; at = place = pos; }   // first through the aleph: it does not turn back for the bomber
            else if (goal != sector) { path = cs.World.Graph?.FindShortestPath(sector, goal); at = place = pos; }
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
                enemies = HeroEnemies(cs.World, bot.Side, sector, at);
            if (goal == sector && !bot.HeroNanite) danger = HeroDanger(cs.World, enemies, at);
            if (goal == sector) place = AroundFields(pos, place, EnemyFields(cs.World, bot.Side, sector));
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
            NoteBomberRepair(bot, id, sector, whole, (at - pos).Length() < HeroRepairReach, now);
            if (whole is > 0f and < 1f && (at - pos).Length() < HeroRepairReach)
                FlyRepairTarget(bot, cs, new(id, false, sector, at, velocity, radius, HullFraction: whole));
            else if (!TryGuardFire(bot, cs, pos, sector, at, HeroRepairReach)) CombatFlyTo(bot, place, 15f, 120f, 0);
            return true;
        }
        // Half of the guards take the ship with gunners; the others keep the fighters away.
        bot.TargetId = (bot.ShipId & 1) == 0 && danger is not null ? danger : ShowcaseFinale.EscortTarget(pos, at, enemies, HeroGuardRadius, HeroLeash);
        if (bot.TargetId is { } threat) EngageShipAt(bot, cs, threat, now, 0, 0);
        else CombatFlyTo(bot, place, 15f, 150f, 0);
        return true;
    }
}
