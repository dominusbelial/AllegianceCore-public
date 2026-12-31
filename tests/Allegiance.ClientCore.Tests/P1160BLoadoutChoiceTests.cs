using System.Collections.Concurrent;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1160b — an expansion race buys its own fighter and gun; the stock races buy what they always bought.
/// Not parallel: the driver's core is one setting per process.</summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class P1160BLoadoutChoiceTests(P1160BExpansion expansion) : IClassFixture<P1160BExpansion>
{
    /// <summary>Made with the driver as it was before P1160b, on PCore001.igc. Races 2 and 3 since CR1: their repair ships carry a normal gun on the spare mount.</summary>
    private static readonly Dictionary<short, string> Before = new()
    {
        [1] = "DCA7FC7ED1DD37C8", [2] = "39104AE5D45BDF56", [3] = "2857CF98E200FC31", [4] = "2C1E2CF19E3092FF",
        [5] = "0FD9E56C787F6CE9", [18] = "7C80A7718BC0B80D", [25] = "24F7F21E17C6D565", [35] = "2F90E87A40A187DF",
        [101] = "A49BC1CC9BEE7C91", [201] = "4A46415912C6EDDE",
    };

    [SkippableTheory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]   // the same stock races, in a match on the expansion core
    [InlineData(true, 1)]
    public void All_ten_stock_races_choose_exactly_as_before(bool onExpansion, int half)
    {
        Require.Artwork();
        using var run = P1160BExpansion.Drive(expansion.Dir, onExpansion ? P1160BExpansion.File : null);
        var core = Catalog.RepresentativeCore();
        Assert.Equal(onExpansion, Catalog.ExpansionOf(core) is not null);
        Assert.Equal(Allegiance.SinglePlayer.SkirmishOptions.Civilizations.Select(c => (short)c.Id).Order(), Before.Keys.Order());
        var now = new ConcurrentDictionary<short, string>();
        var races = Before.Where((_, i) => i % 2 == half).ToDictionary();
        Parallel.ForEach(races.Keys, new() { MaxDegreeOfParallelism = 5 }, civ => now[civ] = P1160BLoadoutDigest.Of(core, civ));
        Assert.Equal(races.OrderBy(x => x.Key), now.OrderBy(x => x.Key));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_new_race_flies_its_fighter_with_its_gun_from_start_to_full_research(bool research)
    {
        Require.Artwork();
        using var run = P1160BExpansion.Drive(expansion.Dir, P1160BExpansion.File);
        var core = Catalog.RepresentativeCore();
        var state = new ResearchState(new ResearchTree(core, P1160BExpansion.Race));
        if (research) foreach (var step in state.Tree.Generate("PCore001").Steps) state.Apply(step);
        short dock = state.Stations.Order().First(d => TechLoadoutSelector.Select(core, P1160BExpansion.Race, Showcase.HullRole.Fighter, state.Techs, d) is not null);
        void Check(TechLoadoutSelector.Selection? s)
        {
            Assert.Equal(P1160BExpansion.Fighter, s!.HullId);
            Assert.Equal([0, 1], s.Parts.Where(p => p.PartId == P1160BExpansion.Gun).Select(p => (int)p.MountId).Order());
        }
        Check(TechLoadoutSelector.Select(core, P1160BExpansion.Race, Showcase.HullRole.Fighter, state.Techs, dock));
        for (int i = 0; i < 20; i++)
            Check(TechLoadoutSelector.SelectVaried(core, P1160BExpansion.Race, Showcase.HullRole.Fighter, state.Techs, dock, new(0, 1160, i,
                new Dictionary<short, int> { [P1160BExpansion.Fighter] = i }, new Dictionary<short, int> { [P1160BExpansion.Gun] = 2 * i })));
    }

    [SkippableTheory]
    [InlineData(P1160BExpansion.Race, true)]
    [InlineData((short)1, false)]
    public void The_mine_layer_seat_flies_the_new_fighter_only_for_the_new_race(short civ, bool newFighter)
    {
        Require.Artwork();
        using var run = P1160BExpansion.Drive(expansion.Dir, P1160BExpansion.File);
        var core = Catalog.RepresentativeCore();
        var state = new ResearchState(new ResearchTree(core, civ));
        short dock = state.Tree.Civ.InitialStationTypeId;
        foreach (bool varied in new[] { false, true })
        {
            var s = BotManager.PickTechLoadout(new(civ, dock, state.Techs, 100_000, Side: 0), Showcase.HullRole.Fighter,
                defensiveMines: true, varied: varied)!;
            Assert.Equal(newFighter, s.HullId == P1160BExpansion.Fighter);
            Assert.Equal(!newFighter, s.Parts.Any(p => Showcase.IsMineLauncher(core, p.PartId)));
        }
    }

    [SkippableFact]
    public void The_driver_goes_from_stock_to_expansion_and_back()
    {
        Require.Artwork();
        foreach (string? file in new[] { null, P1160BExpansion.File, null })
        {
            using var run = P1160BExpansion.Drive(expansion.Dir, file);
            var core = Catalog.RepresentativeCore();
            Assert.Equal(file is not null, core.HullTypes.ContainsKey(P1160BExpansion.Fighter));
            Assert.Same(core, Catalog.RepresentativeCore());
            Assert.Equal(file, Catalog.ExpansionOf(core)?.FileName);
            Assert.True(core.HullTypes.ContainsKey(Catalog.DefaultFighterHull().Id));
        }
    }
}
