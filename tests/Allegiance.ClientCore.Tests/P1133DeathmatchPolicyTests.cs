using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1133 — the pure policy of the economy-free deathmatch: what a bot can observe
/// (<see cref="BotManager.EconomyObservation"/>) and the enemy-home standoff rule.
///
/// Native facts the rules read:
///   • kill goal = <c>nGoalTeamKills != 0</c> (<c>Igc/igc.h:1521-1523</c>);
///   • mineable ore = <c>c_aabmMineHe3</c> (<c>Igc/igc.h:761</c>);
///   • He3 rocks per home / neutral sector, a mission parameter every client gets
///     (<c>Igc/igc.h:1205-1206</c>);
///   • home station repairs/re-arms respawns (<c>c_sabmRepair</c>/<c>c_sabmReload</c>,
///     <c>Igc/igc.h:750-752</c>) — the envelope the standoff rule leaves.
/// </summary>
public sealed class P1133DeathmatchPolicyTests
{
    private static BotManager.EconomyObservation Obs(MissionGoals? goals, bool ready = true,
        int rocks = 0, int mineable = 0, int? homeOre = 0, int? neutralOre = 0)
        => new(goals, ready, rocks, mineable, homeOre, neutralOre);

    [Fact]
    public void Kill_goal_only_on_a_map_made_without_ore_is_economy_free()
    {
        Assert.True(BotManager.EconomyFreeDeathmatch(Obs(new() { TeamKills = 40 }, rocks: 20), out string why));
        Assert.Contains("no mineable He3", why);
        Assert.Contains("20 known asteroids", why);
    }

    [Fact]
    public void Ordinary_games_are_never_economy_free()
    {
        Assert.False(BotManager.EconomyFreeDeathmatch(Obs(new() { ConquestPercentage = 100 }, rocks: 20), out _));
        Assert.False(BotManager.EconomyFreeDeathmatch(Obs(new() { TeamKills = 0 }, rocks: 20), out _));
        Assert.False(BotManager.EconomyFreeDeathmatch(Obs(null, rocks: 20), out _));
    }

    [Fact]
    public void A_deathmatch_with_another_win_goal_keeps_the_economy()
    {
        var otherGoals = new[]
        {
            new MissionGoals { TeamKills = 40, Flags = 1 },
            new MissionGoals { TeamKills = 40, Artifacts = 1 },
            new MissionGoals { TeamKills = 40, TeamMoney = 1 },
            new MissionGoals { TeamKills = 40, TerritoryPercentage = 70 },
            new MissionGoals { TeamKills = 40, ConquestPercentage = 50 },
        };
        foreach (var goals in otherGoals)
        {
            Assert.False(BotManager.EconomyFreeDeathmatch(Obs(goals, rocks: 20), out string why));
            Assert.Contains("another win goal", why);
        }
    }

    [Fact]
    public void A_known_mineable_rock_keeps_todays_behaviour()
    {
        Assert.False(BotManager.EconomyFreeDeathmatch(Obs(new() { TeamKills = 40 }, rocks: 20, mineable: 1), out string why));
        Assert.Contains("mineable He3", why);
    }

    [Fact]
    public void An_incomplete_world_never_decides()
    {
        Assert.False(BotManager.EconomyFreeDeathmatch(Obs(new() { TeamKills = 40 }, ready: false, rocks: 20), out _));
        Assert.False(BotManager.EconomyFreeDeathmatch(Obs(new() { TeamKills = 40 }, rocks: 20, homeOre: null, neutralOre: null), out string why));
        Assert.Contains("not observed yet", why);
    }

    /// <summary>LM1 — m2xspiderw at the start of a fogged match: the side sees 15 of
    /// 414 rocks, none of them helium-3. That says nothing about the other sectors.</summary>
    [Theory]
    [InlineData(2, 4)]     // a map file: the native defaults (Igc/igc.h:1324-1325)
    [InlineData(0, 4)]     // ore only outside the homes
    [InlineData(2, 0)]     // ore only in the homes, none in sight yet
    public void Rocks_seen_so_far_never_prove_that_the_map_has_no_ore(int homeOre, int neutralOre)
    {
        foreach (int seen in new[] { 0, 15 })
        {
            Assert.False(BotManager.EconomyFreeDeathmatch(
                Obs(new() { TeamKills = 5, GameLengthSeconds = 600 }, rocks: seen, homeOre: homeOre, neutralOre: neutralOre), out string why));
            Assert.Contains("the map has ore", why);
        }
    }

