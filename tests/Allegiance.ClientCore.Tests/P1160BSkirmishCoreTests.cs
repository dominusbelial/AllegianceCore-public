using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1160b — finding an expansion core, the Content row, and what a match on it is started with.</summary>
[Trait("Requires", "Artwork")]
public sealed class P1160BSkirmishCoreTests(P1160BExpansion expansion) : IClassFixture<P1160BExpansion>
{
    private static StaticCore Load(string dir, string file) => StaticCore.Load(IgcReader.ParseFile(Path.Combine(dir, file)));

    [SkippableFact]
    public void An_expansion_is_recognised_by_what_it_holds()
    {
        Require.Artwork();
        var found = Assert.Single(ExpansionCore.Discover(expansion.Dir), e => e.FileName == P1160BExpansion.File);
        Assert.Equal([(P1160BExpansion.Race, P1160BExpansion.RaceName)], found.NewRaces.Select(r => ((short)r.Id, r.Name)));
        Assert.Equal([P1160BExpansion.Fighter], found.NewHulls);
        Assert.Equal([P1160BExpansion.Gun], found.NewParts);
        Assert.Equal([P1160BExpansion.Model], found.NewModels);

        var stock = Load(expansion.Dir, ExpansionCore.StockFile);
        var core = Load(expansion.Dir, P1160BExpansion.File);
        Assert.Null(ExpansionCore.Compare("Copy.igc", stock, stock));         // adds no race
        Assert.Null(ExpansionCore.Compare("Less.igc", core, stock));          // drops objects
        Assert.NotNull(ExpansionCore.Compare("TwelveLetter.igc", stock, core));
        Assert.Null(ExpansionCore.Compare("ThirteenChars.igc", stock, core)); // the mission message would cut the name
    }

    [Fact]
    public void A_missing_or_empty_artwork_folder_offers_the_stock_core_only()
    {
        var empty = Directory.CreateTempSubdirectory("p1160b-empty-");
        try
        {
            Assert.Same(SkirmishCore.Stock, Assert.Single(SkirmishCore.Installed(empty.FullName)));
            Assert.Same(SkirmishCore.Stock, Assert.Single(SkirmishCore.Installed(Path.Combine(empty.FullName, "none"))));
            File.WriteAllBytes(Path.Combine(empty.FullName, ExpansionCore.StockFile), [1]);
            File.WriteAllBytes(Path.Combine(empty.FullName, "broken.igc"), new byte[64]);
            Assert.Same(SkirmishCore.Stock, Assert.Single(SkirmishCore.Installed(empty.FullName)));
        }
        finally { empty.Delete(true); }
    }

    [Fact]
    public void Without_an_expansion_the_screen_is_the_old_one()
    {
        var menu = new SkirmishScreenModel();
        string[] before = menu.Rows;
        menu.Move(3);
        menu.Offer([SkirmishCore.Stock]);
        Assert.Equal(3, menu.Selected);
        Assert.Equal(before, menu.Rows);
        Assert.Equal((SkirmishScreenModel.RowCount, "Your race: "), (menu.Count, menu.Rows[0][..11]));
        menu.Select(SkirmishScreenModel.StartRow); Assert.True(menu.OnStart);
        menu.Select(SkirmishScreenModel.BackRow); Assert.True(menu.OnBack);
        menu.Move(1); Assert.Equal(0, menu.Selected);
    }

    [SkippableFact]
    public void The_content_row_switches_the_races_and_every_other_row_still_works()
    {
        Require.Artwork();
        var menu = new SkirmishScreenModel();
        string[] stockRows = menu.Rows;
        menu.Offer([SkirmishCore.Stock, expansion.Choice]);
        Assert.Equal(["Content: Standard", .. stockRows], menu.Rows);
        Assert.Equal((SkirmishScreenModel.RowCount + 1, 0), (menu.Count, menu.Selected));
        menu.Change(1);
        Assert.Equal(["Content: Test Hive (TestExp)", "Your race: Test Hive", .. stockRows[1..]], menu.Rows);
        menu.Move(1);
        var races = new HashSet<int>();
        for (int i = 0; i < 11; i++) { races.Add(menu.Options.PlayerCiv); menu.Change(1); }
        Assert.Equal(11, races.Count);
        Assert.Equal(P1160BExpansion.Race, menu.Options.PlayerCiv);
        menu.Move(1); menu.Move(1); menu.Change(1);
        Assert.Equal(SkirmishSize.Medium, menu.Options.Size);
        menu.Select(SkirmishScreenModel.StartRow + 1); Assert.True(menu.OnStart);
        menu.Move(1); Assert.True(menu.OnBack);
        menu.Move(1); menu.Change(-1);
        Assert.True(menu.Options.Core.IsStock);
        Assert.Equal(new SkirmishOptions().PlayerCiv, menu.Options.PlayerCiv);
        // The panel head has only the stock files.
        var panel = new SkirmishScreenModel(SkirmishProfile.Panel);
        panel.Offer([SkirmishCore.Stock, expansion.Choice]);
        Assert.Single(panel.Cores);
    }

    [SkippableFact]
    public void The_choice_is_remembered_and_falls_back_when_the_core_is_gone()
    {
        Require.Artwork();
        var chosen = new SkirmishOptions { EnemyCiv = 101 }.On(expansion.Choice) with { PlayerCiv = P1160BExpansion.Race };
        var prefs = JsonSerializer.Deserialize<SkirmishPrefs>(JsonSerializer.Serialize(SkirmishPrefs.From(chosen)))!;
        Assert.Equal(P1160BExpansion.File, prefs.Core);
        var back = prefs.ToOptions([SkirmishCore.Stock, expansion.Choice]);
        Assert.Equal((P1160BExpansion.File, (int)P1160BExpansion.Race, 101), (back.Core.FileName, back.PlayerCiv, back.EnemyCiv));
        var gone = prefs.ToOptions([SkirmishCore.Stock]);
        Assert.Equal((true, new SkirmishOptions().PlayerCiv, 101), (gone.Core.IsStock, gone.PlayerCiv, gone.EnemyCiv));
        Assert.DoesNotContain("Core", JsonSerializer.Serialize(SkirmishPrefs.From(new())));
    }

    [SkippableFact]
    public void The_server_the_race_names_and_the_file_check_follow_the_core()
    {
        Require.Artwork();
        var options = new SkirmishOptions().On(expansion.Choice) with { PlayerCiv = P1160BExpansion.Race };
        var config = options.CreateConfig(expansion.Dir);
        Assert.Equal(P1160BExpansion.File, config.StaticCore);
        Assert.Equal(P1160BExpansion.RaceName, config.Games[0].SideNames![0]);
        Assert.Equal(ExpansionCore.StockFile, new SkirmishOptions().CreateConfig(expansion.Dir).StaticCore);
        Assert.Throws<ArgumentException>(() => new SkirmishOptions { PlayerCiv = P1160BExpansion.Race }.CreateConfig(expansion.Dir));
        Assert.Contains("local skirmish", Assert.Throws<ArgumentException>(() => (options with { HostLan = true }).CreateConfig(expansion.Dir)).Message);

        options.Core.RequireFiles(expansion.Dir);
        string installed = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var missing = Assert.Throws<FileNotFoundException>(() => options.Core.RequireFiles(installed));
        Assert.Equal("Test Hive is not completely installed. Missing in the artwork folder: TestExp.igc, expfig01.mdl, expfig01.cvh.", missing.Message);
        SkirmishCore.Stock.RequireFiles(Path.Combine(installed, "none"));   // the stock core keeps its own checks
    }
}
