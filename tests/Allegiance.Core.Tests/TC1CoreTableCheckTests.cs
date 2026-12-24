using System.Text;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;
using Allegiance.TestInfra;
using Core2Txt = Allegiance.Tools.Core2Txt.Program;

namespace Allegiance.Core.Tests;

/// <summary>
/// TC1: <c>Text2Core</c> reads every cell before it writes and refuses a table that would give a broken core without a
/// word: a table saved from a spreadsheet (commas, quotes), a decimal comma, a line with the wrong number of columns.
/// One plain message per fault — file, line, column title, what is there, what a good value looks like — at most ten,
/// then how many more. The tables are made up here (see <see cref="SmallCore"/>), so only the stock-core test needs the
/// artwork folder.
/// </summary>
public sealed class TC1CoreTableCheckTests
{
    private static string Read(string folder, string table) => File.ReadAllText(Path.Combine(folder, table + ".csv"), Encoding.Latin1);

    private static void Write(string folder, string table, string text) =>
        File.WriteAllText(Path.Combine(folder, table + ".csv"), text, Encoding.Latin1);

    private static void Rewrite(string folder, string table, Func<string[], string[]> change)
    {
        var lines = Read(folder, table).Split("\r\n");
        var kept = lines.Select((line, i) => i == 0 || line.Length == 0 ? line : string.Join('\t', change(line.Split('\t'))));
        File.WriteAllText(Path.Combine(folder, table + ".csv"), string.Join("\r\n", kept), Encoding.Latin1);
    }

    /// <summary>A table written the way core2txt writes it: its own header, then the number rows.</summary>
    private static void WriteRows(string folder, string table, IEnumerable<string[]> rows) =>
        Write(folder, table, CoreFiles.Get(table).Header + "\r\n"
            + string.Join("\r\n", rows.Select(r => string.Join('\t', r))) + "\r\n");

    private static List<string> Messages(IReadOnlyList<CoreTextFault> faults) => faults.Select(CoreTextCheck.Message).ToList();

    /// <summary>A good table set passes the check, and Text2Core writes exactly what the plain build writes today.</summary>
    [Fact]
    public void A_good_core_has_no_fault_and_writes_the_same_body_as_before()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        Assert.Empty(Messages(CoreTextCheck.Run(folder)));

