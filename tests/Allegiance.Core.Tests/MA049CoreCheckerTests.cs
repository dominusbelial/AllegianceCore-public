using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;
using Allegiance.TestInfra;
using Allegiance.Tools.CoreCheck;

namespace Allegiance.Core.Tests;

/// <summary>
/// MA-049 / MA-050: <c>tools/corecheck</c>. The rules run against a small made-up core, written as text tables here, so they need no
/// artwork: it has no problem at all, and each test breaks one thing in it. The shipped cores are checked at the end.
/// </summary>
public sealed class MA049CoreCheckerTests
{
    /// <summary>A small complete text core. Cells are set by table, line number of the item, and column title.</summary>
    private sealed class SmallCore : IDisposable
    {
        private readonly Dictionary<string, List<string[]>> _tables = CoreFiles.Names.ToDictionary(n => n, _ => new List<string[]>());
        public string Folder { get; } = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "ma049", Guid.NewGuid().ToString("N"));

        public SmallCore()
        {
            for (int i = 0; i < 440; i++) _tables["Constants"].Add([(i < 40 ? i : (i - 40) / 20).ToString(), "1", "c"]);
            Row("Civilizations", 1, ("NAME", "Reds"), ("INITIAL STATION TYPE ID", "1"), ("POD HULL TYPE ID", "2"));
            Row("GlobalAttributes", 1, ("COPY OF NAME", "Reds"));
            Row("TypesOfStations", 1, ("NAME", "Garrison"), ("ABILITIES", "CanRestartHere"));
            Row("TypesOfStations", 2, ("NAME", "Outpost"), ("SUCCESSOR STATION TYPE ID", "1"));
            Row("StationsSFX", 1);
            Row("StationsSFX", 2);
            Row("TypesOfDrones", 1, ("NAME", "Constructor"), ("PILOT TYPE", "6"), ("HULL TYPE ID", "3"));
            Row("TypesOfDrones", 2, ("NAME", "Miner"), ("PILOT TYPE", "0"), ("HULL TYPE ID", "3"));
            foreach (var (id, name) in new[] { (1, "Scout"), (2, "Lifepod"), (3, "Drone ship") })
            {
                Row("TypesOfShips", id, ("NAME", name), ("SPEED", "100"));
                Row("Hardpoints", id);
                Row("ShipsSFX", id);
            }
            Set("TypesOfShips", 1, "PREFERRED PART TYPES", "1 -1");
            Row("TypesOfProjectiles", 1);
            Row("Weapons", 1, ("NAME", "Gat Gun"), ("PRICE", "100"));
            Row("Shields", 10, ("NAME", "Small Shield"));
            Row("Cloaks", 11, ("NAME", "Cloak"));
            Row("Afterburners", 12, ("NAME", "Booster"));
            Row("Packs", 13, ("NAME", "Ammo"), ("TYPE", "0"), ("AMOUNT", "100"));
            Row("ExpendableMissiles", 1);
            Row("Expendables", 1, ("PART ID", "20"), ("NAME", "Seeker"), ("PRICE", "50"));
            Row("Developments", 2, ("NAME", "Fast Engines"));
            Row("GlobalAttributes", 2, ("COPY OF NAME", "Fast Engines"), ("MAX SPEED", "1.1"));
            _tables["TypesOfTreasures"].Add(["1", "Crates", "1", "false", "1 Part 10"]);
        }

        public static int Column(string table, string column) => Array.IndexOf(CoreFiles.Get(table).Header.Split('\t'), column) is >= 0 and var c
            ? c : throw new ArgumentException($"{table} has no column {column}");

        public void Row(string table, int id, params (string Column, string Value)[] set)
        {
            string[] cells = CoreFiles.Get(table).Header.Split('\t').Select((c, i) => i == 0 ? id.ToString()
                : c.Contains("TECH ") || c == "STARTING TECH" ? "0"
                : c.StartsWith("COLOR") ? "1 1 1 1" : c.StartsWith("MAX TURN RATES") || c.StartsWith("TURN TORQUES") ? "1 1 1"
                : c.Contains("SUCCESSOR") || c == "EXPENDABLE TYPE ID" || c.StartsWith("PREFERRED") ? "-1"
                : c.Contains("NAME") || c is "DESCRIPTION" or "INVENTORY MODEL" or "ICON" or "HUD" ? "x"
                : c is "ABILITIES" ? "" : c == "ALLOWED ASTEROIDS" ? "CanBeRegular"
                : c is "FIXED" ? "true" : c is "DIRECTIONAL" or "ABSOLUTE" ? "false" : "1").ToArray();
            _tables[table].Add(cells);
            foreach (var (column, value) in set) cells[Column(table, column)] = value;
        }

