using System.Text.Json.Nodes;
using Allegiance.Core.Collision;
using Allegiance.Core.Content;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1156 — Humans vs AI: who may ask for which side, over the wire. Side 0 is the human side unless a
/// test says otherwise.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1156HumansVsAiTests
{
    private const string Key = "p1156-bot-key-for-tests";

    private static World Mode(Action<ServerConfig>? configure = null, short human = 0, ZombieModeConfig? zombie = null) =>
        new(zombie, configure: c =>
        {
            c.BotAuthenticationSecret = Key;
            c.Games[0].HumansVsAi = new() { HumanSide = human, AiSide = (short)(1 - human) };
            configure?.Invoke(c);
        });

    private static short Logon(World w, int conn, string name, string key = "ABCDEFGHIJKL")
    {
        w.Send(conn, new LogonRequest
        {
            CharacterName = name, CDKey = key, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue,
            SteamAuthTicket = new byte[16],
            // MA-042: a zombie server refuses a client that does not know its rules.
            Terms = w.Config.Games[0].ZombieEnabled ? new GameTerms { Rulesets = KnownRulesets.All } : null,
        });
        var ack = LogonAck.Decode(w.SentTo(conn, LogonAck.Fmid)[^1]);
        Assert.True(ack.FValidated, ack.CharNameOrFailureReason);
        return ack.ShipID;
    }
    private static void Ask(World w, int conn, short side) { w.Send(conn, new PositionReq { SideId = side }); w.Tick(3); }
    private static Ship? Find(World w, short id) => w.Server.Ships.FirstOrDefault(s => s.Ship.Id == id)?.Ship;
    private static Ship Join(World w, int conn, string name, short side, string key = "ABCDEFGHIJKL")
    {
        short id = Logon(w, conn, name, key);
        Ask(w, conn, side);
        return Assert.IsType<Ship>(Find(w, id));
    }
    private static (short Side, DelPositionReqReason Reason)[] Refusals(World w, int conn) =>
        [.. w.SentTo(conn, DelPositionReq.Fmid).Select(m => DelPositionReq.Decode(m)).Select(d => (d.SideId, d.Reason))];

    // ── requests ─────────────────────────────────────────────────────────────

    [SkippableTheory]
    [InlineData("Ann", "ABCDEFGHIJKL")]
    [InlineData("mcp-b1", "ABCDEFGHIJKL")]            // a bot's name is no pass
    [InlineData("research-cmd-1", "")]
    [InlineData("mcp-b1", "p1156-bot-key-for-test")]  // nor is almost the key
    public void A_human_asking_for_the_AI_side_is_told_it_is_for_bots_and_can_still_pick_the_human_side(string name, string key)
    {
        using var w = Mode();
        short id = Logon(w, 1, name, key);
        Ask(w, 1, 1);
        Assert.Null(Find(w, id));
        Assert.Equal([((short)1, DelPositionReqReason.BotsOnTeam0Only)], Refusals(w, 1));
        Ask(w, 1, 0);
        Assert.Equal((short?)0, Find(w, id)!.SideId);
    }

    [SkippableTheory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void Auto_pick_quick_play_and_the_timer_seat_every_human_on_the_human_side(bool quickPlay, short human)
    {
        using var w = Mode(c => { c.QuickPlayBalance = quickPlay; c.SideSelectAutoSeatSeconds = 1; }, human);
        for (int i = 1; i <= 4; i++) Assert.Equal(human, Join(w, i, "Pick" + i, -1).SideId);
        short silent = Logon(w, 5, "Silent");
        w.Tick(30);
        Assert.Equal((short?)human, Find(w, silent)!.SideId);
        for (int i = 1; i <= 5; i++) Assert.Empty(Refusals(w, i));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_human_side_full_the_server_says_full(bool quickPlay)
    {
        using var w = Mode(c => { c.QuickPlayBalance = quickPlay; c.Games[0].MaxPlayersPerTeam = 1; }, human: 1);
        Join(w, 1, "Ann", 1);
        short id = Logon(w, 2, "Ben");
        Ask(w, 2, -1);
        Assert.Null(Find(w, id));
        Assert.Equal(DelPositionReqReason.TeamFull, Assert.Single(Refusals(w, 2)).Reason);
        Logon(w, 3, "mcp-f1", Key);
        Ask(w, 3, 1);                                             // a filler bot obeys the same limit
        Assert.Equal(DelPositionReqReason.TeamFull, Assert.Single(Refusals(w, 3)).Reason);
    }

    [SkippableFact]
    public void A_logged_in_bot_may_join_either_side_whatever_its_name()
    {
        using var w = Mode();
        Assert.Equal((short?)1, Join(w, 1, "mcp-b1", 1, Key).SideId);
        Assert.Equal((short?)0, Join(w, 2, "mcp-b2", 0, Key).SideId);
        Assert.Equal((short?)1, Join(w, 3, "Plain Name", 1, Key).SideId);
    }

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(0x7ffe)]
    public void Unequal_sides_never_block_the_human_side_but_capacity_does(int imbalance)
    {
        using var w = Mode(c => { c.Games[0].MaxTeamImbalance = imbalance; c.Games[0].MaxPlayersPerTeam = 6; });
        Join(w, 1, "mcp-b1", 1, Key);
        Join(w, 2, "Ann", 0);
        w.Mission.Stage = MissionStage.Started;
        for (int i = 3; i <= 7; i++)
        {
            foreach (var s in w.Server.Ships) s.PlayerScore.Rank = 20;
            Assert.Equal((short?)0, Join(w, i, "Late" + i, i % 2 == 0 ? (short)0 : (short)-1).SideId);
        }
        for (int i = 8; i <= 12; i++) Join(w, i, "mcp-b" + i, 1, Key);           // the AI side may outgrow or lag
        Logon(w, 13, "Over");
        Ask(w, 13, 0);
        Assert.Equal(DelPositionReqReason.TeamFull, Assert.Single(Refusals(w, 13)).Reason);
    }

    [SkippableTheory]
    [InlineData(MissionStage.NotStarted)]
    [InlineData(MissionStage.Started)]
    public void A_seated_human_cannot_switch_and_is_not_left_waiting(MissionStage stage)
    {
        using var w = Mode();
        Join(w, 1, "mcp-b1", 1, Key);                                         // the AI side has a leader
        var ann = Join(w, 2, "Ann", 0);
        w.Mission.Stage = stage;
        foreach (bool auto in new[] { false, true })
        {
            w.Mission.Sides[1].AutoAccept = auto;
            Ask(w, 2, 1);
        }
        Assert.Equal((short?)0, ann.SideId);
        Assert.All(Refusals(w, 2), r => Assert.Equal(((short)1, DelPositionReqReason.BotsOnTeam0Only), r));
        Assert.Equal(2, Refusals(w, 2).Length);
        Assert.Empty(w.SentTo(2, PositionReqBroadcast.Fmid));
    }

    [SkippableFact]
    public void Randomized_teams_keep_humans_on_the_human_side()
    {
        using var w = Mode(c => c.Games[0].MaxTeamImbalance = 0x7ffe);
        var ships = Enumerable.Range(1, 5).Select(i => Join(w, i, "Human" + i, 0)).ToArray();
        var bot = Join(w, 6, "mcp-b1", 1, Key);
        for (int i = 1; i <= 6; i++) w.Send(i, new PlayerReady { FReady = true });
        int before = w.SentTo(1, QuitSide.Fmid).Count;
        w.Mission.MissionOwnerSideId = 0;
        w.Send(1, new RandomizeTeams());
        w.Tick(2);
        Assert.True(w.SentTo(1, QuitSide.Fmid).Count > before, "the teams were not randomized");
        Assert.All(ships, s => Assert.Equal((short?)0, s.SideId));
        Assert.Equal((short?)1, bot.SideId);                                  // the AI side's leader stays put, as native
    }

    [SkippableFact]
    public void A_team_added_in_the_lobby_is_closed_to_humans_too()
    {
        using var w = Mode();
        var ann = Join(w, 1, "Ann", 0);
        var bot = Join(w, 2, "mcp-b1", 1, Key);
        w.Mission.AddSide(2, "Third", w.Mission.Sides[0].Civilization);
        Assert.Equal(DelPositionReqReason.BotsOnTeam0Only, w.Server.TestCheckPositionRequest(w.Mission, 2, ann));
        Assert.Null(w.Server.TestCheckPositionRequest(w.Mission, 2, bot));
    }

    [SkippableFact]
    public void A_custom_spawner_does_not_put_an_auto_picked_human_on_the_AI_side()
    {
        using var w = Mode();
        w.Server.ShipSpawner = (core, mission, id) =>
        {
            var home = mission.Sectors.First(s => s.Stations.Any(st => st.SideId == 1));
            var ship = new Ship(id, P1166InfectionMeterTests.Fighter(core), Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 1 };
            mission.PlaceShip(ship, home);
            return (ship, home);
        };
        Assert.Equal((short?)0, Join(w, 1, "Ann", -1).SideId);
    }

    // ── moves the server makes itself ────────────────────────────────────────

    [SkippableFact]
    public void The_server_itself_may_move_a_human_to_the_AI_side()
    {
        using var w = Mode();
        var ann = Join(w, 1, "Ann", 0);
        Assert.True(w.Server.TryJoinSide(ann, 1));
        w.Tick(10);
        Assert.Equal((short?)1, ann.SideId);
        Assert.Empty(Refusals(w, 1));
    }

    [SkippableFact]
    public void A_converted_human_stays_on_the_AI_side_and_only_a_logged_in_bot_is_exempt()
    {
        using var w = Mode(zombie: World.On);
        // "mcp-…" matches the bot names: with a secret configured that no longer protects a human (P1168's gap).
        var human = Join(w, 1, "mcp-pretender", 0);
        var filler = Join(w, 2, "mcp-filler", 0, Key);
        var mate = Join(w, 4, "Mate", 0);
        var hive = Join(w, 3, "mcp-hive", 1, Key);
        w.Mission.Stage = MissionStage.Started;
        int n = 0;
        var sector = human.Sector!;
        foreach (var ship in new[] { human, filler, hive, mate }) w.Launch(ship, sector, new Vector3(4000 + 600 * n++, 3000, 3000));
        w.Tick();
        w.Hit(human, hive, 0.6f);
        w.Hit(filler, hive, 0.6f);
        w.Tick(60);
        Assert.Equal(2, w.Full.Count);
        Assert.Equal((short?)1, human.SideId);
        Assert.Equal((short?)0, filler.SideId);
        Assert.Empty(Refusals(w, 1));
        Ask(w, 1, 0);                                                         // a zombie game allows no way back
        Assert.Equal(DelPositionReqReason.NoDefections, Assert.Single(Refusals(w, 1)).Reason);
        w.Tick(60);
        Assert.Equal((short?)1, human.SideId);
        Assert.NotNull(human.StationId);
    }

    // ── settings and the game list ───────────────────────────────────────────

    [SkippableFact]
    public void The_game_list_names_the_mode_and_counts_only_seats_a_human_can_take()
    {
        using var w = Mode(c => c.Games[0].MaxPlayersPerTeam = 1);
        w.Tick(2);
        var listing = Assert.Single(w.Server.LiveMissions);
        Assert.Equal("Humans vs AI: P1166", listing.Name);
        Assert.True(listing.Game.AnySlotsAvailable);
        Join(w, 1, "Ann", 0);
        w.Tick(2);
        Assert.False(Assert.Single(w.Server.LiveMissions).Game.AnySlotsAvailable);

        Assert.Equal("Plain", new GameConfig { Name = "Plain" }.ListedName);
        Assert.Equal("My humans vs ai night", new GameConfig { Name = "My humans vs ai night", HumansVsAi = new() }.ListedName);
        foreach (string level in HumansVsAiConfig.Levels)                     // P1156b2
        {
            Assert.Equal($"Humans vs AI ({level}): Night", new GameConfig { Name = "Night", HumansVsAi = new() { Difficulty = level } }.ListedName);
            Assert.Equal($"Humans vs AI night ({level})", new GameConfig { Name = "Humans vs AI night", HumansVsAi = new() { Difficulty = level } }.ListedName);
        }
    }

    [Fact]
    public void Settings_that_cannot_work_stop_the_boot_with_a_reason()
    {
        static GameConfig Game(int teams = 2, short human = 0, short ai = 1) =>
            new() { Name = "g", Teams = teams, HumansVsAi = new() { HumanSide = human, AiSide = ai } };
        Game().HumansVsAi!.Validate(Game(), Key);
        Game(2, 1, 0).HumansVsAi!.Validate(Game(), Key);
        void Bad(string part, GameConfig g, string? key = Key) =>
            Assert.Contains(part, Assert.Throws<InvalidDataException>(() => g.HumansVsAi!.Validate(g, key)).Message);
        Bad("2 teams", Game(3)); Bad("2 teams", Game(1));
        foreach (string wrong in new[] { "", "Hard", "insane" })
        {
            var game = Game();
            game.HumansVsAi!.Difficulty = wrong;
            Bad("difficulty", game);
        }
        Bad("aiSide", Game(2, 0, 0)); Bad("aiSide", Game(2, 0, 2)); Bad("aiSide", Game(2, -1, 1));
        foreach (string? key in new[] { null, "", "ABCDEFGHIJKL", "                    ", "<bot-authentication-secret>" })
            Bad("botAuthenticationSecret", Game(), key);
    }

    [SkippableFact]
    public void The_boot_itself_refuses_the_mode_without_a_bot_secret() =>
        Assert.Contains("botAuthenticationSecret",
            Assert.Throws<InvalidDataException>(() => Mode(c => c.BotAuthenticationSecret = null)).Message);

    [Fact]
    public void The_example_is_the_perpetual_example_plus_the_mode()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        ServerConfig Load(string name) => ServerConfigLoader.Load(Path.Combine(root, "docker/public", name), []);
        var (plain, mode) = (Load("server.perpetual.example.json"), Load("server.humans-vs-ai.example.json"));
        Assert.Null(plain.Games[0].HumansVsAi);
        var rule = mode.Games[0].HumansVsAi!;
        Assert.Equal((0, 1), (rule.HumanSide, rule.AiSide));
        Assert.Throws<InvalidDataException>(() => rule.Validate(mode.Games[0], mode.BotAuthenticationSecret));   // still the placeholder
        rule.Validate(mode.Games[0], Key);

        JsonObject Text(string name) => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(root, "docker/public", name)),
            documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;
        var (a, b) = (Text("server.perpetual.example.json"), Text("server.humans-vs-ai.example.json"));
        Assert.True(b.Remove("botAuthenticationSecret"));
        Assert.True(((JsonObject)b["games"]![0]!).Remove("humansVsAi"));
        foreach (var names in new[] { a, b })
        {
            var game = (JsonObject)names["games"]![0]!;
            Assert.True(game.Remove("name") && game.Remove("sideNames") && ((JsonObject)names["lobby"]!).Remove("displayName"));
        }
        Assert.Equal(a.ToJsonString(), b.ToJsonString());
    }
}
