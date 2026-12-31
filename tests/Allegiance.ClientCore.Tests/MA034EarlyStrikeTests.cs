using System.Collections;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-034 — the option, the deadline it carries and the pure rules.</summary>
public sealed class MA034EarlyStrikeTests
{
    private static StrikeVolley.Requirement Need(int wanted, int kill, bool canKill = true)
        => new(wanted, kill, 8, 20, 50, 5000, 5000, 1, CanKill: canKill);

    [Theory]
    [InlineData(3, 3)]
    [InlineData(4, 3)]    // a 5v5 team: four combat pilots and one support ship
    [InlineData(5, 4)]
    [InlineData(6, 5)]
    [InlineData(13, 10)]  // 15v15: three pilots stay home
    [InlineData(28, 18)]  // the volley planner's own limit
    [InlineData(0, 1)]
    public void The_wing_never_exceeds_the_team_and_leaves_a_home_guard(int combatants, int expected)
        => Assert.Equal(expected, EarlyStrikePolicy.WingCap(combatants, 18));

    [Theory]
    [InlineData(true, 10, 0, 60, true)]    // the whole wing
    [InlineData(true, 5, 0, 60, false)]    // enough, but more may still come
    [InlineData(true, 5, 45, 60, true)]
    [InlineData(true, 4, 45, 60, false)]   // too few spares: wait longer
    [InlineData(true, 2, 45, 300, true)]
    [InlineData(true, 1, 999, 9999, false)] // never a volley that cannot destroy the base
    [InlineData(false, 9, 999, 9999, false)]
    public void A_strike_needs_a_seen_target_and_a_destroying_volley(bool seen, int ready, double waited, double preparing, bool launch)
        => Assert.Equal(launch, EarlyStrikePolicy.ShouldLaunch(seen, ready, Need(3, 2), 10, waited, preparing));

    [Theory]
    [InlineData(2, 10, 5)]
    [InlineData(2, 4, 4)]   // 5v5: everybody, never more
    [InlineData(4, 4, 4)]
    [InlineData(1, 4, 3)]
    public void A_useful_wing_has_spares_up_to_what_the_side_can_field(int kill, int cap, int useful)
        => Assert.Equal(useful, EarlyStrikePolicy.Useful(Need(kill + 1, kill), cap));

    [Theory]
    [InlineData(new[] { 2, 2, 2, 10 }, 2)]   // the weak one stays behind
    [InlineData(new[] { 2, 4, 4, 4, 4 }, 4)] // five that need four beat one that needs two
    [InlineData(new[] { 3 }, 3)]
    [InlineData(new int[0], 0)]
    public void One_weakly_armed_pilot_does_not_raise_the_demand(int[] kills, int accepted)
        => Assert.Equal(accepted, EarlyStrikePolicy.WeakestAccepted(kills));

    [Theory]
    [InlineData(false, 1800, false)] [InlineData(true, 1800, true)] [InlineData(true, 1799, false)]
    public void The_final_phase_starts_without_duels_so_the_match_always_ends(bool on, double age, bool starts)
        => Assert.Equal(starts, ShowcaseFinale.TriggerSides(new(Side: "both", EarlyStrikes: on), age,
            [new(0, 4, 1, 0), new(1, 4, 1, 0)], recentKills: 0).Length > 0);

    [Fact]
    public void A_base_too_strong_for_the_wing_is_skipped_for_another_or_for_nothing()
    {
        Assert.False(EarlyStrikePolicy.ShouldLaunch(true, 18, Need(4, 4, canKill: false), 4, 9999, 9999));
        EarlyStrikePolicy.Option strong = new(1, true, Need(4, 4, canKill: false)), outpost = new(2, false, Need(2, 1)),
            restart = new(3, true, Need(4, 3));
        Assert.Equal(outpost, EarlyStrikePolicy.PickTarget([strong, outpost], 4));
        Assert.Equal(restart, EarlyStrikePolicy.PickTarget([strong, outpost, restart], 4));
        Assert.Equal(outpost, EarlyStrikePolicy.PickTarget([strong, outpost, restart], 3));   // no spare bomber left for the restart base
        Assert.Null(EarlyStrikePolicy.PickTarget([strong], 4));
        Assert.Null(EarlyStrikePolicy.PickTarget([], 4));
    }