        string outPath = Path.Combine(core.Folder, "cli.igc");
        Assert.Equal(0, Core2Txt.Main(["Text2Core", folder, outPath]));
        Assert.Equal(StaticCoreRoundtrip.ImportBody(folder, out _), IgcReader.ParseFile(outPath).Body.ToArray());
    }

    /// <summary>Mistake 2a of the page: a spreadsheet saved the table with commas instead of tabs, so every line is one
    /// wide column. Nothing was written.</summary>
    [Fact]
    public void Commas_instead_of_tabs_are_refused_with_file_line_and_columns()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        Write(folder, "TypesOfProjectiles", Read(folder, "TypesOfProjectiles").Replace('\t', ','));

        var faults = CoreTextCheck.Run(folder);
        Assert.Equal(["TypesOfProjectiles.csv:2: the line has 1 column. Good: 17 columns with one tab between them"], Messages(faults));

        string outPath = Path.Combine(core.Folder, "comma.igc");
        Assert.Equal(1, Core2Txt.Main(["Text2Core", folder, outPath]));
        Assert.False(File.Exists(outPath));
    }

    /// <summary>Mistake 2b of the page: a spreadsheet added quotes around every cell. The game reads the quote as the
    /// first character of a number, so the cell has to be named.</summary>
    [Fact]
    public void Quotes_around_the_cells_are_refused_with_the_column_title()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        Rewrite(folder, "TypesOfShips", cells => cells.Select(c => $"\"{c}\"").ToArray());

        var faults = CoreTextCheck.Run(folder);
        Assert.Equal("TypesOfShips.csv:2: column 'ID': '\"1\"' is not a number the game can read. Good: a whole number, for example 100", Messages(faults)[0]);
        Assert.All(faults, f => Assert.Equal("TypesOfShips", f.File));
        Assert.Contains(faults, f => f.Line == 2 && f.Column == 0);
    }

    /// <summary>Mistake 3 of the page: <c>4,2</c> for <c>4.2</c>. The message says what the game would really read; the
    /// reader in the game keeps behaving as it did (it is not stricter than native).</summary>
    [Fact]
    public void A_decimal_comma_is_refused_and_says_what_the_game_would_read()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        core.Set("TypesOfProjectiles", 1, "POWER", "4,2");
        WriteRows(folder, "TypesOfProjectiles", core.Table("TypesOfProjectiles"));

        Assert.Equal(
            ["TypesOfProjectiles.csv:2: column 'POWER': '4,2' is read as 4, because the game stops at the first character it cannot use in a number. "
             + "Good: a point, not a comma: 4.2, not 4,2"],
            Messages(CoreTextCheck.Run(folder)));

        // What the core held, silently, before this check: Text2Core's build path never looks at the cell.
        byte[] igc = StaticCoreRoundtrip.BuildIgc(folder);
        Assert.Equal(4f, StaticCore.Load(IgcReader.Parse(igc)).ProjectileTypes[1].Power);

        // The game's own read of the folder is unchanged: a float cell it cannot read whole stops it, exactly as today.
        var refused = Assert.Throws<InvalidDataException>(() => new StaticCoreCache().Load("small", folder));
        Assert.Contains("invalid finite number '4,2'", refused.Message);

        // A whole-number cell is still read up to the comma by the game, as native atoi does; the check is Text2Core's.
        core.Set("TypesOfProjectiles", 1, "POWER", "1");
        core.Set("Weapons", 1, "PRICE", "1,2");
        WriteRows(folder, "Weapons", core.Table("Weapons"));
        WriteRows(folder, "TypesOfProjectiles", core.Table("TypesOfProjectiles"));
        Assert.Contains(CoreTextCheck.Run(folder), f => f.File == "Weapons" && f.What.StartsWith("'1,2' is read as 1", StringComparison.Ordinal));
        using var lease = new StaticCoreCache().Load("small", folder);
        Assert.Equal(1, lease.Core.PartTypes.Values.Single(p => p.EquipmentType == EquipmentType.Weapon).Price);
    }

    /// <summary>A line with fewer columns than its table has is refused — the values after it move one column left.</summary>
    [Fact]
    public void A_missing_column_is_refused_but_a_line_that_ends_one_short_is_not()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        string good = Read(folder, "Weapons");
        Rewrite(folder, "Weapons", cells => cells[..^2]);
        Assert.Equal(["Weapons.csv:2: the line has 22 columns. Good: 24 columns with one tab between them"], Messages(CoreTextCheck.Run(folder)));

        // Native std::getline drops a trailing empty cell, so a last column left empty comes back one shorter. That is
        // a good table, and every stock table whose last column is empty is written this way.
        Write(folder, "Weapons", good);
        Rewrite(folder, "Weapons", cells => cells[..^1]);
        Assert.Empty(Messages(CoreTextCheck.Run(folder)));
    }

    /// <summary>Ten faults are shown, then the count of the rest.</summary>
    [Fact]
    public void Ten_faults_are_shown_and_the_rest_are_counted()
    {
        var faults = Enumerable.Range(1, 12)
            .Select(i => new CoreTextFault("Weapons", i, -1, "", $"the line has {i} column{(i == 1 ? "" : "s")}", "24 columns with one tab between them"))
            .ToList();
        var lines = CoreTextCheck.Lines(faults).ToList();
        Assert.Equal(CoreTextCheck.Shown + 1, lines.Count);
        Assert.Equal("Weapons.csv:1: the line has 1 column. Good: 24 columns with one tab between them", lines[0]);
        Assert.Equal("and 2 more.", lines[^1]);
        Assert.Single(CoreTextCheck.Lines(faults[..1]));
    }

    /// <summary>The stock core's exported text has no fault, and Text2Core returns the original bytes.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void The_stock_core_text_has_no_fault_and_round_trips_to_the_same_bytes()
    {
        Require.Artwork();
        string corePath = Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc");
        using var tmp = new TempDir();
        string folder = Path.Combine(tmp.Path, "text");
        Assert.Equal(0, Core2Txt.Main(["Core2Text", corePath, folder]));

        Assert.Empty(Messages(CoreTextCheck.Run(folder)));
        string outPath = Path.Combine(tmp.Path, "back.igc");
        Assert.Equal(0, Core2Txt.Main(["Text2Core", folder, outPath]));
        Assert.Equal(File.ReadAllBytes(corePath), File.ReadAllBytes(outPath));
    }

    /// <summary>One edit of the page's own row (<c>POWER</c> of shot 39) gives exactly one fault, in that row.</summary>
    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void One_edited_number_is_the_only_fault_of_the_stock_core()
    {
        Require.Artwork();
        string corePath = Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc");
        using var tmp = new TempDir();
        string folder = Path.Combine(tmp.Path, "text");
        Assert.Equal(0, Core2Txt.Main(["Core2Text", corePath, folder]));
        var lines = Read(folder, "TypesOfProjectiles").Split("\r\n");
        for (int i = 1; i < lines.Length; i++)
        {
            var cells = lines[i].Split('\t');
            if (cells[0] != "39") continue;
            cells[1] = "4,2";
            lines[i] = string.Join('\t', cells);
        }
        Write(folder, "TypesOfProjectiles", string.Join("\r\n", lines));

        var faults = CoreTextCheck.Run(folder);
        Assert.Contains(faults, f => f.File == "TypesOfProjectiles" && f.Column == SmallCore.Column("TypesOfProjectiles", "POWER")
            && f.What.StartsWith("'4,2' is read as 4", StringComparison.Ordinal));
        Assert.All(faults, f => Assert.Equal("TypesOfProjectiles", f.File));
        string outPath = Path.Combine(tmp.Path, "dec.igc");
        Assert.Equal(1, Core2Txt.Main(["Text2Core", folder, outPath]));
        Assert.False(File.Exists(outPath));
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "tc1-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch { /* best effort */ }
        }
    }
}
