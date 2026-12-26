using System.Text.Json;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using static Allegiance.TestInfra.BM1BombRunWorld;

namespace Allegiance.ClientCore.Tests;

/// <summary>BM1 — the bomb mission as every client of a side reads it, who leads when nobody chooses, and the leader's team.</summary>
[Trait("Requires", "Artwork")]
public sealed class BM1BombMissionTests
{
    private const short Chief = 9, Ann = 5, Viper = 7, Falcon = 8;

    private static ClientWorld World(short me)
    {
        Require.Artwork();
        var world = new ClientWorld();
        Fill(world);
        foreach (var (id, name) in new[] { (Chief, "research-cmd0-1-1000"), (Ann, "Ann"), (Viper, "mcp-w1-b001-1000"), (Falcon, "mcp-w2-b001-1000") }) { Docked(world, id, Fighter); Pilot(world, id, name); }
        typeof(ClientWorld).GetProperty("MyShipId")!.SetValue(world, (short?)me);
        return world;
    }

    private sealed class Eyes(ClientWorld world)
    {
        public readonly BombMissionBook Book = new();
        private long _heard;
        public ClientWorld World => world;
        public void Look(double now) { Book.Step(world, BM1BombRunWorld.Core, 0, now, world.Events.ChatsAfter(_heard).ToArray()); _heard = world.Events.ChatSequence; }
    }

    private static Eyes Ordered(short me = Chief, short leader = Viper)
    {
        var eyes = new Eyes(World(me));
        eyes.World.Apply(Line(Chief, leader, "Viper"));
        eyes.Look(0);
        return eyes;
    }

    [SkippableFact]
    public void A_mission_goes_from_the_order_to_the_base()
    {
        var eyes = Ordered();
        var mission = eyes.Book.Open!;
        Assert.Equal((Viper, Enemy, BombMissionPhase.Ordered), (mission.Leader, mission.Base, mission.Phase));
        Accepted(eyes.World, Viper, Enemy); eyes.Look(1);
        Assert.Equal(BombMissionPhase.Gathering, mission.Phase);
        Docked(eyes.World, Viper, Bomber); eyes.Look(60);
        Assert.Equal(BombMissionPhase.Gathering, mission.Phase);     // in the hangar it waits for its team
        Flying(eyes.World, Viper, Bomber); eyes.Look(62);
        Assert.Equal((BombMissionPhase.Flying, true), (mission.Phase, mission.Launched));
        eyes.World.Apply(new StationDestroyed { StationId = Enemy }); eyes.Look(100);
        Assert.Equal((BombMissionPhase.Over, BombMissionEnd.BaseGone), (mission.Phase, mission.End));
        Assert.False(eyes.Book.MayBegin(100 + BombMissionBook.PauseSeconds - 1));
        Assert.True(eyes.Book.MayBegin(100 + BombMissionBook.PauseSeconds));
    }

    [SkippableTheory]
    [InlineData("refused", BombMissionEnd.Refused, false)] [InlineData("no bomber", BombMissionEnd.NoBomber, false)] [InlineData("shot down on the way home", BombMissionEnd.NoBomber, false)]
    [InlineData("given up", BombMissionEnd.GivenUp, false)] [InlineData("gone", BombMissionEnd.LeaderGone, false)] [InlineData("lost", BombMissionEnd.BomberLost, true)]
    [InlineData("other order", BombMissionEnd.GivenUp, true)] [InlineData("too long", BombMissionEnd.TimeUp, true)]
    public void It_ends_as_it_should(string how, BombMissionEnd end, bool launched)
    {
        var eyes = Ordered();
        var (world, mission) = (eyes.World, eyes.Book.Open!);
        double now = 1;
        if (how != "refused") { Accepted(world, Viper, Enemy); eyes.Look(now); }
        if (launched) { Flying(world, Viper, Bomber); eyes.Look(++now); }
        switch (how)
        {
            case "refused": eyes.Look(BombMissionBook.AcceptSeconds); Assert.True(mission.Open); now = BombMissionBook.AcceptSeconds; break;
            case "no bomber": now += BombMissionBook.GatherSeconds; break;
            case "shot down on the way home": Flying(world, Viper, Pod); break;
            case "given up": Accepted(world, Viper, -1); break;
            case "gone": Pilot(world, Viper, "mcp-w1-b001-1000", side: 1); world.Ships[Viper].GetType().GetProperty("SideId")!.SetValue(world.Ships[Viper], (short)1); break;
            case "lost": Flying(world, Viper, Pod); break;
            case "other order": Accepted(world, Viper, FarEnemy); break;
            case "too long": now += BombMissionBook.FlightSeconds; break;
        }
        eyes.Look(now + .5);
        Assert.Equal((end, launched), (mission.End, mission.Launched));
        Assert.Null(eyes.Book.Open);
    }