        public void Set(string table, int id, string column, string value) =>
            _tables[table].First(r => r[0] == id.ToString())[Column(table, column)] = value;
        public List<string[]> Table(string name) => _tables[name];

        public string Write(string? name = null)
        {
            string folder = Path.Combine(Folder, name ?? "core");
            Directory.CreateDirectory(folder);
            foreach (var spec in CoreFiles.All)
                TextCoreFiles.Write(folder, spec, _tables[spec.BaseName].Select(r => string.Join('\t', r)));
            return folder;
        }

        public void Dispose() { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
    }

    private static string Words(Problem p) => $"[{p.Rule.Code}] {p.Item}: {p.What}. Good: {p.Good}";
    private static string All(IEnumerable<Problem> p) => string.Join('\n', p.Select(Words));

    [Fact]
    public void The_small_core_has_no_problem_as_text_or_binary()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        Assert.Equal("", All(CoreChecker.Check(folder)));
        File.WriteAllBytes(folder + "2.igc", StaticCoreRoundtrip.BuildIgc(folder));
        Assert.Equal("", All(CoreChecker.Check(folder + "2.igc")));
    }

    private static readonly Dictionary<string, (Rule Rule, string Item, string What, string Good, Action<SmallCore> Break)> Broken = new()
    {
        ["cell is not a number"] = (CoreChecker.BadText, "Ship \"Scout\" (number 1), TypesOfShips.csv line 2", "SPEED: 'fast' is not a number", "for example 1.5",
            c => c.Set("TypesOfShips", 1, "SPEED", "fast")),
        ["cell is empty"] = (CoreChecker.BadText, "Gun \"Gat Gun\" (number 1), Weapons.csv line 2", "AMMO PER SHOT: the cell is empty", "a number",
            c => c.Set("Weapons", 1, "AMMO PER SHOT", "")),
        ["line is too long"] = (CoreChecker.BadText, "Shields.csv line 2", "the line has 21 columns", "20 columns",
            c => c.Table("Shields")[0] = [.. c.Table("Shields")[0], "7"]),
        ["constants are cut off"] = (CoreChecker.BadText, "Constants.csv", "the table has 439 lines", "440 lines", c => c.Table("Constants").RemoveAt(439)),
        ["constant number twice"] = (CoreChecker.BadText, "Constants.csv line 3", "the number 0 is out of range or used twice", "1 on this line",
            c => c.Table("Constants")[1][0] = "0"),
        ["ship number twice"] = (CoreChecker.Duplicate, "Ship \"Copy\" (number 1)", "Ship \"Scout\" (number 1) already uses number 1", "for example 4",
            c => c.Row("TypesOfShips", 1, ("NAME", "Copy"))),
        ["part number twice"] = (CoreChecker.Duplicate, "Shield \"Copy\" (number 1)", "Gun \"Gat Gun\" (number 1) already uses number 1", "no other part uses, for example 2",
            c => c.Row("Shields", 1, ("NAME", "Copy"))),
        ["missile and chaff share a number"] = (CoreChecker.Duplicate, "Chaff \"Seeker\" (number 1)", "Missile \"Seeker\" (number 1) already uses number 1", "no other missile, mine, probe or chaff uses",
            c => c.Row("ExpendableChaff", 1)),
        ["station without constructor"] = (CoreChecker.Missing, "Station \"Outpost\" (number 2)", "CON DRONE ID is 9, but there is no constructor drone", "for example 1 for \"Constructor\"",
            c => c.Set("TypesOfStations", 2, "CON DRONE ID", "9")),
        ["station upgrade"] = (CoreChecker.Missing, "Station \"Outpost\" (number 2)", "SUCCESSOR STATION TYPE ID is 9, but there is no station", "or -1 for none",
            c => c.Set("TypesOfStations", 2, "SUCCESSOR STATION TYPE ID", "9")),
        ["faction start station"] = (CoreChecker.Missing, "Faction \"Reds\" (number 1)", "INITIAL STATION TYPE ID is 9", "for example 1 for \"Garrison\"",
            c => c.Set("Civilizations", 1, "INITIAL STATION TYPE ID", "9")),
        ["faction pod"] = (CoreChecker.Missing, "Faction \"Reds\" (number 1)", "POD HULL TYPE ID is 9, but there is no escape pod", "the number of an escape pod",
            c => c.Set("Civilizations", 1, "POD HULL TYPE ID", "9")),
        ["preferred part"] = (CoreChecker.Missing, "Ship \"Scout\" (number 1)", "PREFERRED PART TYPES is 9, but there is no part", "the number of a part",
            c => c.Set("TypesOfShips", 1, "PREFERRED PART TYPES", "1 9 -1")),
        ["gun without shot"] = (CoreChecker.Missing, "Gun \"Gat Gun\" (number 1)", "PROJECTILE TYPE ID is 9, but there is no shot", "the number of a shot",
            c => c.Set("Weapons", 1, "PROJECTILE TYPE ID", "9")),
        ["launcher without missile"] = (CoreChecker.Missing, "Launcher \"\" (number 20)", "EXPENDABLE ID is 9, but there is no missile, mine, probe or chaff", "the number of a missile",
            c => c.Table("Expendables")[0][0] = "9"),
        ["probe without shot"] = (CoreChecker.Missing, "Probe \"Seeker\" (number 1)", "PROJECTILE TYPE ID is 9, but there is no shot", "or -1 for none",
            c => { c.Table("ExpendableMissiles").Clear(); c.Row("ExpendableProbes", 1, ("PROJECTILE TYPE ID", "9")); }),
        ["drone without ship"] = (CoreChecker.Missing, "Drone \"Miner\" (number 2)", "HULL TYPE ID is 9, but there is no ship", "the number of a ship",
            c => c.Set("TypesOfDrones", 2, "HULL TYPE ID", "9")),
        ["treasure part"] = (CoreChecker.Missing, "Treasure set \"Crates\" (number 1)", "is 9, but there is no part", "the number of a part",
            c => c.Set("TypesOfTreasures", 1, "TREASURES  OBJID TYPE CHANCEPCT", "9 Part 10")),
        ["treasure research"] = (CoreChecker.Missing, "Treasure set \"Crates\" (number 1)", "is 9, but there is no research", "for example 2 for \"Fast Engines\"",
            c => c.Set("TypesOfTreasures", 1, "TREASURES  OBJID TYPE CHANCEPCT", "9 Development 10")),
        ["upgrade comes later"] = (CoreChecker.Order, "Station \"Garrison\" (number 1)", "SUCCESSOR STATION TYPE ID is 2, but \"Outpost\" comes later", "put the line of \"Outpost\" above",
            c => { c.Set("TypesOfStations", 1, "SUCCESSOR STATION TYPE ID", "2"); c.Set("TypesOfStations", 2, "SUCCESSOR STATION TYPE ID", "-1"); }),
        ["built by a miner"] = (CoreChecker.NotBuilder, "Station \"Outpost\" (number 2)", "CON DRONE ID is 2, and \"Miner\" has PILOT TYPE 0", "for example 1 for \"Constructor\" (PILOT TYPE 6)",
            c => c.Set("TypesOfStations", 2, "CON DRONE ID", "2")),
        ["cannot start there"] = (CoreChecker.NoRestart, "Faction \"Reds\" (number 1)", "\"Outpost\" does not have the ability CanRestartHere", "for example 1 for \"Garrison\"",
            c => c.Set("Civilizations", 1, "INITIAL STATION TYPE ID", "2")),
        ["armour number"] = (CoreChecker.DamageNumber, "Shield \"Small Shield\" (number 10)", "is 20", "0 to 19",
            c => c.Set("Shields", 10, "DEFENSE CONSTANT ID (COMMENT)", "20")),
        ["damage number"] = (CoreChecker.DamageNumber, "Shot \"Gat Gun\" (number 1)", "DAMAGE TYPE is 25", "0 to 19",
            c => c.Set("TypesOfProjectiles", 1, "DAMAGE TYPE", "25")),
        ["ship without mass"] = (CoreChecker.Impossible, "Ship \"Scout\" (number 1)", "MASS is 0", "above 0", c => c.Set("TypesOfShips", 1, "MASS", "0")),
        ["ship without speed"] = (CoreChecker.Impossible, "Ship \"Scout\" (number 1)", "SPEED is -5", "above 0", c => c.Set("TypesOfShips", 1, "SPEED", "-5")),
        ["shield without strength"] = (CoreChecker.Impossible, "Shield \"Small Shield\" (number 10)", "MAX STRENGTH is 0", "above 0",
            c => c.Set("Shields", 10, "MAX STRENGTH", "0")),
        ["station without armour"] = (CoreChecker.Impossible, "Station \"Outpost\" (number 2)", "MAX ARMOR HP is 0", "above 0",
            c => c.Set("TypesOfStations", 2, "MAX ARMOR HP", "0")),
        ["probe that never pauses"] = (CoreChecker.Impossible, "Probe \"Seeker\" (number 1)", "TIME TO LIVE is 0", "the seconds between two shots",
            c => { c.Table("ExpendableMissiles").Clear(); c.Row("ExpendableProbes", 1, ("TIME TO LIVE", "0")); }),
        ["treasure without a chance"] = (CoreChecker.Impossible, "Treasure set \"Crates\" (number 1)", "has no entry with a chance above 0", "for example 10",
            c => c.Set("TypesOfTreasures", 1, "TREASURES  OBJID TYPE CHANCEPCT", "1 Part 0")),
        ["treasure pack too small"] = (CoreChecker.Impossible, "Treasure set \"Crates\" (number 1)", "gives \"Ammo\", whose AMOUNT is 2", "an AMOUNT of 3 or more",
            c => { c.Set("Packs", 13, "AMOUNT", "2"); c.Set("TypesOfTreasures", 1, "TREASURES  OBJID TYPE CHANCEPCT", "13 Part 10"); }),
        ["nine guns"] = (CoreChecker.TooManyMounts, "Ship \"Scout\" (number 1)", "MAX WEAPONS is 9", "0 to 8",
            c => { c.Set("TypesOfShips", 1, "MAX WEAPONS", "9"); for (int i = 0; i < 8; i++) c.Row("Hardpoints", 1, ("FIXED", "false")); }),
        ["treasure kind"] = (CoreChecker.TreasureCodeRule, "Treasure set \"Crates\" (number 1)", "has an entry of unknown kind 0", "Part, Powerup, Development, Cash or Flag",
            c => c.Set("TypesOfTreasures", 1, "TREASURES  OBJID TYPE CHANCEPCT", "1 Gift 10")),
        ["treasure count"] = (CoreChecker.BadSize, "Treasure set \"Crates\"", "NUMTREASURES says 3 but the list holds 1", "1 in NUMTREASURES",
            c => c.Set("TypesOfTreasures", 1, "NUMTREASURES", "3")),

        ["part upgrade"] = (CoreChecker.OddReference, "Gun \"Gat Gun\" (number 1)", "SUCCESSOR PART ID is 9, but there is no part", "or -1 for none",
            c => c.Set("Weapons", 1, "SUCCESSOR PART ID", "9")),
        ["ship upgrade comes later"] = (CoreChecker.OddReference, "Ship \"Scout\" (number 1)", "\"Lifepod\" comes later in the core", "above the line of \"Scout\"",
            c => c.Set("TypesOfShips", 1, "SUCCESSOR HULL ID", "2")),
        ["free money"] = (CoreChecker.OddValue, "Gun \"Gat Gun\" (number 1)", "PRICE is -5, so buying it gives money", "0 or more", c => c.Set("Weapons", 1, "PRICE", "-5")),
        ["powerup"] = (CoreChecker.OddValue, "Treasure set \"Crates\" (number 1)", "has the powerup 64", "8 fuel, 16 ammo",
            c => c.Set("TypesOfTreasures", 1, "TREASURES  OBJID TYPE CHANCEPCT", "64 Powerup 10")),
        ["nobody can research"] = (CoreChecker.NotReachable, "Research \"Fast Engines\" (number 2)", "asks for tech 7, and nothing in this core gives it", "a tech that a faction",
            c => c.Set("Developments", 2, "TECH REQUIRED", "01")),
        ["nobody can buy"] = (CoreChecker.NotReachable, "Ship \"Scout\" (number 1)", "asks for techs 7, 8, and nothing in this core gives them", "a tech that a faction",
            c => c.Set("TypesOfShips", 1, "TECH REQUIRED", "0180")),
        ["research does nothing"] = (CoreChecker.Useless, "Research \"Fast Engines\" (number 2)", "it gives no tech and no bonus", "or a bonus in GlobalAttributes.csv",
            c => c.Set("GlobalAttributes", 2, "MAX SPEED", "1")),
        ["no ship takes it"] = (CoreChecker.NoShip, "Cloak \"Cloak\" (number 11)", "PART MASK is 4", "at least one ship", c => c.Set("Cloaks", 11, "PART MASK", "4")),
        ["number too big"] = (CoreChecker.Ignored, "Ship \"Scout\" (number 1), TypesOfShips.csv line 2", "MAX AMMO says '70000', but the game uses '4464'", "a smaller number",
            c => c.Set("TypesOfShips", 1, "MAX AMMO", "70000")),
        ["name too long"] = (CoreChecker.Ignored, "(number 11), Cloaks.csv line 2", "but the game uses 'A very long name for a c'", "at most 24 letters",
            c => c.Set("Cloaks", 11, "NAME", "A very long name for a cloak")),
        ["unknown ability"] = (CoreChecker.Ignored, "Ship \"Scout\" (number 1), TypesOfShips.csv line 2", "ABILITIES has 'CanFly', which the game does not know", "spelled as core2txt",
            c => c.Set("TypesOfShips", 1, "ABILITIES", "IsFighter CanFly")),
        ["unknown tech name"] = (CoreChecker.Ignored, "Cloak \"Cloak\" (number 11), Cloaks.csv line 2", "TECH EFFECT has 'Magic', which the game does not know", "BitsOfTechs.csv",
            c => c.Set("Cloaks", 11, "TECH EFFECT", "Magic")),
        ["mount for no ship"] = (CoreChecker.Ignored, "Hardpoints.csv line 5", "there is no ship 9", "a line for something that exists", c => c.Row("Hardpoints", 9)),
        ["mount too many"] = (CoreChecker.Ignored, "Ship \"Scout\" (number 1), Hardpoints.csv line 5", "has only 1 mounts", "as many Hardpoints lines", c => c.Row("Hardpoints", 1)),
        ["mount too few"] = (CoreChecker.Ignored, "Ship \"Scout\" (number 1)", "Hardpoints.csv has fewer lines", "one Hardpoints line for every mount",
            c => c.Table("Hardpoints").RemoveAt(0)),
        ["bonus for nobody"] = (CoreChecker.Ignored, "GlobalAttributes.csv line 3", "no research or faction has number 2 and the name 'Fast Engine'", "the same number and name",
            c => c.Set("GlobalAttributes", 2, "COPY OF NAME", "Fast Engine")),
        ["two launchers for one missile"] = (CoreChecker.Ignored, "Launcher \"Hunter\" (number 20), Expendables.csv line 2", "PRICE says '50', but a later line has the same EXPENDABLE ID 1, and the game uses its '60'",
            "the same value on every line", c => c.Row("Expendables", 1, ("PART ID", "21"), ("NAME", "Hunter"), ("PRICE", "60"))),
    };

    public static TheoryData<string> BrokenNames => [.. Broken.Keys];

    [Theory]
    [MemberData(nameof(BrokenNames))]
    public void One_broken_thing_gives_its_message(string name)
    {
        var (rule, item, what, good, break_) = Broken[name];
        using var core = new SmallCore();
        break_(core);
        var problems = CoreChecker.Check(core.Write());
        var hit = problems.Where(p => p.Rule == rule).ToList();
        Assert.True(hit.Any(p => p.Item.Contains(item) && p.What.Contains(what) && p.Good.Contains(good)), $"expected {item}: {what}. Good: {good}\ngot:\n{All(problems)}");
        // The one mistake is the only error, and an error only when the rule is one.
        Assert.All(problems.Where(p => p.Rule.IsError), p => Assert.Same(rule, p.Rule));
        if (rule.IsError) Assert.Single(problems, p => p.Rule.IsError);
    }

    [Fact]
    public void Every_rule_has_a_broken_core_and_every_error_names_its_source()
    {
        // These need a damaged file, a moved file or artwork, and have their own tests below.
        Rule[] elsewhere = [CoreChecker.Unreadable, CoreChecker.NoConstants, CoreChecker.UnknownRecord, CoreChecker.NoModel];
        Assert.Empty(CoreChecker.Rules.Except(Broken.Values.Select(b => b.Rule)).Except(elsewhere));
        Assert.All(CoreChecker.Rules.Where(r => r.IsError), r => Assert.Matches(@"\.(cpp|h):\d", r.Native));
    }

    [Fact]
    public void All_problems_are_listed_together_and_the_game_still_stops_at_the_first()
    {
        using var core = new SmallCore();
        core.Set("TypesOfShips", 1, "SPEED", "fast");
        core.Set("Weapons", 1, "PRICE", "cheap");
        core.Set("Civilizations", 1, "INITIAL STATION TYPE ID", "9");
        string folder = core.Write();
        var errors = CoreChecker.Check(folder).Where(p => p.Rule.IsError).ToList();
        Assert.True(errors.Count == 3, All(errors));
        var refused = Assert.Throws<InvalidDataException>(() => new StaticCoreCache().Load("small", folder));
        Assert.Contains("Weapons.csv:2: column 16: invalid integer 'cheap'", refused.Message);
    }

    [Fact]
    public void Unknown_columns_files_and_a_binary_beside_the_folder_are_named()
    {
        using var core = new SmallCore();
        string folder = core.Write();
        string cloaks = Path.Combine(folder, "Cloaks.csv");
        File.WriteAllText(cloaks, File.ReadAllText(cloaks).Replace("TECH EFFECT\r", "TECH EFFECT\tGLOW\r"));
        string drones = Path.Combine(folder, "TypesOfDrones.csv");
        File.WriteAllText(drones, File.ReadAllText(drones).Replace("BRAVERY", "COURAGE"));
        File.WriteAllText(Path.Combine(folder, "Weapon.csv"), "x");
        File.WriteAllText(folder + ".igc", "x");
        string all = All(CoreChecker.Check(folder));
        Assert.Contains("Cloaks.csv line 1: there is an unknown column 'GLOW'", all);
        Assert.Contains("TypesOfDrones.csv line 1: column 4 is called 'COURAGE', but the game always reads it as BRAVERY", all);
        Assert.Contains("Weapon.csv: the game never reads a file with this name", all);
        Assert.Contains("the game will not read it, because core.igc lies beside it", all);
        Assert.Equal(4, all.Split('\n').Length);
        File.Delete(drones);
        Assert.Contains("[bad-text] TypesOfDrones.csv: the file is missing", All(CoreChecker.Check(folder)));
        File.Delete(Path.Combine(folder, "Constants.csv"));
        Assert.Contains("Constants.csv", All(CoreChecker.Check(folder)));
    }

    /// <summary>Records of a built core, to damage one of them.</summary>
    private static string Binary(SmallCore core, string name, Func<List<(short Type, byte[] Data)>, IEnumerable<(short Type, byte[] Data)>> change, int cut = 0)
    {
        var igc = IgcReader.Parse(StaticCoreRoundtrip.BuildIgc(core.Write()));
        var records = igc.Records.Select(r => ((short)r.Type, igc.Body.Slice(r.PayloadOffset, r.Size).ToArray())).ToList();
        var body = new MemoryStream();
        Span<byte> n = stackalloc byte[6];
        foreach (var (type, data) in change(records))
        {
            BinaryPrimitives.WriteInt16LittleEndian(n, type);
            BinaryPrimitives.WriteInt32LittleEndian(n[2..], data.Length);
            body.Write(n);
            body.Write(data);
        }
        byte[] raw = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(raw, 7);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(4), (int)body.Length);
        body.ToArray().CopyTo(raw, 8);
        string path = Path.Combine(core.Folder, name + ".igc");
        File.WriteAllBytes(path, raw[..^cut]);
        return path;
    }

    [Fact]
    public void Damaged_files_say_what_is_damaged()
    {
        using var core = new SmallCore();
        Assert.Equal("", All(CoreChecker.Check(Binary(core, "same", r => r))));
        Assert.Contains("[unknown-record] Record 1: it has type 11", All(CoreChecker.Check(Binary(core, "map", r => r.Prepend(((short)11, new byte[4]))))));
        Assert.Contains("[no-constants]", All(CoreChecker.Check(Binary(core, "none", r => r.Where(x => x.Type != (short)IgcObjectType.Constants)))));
        Assert.Contains("[bad-size] Ship \"Scout\": it is 566 bytes long, but its values need 570", All(CoreChecker.Check(Binary(core, "short",
            r => r.Select(x => x.Type == (short)IgcObjectType.HullType && Bin.Str(x.Data, 35, 25) == "Scout" ? (x.Type, x.Data[..^4]) : x)))));
        Assert.Contains("[unreadable] The core: the file is damaged, cut off, or not a core", All(CoreChecker.Check(Binary(core, "cut", r => r, cut: 100))));
        Assert.Contains("[unreadable]", All(CoreChecker.Check(Path.Combine(core.Folder, "nothing"))));
    }

    [Fact]
    public void Models_are_looked_up_only_when_a_folder_is_given()
    {
        using var core = new SmallCore();
        core.Set("TypesOfShips", 1, "MODEL NAME", "sct01");
        string folder = core.Write(), art = Path.Combine(core.Folder, "art");
        Directory.CreateDirectory(art);
        File.WriteAllText(Path.Combine(art, "X.cvh"), "");
        Assert.Empty(CoreChecker.Check(folder));
        Assert.Equal("[no-model] Ship \"Scout\" (number 1): MODEL NAME is \"sct01\", and there is no sct01.cvh. "
            + "Good: the name of a model in the artwork folder, without its ending", All(CoreChecker.Check(folder, art)));
    }

    private static (int Code, string Out, string Error) Cli(params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        return (CoreCheckCli.Run(args, o, e), o.ToString().Replace("\r\n", "\n"), e.ToString());
    }

    [Fact]
    public void The_exit_code_says_whether_there_were_errors()
    {
        using var core = new SmallCore();
        string good = core.Write("good");
        core.Set("Weapons", 1, "PRICE", "-5");
        string odd = core.Write("odd");
        core.Set("TypesOfShips", 1, "MASS", "0");
        string bad = core.Write("bad");
        Assert.Equal((0, "good: no errors, no warnings.\n"), (Cli("check", good).Code, Cli("check", good).Out));
        Assert.Equal(0, Cli("check", odd).Code);
        var (code, text, _) = Cli("check", bad);
        Assert.Equal(1, code);
        Assert.True(text.IndexOf("ERRORS") < text.IndexOf("MASS is 0") && text.IndexOf("MASS is 0") < text.IndexOf("WARNINGS")
            && text.IndexOf("WARNINGS") < text.IndexOf("PRICE is -5"), text);
        Assert.EndsWith("bad: 1 error, 1 warning.\n", text);
        Assert.Equal(2, Cli("chek", good).Code);
        Assert.Equal(1, Cli("compare", good, Path.Combine(core.Folder, "nothing")).Code);
    }

    [Fact]
    public void Comparing_shows_nothing_one_edit_and_added_and_removed_items()
    {
        using var core = new SmallCore();
        string a = core.Write("a");
        Assert.Empty(CoreComparer.Compare(a, core.Write("same")));
        Assert.Equal((0, "No difference.\n"), (Cli("compare", a, a).Code, Cli("compare", a, a).Out));

        core.Set("Weapons", 1, "PRICE", "250");
        Assert.Equal([new Change("Gun", "Gun \"Gat Gun\" (number 1)", "PRICE", "100", "250")], CoreComparer.Compare(a, core.Write("price")));

        core.Set("Weapons", 1, "PRICE", "100");
        core.Row("Shields", 14, ("NAME", "Big Shield"));
        core.Table("Cloaks").Clear();
        core.Set("Developments", 2, "TECH EFFECT", "0180");
        core.Set("GlobalAttributes", 2, "MAX SPEED", "1.2");
        core.Table("Constants")[40 + 2 * 20 + 1][1] = "0.5"; // damage type 2 against armour 1
        Assert.Equal(
        [
            new Change("Research", "Research \"Fast Engines\" (number 2)", "TECH EFFECT", "no tech", "techs 7, 8"),
            new Change("Research", "Research \"Fast Engines\" (number 2)", "BONUS MAX SPEED", "1.1", "1.2"),
            new Change("Shield", "Shield \"Big Shield\" (number 14)", "", "not in the core", "added"),
            new Change("Cloak", "Cloak \"Cloak\" (number 11)", "", "in the core", "removed"),
            new Change("Constant", "Constant \"Gattling against Light Ship\"", "VALUE", "1", "0.5"),
        ], CoreComparer.Compare(a, core.Write("many")).OrderBy(c => c.Column == "TECH EFFECT" ? 0 : c.Column == "BONUS MAX SPEED" ? 1 : 2));
    }

    [Fact]
    public void A_long_tech_list_names_only_what_came_and_went()
    {
        using var core = new SmallCore();
        core.Set("Civilizations", 1, "STARTING TECH", "0000FFFFFF");
        string a = core.Write("a");
        core.Set("Civilizations", 1, "STARTING TECH", "0000FFFF7F80");
        string shown = Cli("compare", a, core.Write("b")).Out;
        Assert.True(shown.Contains("Faction \"Reds\" (number 1): STARTING TECH: added 40; removed 32\n"), shown);
    }

    /// <summary>LF1: every launcher counts, not only the first, so there is nothing to warn about.</summary>
    [Fact]
    public void An_edit_of_a_second_launcher_gives_no_warning_and_one_change()
    {
        using var core = new SmallCore();
        core.Row("ExpendableMissiles", 2);
        core.Row("Expendables", 2, ("PART ID", "21"), ("NAME", "Hunter"), ("PRICE", "60"));
        string a = core.Write("a");
        core.Table("Expendables")[1][SmallCore.Column("Expendables", "PRICE")] = "75";
        string b = core.Write("b");
        Assert.Equal("", All(CoreChecker.Check(b)));
        Assert.Equal([new Change("Missile", "Missile \"Hunter\" (number 2)", "PRICE", "60", "75")], CoreComparer.Compare(a, b));
    }

    [Fact]
    public void A_launcher_edit_is_one_change_on_what_it_launches()
    {
        using var core = new SmallCore();
        string a = core.Write("a");
        core.Row("Expendables", 1, ("PART ID", "21"), ("NAME", "Seeker"), ("PRICE", "50"));
        string two = core.Write("two");
        Assert.Equal("Launcher \"Seeker\" (number 21)", Assert.Single(CoreComparer.Compare(a, two)).Item);
        foreach (var row in core.Table("Expendables")) row[SmallCore.Column("Expendables", "PRICE")] = "75";
        Assert.Equal([new Change("Missile", "Missile \"Seeker\" (number 1)", "PRICE", "50", "75")], CoreComparer.Compare(two, core.Write("price")));
    }

    /// <summary>Small parts, so that each stays well inside the Fast time limit on a busy machine.</summary>
    private const int PartCount = 32;
    public static TheoryData<int> Parts => [.. Enumerable.Range(0, PartCount)];

    /// <summary>Every shipped core: no errors, the same problems from its text form, and no difference between the two.</summary>
    [SkippableTheory, Trait("Requires", "Artwork")]
    [MemberData(nameof(Parts))]
    public void Shipped_cores_have_no_errors_as_binary_or_text(int part)
    {
        Require.Artwork();
        var cores = Corpus.Files.Where(f => IgcReader.ParseFile(f).Wrapper == IgcWrapper.VersionAndDataSize).ToList();
        Assert.Equal(Corpus.ExpectedStaticCores, cores.Count);
        var failures = new ConcurrentBag<string>();
        string root = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "ma049", Guid.NewGuid().ToString("N"));
        try
        {
            Parallel.ForEach(cores.Where((_, i) => i % PartCount == part), new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
            {
                string name = Path.GetFileName(path), folder = Path.Combine(root, name + ".txt");
                var binary = CoreChecker.Check(path);
                if (binary.Any(p => p.Rule.IsError)) failures.Add($"{name}: {All(binary.Where(p => p.Rule.IsError))}");
                StaticCoreRoundtrip.Export(IgcReader.ParseFile(path), folder);
                if (All(binary) != All(CoreChecker.Check(folder))) failures.Add($"{name}: the text form gives other problems");
                if (CoreComparer.Compare(path, folder).Count > 0) failures.Add($"{name}: the text form differs");
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Assert.True(failures.IsEmpty, string.Join('\n', failures));
    }
}
