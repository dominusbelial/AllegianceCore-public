using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

public sealed partial class BotFixRegressionTests
{
    private static HomeDeparture Departure(int ordinal = 0) => new(new(ordinal, false, false), _ => null);

    [Fact, Trait("Tier", "Fast")]
    public void P1106_occupancy_holds_at_capacity_and_releases_when_home_clears()
    {
        var pilot = Departure();
        Assert.False(pilot.Hold(47, 0, 0));
        Assert.True(pilot.Hold(48, 0, 1));
        Assert.True(pilot.Hold(0, 48, 2));
        Assert.False(pilot.Hold(3, 4, 3));
    }

    [Fact, Trait("Tier", "Fast")]
    public void P1106_persistent_saturation_bounds_a_dock_wait_without_spending_retries()
    {
        using var cs = Session();
        cs.World.Apply(new MissionDef { DwCookie = 12 });
        DefenseMap(cs.World);
        var cluster = cs.World.Clusters[1];
        cs.World.Apply(new ExportCluster { Cluster = cluster with { HomeSector = true } });
        cs.World.Apply(new DockedNotify { StationId = 100 });
        var bot = Bot(cs);
        var departure = new HomeDeparture(new(7, false, false), k => new(k, 100, []));
        Set(bot, "Departure", departure);
        var launches = new List<bool>();
        Action<short, bool, IReadOnlyList<ExpandedPartData>> send = (_, launch, _) => launches.Add(launch);
        foreach (double t in new double[] { 5, 11, 50, 71 })
            Call("RelaunchDockedPod", null, bot, cs, t, send);
        Assert.Empty(launches);
        Assert.Equal(0, Get<int>(bot, "RelaunchAttempts"));
        Call("RelaunchDockedPod", null, bot, cs, 72.0, send);
        Assert.Equal([true], launches);
    }

    [Fact, Trait("Tier", "Fast")]
    public void P1106_groups_take_different_known_exits_and_keep_their_mouth()
    {
        var pilots = Enumerable.Range(0, 9).Select(i => Departure(i)).ToArray();
        Assert.All(pilots, p => Assert.Null(p.SelectExit([])));
        Assert.Equal(new short?[] { 11, 11, 11, 21, 21, 21, 31, 31, 31 },
            pilots.Select(p => p.SelectExit([11, 21, 31])));
        Assert.Equal((short)21, pilots[3].SelectExit([5, 11, 21, 31]));
    }

    [Fact, Trait("Tier", "Fast")]
    public void P1106_each_side_keeps_two_home_fighters_and_launches_lead_scouts()
    {
        var roster = new HomeRoster();
        foreach (short side in new short[] { 0, 1 })
        {
            var slots = Enumerable.Range(0, 20).Select(i => roster.Assign(true, 200, side, i,
                i < 10 ? "Fighter" : i < 18 ? "Scout" : "support")!).ToArray();
            Assert.Equal(2, slots.Count(s => s.Screen));
            Assert.Equal(4, slots.Count(s => s.ScoutLead));
            Assert.All(slots.Take(2), s => Assert.True(s.Screen));
            Assert.All(slots.Skip(18), s => Assert.False(s.Priority));
            foreach (var slot in slots.Where(s => s.Priority))
            {
                var pilot = new HomeDeparture(slot, _ => null);
                Assert.False(pilot.Hold(99, 99, 0));
                Assert.Equal(slot.Screen, pilot.SelectExit([11]) is null);
            }
        }
        var scoutsOnly = Enumerable.Range(0, 10).Select(i => roster.Assign(true, 80, 2, i, "Scout")!).ToArray();
        Assert.Equal(4, scoutsOnly.Count(s => s.ScoutLead));
        Assert.Equal(2, scoutsOnly.Count(s => s.Screen));
    }

    [Fact, Trait("Tier", "Fast")]
    public void P1106_ten_pilots_bypass_pacing_with_option_on()
    {
        var roster = new HomeRoster();
        for (int i = 0; i < 10; i++) Assert.Null(roster.Assign(true, 10, 0, i, "Fighter"));
    }

    [Fact, Trait("Tier", "Fast")]
    public void P1106_default_off_replays_the_original_launch_requests()
    {
        bool enabled = DriverOptions.Parse(["unused", "1", "--skirmish", "200/200"]).PaceHome;
        Assert.False(enabled);
        var slot = new HomeRoster().Assign(enabled, 200, 0, 80, "Fighter");
        Assert.Null(slot);
        using var cs = Session();
        cs.World.Apply(new DockedNotify { StationId = 100 });
        var bot = Bot(cs);
        var transcript = new List<(double Time, short Hull, bool Launch)>();
        foreach (double now in new double[] { 0, .1, 4.9, 5, 10, 15 })
        {
            Action<short, bool, IReadOnlyList<ExpandedPartData>> send = (h, launch, _) => transcript.Add((now, h, launch));
            Call("RelaunchDockedPod", null, bot, cs, now, send);
        }
        Assert.Equal([(0d, (short)15, true), (5d, (short)15, true), (10d, (short)15, true)], transcript);
    }

    [Fact, Trait("Tier", "Fast")]
    public void P1106_sibling_reports_sum_own_pilots_only_within_the_same_match_and_side()
    {
        var key = new HomeSectorKey(7, 1, "opening", 0, 101);
        var coordinator = new ScenarioCoordinator(new(false, .1, 2), false);
        var a = CoordinationState.Empty with { Home = [new(key, 30, [3, 1])] };
        var b = CoordinationState.Empty with { Home = [new(key, 21, [1, 5]),
            new(key with { Match = "next" }, 99, [7]), new(key with { Side = 1 }, 90, [9])] };
        var rows = coordinator.Decide([a, b], 1, true).Home!;
        var own = Assert.Single(rows, r => r.Key == key);
        Assert.Null(coordinator.Decide([a, b with { Epoch = 1 }], 2, false).Home);
        Assert.Equal(51, own.Undocked);
        Assert.Equal(new short[] { 1, 3, 5 }, own.Exits);
    }
}
