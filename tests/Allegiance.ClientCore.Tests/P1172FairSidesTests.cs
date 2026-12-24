using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1172 — who gives up a seat after a conversion, and when a seat is filled; no server.</summary>
[Trait("Tier", "Fast")]
public sealed class P1172FairSidesPolicyTests
{
    private static BackfillPilot Bot(string name, short side = 1, string role = "fighter", bool kept = false, bool striking = false) =>
        new(name, side, true, kept, role, !kept, Striking: striking);
    private static BackfillPilot Human(string name, short side) => new(name, side, false, true, "human", false);
    private static BackfillPilot[] Team(int bots, int humans, short side) =>
        [Bot("mcp-cmd" + side, side, "commander/external", kept: true), .. Enumerable.Range(1, bots - 1).Select(i => Bot($"mcp-{side}-{i}", side)),
            .. Enumerable.Range(0, humans).Select(i => Human($"H{side}-{i}", side))];

    [Fact]
    public void The_converted_pilot_takes_the_seat_of_a_pilot_who_is_not_on_a_strike()
    {
        BackfillPilot[] hive = [Bot("cmd", kept: true), Bot("miner", role: "miner", kept: true), Bot("a", striking: true),
            Bot("b", role: "bomber"), Bot("c", role: "scout", striking: true), Human("Ann", 1)];
        Assert.Equal(["b", "a", "c"], BackfillSeats.DropOrder(hive).Select(p => p.Name));
        Assert.Equal(new(1, 1, 5, "quit", "b"), new BackfillSeats(5).Decide(1, hive, 0, 5));
        // Only commander and economy left: they stay, and the hive is one larger.
        Assert.Equal("protected", new BackfillSeats(5).Decide(1, [.. hive.Where(p => p.Protected)], 0, 2)!.Action);
    }

    [Fact]
    public void A_seat_left_by_conversion_is_filled_at_once_but_one_left_by_a_departure_is_kept()
    {
        var policy = new BackfillSeats(5);
        Assert.Null(policy.Decide(0, Team(1, 2, 0), 0, 3, nobodyMissing: true));
        Assert.Equal("join", policy.Decide(0, Team(1, 1, 0), 1, 3, nobodyMissing: true)!.Action);
        Assert.Null(policy.Decide(0, Team(2, 1, 0), 2, 3, nobodyMissing: true));

        // One leaves the game and another is converted: whose seat it is cannot be told, so it is kept.
        Assert.Null(policy.Decide(0, Team(2, 0, 0), 10, 3));
        Assert.Null(policy.Decide(0, Team(2, 0, 0), 39, 3));
        Assert.Equal("join", policy.Decide(0, Team(2, 0, 0), 40, 3)!.Action);

        // A bot that lost its connection keeps its seat for the grace, although no human is missing.
        policy = new(5);
        Assert.Null(policy.Decide(1, Team(5, 0, 1), 0, 5, nobodyMissing: true));
        Assert.Null(policy.Decide(1, Team(4, 0, 1), 1, 5, nobodyMissing: true));
        Assert.Null(policy.Decide(1, Team(4, 0, 1), 30, 5, nobodyMissing: true));
        Assert.Equal("join", policy.Decide(1, Team(4, 0, 1), 31, 5, nobodyMissing: true)!.Action);
    }

    [Fact]
    public void A_roster_caught_between_leaving_and_joining_costs_no_grace()
    {
        var policy = new BackfillSeats(5);
        Assert.Null(policy.Decide(0, Team(1, 2, 0), 0, 3, nobodyMissing: true));
        Assert.Null(policy.Decide(0, Team(1, 1, 0), 1, 3, nobodyMissing: false));     // left, not yet in the hive
        Assert.Equal("join", policy.Decide(0, Team(1, 1, 0), 1.25, 3, nobodyMissing: true)!.Action);
    }