    /// <summary>Seen in the first match: the leader was shot down and had bought its next bomber before the bot program looked again.</summary>
    [SkippableTheory] [InlineData(true)] [InlineData(false)]
    public void A_loss_between_two_looks_is_not_missed(bool died)
    {
        var eyes = Ordered();
        Accepted(eyes.World, Viper, Enemy); Flying(eyes.World, Viper, Bomber); eyes.Look(1); eyes.Look(2);
        Assert.Equal(BombMissionPhase.Flying, eyes.Book.Open!.Phase);
        eyes.World.Apply(new KillShip { ShipId = Viper, BDeathCredit = died });
        Docked(eyes.World, Viper, Bomber);
        eyes.Look(3);
        Assert.Equal((BombMissionEnd.BomberLost, true), (eyes.Book.Mission!.End, eyes.Book.Mission.Launched));
    }

    [SkippableFact]
    public void A_miner_is_no_pilot()
    {
        var world = World(Chief);
        Docked(world, 1, Fighter); world.Apply(new PlayerInfo { ShipId = 1, ISide = 0, CharacterName = "", PilotType = 0, DtidDrone = 1 });
        Assert.DoesNotContain(Pilots(world), p => p.Ship == 1);
        Assert.Equal(Viper, Leader(world));
        Docked(world, Viper, Fighter, Home, parent: Ann); Docked(world, Falcon, Fighter, Home, parent: Ann);
        Assert.Equal(Ann, Leader(world, persons: true));
    }

    [SkippableFact]
    public void Two_bases_of_one_name_are_told_apart_by_the_order_that_was_accepted()
    {
        var eyes = new Eyes(World(Chief));
        eyes.World.Apply(new ExportStation { Station = eyes.World.Stations[FarEnemy] with { StationId = 202, ClusterId = 3 } });
        eyes.World.Apply(Line(Chief, Viper, "Viper", "Garrison")); eyes.Look(0);
        Assert.Equal(-1, eyes.Book.Open!.Base);
        Accepted(eyes.World, Viper, 202); eyes.Look(1);
        Assert.Equal((short)202, eyes.Book.Open!.Base);
    }

    [SkippableFact]
    public void Only_the_line_of_a_mate_with_a_leader_counts()
    {
        var eyes = new Eyes(World(Chief));
        Docked(eyes.World, 30, Fighter, FarEnemy); Pilot(eyes.World, 30, "Eve", side: 1);
        var typed = Line(Ann, Viper, "Viper"); typed.OtTarget = -1;                         // a person who writes the same words
        var all = Line(Ann, Viper, "Viper"); all.ChatTarget = (int)ChatTarget.Everyone;
        foreach (var chat in new[] { typed, all, Line(30, Viper, "Viper"), Line(Chief, 30, "Eve") }) eyes.World.Apply(chat);
        eyes.Look(0);
        Assert.Null(eyes.Book.Mission);
    }

