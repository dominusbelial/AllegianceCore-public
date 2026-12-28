using Xunit;
using Allegiance.TestInfra;
using Allegiance.Core.Wire;
using Allegiance.Core.Model;
using Allegiance.Core;
using Allegiance.ClientCore.Session;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>The strike wing that assembles at home (<c>finale_gather_seconds</c>).</summary>
public sealed class BotFinaleGatherTests
{
    [Fact]
    public void The_escorts_hold_the_enemy_home_and_no_nova_bomb_falls_before_the_attack()
    {
        Assert.True(BotManager.EscortHoldsEnemyHome(150, 7, 7, 5));
        Assert.False(BotManager.EscortHoldsEnemyHome(150, 7, 7, 7));    // the bombers are here: beside them
        Assert.False(BotManager.EscortHoldsEnemyHome(150, 5, 7, 5));
        Assert.False(BotManager.EscortHoldsEnemyHome(0, 7, 7, 5));      // without gathering as before
        Assert.True(BotManager.NovaTime(200, 5));
        Assert.False(BotManager.NovaTime(215, 5));
    }

    [Theory]
    [InlineData(0, true)] [InlineData(11.9, true)] [InlineData(12, false)] [InlineData(179, false)] [InlineData(180, true)] [InlineData(1_800_000_000, true)]
    public void The_way_is_open_for_a_moment_at_each_departure(double clock, bool open) => Assert.Equal(open, BotManager.GatherOpen(clock, 180));

    [Fact]
    public void Every_pilot_waits_at_a_place_of_its_own_in_front_of_the_aleph()
    {
        foreach (var mouth in new[] { new Vector3(4000, 1000, 0), new Vector3(0, 0, 5000), new Vector3(-300, 6000, -200), new Vector3(0, 0, 0) })
        {
            var places = Enumerable.Range(8100, 48).Select(id => BotManager.GatherPoint(mouth, (short)id)).ToArray();
            foreach (var place in places) Assert.InRange((place - mouth).Length(), 1199, 1750);
            float closest = float.MaxValue;
            for (int i = 0; i < places.Length; i++)
                for (int j = 0; j < i; j++) closest = MathF.Min(closest, (places[i] - places[j]).Length());
            Assert.True(closest > 40, $"closest={closest}");
        }
    }

    [Theory] [InlineData("0")] [InlineData("60")] [InlineData("900")]
    public void The_option_accepts_its_range(string value) => Assert.Equal(double.Parse(value), Read(value).GatherSeconds);

    [Theory] [InlineData("-1")] [InlineData("30")] [InlineData("901")]
    public void A_wrong_value_is_refused(string value) => Assert.Throws<ArgumentException>(() => Read(value));

    private static ShowcaseFinale.Settings Read(string value) => McpTools.ReadFinaleSettings(
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>($$"""{"finale_gather_seconds":{{value}}}""")!, false);

    /// <summary>The Nova Bomb Reactor (94) has a long scanner range, so scouts once dropped it as a scanner and killed whole fleets.</summary>
    [SkippableFact]
    public void A_scout_never_takes_a_bomb_for_a_scanner()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        Assert.Equal([(short)94], core.ProbeTypes.Where(t => TechLoadoutSelector.IsBombProbe(core, t.Value)).Select(t => t.Key).ToArray());
        double Score(short id) => TechLoadoutSelector.SupportScore(core, TechLoadoutSelector.Part(core, id), Showcase.HullRole.Scout);
        Assert.Equal(0, Score(94));
        Assert.True(Score(17) > 0);   // the Pulse Probe is a scanner
    }

    [Theory]
    [InlineData(0, false)] [InlineData(99, false)] [InlineData(100, true)] [InlineData(124.9, true)] [InlineData(125, false)] [InlineData(149, false)]
    public void The_resonator_is_fired_shortly_before_a_departure(double clock, bool fires) => Assert.Equal(fires, BotManager.ResonatorTime(clock, 150));

    [SkippableFact]
    public void A_bomber_swaps_its_missiles_for_a_resonator_that_spares_the_waiting_wing()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        const short civ = 3, dock = 44;
        var all = TechTreeBitMask.FromBytes(Enumerable.Repeat((byte)0xff, 50).ToArray());
        var fit = TechLoadoutSelector.Select(core, civ, Showcase.HullRole.Bomber, all, dock)!;
        var armed = BotManager.WithResonator(core, civ, all, dock, long.MaxValue, fit);
        var weapon = Assert.Single(armed.Parts, p => BotManager.Resonator(core, p.PartId) is not null);
        Assert.Equal(1000, BotManager.Resonator(core, weapon.PartId)!.Value.BlastRadius);   // the wing waits 1,200 m away
        Assert.True(TechLoadoutSelector.Legal(core, civ, all, dock, armed.HullId, armed.Parts));
        Assert.Same(fit, BotManager.WithResonator(core, civ, all, dock, 0, fit));   // no money: the old loadout
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_scout_swaps_its_probes_for_one_nova_bomb()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        const short civ = 3, dock = 44;
        var all = TechTreeBitMask.FromBytes(Enumerable.Repeat((byte)0xff, 50).ToArray());
        var fit = TechLoadoutSelector.Select(core, civ, Showcase.HullRole.Scout, all, dock)!;
        bool Bomb(short part) => TechLoadoutSelector.Part(core, part).Type is DataPartTypeIGC.ProbeLauncher p
            && core.ProbeTypes.TryGetValue(p.ExpendableTypeId, out var probe) && TechLoadoutSelector.IsBombProbe(core, probe);
        Assert.DoesNotContain(fit.Parts, p => Bomb(p.PartId));   // never by itself
        var armed = BotManager.WithNovaBomb(core, civ, all, dock, long.MaxValue, fit);
        Assert.Equal(1, Assert.Single(armed.Parts, p => Bomb(p.PartId)).Amount);
        Assert.True(TechLoadoutSelector.Legal(core, civ, all, dock, armed.HullId, armed.Parts));
        Assert.Same(fit, BotManager.WithNovaBomb(core, civ, all, dock, 0, fit));
    }
}