    [Fact]
    public void No_bot_leaves_the_hive_that_a_new_human_needs_there_in_a_moment()
    {
        var policy = new BackfillSeats(5);
        Assert.Null(policy.Decide(1, Team(12, 1, 1), 0, target: 12, keep: 14));
        Assert.Equal("join", policy.Decide(1, Team(12, 1, 1), 5, target: 14, keep: 14)!.Action);
        Assert.Equal("quit", policy.Decide(1, Team(12, 1, 1), 6, target: 12, keep: 12)!.Action);   // only looked in
    }

    [Theory]
    [InlineData(8, 32, 12)]
    [InlineData(21, 32, 31)]
    [InlineData(1, 5, 4)]
    [InlineData(1, 1, 1)]
    public void The_hive_keeps_one_seat_free(int humans, int limit, int seats) =>
        Assert.Equal(seats, new HumansVsAiMode(0, 1).HiveSeats(humans, limit));
}

/// <summary>P1172 — the real driver and a real zombie server on loopback, in real time. A conversion here is the
/// server's own: an infecting hit fills the meter, the ship explodes and the server moves the pilot. Only the hit and
/// the launch before it are set by the test.</summary>
[Collection("LiveNetwork"), Trait("Tier", "Live"), Trait("Requires", "Artwork")]
public sealed class P1172FairSidesDriverTests(ITestOutputHelper output)
{
    private readonly record struct Sides(int Humans, int Filler, int HiveBots, int Converted)
    {
        public int Hive => HiveBots + Converted;
        public override string ToString() => $"{Humans} + {Filler} against {HiveBots} + {Converted}";
    }

    private sealed class Game : IAsyncDisposable
    {
        internal readonly P1156BHumansVsAiDriverTests.Match Match;
        internal readonly ConcurrentQueue<string> Hive = new();      // every bot name ever seen in the hive
        internal int Smallest = int.MaxValue, Largest, LargestHumanSide;
        private readonly short _lance;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _watch;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        internal double Seconds => _clock.Elapsed.TotalSeconds;