    [SkippableFact]
    public void An_ordinary_strike_is_no_mission_and_a_new_line_replaces_an_open_one()
    {
        var eyes = new Eyes(World(Chief));
        Accepted(eyes.World, Viper, Enemy); eyes.Look(0);
        Assert.Null(eyes.Book.Mission);
        eyes.World.Apply(Line(Chief, Viper, "Viper")); eyes.Look(1);
        var first = eyes.Book.Open!;
        eyes.World.Apply(Line(Chief, Falcon, "Falcon")); eyes.Look(2);
        Assert.Equal((BombMissionEnd.Replaced, Falcon), (first.End, eyes.Book.Open!.Leader));
    }

    /// <summary>Two bot programs and the leader's own client: three worlds that got the same messages, one of them late.</summary>
    [SkippableFact]
    public void Programs_agree_on_the_leader_and_on_the_order_of_the_teams()
    {
        Eyes[] all = [new(World(Falcon)), new(World(Chief)), new(World(Viper))];
        for (int i = 0; i < all.Length; i++)
        {
            var world = all[i].World;
            Flying(world, Falcon, Bomber); Docked(world, Ann, Bomber);
            world.Apply(Line(Chief, Viper, "Viper"));
            Accepted(world, Viper, Enemy);
            if (world.MyShipId == Viper) typeof(ClientWorld).GetProperty("MyAcceptedCommand")!.SetValue(world, new QueuedCommandState(OrderChange.CidAttack, IgcObjectType.Station, Enemy));
            Docked(world, Viper, Bomber);
            all[i].Look(10 + i * .9);
            Assert.Equal((Viper, Enemy), (all[i].Book.Open!.Leader, all[i].Book.Open!.Base));
        }
        foreach (var eyes in all)
        {
            Assert.Equal(new[] { Viper, Ann, Falcon }, BotManager.HeroBombers(eyes.World, 0, 9, Viper));    // leader, person, bot
            Assert.Equal(new[] { Ann, Falcon }, BotManager.HeroBombers(eyes.World, 0, 9));                  // without a mission as before: a docked bot has no team
        }
        // Each program brings its share; together they are one team.
        foreach (int members in new[] { 1, 3, 10 }) foreach (int programs in new[] { 1, 2, 7 })
            Assert.Equal(members, Enumerable.Range(0, programs).Sum(i => BotManager.HeroShare(members, i, programs)));
    }

    [SkippableFact]
    public void A_leader_in_the_hangar_gets_gunners_before_a_person_does()
    {
        var world = World(Chief);
        var ship = TechLoadoutSelector.SelectAtLocal(BM1BombRunWorld.Core, 3, Showcase.HullRole.Heavy, BM1BombRunWorld.Core.ComputeRequiredTechUnion(), null)!;
        foreach (short id in new[] { Ann, Viper }) { Docked(world, id, ship.HullId); world.Ships[id].GetType().GetProperty("Loadout")!.SetValue(world.Ships[id], ship.Parts); }
        Assert.Equal(Ann, BotManager.PlayerWithOpenTurret(world, Home, 0));
        Assert.Equal(Viper, BotManager.PlayerWithOpenTurret(world, Home, 0, Viper));
    }

    // ---- who leads, against which base ----

    private static List<BombPilot> Pilots(ClientWorld world, long purse = 100_000) =>
        BombMissions.Pilots(world, BM1BombRunWorld.Core, 0, BombMissions.Target(world, BM1BombRunWorld.Core, 0)!.Value, purse, s => BombMissions.IsDesk(s.CharacterName));
    private static short? Leader(ClientWorld world, bool persons = false, params short[] failed) => BombMissions.Choose(Pilots(world), failed.ToHashSet(), persons)?.Ship;

