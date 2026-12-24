using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1156b — how big the driver makes each side; no server.</summary>
[Trait("Tier", "Fast")]
public sealed class P1156BHumansVsAiSizeTests
{
    [Fact]
    public void Option_is_off_by_default_and_wrong_setups_are_refused()
    {
        static DriverOptions Parse(params string[] more) => DriverOptions.Parse(["localhost", "6073", .. more]);
        static string Refused(params string[] more) => Assert.Throws<ArgumentException>(() => Parse(more)).Message;
        Assert.Null(Parse().HumansVsAi);
        Assert.Null(Parse("--backfill-seats", "5").HumansVsAi);
        Assert.Equal(new HumansVsAiMode(0, 1, 5, 1.5, 3), Parse("--humans-vs-ai", "0:1").HumansVsAi);
        Assert.Equal(new HumansVsAiMode(1, 0, 8, 2.5, 4),
            Parse("--humans-vs-ai", "1:0", "--min-ai", "8", "--ai-ratio", "2.5", "--min-human-side", "4", "--client-version", "2.0.0").HumansVsAi);
        foreach (string sides in new[] { "0", "0:0", "1:2", "0-1", "-1:0", "a:b", "0:1:0", "" }) Assert.Contains("HUMAN_SIDE:AI_SIDE", Refused("--humans-vs-ai", sides));
        foreach (string ratio in new[] { "0", "-1", "11", "NaN", "x" }) Assert.Contains("--ai-ratio", Refused("--humans-vs-ai", "0:1", "--ai-ratio", ratio));
        Assert.Contains("--min-ai", Refused("--humans-vs-ai", "0:1", "--min-ai", "0"));
        Assert.Contains("--humans-vs-ai", Refused("--min-ai", "5"));
        Assert.Contains("--humans-vs-ai", Refused("--backfill-seats", "5", "--ai-ratio", "2"));
        Assert.Contains("--backfill-seats", Refused("--humans-vs-ai", "0:1", "--backfill-seats", "5"));
        Assert.Contains("login", Refused("--humans-vs-ai", "0:1", "--bot-names", "mcp-*"));
        Assert.Contains("one driver", Refused("--humans-vs-ai", "0:1", "--workers", "2"));
    }

    [Theory]
    [InlineData(0, 32, 5)]
    [InlineData(1, 32, 5)]
    [InlineData(3, 32, 5)]
    [InlineData(4, 32, 6)]
    [InlineData(5, 32, 8)]
    [InlineData(8, 32, 12)]
    [InlineData(21, 32, 32)]
    [InlineData(30, 32, 32)]
    [InlineData(0, 4, 4)]
    public void AI_side_is_the_larger_of_the_minimum_and_the_share_and_never_over_the_limit(int humans, int limit, int seats) =>
        Assert.Equal(seats, new HumansVsAiMode(0, 1).AiSeats(humans, limit));

    [Fact]
    public void Rounding_and_the_free_seat_on_the_human_side()
    {
        Assert.Equal(11, new HumansVsAiMode(0, 1, 1, 1.1).AiSeats(10, 100));      // not 12 from 11.000000000000002
        Assert.Equal(3, new HumansVsAiMode(0, 1).HumanSideSeats(32));
        Assert.Equal(2, new HumansVsAiMode(0, 1).HumanSideSeats(3));              // else no human could ever get in
        Assert.Equal(1, new HumansVsAiMode(0, 1).HumanSideSeats(1));
    }

    [Fact]
    public void Human_count_follows_a_rise_after_five_seconds_and_a_fall_after_thirty()
    {
        var count = new SteadyHumanCount();
        Assert.Equal(3, count.Update(3, 0));                    // the first look counts at once
        Assert.Equal(3, count.Update(4, 10));
        Assert.Equal(3, count.Update(3, 14));                   // looked in for four seconds
        Assert.Equal(3, count.Update(4, 15));
        Assert.Equal(4, count.Update(4, 20));
        Assert.Equal(4, count.Update(2, 30));                   // two drop, one returns, one stays away
        Assert.Equal(4, count.Update(3, 45));
        Assert.Equal(4, count.Update(2, 50));
        Assert.Equal(3, count.Update(2, 60));                   // only the level that held for all thirty seconds
        Assert.Equal(3, count.Update(3, 61));                   // and back: nothing to do
        Assert.Equal(3, count.Update(2, 70));
        count.NewMatch();                                       // the grace starts again in the new roster
        Assert.Equal(3, count.Update(2, 101));
        Assert.Equal(2, count.Update(2, 131));
    }