    [Fact]
    public void A_map_made_without_any_rock_is_economy_free_at_once()
        => Assert.True(BotManager.EconomyFreeDeathmatch(Obs(new() { TeamKills = 40 }, rocks: 0), out _));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]    // a contact is a fight: hunt it, don't leave
    [InlineData(false, false, false)]  // outside the envelope: nothing to leave
    public void Standoff_withdraws_only_from_an_contact_free_envelope(bool inside, bool contact, bool expected)
        => Assert.Equal(expected, BotManager.ShouldLeaveEnemyHomeStandoff(inside, contact));

    [Fact]
    public void Standoff_hold_point_lies_outside_the_envelope_on_our_side()
    {
        var enemy = new Vector3(0, 0, 0);
        var own = new Vector3(5000, 0, 0);
        var mine = new Vector3(1500, 0, 0);          // camping near the enemy base
        var hold = BotManager.StandoffHoldPoint(enemy, own, mine, BotManager.EnemyHomeStandoff);
        Assert.True((hold - enemy).Length() > BotManager.EnemyHomeStandoff);
        Assert.True(hold.X > 0);                     // pushed toward our own home
        // Unknown own home: fall back to the direction away from the enemy base.
        var fallback = BotManager.StandoffHoldPoint(enemy, enemy, new Vector3(-800, 0, 0), BotManager.EnemyHomeStandoff);
        Assert.True((fallback - enemy).Length() > BotManager.EnemyHomeStandoff);
        Assert.True(fallback.X < 0);
    }

    [SkippableFact]
    public void Fighter_fleet_composes_one_representative_fighter_per_pilot()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var fleet = Showcase.ComposeFighterFleet(core, 5);
        var entry = Assert.Single(fleet);
        Assert.Equal(5, entry.Count);
        Assert.Equal(Showcase.HullRole.Fighter, Showcase.ClassifyHull(core.HullTypes[entry.HullId]));
        Assert.Throws<ArgumentOutOfRangeException>(() => Showcase.ComposeFighterFleet(core, 0));
    }

    // Booting a real mission (map generation + plan validation) takes ~15 s:
    // Live tier per the lane rule for any test over 10 s.
    [SkippableFact]
    [Trait("Tier", "Live")]
    public void The_public_example_config_loads_and_boots_as_a_deathmatch()
    {
        Require.Artwork();
        string root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "AllegianceCore.slnx")))
            root = Path.GetDirectoryName(root)!;
        Assert.NotNull(root);
        // The example ships the container path ("/artwork"); point it at this
        // machine's corpus (the env var Require.Artwork just proved present).
        var config = Allegiance.Server.ServerConfigLoader.Load(
            Path.Combine(root!, "examples", "server-deathmatch.json"),
            [("port", "0"), ("artpath", Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH")!)]);
        using var server = new Allegiance.Server.Server();
        server.SpawnInitialMinersAtBoot = false;
        server.Boot(config);
        var mission = server.Missions[0];
        Assert.True(mission.Goals.IsDeathMatchGame);
        Assert.Equal(40, mission.Goals.TeamKills);
        Assert.False(mission.Goals.IsCountdownGame);
        Assert.Equal(0, mission.Research.InitialMinersPerTeam);
        Assert.Equal(Allegiance.Core.Wire.MissionDef.UnlimitedLives, mission.Lives);
    }

    [SkippableFact]
    public void Ordinary_showcase_composition_is_unchanged()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var mixed = Showcase.ComposeShowcaseFleetCount(core, 15);
        Assert.True(mixed.Sum(e => e.Count) == 15);
        Assert.Contains(mixed, e => Showcase.ClassifyHull(core.HullTypes[e.HullId]) != Showcase.HullRole.Fighter);
    }
}