    [SkippableFact]
    public void The_table_of_leaders_holds()
    {
        var world = World(Chief);
        Assert.Equal(Viper, Leader(world));                                                     // docked bots: the lower number
        Docked(world, Falcon, Bomber); Assert.Equal(Falcon, Leader(world));                     // who sits in a bomber before who would buy one
        Assert.Equal(Viper, Leader(world, false, Falcon));                                      // who failed is not asked again
        Docked(world, Viper, Fighter, Home, parent: Ann);
        Flying(world, Falcon, Bomber); Assert.Equal(Falcon, Leader(world));                     // a bomber in flight
        Flying(world, Falcon, Bomber, whole: .3f); Assert.Null(Leader(world));                  // not a damaged one
        Flying(world, Falcon, Fighter); Assert.Null(Leader(world));                             // nobody is called home for it
        Assert.Equal(Ann, Leader(world, persons: true));                                        // a person only when no bot can
        Docked(world, Viper, Fighter); Assert.Equal(Viper, Leader(world, persons: true));
        Assert.DoesNotContain(Pilots(world), p => p.Ship == Chief);                             // the commander's seat never flies
    }

    [SkippableFact]
    public void Nobody_leads_out_of_a_fight()
    {
        var world = World(Chief);
        Docked(world, Viper, Fighter, Home, parent: Ann);
        Flying(world, Falcon, Bomber);
        Flying(world, 30, Fighter, x: 1000); Pilot(world, 30, "Eve", side: 1);
        Assert.Equal(BombPilotState.Fighting, Pilots(world).Single(p => p.Ship == Falcon).State);
        Assert.Null(Leader(world));
        Flying(world, 30, Fighter, x: 9000);
        Assert.Equal(Falcon, Leader(world));
    }

    [SkippableFact]
    public void The_bomber_must_be_for_sale_and_paid_for()
    {
        var world = World(Chief);
        var bot = Pilots(world, 0).Single(p => p.Ship == Viper);
        Assert.True(bot.Price > 0);
        Assert.Equal((false, bot.Price), (bot.CanLead, bot.Lacks));
        Assert.True(Pilots(world, bot.Price).Single(p => p.Ship == Viper).CanLead);              // whoever gives the order adds the money
        Purse(world, Viper, (int)bot.Price - 100);
        Assert.Equal(100, Pilots(world).Single(p => p.Ship == Viper).Lacks);
        Techs(world, all: false);
        Assert.Null(Leader(world));
    }

    [SkippableFact]
    public void The_nearest_base_the_side_can_reach_is_the_target()
    {
        var world = World(Chief);
        Assert.Equal(Enemy, BombMissions.Target(world, BM1BombRunWorld.Core, 0)!.Value.StationId);
        world.Apply(new StationDestroyed { StationId = Enemy });
        Assert.Equal(FarEnemy, BombMissions.Target(world, BM1BombRunWorld.Core, 0)!.Value.StationId);
        typeof(ClientWorld).GetProperty("Graph")!.SetValue(world, new ClusterGraph());
        Assert.Null(BombMissions.Target(world, BM1BombRunWorld.Core, 0));
    }

    // ---- the settings ----

    private static (bool On, BotManager.MissionTeam Team) Read(string json) => BotManager.ReadBombMissions(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);

    [Fact]
    public void Missions_are_off_unless_asked_for()
    {
        Assert.Equal((false, new(4, 2, 3)), Read("{}"));
        Assert.Equal((true, new(1, 0, 8)), Read("""{"bomb_missions":true,"mission_escorts":1,"mission_nanites":0,"mission_wing":8}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"bomb_missions":1}"""));
        Assert.Throws<ArgumentException>(() => Read("""{"mission_wing":41}"""));
    }

    [Theory]
    [InlineData(200, 10, 4, 8)] [InlineData(60, 3, 2, 3)] [InlineData(5, 1, 1, 2)]
    public void Every_skirmish_has_them_with_a_team_for_its_size_but_no_challenge(int side, int escorts, int nanites, int wing)
    {
        var args = SkirmishBotsHost.SpawnArguments([side, side], paceHome: false, earlyStrikeDeadline: null);
        Assert.Equal((true, new(escorts, nanites, wing)), BotManager.ReadBombMissions(args));
        Assert.False(SkirmishBotsHost.SpawnArguments([side, side], false, null, startSeed: 1).ContainsKey("bomb_missions"));
    }
}