    [Theory]
    [InlineData(SkirmishSpeed.Normal)] [InlineData(SkirmishSpeed.Fast)] [InlineData(SkirmishSpeed.Showcase)]
    public void The_bots_plan_with_the_servers_own_finale_timeout(SkirmishSpeed speed)
    {
        var options = new SkirmishOptions { Speed = speed, EarlyBotStrikes = true };
        double server = options.CreateConfig("artwork").Showcase.FinaleTimeoutSeconds;
        Assert.Equal(server, options.EarlyStrikeDeadline);
        // The child process gets it as an argument, the in-process driver as an option.
        var driver = DriverOptions.Parse(["127.0.0.1", "1", "--skirmish", "5/5", "--early-strikes",
            server.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        Assert.Equal(server, driver.EarlyStrikeDeadline);
        var settings = McpTools.ReadFinaleSettings(SkirmishBotsHost.SpawnArguments([5, 5], false, driver.EarlyStrikeDeadline), showcase: true);
        Assert.True(settings.EarlyStrikes);
        Assert.Equal(server, settings.DeadlineSeconds);
    }

    [Fact]
    public void Off_is_the_default_and_leaves_the_spawn_call_as_it_was()
    {
        Assert.False(new SkirmishOptions().EarlyBotStrikes);
        Assert.Null(new SkirmishOptions().EarlyStrikeDeadline);
        Assert.Null(DriverOptions.Parse(["127.0.0.1", "1", "--skirmish", "5/5"]).EarlyStrikeDeadline);
        Assert.Equal("""{"preset":"showcase","count_a":4,"count_b":5,"staging":true,"meeting_engagement":true,"bot_voice_lines":8,"base_truce_minutes":8,"bomb_missions":true,"mission_escorts":1,"mission_nanites":2,"mission_wing":2,"teleports":true,"bot_prizes":true}""",
            JsonSerializer.Serialize(SkirmishBotsHost.SpawnArguments([4, 5], false, null)));   // BM1: with bomb missions; PZ1: with prizes
        Assert.Equal(new ShowcaseFinale.Settings(Side: "both"),
            McpTools.ReadFinaleSettings(SkirmishBotsHost.SpawnArguments([4, 5], false, null), showcase: true));
        Assert.Throws<ArgumentException>(() => DriverOptions.Parse(["127.0.0.1", "1", "--early-strikes", "300"]));
        Assert.Throws<ArgumentException>(() => DriverOptions.Parse(["127.0.0.1", "1", "--skirmish", "5/5", "--early-strikes", "0"]));
    }
}

public sealed partial class BotFixRegressionTests
{
    // Hull 23 with two SRM Anti-Base 2: four of them destroy garrison type 315 in one volley.
    private static readonly IReadOnlyList<ExpandedPartData> Ma034Bombs = [new(158, 2, 0, ExpandedPartData.FullyMounted)];

    private static void Ma034Arm(FinaleRig rig, int index)
    {
        var bot = rig.Bots[index]; var cs = rig.Sessions[index]; short id = (short)(index + 1);
        cs.World.Apply(new ExportShip { ShipId = id, SideId = Get<short>(bot, "Side"), HullId = 23 });
        cs.World.Apply(new SetCluster { SectorId = 1, Ship = Pose(id, 3500) });
        // A known way from home (sector 1) to the garrison's sector 4.
        for (short hop = 1; hop < 4; hop++)
        {
            cs.World.Apply(new ExportWarp { Warp = new((short)(hop * 10), (short)(hop * 10 + 1), 60, "", "", "exit", [500, 0, 0], [0, 0, -1], [0, 0, 0, 1], 0, hop) });
            cs.World.Apply(new ExportWarp { Warp = new((short)(hop * 10 + 1), (short)(hop * 10), 60, "", "", "entry", [0, 0, 0], [0, 0, -1], [0, 0, 0, 1], 0, (short)(hop + 1)) });
        }
        Set(bot, "HullId", (short)23); Set(bot, "Parts", Ma034Bombs);
        Set(bot, "Granted", new BotManager.LoadoutGrant(23, Ma034Bombs));
    }

    private static object Ma034Plan(FinaleRig rig, short side = 0) => Get<IDictionary>(Get<object>(rig.Bots[0], "Finale"), "Plans")[side]!;

    private static void Ma034SeeGarrison(FinaleRig rig, int bots)
    {
        for (int i = 0; i < bots; i++)
            rig.Sessions[i].World.Apply(new ExportStation { Station = rig.Stations[1] with { StationTypeId = 315 } });
    }

    [SkippableTheory]
    [InlineData(false, 12)]   // before: the configured wing, although only four can fly
    [InlineData(true, 3)]
    public void MA034_five_on_five_is_never_asked_for_more_bombers_than_it_has(bool on, int cap)
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new FinaleRig(new(EarlyStrikes: on), perSide: 5);
        Set(rig.Bots[4], "Role", "support");
        var run = Get<object>(rig.Bots[0], "Finale");
        Assert.Equal(cap, Call("FinaleWingCap", null, run, Ma034Plan(rig), (short)0));
        // The final phase uses everybody the team has, still not more.
        rig.Tick(0);   // both sides have seen a base: the clock of the final phase starts
        rig.Mature();
        Assert.Equal(on ? 4 : 12, Call("FinaleWingCap", null, run, Ma034Plan(rig), (short)0));
    }

    [SkippableTheory]
    [InlineData(true)] [InlineData(false)]
    public void MA034_known_target_and_armed_wing_strike_long_before_the_final_phase(bool on)
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new FinaleRig(new(EarlyStrikes: on), perSide: 5);
        Ma034SeeGarrison(rig, 5);
        for (int i = 0; i < 5; i++) Ma034Arm(rig, i);
        for (int t = 1; t <= 120; t++) rig.Tick(t);
        var plan = Ma034Plan(rig);
        Assert.Equal(on, Get<bool>(plan, "EarlyWave"));
        Assert.Equal(on ? 4 : 0, rig.Bots.Take(5).Count(b => Get<bool>(b, "FinaleBomberActive")));
        if (!on) { Assert.All(rig.Bots, b => Assert.False(Get<bool>(b, "FinaleBomberReserved"))); return; }
        Assert.Equal((short)101, Get<short>(plan, "TargetId"));
        Assert.Equal(4, rig.Bots.Take(5).Count(b => Get<short?>(b, "TargetSector") == 4));   // one stays home
        // Too weak a wing at the target is called home, and everybody goes back to the order they had.
        rig.Tick(1500);
        Assert.False(Get<bool>(plan, "EarlyWave"));
        Assert.All(rig.Bots.Take(5), b => { Assert.False(Get<bool>(b, "FinaleBomberReserved")); Assert.Equal((short?)3, Get<short?>(b, "TargetSector")); });
    }