    [Fact]
    public void A_raised_target_is_filled_at_once_but_a_lost_bot_still_waits_out_the_grace()
    {
        static BackfillPilot[] Bots(int n) => [.. Enumerable.Range(0, n).Select(i => new BackfillPilot($"mcp-{i}", 1, true, i == 0, "fighter", true))];
        var policy = new BackfillSeats(5);
        Assert.Null(policy.Decide(1, Bots(5), 0, 5));
        Assert.Equal("join", policy.Decide(1, Bots(5), 1, 7)!.Action);
        Assert.Equal("join", policy.Decide(1, Bots(6), 2, 7)!.Action);
        Assert.Null(policy.Decide(1, Bots(7), 3, 7));
        Assert.Null(policy.Decide(1, Bots(6), 4, 7));
        Assert.Null(policy.Decide(1, Bots(6), 33, 7));
        Assert.Equal("join", policy.Decide(1, Bots(6), 34, 7)!.Action);
        Assert.Equal(new(1, 0, 7, "quit", "mcp-1"), policy.Decide(1, Bots(7), 35, 5));
        Assert.Equal("protected", policy.Decide(1, [new("mcp-cmd", 1, true, true, "commander/external", false)], 36, 0)!.Action);
    }

    [Fact]
    public void Finale_of_the_AI_side_needs_no_ready_human_side()
    {
        ShowcaseFinale.Maturity[] ai = [new(1, 4, 4, 9)];
        Assert.Empty(ShowcaseFinale.TriggerSides(new(), 1800, ai, 9));
        Assert.Equal([(short)1], ShowcaseFinale.TriggerSides(ShowcaseFinale.HumansVsAi, 1800, ai, 0));
        Assert.Empty(ShowcaseFinale.TriggerSides(ShowcaseFinale.HumansVsAi, 1799, ai, 9));
        Assert.Empty(ShowcaseFinale.TriggerSides(ShowcaseFinale.HumansVsAi, 1800, [], 9));
        ShowcaseFinale.HumansVsAi.Validate();
        Assert.Throws<ArgumentException>(() => new ShowcaseFinale.Settings(MinKillsLastFiveMinutes: 0).Validate());
    }

    [Fact]
    public void The_mode_needs_a_bot_secret()
    {
        string message = Assert.Throws<BotSetupException>(() => BotLogonSecret.RequireBotLogin(_ => null)).Message;
        Assert.Contains("ALLEGIANCE_BOT_SECRET", message);
        BotLogonSecret.RequireBotLogin(name => name == "ALLEGIANCE_BOT_SECRET" ? "value" : null);
    }
}

/// <summary>P1156b — the real driver against a real Humans vs AI server on loopback, in real time.</summary>
[Collection("LiveNetwork"), Trait("Tier", "Live"), Trait("Requires", "Artwork")]
public sealed class P1156BHumansVsAiDriverTests(ITestOutputHelper output)
{
    internal const string Key = "p1156b-bot-key-for-tests";

    internal sealed class Match : IAsyncDisposable
    {
        internal readonly P1072WebSocketBotsLiveTests.Rig Rig;
        internal readonly BotManager Manager;
        internal readonly Dictionary<string, ConnectionSession> Humans = [];
        private readonly IDisposable _environment;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _driving;
        private readonly HumansVsAiMode _mode;

        internal Match(HumansVsAiMode mode, int limit = 32, string key = Key, Action<Allegiance.Server.ServerConfig>? configure = null)
        {
            _mode = mode;
            Rig = new(configure: c =>
            {
                c.BotAuthenticationSecret = Key;
                c.Games[0].HumansVsAi = new() { HumanSide = mode.HumanSide, AiSide = mode.AiSide };
                c.Games[0].MaxPlayersPerTeam = limit;
                configure?.Invoke(c);
            });
            _environment = DriverEnvironment.Activate(new Dictionary<string, string?>
            {
                [BotLogonSecret.BotVariable] = key, [BotLogonSecret.PrivilegeVariable] = null,
            });
            try
            {
                Manager = new BotManager("127.0.0.1", (ushort)Rig.Server.BoundPort, backfill: true, transport: new(), humansVsAi: mode);
                _driving = new BackfillDriver(Manager, mode).RunAsync(_stop.Token);
            }
            catch { _environment.Dispose(); Rig.Dispose(); throw; }
        }

        /// <summary>What the server has: humans and bots on the human side, everybody on the AI side.</summary>
        internal (int Humans, int Filler, int Ai) Seats()
        {
            lock (Rig.Gate)
            {
                var ships = Rig.Server.Ships.Select(s => (s.Ship.Name, s.Ship.SideId)).ToArray();
                int humans = ships.Count(s => s.SideId == _mode.HumanSide && Humans.ContainsKey(s.Name ?? ""));
                return (humans, ships.Count(s => s.SideId == _mode.HumanSide) - humans, ships.Count(s => s.SideId == _mode.AiSide));
            }
        }

