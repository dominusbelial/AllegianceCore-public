using System.Globalization;
using System.Text;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// LF1: in a text core, <c>Expendables.csv</c> counts for every launcher, as native reads it (<c>missionigc.cpp:746-796</c>), and an
/// edited table always wins over the <c>.coremeta</c> file beside it. Loaded through <see cref="StaticCoreCache"/>, as the game does.
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class LF1LauncherRowsTests
{
    /// <summary>PCore001 as tables, with cells set by column title.</summary>
    private sealed class TextFolder : IDisposable
    {
        public string Root { get; } = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "lf1", Guid.NewGuid().ToString("N"));
        public string Text => Path.Combine(Root, "text");
        public string Meta => Path.Combine(Text, StaticCoreRoundtrip.MetaFileName);
        public static string Source => Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), "PCore001.igc");

        public TextFolder(bool sidecar = true)
        {
            Require.Artwork();
            StaticCoreRoundtrip.Export(IgcReader.ParseFile(Source), Text);
            if (!sidecar) File.Delete(Meta);
        }

        private string File_(string table) => Path.Combine(Text, table + ".csv");
        public static int Column(string table, string title) => Array.IndexOf(CoreFiles.Get(table).Header.Split('\t'), title) is >= 0 and var c
            ? c : throw new ArgumentException($"{table} has no column {title}");
        public List<string[]> Rows(string table) =>
            File.ReadAllText(File_(table), Encoding.Latin1).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Split('\t')).ToList();
        public void Write(string table, IEnumerable<string[]> rows) => TextCoreFiles.Write(Text, CoreFiles.Get(table), rows.Select(r => string.Join('\t', r)));
        public void Edit(string table, int id, params (string Column, string Value)[] cells)
        {
            var rows = Rows(table);
            var row = rows.Single(r => int.Parse(r[0], CultureInfo.InvariantCulture) == id);
            foreach (var (column, value) in cells) row[Column(table, column)] = value;
            Write(table, rows);
        }
        public StaticCore Load()
        {
            using var lease = new StaticCoreCache().Load("lf1", Text);
            return lease.Core;
        }
        /// <summary>Launchers of one kind in the order of Expendables.csv, as the numbers of what they launch.</summary>
        public List<int> Launched(string table)
        {
            var kind = Rows(table).Select(r => r[0]).ToHashSet();
            return Rows("Expendables").Select(r => r[0]).Where(kind.Contains).Select(int.Parse).ToList();
        }
        public void Dispose() { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }

    private sealed record Def(int Price, uint Time, string Model, string Icon, string Name, string Description, byte Group, string Required, string Effects);

    private static Def LauncherOf(StaticCore core, string table, int id)
    {
        static string Hex(byte[] b) => Convert.ToHexString(b);
        short key = (short)id;
        switch (table)
        {
            case "ExpendableMissiles":
                var a = core.MissileTypes[key];
                return new(a.Price, a.TimeToBuild, a.LauncherModelName, a.LauncherIconName, a.LauncherName, a.LauncherDescription, a.LauncherGroupId, Hex(a.LauncherTtbmRequired), Hex(a.LauncherTtbmEffects));
            case "ExpendableMines":
                var b = core.MineTypes[key];
                return new(b.Price, b.TimeToBuild, b.LauncherModelName, b.LauncherIconName, b.LauncherName, b.LauncherDescription, b.LauncherGroupId, Hex(b.LauncherTtbmRequired), Hex(b.LauncherTtbmEffects));
            case "ExpendableProbes":
                var c = core.ProbeTypes[key];
                return new(c.Price, c.TimeToBuild, c.LauncherModelName, c.LauncherIconName, c.LauncherName, c.LauncherDescription, c.LauncherGroupId, Hex(c.LauncherTtbmRequired), Hex(c.LauncherTtbmEffects));
            default:
                var d = core.ChaffTypes[key];
                return new(d.Price, d.TimeToBuild, d.LauncherModelName, d.LauncherIconName, d.LauncherName, d.LauncherDescription, d.LauncherGroupId, Hex(d.LauncherTtbmRequired), Hex(d.LauncherTtbmEffects));
        }
    }

    private static string Mask(string firstBytes) => firstBytes.PadRight(100, '0');

    public static TheoryData<string, string, bool> Launchers()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (string table in new[] { "ExpendableMissiles", "ExpendableMines", "ExpendableProbes", "ExpendableChaff" })
            foreach (string which in new[] { "first", "middle", "last" })
                foreach (bool sidecar in new[] { true, false }) data.Add(table, which, sidecar);
        return data;
    }

    [SkippableTheory]
    [MemberData(nameof(Launchers))]
    public void An_edit_of_any_launcher_reaches_the_loaded_core(string table, string which, bool sidecar)
    {
        using var folder = new TextFolder(sidecar);
        var ids = folder.Launched(table);
        Assert.True(ids.Count >= 3, $"{table}: {ids.Count} launchers");
        int id = which switch { "first" => ids[0], "middle" => ids[ids.Count / 2], _ => ids[^1] };
        folder.Edit("Expendables", id, ("PRICE", "4321"), ("TIME TO BUILD", "77"), ("MODEL NAME", "lf1mdl"), ("ICON NAME", "lf1icn"),
            ("NAME", "LF1 Edited"), ("DESCRIPTION", "Edited."), ("GROUP", "5"), ("TECH REQUIRED", Mask("21")), ("TECH EFFECT", Mask("0042")));
        var core = folder.Load();
        Assert.Equal(new Def(4321, 77, "lf1mdl", "lf1icn", "LF1 Edited", "Edited.", 5, Mask("21"), Mask("0042")), LauncherOf(core, table, id));
        // Every other launcher keeps its own values.
        var stock = StaticCore.Load(IgcReader.ParseFile(TextFolder.Source));
        Assert.All(ids.Where(i => i != id), i => Assert.Equal(LauncherOf(stock, table, i), LauncherOf(core, table, i)));
    }

    [SkippableFact]
    public void Of_two_launchers_for_one_missile_the_later_line_counts()
    {
        using var folder = new TextFolder();
        var rows = folder.Rows("Expendables");
        var copy = (string[])rows[1].Clone();
        copy[1] = "9001";
        copy[TextFolder.Column("Expendables", "PRICE")] = "777";
        folder.Write("Expendables", rows.Append(copy)); // other launchers stand between the two
        string table = new[] { "ExpendableMissiles", "ExpendableMines", "ExpendableProbes", "ExpendableChaff" }
            .Single(t => folder.Rows(t).Any(r => r[0] == copy[0]));
        Assert.Equal(777, LauncherOf(folder.Load(), table, int.Parse(copy[0], CultureInfo.InvariantCulture)).Price);
    }

    private static List<(IgcObjectType Type, int Id, byte[] Bytes)> Records(IgcFile f)
    {
        StaticCoreRoundtrip.RegisterCodecs();
        return f.Records.Select(r => f.Body.Slice(r.PayloadOffset, r.Size).ToArray() is var b ? (r.Type, TypeCodecRegistry.RecordId(r.Type, b), b) : default).ToList();
    }

    /// <summary>Every table but Constants: change one line, and that item is the one the tables alone give, while all others keep every byte.</summary>
    [SkippableTheory]
    [InlineData("TypesOfShips", "PRICE")]
    [InlineData("TypesOfStations", "PRICE")]
    [InlineData("TypesOfProjectiles", "SPEED")]
    [InlineData("Weapons", "PRICE")]
    [InlineData("Shields", "PRICE")]
    [InlineData("Cloaks", "PRICE")]
    [InlineData("Afterburners", "PRICE")]
    [InlineData("Packs", "PRICE")]
    [InlineData("Expendables", "PRICE")]
    [InlineData("ExpendableMissiles", "POWER")]
    [InlineData("ExpendableMines", "POWER")]
    [InlineData("ExpendableMines", "RADIUS")]
    [InlineData("ExpendableProbes", "SCAN RANGE")]
    [InlineData("ExpendableChaff", "STRENGTH")]
    [InlineData("Developments", "PRICE")]
    [InlineData("TypesOfDrones", "PRICE")]
    [InlineData("Civilizations", "INCOME MODIFIER")]
    [InlineData("TypesOfTreasures", "ZONE ONLY")]
    [InlineData("GlobalAttributes", "MAX SPEED")]
    [InlineData("ShipsSFX", "EXTERIOR")]
    [InlineData("StationsSFX", "EXTERIOR")]
    public void An_edited_line_gets_nothing_from_the_sidecar_and_the_others_keep_every_byte(string table, string column)
    {
        using var folder = new TextFolder();
        var rows = folder.Rows(table);
        var row = rows[rows.Count / 2];
        int c = TextFolder.Column(table, column);
        row[c] = row[c] switch { "true" => "false", "false" => "true", _ => "37" };
        folder.Write(table, rows);
        var stock = Records(IgcReader.ParseFile(TextFolder.Source));
        var edited = Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text)));
        File.Delete(folder.Meta);
        var bare = Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text))).ToLookup(r => (r.Type, r.Id), r => r.Bytes);

        Assert.Equal(stock.Select(r => (r.Type, r.Id)), edited.Select(r => (r.Type, r.Id)));
        var changed = edited.Where((r, i) => !r.Bytes.AsSpan().SequenceEqual(stock[i].Bytes)).ToList();
        Assert.InRange(changed.Count, 1, 2); // a launcher line belongs to the launcher and to what it launches
        Assert.All(changed, r => Assert.Equal(bare[(r.Type, r.Id)].Single(), r.Bytes));
    }

    /// <summary>A research and a faction may have the same number in GlobalAttributes.csv. Only the one whose line changed is edited.</summary>
    [SkippableFact]
    public void A_bonus_line_edits_only_the_item_with_its_name()
    {
        using var folder = new TextFolder();
        var rows = folder.Rows("GlobalAttributes");
        var shared = folder.Rows("Civilizations").Select(r => r[0]).Intersect(folder.Rows("Developments").Select(r => r[0])).First();
        string name = folder.Rows("Civilizations").Single(r => r[0] == shared)[TextFolder.Column("Civilizations", "NAME")];
        rows.Single(r => r[0] == shared && r[1] == name)[2] = "1.75";
        folder.Write("GlobalAttributes", rows);
        var stock = Records(IgcReader.ParseFile(TextFolder.Source));
        var edited = Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text)));
        Assert.Equal(IgcObjectType.Civilization, Assert.Single(edited.Where((r, i) => !r.Bytes.AsSpan().SequenceEqual(stock[i].Bytes))).Type);
    }

    [SkippableFact]
    public void A_name_as_long_as_its_field_does_not_end_in_an_old_byte()
    {
        using var folder = new TextFolder();
        string wide = new('W', 25);
        foreach (string table in new[] { "Weapons", "TypesOfStations", "Expendables" })
        {
            var rows = folder.Rows(table);
            foreach (var r in rows) r[TextFolder.Column(table, "NAME")] = wide;
            folder.Write(table, rows);
        }
        var core = folder.Load();
        Assert.All(core.StationTypes.Values, s => Assert.Equal(wide[..24], s.Name));
        Assert.All(folder.Rows("Weapons"), r => Assert.Equal(wide[..24], core.PartTypes[short.Parse(r[0])].Name));
        Assert.All(folder.Launched("ExpendableMissiles"), id => Assert.Equal(wide[..24], LauncherOf(core, "ExpendableMissiles", id).Name));
    }

    /// <summary>A sidecar made before LF1 cannot show which lines are unedited, so nothing of it but the order is used. It could also
    /// hold old launcher values; here it claims a wrong byte everywhere.</summary>
    [SkippableFact]
    public void An_older_sidecar_cannot_bring_old_values_back()
    {
        using var folder = new TextFolder();
        File.WriteAllLines(folder.Meta, File.ReadAllLines(folder.Meta).Select(l => l.Split('\t') is { Length: 5 } p
            ? string.Join('\t', p[0], p[1], p[2], string.Join(',', Enumerable.Range(0, 380).Select(i => i + ":41"))) : l));
        folder.Edit("Expendables", folder.Launched("ExpendableMissiles")[^1], ("NAME", new string('N', 25)));
        var withOld = Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text)));
        File.Delete(folder.Meta);
        var bare = Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text))).ToLookup(r => (r.Type, r.Id), r => r.Bytes);
        Assert.All(withOld, r => Assert.Equal(bare[(r.Type, r.Id)].Single(), r.Bytes));
    }

    [SkippableFact]
    public void The_order_of_the_lines_decides_and_not_the_sidecar()
    {
        using var folder = new TextFolder();
        List<int> Order(IgcObjectType type, int size = 0) => Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text)))
            .Where(r => r.Type == type && (size == 0 || r.Bytes.Length == size)).Select(r => r.Id).ToList();
        static List<int> Ids(List<string[]> rows, int c = 0) => rows.Select(r => int.Parse(r[c])).ToList();

        // Move the last station to the top.
        var stations = folder.Rows("TypesOfStations");
        stations = [stations[^1], .. stations[..^1]];
        folder.Write("TypesOfStations", stations);
        // Take out one shield; put a new one above the last, and a new one below it.
        var shields = folder.Rows("Shields");
        var added = Enumerable.Range(9001, 2).Select(id => { var r = (string[])shields[0].Clone(); r[0] = id.ToString(); return r; }).ToList();
        shields = [.. shields[1..^1], added[0], shields[^1], added[1]];
        folder.Write("Shields", shields);
        Assert.Equal(Ids(stations), Order(IgcObjectType.StationType));
        Assert.Equal(Ids(shields), Order(IgcObjectType.PartType, 412));
        Assert.Equal(Ids(folder.Rows("Weapons")), Order(IgcObjectType.PartType, 424));
        // The new line at the end follows every known record, as an expansion core needs (P1157).
        Assert.Equal(9002, Records(IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(folder.Text)))[^1].Id);
    }
}