    [SkippableFact]
    public void MA034_armed_wing_without_a_sighting_stays_on_its_own_duty()
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new FinaleRig(new(EarlyStrikes: true), perSide: 5);
        // Only side 1 has seen a base. Side 0 must not learn of side 1's base from it.
        for (int i = 0; i < 5; i++)
        {
            var world = rig.Sessions[i].World;
            world.Reset(); Seat(world, (short)(i + 1), 1); DefenseMap(world);
            Ma034Arm(rig, i);
        }
        var plan = Ma034Plan(rig);
        Set(plan, "TargetId", (short)-1); Set(plan, "ObservedTarget", false);
        for (int t = 1; t <= 120; t++) rig.Tick(t);
        Assert.Equal((short)-1, Get<short>(plan, "TargetId"));
        Assert.False(Get<bool>(plan, "EarlyWave"));
        Assert.All(rig.Bots.Take(5), b => Assert.False(Get<bool>(b, "FinaleBomberReserved")));
    }

    [SkippableTheory]
    [InlineData(true)] [InlineData(false)]
    public void MA034_a_fighter_pilot_called_to_the_wing_buys_a_bomber_at_the_dock(bool preparing)
    {
        Require.Artwork(); using var reads = new DefenseLiveReads();
        using var rig = new FinaleRig(new(EarlyStrikes: true), perSide: 5);
        var core = Catalog.RepresentativeCore();
        var pilot = rig.Bots[3];   // rides a fighter by role
        Assert.NotEqual("bomber", Get<string>(pilot, "Role"));
        Set(pilot, "FinaleBomberReserved", true);
        var plan = Ma034Plan(rig);
        Set(plan, "PrearmAt", preparing ? (double?)1 : null);
        var target = core.StationTypes[Get<short>(plan, "TargetTypeId")];
        var shop = new BotManager.LoadoutShop(core.Civilizations.Keys.Min(), rig.Stations[0].StationTypeId, core.ComputeRequiredTechUnion(), 1_000_000);
        var fit = (TechLoadoutSelector.Selection?)Call("PickEarlyStrikeFit", null, pilot, shop);
        if (!preparing) { Assert.Null(fit); return; }
        Assert.NotNull(fit);
        Assert.True(StrikeVolley.DamagesStation(StrikeVolley.StationProfile.From(core, target), StrikeVolley.FromParts(core, fit.HullId, fit.Parts)!));
        // Nothing it can pay for: the ordinary ship, so it is never left at the dock.
        Assert.Null(Call("PickEarlyStrikeFit", null, pilot, shop with { Budget = -1 }));
    }
}