        internal Game(int limit = 32)
        {
            // Any stock gun plays the Lance, as in P1166's tests; the server finds the part in its own core.
            var core = Allegiance.Tools.McpSpawner.Catalog.RepresentativeCore();
            _lance = core.PartTypes.Values.Where(p => p.Type is DataPartTypeIGC.Weapon).Min(p => p.PartId);
            Match = new(new(0, 1), limit, configure: c => c.Games[0].ZombieMode = new() { Enabled = true, InfectingPartIds = [_lance] });
            _watch = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested) { Look(); await Task.Delay(20); }
            });
        }

        internal Mission Mission { get { lock (Match.Rig.Gate) return Match.Rig.Server.Missions[0]; } }

        /// <summary>Every seated player by callsign. A ship made for the next match does not carry it.</summary>
        private (string Name, Ship Ship)[] Players()
        {
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            var server = Match.Rig.Server;
            var names = (Dictionary<ConnectionId, string>)typeof(Allegiance.Server.Server).GetField("_peerNames", fields)!.GetValue(server)!;
            var ships = (System.Collections.IDictionary)typeof(Allegiance.Server.Server).GetField("_peerShips", fields)!.GetValue(server)!;
            return [.. ships.Keys.Cast<ConnectionId>().Select(c => (names.GetValueOrDefault(c, ""), ((Allegiance.Server.Server.LiveShip)ships[c]!).Ship))];
        }

        internal Ship ShipOf(string name) => Players().Single(p => p.Name == name).Ship;

        internal Sides Look()
        {
            lock (Match.Rig.Gate)
            {
                var ships = Players().Select(s => (s.Name, s.Ship.SideId)).ToArray();
                int On(short side, bool human) => ships.Count(s => s.SideId == side && Match.Humans.ContainsKey(s.Name) == human);
                foreach (var s in ships)
                    if (s.SideId == 1 && !Match.Humans.ContainsKey(s.Name) && !Hive.Contains(s.Name)) Hive.Enqueue(s.Name);
                var now = new Sides(On(0, true), On(0, false), On(1, false), On(1, true));
                (Smallest, Largest) = (Math.Min(Smallest, now.Hive), Math.Max(Largest, now.Hive));
                LargestHumanSide = Math.Max(LargestHumanSide, now.Humans + now.Filler);
                return now;
            }
        }

        /// <summary>From now on the extremes and the names are those of the step under test.</summary>
        internal void Mark() { lock (Match.Rig.Gate) { (Smallest, Largest, LargestHumanSide) = (int.MaxValue, 0, 0); Hive.Clear(); Look(); } }

        internal async Task Until(Sides want, double seconds = 60)
        {
            for (double end = Seconds + seconds; Seconds < end && Look() != want; await Task.Delay(20)) { }
            Assert.Equal(want, Look());
        }

        internal async Task Hold(Sides want, double seconds)
        {
            for (double end = Seconds + seconds; Seconds < end; await Task.Delay(50)) Assert.Equal(want, Look());
        }

        internal async Task Started() => await Match.Rig.Until(() => { lock (Match.Rig.Gate) return Mission.Stage == MissionStage.Started; }, 60);

        /// <summary>Launches this pilot and lets a hive ship land one infecting hit worth 60 % of the hull.</summary>
        internal void Infect(string name)
        {
            lock (Match.Rig.Gate)
            {
                var (server, mission) = (Match.Rig.Server, Mission);
                var victim = ShipOf(name);
                var attacker = Players().First(p => p.Ship.SideId == 1 && !Match.Humans.ContainsKey(p.Name)).Ship;
                victim.ChangeHull(mission.Core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.HasCapability(DataHullTypeIGC.HabmFighter)
                    && !h.HasCapability(DataHullTypeIGC.HabmLifepod) && !h.HasCapability(DataHullTypeIGC.HabmMiner)
                    && !h.HasCapability(DataHullTypeIGC.HabmBuilder) && h.HitPoints >= 200));
                victim.ClearLoadout();
                victim.SetFraction(1f);
                victim.StationId = null;
                mission.PlaceShip(victim, mission.Sectors[0]);
                victim.Position = new Vector3(4000, 3000, 3000);
                victim.Velocity = Vector3.Zero;
                float armour = mission.Core.Constants.DamageConstants[1][victim.HullType.DefenseType];
                victim.PendingHit = new(HitKind.Gun, null, 1, server.SimNow, _lance);
                victim.ReceiveDamage(1, 0.6f * victim.EffectiveMaxHitPoints() / armour / attacker.ExperienceMultiplier,
                    server.SimNow, victim.Position, attacker.Position, attacker);
                Assert.Equal(1, server.InfectionOf(victim).Level, 3);
            }
        }

        internal async Task Convert(string name)
        {
            Infect(name);
            await Match.Rig.Until(() => { lock (Match.Rig.Gate) return SideOf(name) == 1; }, 5);
        }

        internal short? SideOf(string name) { lock (Match.Rig.Gate) return ShipOf(name).SideId; }

        internal void EndMatch(short winner)
        {
            lock (Match.Rig.Gate)
                typeof(Allegiance.Server.Server).GetMethod("DeclareGameOver", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(Match.Rig.Server, [Mission, winner, "P1172 test"]);
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            await _watch;
            await Match.DisposeAsync();
            _stop.Dispose();
        }
    }

    private static readonly string[] Names = ["Ann", "Bob", "Cat", "Dan", "Eve", "Fay", "Gus", "Hal"];

    private async Task<Game> Begin(int humans, Sides start, int limit = 32)
    {
        Require.Artwork();
        var game = new Game(limit);
        try
        {
            await game.Match.Join(Names[..humans]);
            await game.Until(start, 120);
            await game.Started();
            Assert.True(game.Match.Manager.ZombieGame);
            return game;
        }
        catch { await game.DisposeAsync(); throw; }
    }

    private static int Filler(int humans) => Math.Max(1, 3 - humans);   // the commander always stays

    [SkippableTheory]
    [InlineData(1, 5)]
    [InlineData(3, 5)]
    [InlineData(8, 12)]
    public async Task One_conversion_at_a_time_down_to_no_human_and_then_the_next_match(int humans, int hive)
    {
        var start = new Sides(humans, Filler(humans), hive, 0);
        await using var game = await Begin(humans, start);
        output.WriteLine($"| {humans} | start | {start.Humans} + {start.Filler} | {start.HiveBots} + 0 = {hive} | |");
        string commander = game.Match.AiNames().Single(n => n.StartsWith("mcp-probe", StringComparison.Ordinal));
        for (int gone = 1; gone <= humans; gone++)
        {
            game.Mark();
            var before = game.Hive.ToHashSet();
            double at = game.Seconds;
            await game.Convert(Names[gone - 1]);
            int left = humans - gone;
            var want = new Sides(left, Filler(left), Math.Max(1, hive - gone), gone);
            await game.Until(want, 20);
            double took = game.Seconds - at;
            await game.Hold(want, 3);
            output.WriteLine($"| {humans} | {gone} converted | {want.Humans} + {want.Filler} | {want.HiveBots} + {want.Converted} = {want.Hive} | {took:F1} s |");
            Assert.InRange(game.Largest, hive, hive + 1);              // the pilot arrives, then a bot goes
            Assert.Equal(hive, game.Smallest);
            Assert.InRange(game.LargestHumanSide, 0, Math.Max(3, left + 2));
            Assert.Subset(before, game.Hive.ToHashSet());              // nobody new was brought in
            Assert.Contains(commander, game.Match.AiNames());
        }

        // The last human is gone from the human side: only bots hold it, and the match goes on.
        await game.Hold(new(0, 3, hive - humans, humans), 35);         // past the grace after a departure
        Assert.Equal(MissionStage.Started, game.Mission.Stage);
        Assert.All(game.Mission.Sides, s => Assert.True(s.Active));

        var old = game.Mission;
        game.EndMatch(1);
        await game.Match.Rig.Until(() => !ReferenceEquals(game.Mission, old), 30);
        double rotated = game.Seconds;
        await game.Until(start, 60);
        output.WriteLine($"| {humans} | next match | {start.Humans} + {start.Filler} | {start.HiveBots} + 0 = {hive} | {game.Seconds - rotated:F1} s |");
        await game.Hold(start, 5);
        Assert.Equal(0, game.Match.Rig.Server.SimPassStageFailures);
    }

    [SkippableFact]
    public async Task Five_quick_conversions_while_one_human_joins_and_another_drops_out_and_returns()
    {
        var start = new Sides(7, 1, 11, 0);
        await using var game = await Begin(7, start);
        game.Mark();
        var before = game.Hive.ToHashSet();
        foreach (string name in Names[..3]) game.Infect(name);         // all in one tick
        await game.Match.Join("Hal");                                  // the eighth: 12 seats
        foreach (string name in Names[3..5]) { game.Infect(name); await Task.Delay(400); }
        game.Match.Rig.Drop("Gus");
        await Task.Delay(8000);
        game.Match.Leave("Gus");
        await game.Match.Join("Gus");
        await game.Until(new(3, 1, 7, 5), 40);
        await game.Hold(new(3, 1, 7, 5), 35);
        output.WriteLine($"quick: {start} -> {game.Look()}; hive between {game.Smallest} and {game.Largest}; new bots in the hive: "
            + game.Hive.Except(before).Count());
        Assert.InRange(game.Largest, 12, 16);
        Assert.InRange(game.Smallest, 11, 12);
        Assert.InRange(game.Hive.Except(before).Count(), 0, 1);        // at most the one seat the eighth human brings

        // A converted pilot whose connection is lost comes back to the hive; nobody takes or loses a seat for it.
        game.Mark();
        before = game.Hive.ToHashSet();
        game.Match.Rig.Drop("Ann");
        await Task.Delay(8000);
        game.Match.Leave("Ann");
        await game.Match.JoinOn(1, "Ann");
        await game.Until(new(3, 1, 7, 5), 20);
        await game.Hold(new(3, 1, 7, 5), 30);
        Assert.Equal((11, 12), (game.Smallest, game.Largest));
        Assert.Subset(before, game.Hive.ToHashSet());

        foreach (string name in new[] { "Fay", "Gus", "Hal" }) game.Infect(name);
        await game.Until(new(0, 3, 4, 8), 40);
        await game.Hold(new(0, 3, 4, 8), 5);
        Assert.Equal(MissionStage.Started, game.Mission.Stage);
    }

    [SkippableFact]
    public async Task A_full_hive_still_takes_a_converted_pilot_and_a_cured_one_goes_back()
    {
        // Three seats a side: one stays free on both.
        await using var game = await Begin(1, new(1, 1, 2, 0), limit: 3);
        await game.Hold(new(1, 1, 2, 0), 3);
        await game.Convert("Ann");
        await game.Until(new(0, 2, 1, 1), 20);
        await game.Hold(new(0, 2, 1, 1), 3);

        // The cure itself is P1189's; this is the server's own change of side, backwards.
        lock (game.Match.Rig.Gate)
            Assert.True(game.Match.Rig.Server.TryJoinSide(game.ShipOf("Ann"), 0));
        double at = game.Seconds;
        await game.Until(new(1, 1, 2, 0), 20);
        output.WriteLine($"cured: back to {game.Look()} after {game.Seconds - at:F1} s");
        await game.Hold(new(1, 1, 2, 0), 3);
    }

    [SkippableFact]
    public async Task Two_pilots_filled_in_one_tick_at_the_limit_share_the_one_free_seat()
    {
        await using var game = await Begin(2, new(2, 1, 3, 0), limit: 4);
        game.Infect("Ann");
        game.Infect("Bob");
        await game.Until(new(1, 2, 2, 1), 20);                         // the second loses the ship and stays human
        await game.Hold(new(1, 2, 2, 1), 3);
        string left = game.SideOf("Ann") == 0 ? "Ann" : "Bob";
        await game.Convert(left);                                      // the seat is free again
        await game.Until(new(0, 3, 1, 2), 20);
    }

    [SkippableFact]
    public async Task A_pilot_on_a_strike_stays_when_another_can_go()
    {
        await using var game = await Begin(1, new(1, 2, 5, 0));
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        object Get(object bot, string name) => bot.GetType().GetField(name, fields)!.GetValue(bot)!;
        string[] order = [];
        // The driver lists a new pilot a moment after the server seats it.
        await game.Match.Rig.Until(() => (order = [.. BackfillSeats.DropOrder(game.Match.Manager.BackfillRoster([]).Pilots
            .Where(p => p.Side == 1)).Select(p => p.Name)]).Length == 4, 10);
        var bots = ((System.Collections.IEnumerable)typeof(BotManager).GetField("_bots", fields)!.GetValue(game.Match.Manager)!).Cast<object>().ToArray();
        // Everybody but the one whose turn is last is out on a strike.
        foreach (object bot in bots.Where(b => (short)Get(b, "Side") == 1 && (string)Get(b, "Name") != order[^1]))
            bot.GetType().GetField("FinaleEscort", fields)!.SetValue(bot, true);
        await game.Convert("Ann");
        await game.Until(new(0, 3, 4, 1), 20);
        Assert.DoesNotContain(order[^1], game.Match.AiNames());
        Assert.Subset(game.Match.AiNames().ToHashSet(), order[..^1].ToHashSet());
    }
}
