using System.Text;
using System.Text.Json.Nodes;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;
using Allegiance.TestInfra;
using Allegiance.Tools.Core2Txt;

namespace Allegiance.Core.Tests;

/// <summary>P1157/P1158: stock core + expansions/crystal = PCrys001.igc.</summary>
public sealed class P1157ExpansionBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "p1157-" + Guid.NewGuid().ToString("N"));

    public P1157ExpansionBuilderTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    private static string CrystalFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "expansions", "crystal");
    }

    // ---- a tiny made-up stock core, so the refusals are tested without the artwork ----

    private byte[] SyntheticStock()
    {
        string text = Path.Combine(_root, "synthetic");
        Directory.CreateDirectory(text);
        var lines = CoreFiles.Names.ToDictionary(n => n, _ => new List<string>());
        void Row(string table, params (string Column, string Value)[] cells)
        {
            string[] header = CoreFiles.Get(table).Header.Split('\t');
            var row = header.Select(h => h.Contains("TECH") ? new string('0', 100)
                : h.Contains("SUCCESSOR") || h == "CON DRONE ID" ? "-1" : "0").ToArray();
            foreach (var (column, value) in cells)
            {
                Assert.Contains(column, header);
                row[Array.IndexOf(header, column)] = value;
            }
            lines[table].Add(string.Join('\t', row));
        }
        for (int i = 0; i < CoreTable.CFcidMax; i++) lines["Constants"].Add($"{i}\t1\t");
        for (int i = 0; i < CoreTable.CDmgidMax * CoreTable.CDefidMax; i++) lines["Constants"].Add($"{i / CoreTable.CDefidMax}\t1\t");
        Row("TypesOfProjectiles", ("ID", "50"), ("TEXTURE NAME", "f20"));
        foreach (string id in new[] { "23", "80", "13", "113", "150" })
            Row("Weapons", ("ID", id), ("PROJECTILE TYPE ID", "50"), ("NAME", "Part " + id));
        Row("TypesOfShips", ("ID", "33"), ("NAME", "Pod"), ("MODEL NAME", "pod"));
        Row("TypesOfShips", ("ID", "515"), ("NAME", "Fighter"), ("MODEL NAME", "fig30"), ("MAX WEAPONS", "2"), ("MAX FIXED WEAPONS", "2"));
        foreach (string id in new[] { "33", "515" }) Row("ShipsSFX", ("ID", id));
        foreach (string frame in new[] { "lwepemt", "rwepemt" })
            Row("Hardpoints", ("SHIP TYPE ID", "515"), ("FRAME NAME", frame), ("ALLOWED WEAPONS", "1"), ("FIXED", "true"));
        Row("TypesOfStations", ("ID", "26"), ("NAME", "Garrison"), ("MODEL NAME", "base"));
        Row("StationsSFX", ("ID", "26"));
        Row("Civilizations", ("ID", "1"), ("NAME", "Dreghklar"), ("POD HULL TYPE ID", "33"), ("INITIAL STATION TYPE ID", "26"));
        Row("GlobalAttributes", ("ID", "1"), ("COPY OF NAME", "Dreghklar"));
        foreach (var spec in CoreFiles.All) TextCoreFiles.Write(text, spec, lines[spec.BaseName]);
        return StaticCoreRoundtrip.BuildIgc(text);
    }

    /// <summary>A copy of the real crystal folder that expects <paramref name="stock"/>.</summary>
    private string CopyCrystal(byte[] stock)
    {
        string folder = Path.Combine(_root, "crystal");
        Directory.CreateDirectory(Path.Combine(folder, "rows"));
        foreach (string f in Directory.EnumerateFiles(Path.Combine(CrystalFolder(), "rows")))
            File.Copy(f, Path.Combine(folder, "rows", Path.GetFileName(f)));
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(CrystalFolder(), "expansion.json")), null,
            new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!;
        manifest["base"]!["sha256"] = ExpansionBuilder.Hex(stock);
        File.WriteAllText(Path.Combine(folder, "expansion.json"), manifest.ToJsonString());
        return folder;
    }

    private static void Edit(string folder, string table, Action<JsonArray> change)
    {
        string path = Path.Combine(folder, "rows", table + ".json");
        var rows = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsArray() : new JsonArray();
        change(rows);
        File.WriteAllText(path, rows.ToJsonString());
    }

    private static void EditManifest(string folder, Action<JsonNode> change)
    {
        string path = Path.Combine(folder, "expansion.json");
        var m = JsonNode.Parse(File.ReadAllText(path))!;
        change(m);
        File.WriteAllText(path, m.ToJsonString());
    }

    [Fact]
    public void Crystal_rows_build_on_a_made_up_stock_core_and_leave_its_records_alone()
    {
        byte[] stock = SyntheticStock();
        string folder = CopyCrystal(stock);
        var a = ExpansionBuilder.Build(stock, folder);
        var b = ExpansionBuilder.Build(stock, folder);
        Assert.Equal(a.Bytes, b.Bytes);
        Assert.Equal(new[] { IgcObjectType.ProjectileType, IgcObjectType.ProjectileType, IgcObjectType.PartType, IgcObjectType.PartType,
            IgcObjectType.HullType, IgcObjectType.Civilization },
            a.Added.Select(x => x.Type));
        // Any content change must show in the version.
        Edit(folder, "TypesOfProjectiles", r => r[0]!["set"]!["POWER"] = 13);
        Assert.NotEqual(a.Version, ExpansionBuilder.Build(stock, folder).Version);
    }

    public static TheoryData<string, string> BadFixtures => new()
    {
        { "duplicate id with stock", "duplicate hull id 515" },
        { "duplicate id between new rows", "duplicate projectile id 1010" },
        { "part id taken by another part table", "duplicate part id 1010" },
        { "id outside the reserved range", "outside this expansion's reserved range" },
        { "civilization without attributes", "needs exactly one GlobalAttributes row with the same id and name, found 0" },
        { "attributes with the right id, wrong name", "needs exactly one GlobalAttributes row with the same id and name, found 0" },
        { "attributes with the right name, wrong id", "no civilization or development with id 151" },
        { "attributes twice", "found 2" },
        { "missing projectile", "points at missing projectile '1019'" },
        { "missing preferred part", "points at missing part '1012'" },
        { "missing pod", "points at missing hull '34'" },
        { "missing station", "points at missing station '27'" },
        { "no pod at all", "points at missing hull '-1'" },
        { "missing successor", "points at missing hull '1501'" },
        { "missing sounds", "needs exactly one ShipsSFX row, found 0" },
        { "missing mount", "MAX WEAPONS is 2 but there are 1 Hardpoints rows" },
        { "mount on a stock hull", "adds a gun mount to stock hull 515" },
        { "bad damage type", "'DAMAGE TYPE' must be 0..19" },
        { "unknown column", "unknown column 'SPEEED'" },
        { "missing column", "column 'SPEED' has no value" },
        { "name too long", "is stored as" },
        { "not a number", "is stored as '0'" },
        { "copyFrom finds nothing", "copyFrom must match exactly one stock row, matched 0" },
        { "copyFrom is ambiguous", "copyFrom must match exactly one stock row, matched 2" },
        { "unreserved tech bit", "uses new tech bit 390, which is not reserved" },
        { "tech nobody grants", "needs tech bit 397, which nothing grants" },
        { "server bit that is not reserved", "bit 390 is not in reservedTechBits" },
        { "server bit that a record gives", "a record already gives bit 399" },
        { "model without a file or stand-in", "has no modelFallbacks entry" },
        { "texture without a file or stand-in", "has no textureFallbacks entry" },
        { "stand-in that is not stock", "'nosuchmodel' is not a stock model" },
        { "stand-in that replaces stock art", "'fig30' would replace a stock model" },
        { "constants cannot be changed", "not a core table that can take new rows" },
        { "different stock core", "is not the expected stock core" },
        { "output named like stock", "output must not have the stock core's name" },
        { "output outside the folder", "output must be a plain .igc file name" },
    };

    [Theory]
    [MemberData(nameof(BadFixtures))]
    public void Bad_fixture_is_refused_with_a_reason(string fixture, string expected)
    {
        byte[] stock = SyntheticStock();
        string f = CopyCrystal(stock);
        void Set(string table, string column, JsonNode value) => Edit(f, table, r => r[0]!["set"]![column] = value);
        void Repeat(string table) => Edit(f, table, r => r.Add(r[0]!.DeepClone()));
        switch (fixture)
        {
            case "duplicate id with stock": Set("TypesOfShips", "ID", 515); break;
            case "duplicate id between new rows": Repeat("TypesOfProjectiles"); break;
            case "part id taken by another part table":
                Edit(f, "Shields", r => r.Add(new JsonObject { ["set"] = new JsonObject(
                    CoreFiles.Get("Shields").Header.Split('\t').Select(h =>
                        KeyValuePair.Create<string, JsonNode?>(h, h == "ID" ? 1010 : h.Contains("TECH") ? new JsonArray() : -1))) }));
                break;
            case "id outside the reserved range": Set("TypesOfProjectiles", "ID", 2000); break;
            case "civilization without attributes": File.Delete(Path.Combine(f, "rows", "GlobalAttributes.json")); break;
            case "attributes with the right id, wrong name": Set("GlobalAttributes", "COPY OF NAME", "Crystal"); break;
            case "attributes with the right name, wrong id": Set("GlobalAttributes", "ID", 151); break;
            case "attributes twice": Repeat("GlobalAttributes"); break;
            case "missing projectile": Set("Weapons", "PROJECTILE TYPE ID", 1019); break;
            case "missing preferred part": Set("TypesOfShips", "PREFERRED PART TYPES", new JsonArray(1012)); break;
            case "missing pod": Set("Civilizations", "POD HULL TYPE ID", 34); break;
            case "missing station": Set("Civilizations", "INITIAL STATION TYPE ID", 27); break;
            case "no pod at all": Set("Civilizations", "POD HULL TYPE ID", -1); break;
            case "missing successor": Set("TypesOfShips", "SUCCESSOR HULL ID", 1501); break;
            case "missing sounds": File.Delete(Path.Combine(f, "rows", "ShipsSFX.json")); break;
            case "missing mount": Edit(f, "Hardpoints", r => r.RemoveAt(1)); break;
            case "mount on a stock hull": Set("Hardpoints", "SHIP TYPE ID", 515); break;
            case "bad damage type": Set("TypesOfProjectiles", "DAMAGE TYPE", 20); break;
            case "unknown column": Set("TypesOfProjectiles", "SPEEED", 1); break;
            case "missing column": Edit(f, "TypesOfProjectiles", r => r[0]!["set"]!.AsObject().Remove("SPEED")); break;
            case "name too long": Set("TypesOfShips", "NAME", new string('x', 40)); break;
            case "not a number": Set("TypesOfProjectiles", "SPEED", "fast"); break;
            case "copyFrom finds nothing": Edit(f, "ShipsSFX", r => r[0]!["copyFrom"]!["ID"] = 516); break;
            case "copyFrom is ambiguous": Edit(f, "Hardpoints", r => r[0]!["copyFrom"]!.AsObject().Remove("FRAME NAME")); break;
            case "unreserved tech bit": Set("Weapons", "TECH REQUIRED", new JsonArray(390)); break;
            case "tech nobody grants": Set("Weapons", "TECH REQUIRED", new JsonArray(397)); break;
            case "server bit that is not reserved": EditManifest(f, m => m["techBitsGrantedByServer"] = new JsonArray(398, 390)); break;
            case "server bit that a record gives": EditManifest(f, m => m["techBitsGrantedByServer"] = new JsonArray(398, 399)); break;
            case "model without a file or stand-in": Set("TypesOfShips", "MODEL NAME", "cryfig02"); break;
            case "texture without a file or stand-in": Set("TypesOfProjectiles", "TEXTURE NAME", "nosuch"); break;
            case "stand-in that is not stock": EditManifest(f, m => m["modelFallbacks"]!["cryfig01"] = "nosuchmodel"); break;
            case "stand-in that replaces stock art": EditManifest(f, m => m["modelFallbacks"]!["fig30"] = "fig30"); break;
            case "constants cannot be changed": File.WriteAllText(Path.Combine(f, "rows", "Constants.json"), "[]"); break;
            case "different stock core": stock = [.. stock, 0]; break;
            case "output named like stock": EditManifest(f, m => m["output"] = "pcore001.igc"); break;
            case "output outside the folder": EditManifest(f, m => m["output"] = "../PCrys001.igc"); break;
            default: Assert.Fail(fixture); break;
        }
        var e = Assert.Throws<ExpansionException>(() => ExpansionBuilder.Build(stock, f));
        Assert.Contains(e.Problems, p => p.Contains(expected));
    }

    [Fact]
    public void Every_problem_is_listed_at_once()
    {
        byte[] stock = SyntheticStock();
        string f = CopyCrystal(stock);
        Edit(f, "Weapons", r => r[0]!["set"]!["PROJECTILE TYPE ID"] = 1019);
        Edit(f, "Civilizations", r => r[0]!["set"]!["POD HULL TYPE ID"] = 34);
        Assert.Equal(2, Assert.Throws<ExpansionException>(() => ExpansionBuilder.Build(stock, f)).Problems.Count);
    }

    [Fact]
    public void Overlay_refuses_foreign_folders_and_stock_names_and_never_touches_stock_art()
    {
        byte[] stock = SyntheticStock();
        string f = CopyCrystal(stock), art = Path.Combine(_root, "art"), overlay = Path.Combine(_root, "overlay");
        Directory.CreateDirectory(Path.Combine(art, "sub"));
        string core = Path.Combine(art, "PCore001.igc");
        File.WriteAllBytes(core, stock);
        foreach (string n in new[] { "fig30.mdl", "fig30.cvh", "f20bmp.mdl", "sub/x" }) File.WriteAllText(Path.Combine(art, n), n);

        Assert.Equal(["cryfig01 is a copy of fig30", "laserstreak is a copy of f20"], ExpansionBuilder.WriteOverlay(core, f, overlay, null));
        Assert.Equal("fig30.cvh", File.ReadAllText(Path.Combine(overlay, "cryfig01.cvh")));
        Assert.Equal("f20bmp.mdl", File.ReadAllText(Path.Combine(overlay, "laserstreakbmp.mdl")));
        Assert.True(File.Exists(Path.Combine(overlay, "sub", "x")));
        // Writing over the stand-in must not reach the stock file, and rebuilding must not empty linked folders.
        File.WriteAllText(Path.Combine(overlay, "cryfig01.mdl"), "real art");
        ExpansionBuilder.WriteOverlay(core, f, overlay, null);
        Assert.Equal("fig30.mdl", File.ReadAllText(Path.Combine(art, "fig30.mdl")));
        Assert.True(File.Exists(Path.Combine(art, "sub", "x")));

        string own = Path.Combine(_root, "own");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "cryfig01.mdl"), "ours");
        File.WriteAllText(Path.Combine(own, "laserstreakbmp.mdl"), "ours");
        Assert.Empty(ExpansionBuilder.WriteOverlay(core, f, overlay, own));
        Assert.Equal("ours", File.ReadAllText(Path.Combine(overlay, "cryfig01.mdl")));
        File.WriteAllText(Path.Combine(own, "fig30.mdl"), "replaces stock");
        Assert.Throws<ExpansionException>(() => ExpansionBuilder.WriteOverlay(core, f, overlay, own));

        Assert.Throws<ExpansionException>(() => ExpansionBuilder.WriteOverlay(core, f, art, null));
        Assert.Throws<ExpansionException>(() => ExpansionBuilder.WriteOverlay(core, f, own, null));
        Assert.True(File.Exists(Path.Combine(own, "cryfig01.mdl")));
        Assert.Equal(stock, File.ReadAllBytes(core));
    }

    // ---- the real thing ----

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Two_clean_builds_match_and_every_stock_record_and_the_stock_file_are_unchanged()
    {
        Require.Artwork();
        string stockPath = Path.Combine(TestArtRoot.Value, "PCore001.igc");
        byte[] before = File.ReadAllBytes(stockPath);
        var (one, pathOne) = ExpansionBuilder.BuildTo(stockPath, CrystalFolder(), Path.Combine(_root, "one"));
        var (two, pathTwo) = ExpansionBuilder.BuildTo(stockPath, CrystalFolder(), Path.Combine(_root, "two"));
        Assert.Equal(one.Sha256, two.Sha256);
        Assert.Equal(File.ReadAllBytes(pathOne), File.ReadAllBytes(pathTwo));
        Assert.Equal("PCrys001.igc", Path.GetFileName(pathOne));
        Assert.Equal(before, File.ReadAllBytes(stockPath));

        // Independent of the builder's own check: the stock body is a literal prefix of the new body.
        Assert.True(File.ReadAllBytes(pathOne).AsSpan(8).StartsWith(before.AsSpan(8)));
        Assert.Equal([(IgcObjectType.ProjectileType, 1010), (IgcObjectType.ProjectileType, 1011), (IgcObjectType.PartType, 1010), (IgcObjectType.PartType, 1011),
            (IgcObjectType.HullType, 1500), (IgcObjectType.Civilization, 150)], one.Added);
        // The command line does the same.
        Assert.Equal(0, Tools.Core2Txt.Program.Main(["Expand", CrystalFolder(), stockPath, Path.Combine(_root, "cli")]));
        Assert.Equal(one.Bytes, File.ReadAllBytes(Path.Combine(_root, "cli", "PCrys001.igc")));
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Crystal_rows_say_what_the_plan_asks_and_no_other_race_can_reach_them()
    {
        Require.Artwork();
        var build = ExpansionBuilder.Build(File.ReadAllBytes(Path.Combine(TestArtRoot.Value, "PCore001.igc")), CrystalFolder());
        var core = StaticCore.Load(IgcReader.Parse(build.Bytes));
        var civ = core.Civilizations[150];
        var native = core.Civilizations[1];
        Assert.Equal("Crystal Parasite", civ.Name);
        Assert.Equal((native.Lifepod, native.InitialStationTypeId), (civ.Lifepod, civ.InitialStationTypeId));
        Assert.Equal(native.GasBaseAttributes, civ.GasBaseAttributes);
        Assert.DoesNotContain(0f, civ.GasBaseAttributes); // the November trap: a missing attribute row reads as zeros

        var hull = core.HullTypes[1500];
        Assert.Equal("cryfig01", hull.ModelName);
        Assert.Equal(-1, hull.SuccessorHullId);
        Assert.Equal(2, hull.MaxFixedWeapons);
        Assert.Equal("fig30", core.HullTypes[515].ModelName);
        var lance = Assert.IsType<DataPartTypeIGC.Weapon>(core.PartTypes[1010].Type);
        Assert.Equal((0.5f, 24f, (short)0), (lance.DtimeBurst, lance.EnergyPerShot, lance.CAmmoPerShot));
        var shot = core.ProjectileTypes[lance.ProjectileTypeId];
        Assert.Equal((12.8f, 3), (shot.Power, (int)shot.DamageType));
        Assert.True(hull.CanMountPart(core.PartTypes[1010], 0) && hull.CanMountPart(core.PartTypes[1010], 1));

        // With research on and off: ours has the bit from the start, nobody else can ever get it.
        foreach (bool research in new[] { true, false })
            foreach (var c in core.Civilizations.Values)
            {
                var techs = new ResearchSettings { AllowDevelopments = research }.StartingTechs(c);
                bool can = TechTreeBitMask.RequiredTechsBuyable(hull.TtbmRequired, [], techs)
                    && TechTreeBitMask.RequiredTechsBuyable(core.PartTypes[1010].TtbmRequired, [], techs);
                Assert.Equal(c.CivilizationId == 150, can);
            }
        var obtainable = core.Developments.Values.Select(d => d.TtbmEffects)
            .Concat(core.StationTypes.Values.SelectMany(s => new[] { s.TtbmEffects, s.TtbmLocal }));
        Assert.All(obtainable, mask => Assert.Equal(0, mask[49] & 0x01)); // bit 399

        // P1189 — the Cure Lance: the hive Lance's numbers under ids of its own, and a tech bit that no record gives.
        var cure = Assert.IsType<DataPartTypeIGC.Weapon>(core.PartTypes[1011].Type);
        Assert.Equal((lance.DtimeReady, lance.DtimeBurst, lance.EnergyPerShot, lance.CAmmoPerShot, (short)1011),
            (cure.DtimeReady, cure.DtimeBurst, cure.EnergyPerShot, cure.CAmmoPerShot, cure.ProjectileTypeId));
        var cureShot = core.ProjectileTypes[1011];
        Assert.Equal((shot.Power, shot.DamageType, shot.Speed, shot.Lifespan, shot.TextureName),
            (cureShot.Power, cureShot.DamageType, cureShot.Speed, cureShot.Lifespan, cureShot.TextureName));
        Assert.True(cureShot.Color[2] > cureShot.Color[0]);
        Assert.True(core.HullTypes[515].CanMountPart(core.PartTypes[1011], 0));
        var bit = new byte[TechTreeBitMask.ByteCount];
        bit[398 / 8] = 0x80 >> (398 % 8);
        Assert.Equal(bit, core.PartTypes[1011].TtbmRequired);
        Assert.All(obtainable.Concat(core.Civilizations.Values.SelectMany(c => new[] { c.TtbmBaseTechs, c.TtbmNoDevTechs })),
            mask => Assert.Equal(0, mask[398 / 8] & bit[398 / 8]));
    }
}