        internal async Task Until((int, int, int) seats, double seconds = 90)
        {
            for (long end = Environment.TickCount64 + (long)(seconds * 1000); Environment.TickCount64 < end && Seats() != seats; await Task.Delay(50))
                Assert.False(_driving.IsFaulted, _driving.Exception?.ToString());
            Assert.Equal(seats, Seats());
        }

        internal async Task Hold((int, int, int) seats, double seconds)
        {
            for (long end = Environment.TickCount64 + (long)(seconds * 1000); Environment.TickCount64 < end; await Task.Delay(50))
                Assert.Equal(seats, Seats());
        }

        internal Task Join(params string[] names) => JoinOn(_mode.HumanSide, names);

        internal async Task JoinOn(short side, params string[] names)
        {
            foreach (string name in names)
            {
                var human = new ConnectionSession();
                Humans[name] = human;
                human.Connect(Rig.Server.BoundPort, name);
                human.SendLogonRequest(new() { CharacterName = name, CDKey = "ABCDEFGHIJKL", FedsrvVer = LogonRequest.MsgVer, Time = 1 });
                await Rig.Until(() => human.Ack is { FValidated: true });
                human.SendPositionReq(-1);
                await Rig.Until(() => human.World.MySideId is >= 0 && human.World.MyShipId is not null);
                Assert.Equal((short?)side, human.World.MySideId);
                human.SendPlayerReady(true, human.World.MyShipId!.Value);
            }
        }

        internal void Leave(params string[] names)
        {
            foreach (string name in names)
                if (Humans.Remove(name, out var human)) { human.SendLogoff(); human.Dispose(); }
        }

        internal string[] AiNames() { lock (Rig.Gate) return [.. Rig.Server.Ships.Where(s => s.Ship.SideId == _mode.AiSide).Select(s => s.Ship.Name!).Order()]; }

        public async ValueTask DisposeAsync()
        {
            Leave([.. Humans.Keys]);
            _stop.Cancel();
            try { await _driving; } catch (OperationCanceledException) { }
            Manager.Dispose();
            _environment.Dispose();
            _stop.Dispose();
            Rig.Dispose();
        }
    }

    [SkippableFact]
    public async Task Sides_follow_the_humans_and_a_reconnect_moves_nobody()
    {
        Require.Artwork();
        await using var match = new Match(new(0, 1));
        await match.Until((0, 3, 5));
        await match.Join("Ann");
        await match.Until((1, 2, 5));                     // a commander and a wingman stay
        await match.Join("mcp-b1", "research-cmd7");      // two humans with a bot's name
        await match.Until((3, 1, 5));                     // the filler's commander is never removed
        await match.Join("Dan", "Eve", "Fay", "Gus", "Hal");
        await match.Until((8, 1, 12));

        var team = match.AiNames();
        match.Rig.Drop("Hal");                            // a lost connection and a proper logoff
        match.Leave("mcp-b1", "Hal");
        await match.Until((6, 1, 12), 10);
        await match.Hold((6, 1, 12), 15);
        await match.Join("mcp-b1", "Hal");
        await match.Until((8, 1, 12), 10);
        await match.Hold((8, 1, 12), 20);                 // past the time the first departure would have counted
        Assert.Equal(team, match.AiNames());              // the same pilots, not only as many

        match.Leave("Ann", "mcp-b1", "Dan", "Eve");
        await match.Until((4, 1, 12), 10);
        await match.Hold((4, 1, 12), 20);
        await match.Until((4, 1, 6), 60);
        Assert.Contains(match.AiNames(), n => n.StartsWith("mcp-probe", StringComparison.Ordinal));   // the commander
        await match.Hold((4, 1, 6), 5);
        Assert.Equal(0, match.Rig.Server.SimPassStageFailures);
        output.WriteLine($"AI side at the end: {string.Join(", ", match.AiNames())}");
    }

    [SkippableFact]
    public async Task A_full_AI_side_stops_at_the_limit_and_the_human_side_keeps_a_free_seat()
    {
        Require.Artwork();
        await using var match = new Match(new(1, 0, MinAi: 9, MinHumanSide: 9), limit: 4);   // sides swapped as well
        Assert.Equal(4, match.Manager.MaxPlayersPerTeam());
        await match.Until((0, 3, 4));
        foreach (var (name, filler) in new[] { ("Ann", 2), ("Bob", 1) })
        {
            await match.Join(name);
            await match.Until((match.Humans.Count, filler, 4));
        }
        await match.Join("Cat");
        await match.Until((3, 1, 4));
        await match.Hold((3, 1, 4), 5);
    }

    [SkippableFact]
    public void A_wrong_secret_stops_the_driver_and_says_what_to_check()
    {
        Require.Artwork();
        string message = Assert.Throws<BotSetupException>(() => new Match(new(0, 1), key: "not-the-key-of-this-server")).Message;
        Assert.Contains("ALLEGIANCE_BOT_SECRET", message);
        Assert.DoesNotContain("not-the-key", message);
    }
}
