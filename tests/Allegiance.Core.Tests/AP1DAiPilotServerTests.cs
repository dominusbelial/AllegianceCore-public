using System.Reflection;
using System.Text.Json;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>AP1D — the AI pilot online, the server's half: <c>allowAiPilot</c>, AI_PILOTS (226), who is told, and what counts as whose.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class AP1DAiPilotServerTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly string _dir = Directory.CreateTempSubdirectory("ap1d-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private static World Game(bool allow, Action<ServerConfig>? more = null) => new(null, configure: c => { c.AllowAiPilot = allow; more?.Invoke(c); });
    private static List<AiPilots> Told(World w, int conn) => [.. w.SentTo(conn, AiPilots.Fmid).Select(m => AiPilots.Decode(m))];
    private static void Ask(World w, int conn, bool flying, ushort number) => w.Send(conn, new AiPilots { Flying = flying, Number = number });
    private static object? Call(World w, string name, params object?[] args) => typeof(Srv).GetMethod(name, Hidden)!.Invoke(w.Server, args);
    private static void Leave(World w, int conn, bool requested = true) => Call(w, "ReleasePeerWithReason", new ConnectionId((uint)conn), QuitSideReason.LinkDead, requested, "");
    private static PlayerScore Score(World w, Ship ship) => w.Server.Ships.Single(s => s.Ship == ship).PlayerScore;

    private static (Ship Ann, Ship Bob) Two(World w, bool started = true)
    {
        var (ann, bob) = (w.Seat(1, "Ann", 0), w.Seat(2, "Bob", 0));
        if (started) w.Mission.Stage = MissionStage.Started;
        w.Tick(8);
        return (ann, bob);
    }

    [Fact]
    public void The_message_survives_the_round_trip_and_the_setting_is_off_by_default()
    {
        var bytes = new AiPilots { Allowed = true, Flying = true, Number = 513, ShipIds = [8001, -3] }.Encode();
        Assert.Equal("0C00E20003000102411FFDFF", Convert.ToHexString(bytes));
        var back = AiPilots.Decode(bytes);
        Assert.Equal((true, true, (ushort)513), (back.Allowed, back.Flying, back.Number));
        Assert.Equal([8001, -3], back.ShipIds);
        Assert.Throws<ArgumentException>(() => AiPilots.Decode(bytes.AsSpan(0, 6)));
        Assert.Throws<ArgumentException>(() => AiPilots.Decode(new BotLogins { ShipIds = [1, 2] }.Encode()));
        Assert.Equal("AI_PILOTS", FedMessageCatalog.Name(AiPilots.Fmid));
        Assert.False(new ServerConfig().AllowAiPilot);
        Assert.False(JsonSerializer.Deserialize("{}", ServerJsonContext.Default.ServerConfig)!.AllowAiPilot);
        Assert.True(JsonSerializer.Deserialize("{\"allowAiPilot\":true}", ServerJsonContext.Default.ServerConfig)!.AllowAiPilot);
    }

    [SkippableFact]
    public void Off_a_client_that_asks_all_the_same_is_refused_and_nobody_else_hears_of_it()
    {
        List<(uint Conn, string Hex)> Play(bool asks)
        {
            using var w = Game(allow: false);
            var (ann, _) = Two(w);
            if (asks) Ask(w, 1, true, 7);
            w.Tick(40);
            Assert.False(w.Server.AiFlies(ann.Id));
            return [.. w.Wire];
        }
        var plain = Play(false);
        var asked = Play(true);
        bool Is226((uint Conn, string Hex) p) => FedPacket.Unpack(Convert.FromHexString(p.Hex)).Any(m => FedMessageHeader.Read(m).Fmid == AiPilots.Fmid);
        Assert.DoesNotContain(plain, Is226);                                             // off: the server's traffic is the same as before
        var refusal = Assert.Single(asked, Is226);
        Assert.Equal(1u, refusal.Conn);
        var answer = AiPilots.Decode(FedPacket.Unpack(Convert.FromHexString(refusal.Hex)).Single());
        Assert.Equal((false, false, (ushort)7, 0), (answer.Allowed, answer.Flying, answer.Number, answer.ShipIds.Count));
        Assert.Equal(plain, asked.Where(p => !Is226(p)));
    }

    [SkippableFact]
    public void On_everybody_in_the_game_learns_whose_ship_the_AI_flies_and_when_it_ends()
    {
        using var w = Game(allow: true);
        var (ann, bob) = Two(w);
        Assert.True(Told(w, 1)[0].Allowed);                                              // said at logon, before anybody asks
        Assert.Empty(Told(w, 2)[^1].ShipIds);
        Ask(w, 1, true, 1);
        w.Tick(2);
        Assert.Equal((true, true, (ushort)1), (Told(w, 1)[^1].Allowed, Told(w, 1)[^1].Flying, Told(w, 1)[^1].Number));
        Assert.Equal([ann.Id], Told(w, 2)[^1].ShipIds);
        Assert.False(Told(w, 2)[^1].Flying);                                             // it is not Bob's
        w.Tick(20);
        int said = Told(w, 2).Count;
        w.Tick(100);
        Assert.Equal(said, Told(w, 2).Count);                                            // only changes

        Ask(w, 1, false, 2);
        w.Tick(2);                                                                       // the moment of taking over, not the next look
        Assert.Empty(Told(w, 2)[^1].ShipIds);
        Assert.False(Told(w, 1)[^1].Flying);

        Ask(w, 1, true, 3);
        w.Tick(20);
        w.Seat(3, "Cat", 1);                                                             // who comes later is told too
        Assert.Equal([ann.Id], Told(w, 3)[^1].ShipIds);
        Leave(w, 1);
        w.Tick(10);
        Assert.Empty(Told(w, 2)[^1].ShipIds);
        Assert.False(w.Server.AiFlies(bob.Id));
    }

    [SkippableFact]
    public void It_needs_a_seat_in_a_running_battle_and_ends_with_the_battle()
    {
        using var w = Game(allow: true);
        var (ann, _) = Two(w, started: false);
        Ask(w, 1, true, 1);
        Assert.Equal((true, false, (ushort)1), (Told(w, 1)[^1].Allowed, Told(w, 1)[^1].Flying, Told(w, 1)[^1].Number));
        w.Mission.Stage = MissionStage.Started;
        Ask(w, 1, true, 2);
        w.Tick(2);
        Assert.True(w.Server.AiFlies(ann.Id));
        Call(w, "DeclareGameOver", w.Mission, (short)1, "test");
        Assert.False(w.Server.AiFlies(ann.Id));
        w.Tick(10);
        Assert.False(Told(w, 1)[^1].Flying);
    }

    [SkippableFact]
    public void Someone_who_switches_all_the_time_costs_the_others_little()
    {
        using var w = Game(allow: true);
        Two(w);
        int before = Told(w, 2).Count;
        for (ushort i = 1; i <= 100; i++) { Ask(w, 1, i % 2 == 1, i); w.Tick(); }        // five seconds
        Assert.InRange(Told(w, 2).Count - before, 1, 22);
        w.Tick(10);
        Assert.Empty(Told(w, 2)[^1].ShipIds);
        Assert.Equal((ushort)100, Told(w, 1)[^1].Number);
    }

    [SkippableFact]
    public void What_the_AI_does_is_not_the_persons_in_the_play_log_and_the_career()
    {
        string log = Path.Combine(_dir, "plays.jsonl");
        PlayerScore own;
        using (var w = Game(allow: true, c => c.PlayLog = new() { Enabled = true, Path = log }))
        {
            var (ann, _) = Two(w);
            var score = Score(w, ann);
            (score.Kills, score.PlayerKills, score.Deaths) = (2, 2, 1);
            Ask(w, 1, true, 1);
            w.Tick(200);                                                                 // ten seconds
            (score.Kills, score.PlayerKills, score.Deaths, score.Ejections, score.BaseKills) = (7, 7, 3, 1, 1);
            Ask(w, 1, false, 2);
            (score.Kills, score.PlayerKills) = (8, 8);
            w.Tick(20);
            Ask(w, 1, true, 3);                                                          // and open when the match ends
            score.Kills = 9;
            score.TimePlayed = 100;
            Call(w, "DeclareGameOver", w.Mission, (short)1, "test");
            own = (PlayerScore)Call(w, "CareerScoreOf", score, w.Mission)!;
            Assert.Equal(9, score.Kills);                                                // the result screen shows the ship's whole battle
            Assert.Same(score, Call(w, "CareerScoreOf", score, w.Mission));              // nothing is carried into the next match
        }
        Assert.Equal((3, 1, 0, 0f, 3f), (own.Kills, own.Deaths, own.Ejections, own.BaseKills, own.PlayerKills));
        Assert.True(own.Score > 0);
        var rows = File.ReadAllLines(Directory.GetFiles(_dir, "plays-*.jsonl").Single()).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        // The next match has begun by itself; the first rows are the played one.
        var row = rows.First(r => r.TryGetProperty("callsign", out var c) && c.GetString() == "Ann");
        Assert.Equal((3, 1, 0), (row.GetProperty("kills").GetInt32(), row.GetProperty("deaths").GetInt32(), row.GetProperty("ejects").GetInt32()));
        var match = rows.First(r => r.TryGetProperty("humans", out _));
        Assert.Equal((2, 1), (match.GetProperty("humans").GetInt32(), match.GetProperty("bots").GetInt32()));   // Ann, Bob, and Ann's AI
        Assert.DoesNotContain(rows, r => r.TryGetProperty("callsign", out var c) && c.GetString()!.EndsWith("_bot"));
    }

    [SkippableFact]
    public void For_the_server_the_player_stays_a_person()
    {
        using var w = Game(allow: true, c => { c.BotAuthenticationSecret = "ap1d-test-key-0123456789"; c.Games[0].HumansVsAi = new(); });
        var ann = w.Seat(1, "Ann", 0);
        w.Mission.Stage = MissionStage.Started;
        w.Tick(5);
        Ask(w, 1, true, 1);
        w.Tick(5);
        Assert.True(w.Server.AiFlies(ann.Id));
        Assert.DoesNotContain(ann.Id, (short[])Call(w, "BotLoginShips", w.Mission)!);     // what the bots go by
        Assert.Equal("Ann", ann.Name);
    }
}
