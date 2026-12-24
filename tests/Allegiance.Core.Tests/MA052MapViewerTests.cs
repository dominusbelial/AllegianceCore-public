using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;
using Allegiance.Server;
using Allegiance.TestInfra;
using Allegiance.Tools.MapView;
using Cfg = Allegiance.Server.ServerConfig;

namespace Allegiance.Core.Tests;

/// <summary>
/// MA-052: <c>tools/mapview</c>. Each shipped map is compared with a booted server (artwork). The warnings, the page and the
/// messages for broken files run on a small made-up map that is written here, so they need no artwork.
/// </summary>
public sealed class MA052MapViewerTests : IDisposable
{
    private readonly string _folder = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "ma052", Guid.NewGuid().ToString("N"));

    public MA052MapViewerTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, true);

    // ── shipped maps against the server ─────────────────────────────────

    /// <summary>One row for each different map, by path below the artwork folder; one skipped row without artwork.</summary>
    public static TheoryData<string> ShippedMaps()
    {
        var rows = new TheoryData<string>();
        if (!Corpus.Available) { rows.Add(""); return rows; }
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        foreach (var f in Corpus.Files.Where(f => IgcReader.ParseFile(f).Wrapper == IgcWrapper.DataSize)) rows.Add(Path.GetRelativePath(root, f));
        return rows;
    }

    [SkippableFact, Trait("Requires", "Artwork")]
    public void Every_shipped_map_has_a_row()
    {
        Require.Artwork();
        Assert.Equal(Corpus.ExpectedMaps, ShippedMaps().Count);
    }

    [SkippableTheory, Trait("Requires", "Artwork")]
    [MemberData(nameof(ShippedMaps))]
    public void Counts_equal_what_the_server_loads_at_boot(string file)
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var report = MapViewCli.Open(Path.Combine(art, file), Path.Combine(art, MapViewCli.DefaultCore));
        int teams = report.Sides.Count;
        using var server = new Server.Server();
        server.Boot(new Cfg
        {
            ArtPath = art, StaticCore = MapViewCli.DefaultCore, Port = 0, UpdatesPerSecond = 20,
            Games = [new GameConfig { Name = "MA052", Map = file, Teams = teams, CivIds = Enumerable.Repeat(1, teams).ToArray(),
                SideNames = Enumerable.Range(1, teams).Select(i => $"Side {i}").ToArray() }],
        });
        var mission = server.TestMission!;

        using var json = JsonDocument.Parse(MapViewCli.ToJson(report));
        var totals = json.RootElement.GetProperty("totals");
        Assert.Equal(mission.Sectors.Count, totals.GetProperty("sectors").GetInt32());
        Assert.Equal(mission.Sectors.Sum(s => s.Warps.Count), totals.GetProperty("warps").GetInt32());
        Assert.Equal(mission.Sectors.Sum(s => s.StationRuntimes.Count), totals.GetProperty("bases").GetInt32());

        var shown = json.RootElement.GetProperty("sectors").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetInt16());
        foreach (var sector in mission.Sectors)
        {
            var s = shown[sector.Id];
            Assert.Equal(sector.Name.Trim(), s.GetProperty("name").GetString());
            Assert.Equal(sector.Warps.Count, s.GetProperty("warps").GetInt32());
            Assert.Equal(sector.StationRuntimes.Count, s.GetProperty("bases").GetInt32());
            Assert.Equal(sector.StationRuntimes.Where(b => b.Type.HasCapability(DataStationTypeIGC.SabmRestart)).Select(b => b.SideId + 1).Distinct().Order(),
                s.GetProperty("startOfSides").EnumerateArray().Select(x => x.GetInt32()));
            // The server fills sectors that have no asteroids in the file with random ones, and leaves the others alone.
            int inFile = s.GetProperty("asteroids").GetInt32();
            if (inFile > 0) Assert.Equal(sector.Asteroids.Count, inFile);
            else Assert.NotEmpty(sector.Asteroids);
        }
        Assert.Equal(mission.Sectors.Where(s => shown[s.Id].GetProperty("asteroids").GetInt32() > 0).Sum(s => s.Asteroids.Count),
            totals.GetProperty("asteroids").GetInt32());
        foreach (var warp in mission.Warps) Assert.Equal(warp.Destination?.Id, report.Destination(warp.Warp));

        // Maps people have played for years: the only thing the viewer may say is that three of them have crowded sectors.
        Assert.All(report.Warnings, w => Assert.Equal("too-many-warps", w.Kind));
        AssertGoodPage(MapPage.Write(report));
    }

    // ── a small map: two bases, three sectors in a row ──────────────────

    private sealed class SmallMap
    {
        public List<DataClusterIGC> Sectors = [Sector(1, "Alpha", 0), Sector(2, "Middle", 1), Sector(3, "Omega", 2)];
        public List<DataWarpIGC> Warps = [Warp(10, 11, 1, 3000), Warp(11, 10, 2, -3000), Warp(12, 13, 2, 3000), Warp(13, 12, 3, -3000)];
        public List<DataStationIGC> Bases = [Base(20, 0, 1, 0), Base(21, 1, 3, 0)];
        public List<DataAsteroidIGC> Asteroids = [Rock(30, 2, 0, DataAsteroidIGC.AabmMineHe3), Rock(31, 2, 1000, DataAsteroidIGC.AabmSpecial << 1),
            Rock(32, 2, 2000, DataAsteroidIGC.AabmBuildable), Rock(33, 2, -1000, 0)];

        public static DataClusterIGC Sector(short id, string name, float x) => new(1, [0, 0, 1], 0, x, 0, id, 0, 0, name, "", "", 0, 0, 0, false, false);
        public static DataWarpIGC Warp(short id, short to, short sector, float x) => new(id, to, 100, "", "", "w", [x, 0, 0], [0, 0, 1], [0, 0, 1, 0], 1, sector);
        public static DataStationIGC Base(short id, short side, short sector, float x) => new([x, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 1, 0], sector, side, id, 1, 255, 255, "Garrison");
        public static DataAsteroidIGC Rock(short id, short sector, float x, int kind) =>
            new(1, [x, 500, 0], [0, 1, 0], [0, 0, 1], [0, 0, 1, 0], 0, 0, (short)kind, id, 100, 200, "", "", "", sector, "rock", 255);

        public MapReport Report(int? teams = null) => MapReport.Build("small.igc", MissionMap.Load(IgcReader.Parse(Bytes())), teams: teams);

        public byte[] Bytes()
        {
            var body = new List<byte>();
            void Add(IgcObjectType type, byte[] payload)
            {
                var head = new byte[6];
                BinaryPrimitives.WriteInt16LittleEndian(head, (short)type);
                BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(2), payload.Length);
                body.AddRange([.. head, .. payload]);
            }
            foreach (var x in Sectors) Add(IgcObjectType.Cluster, x.Encode());
            foreach (var x in Warps) Add(IgcObjectType.Warp, x.Encode());
            foreach (var x in Bases) Add(IgcObjectType.Station, x.Encode());
            foreach (var x in Asteroids) Add(IgcObjectType.Asteroid, x.Encode());
            return [.. BitConverter.GetBytes(body.Count), .. body];
        }
    }

    private static readonly Dictionary<string, (Action<SmallMap> Break, string Text)> Broken = new()
    {
        ["unreachable-sector"] = (m => m.Sectors.Add(SmallMap.Sector(4, "Lost", 3)), "Nobody can reach Lost: no chain of warps leads there from any base."),
        ["unreachable-sector one way out"] = (m => { m.Sectors.Add(SmallMap.Sector(4, "Lost", 3)); m.Warps.Add(SmallMap.Warp(14, 11, 4, 0)); }, "Nobody can reach Lost: no chain of warps leads there from any base."),
        ["no-start-base"] = (m => m.Bases[1] = m.Bases[1] with { SideId = 2 }, "Side 2 has no base, so it has no place to start."),
        ["no-start-base no bases"] = (m => m.Bases.Clear(), "The map has no bases, so no side has a place to start."),
        ["inside-each-other warps"] = (m => m.Warps[2] = m.Warps[2] with { Position = [-2850, 0, 0] },
            "In Middle, the warp to Alpha (number 11) and the warp to Omega (number 12) are inside each other: 150 apart, but they need 200."),
        ["inside-each-other bases"] = (m => m.Bases.Add(SmallMap.Base(22, 0, 1, 0)),
            "In Alpha, the base \"Garrison\" (number 20) and the base \"Garrison\" (number 22) are at the same place."),
        ["warp-to-nowhere"] = (m => m.Warps.Add(SmallMap.Warp(14, 99, 2, 0)), "A warp in Middle (number 14) leads to number 99, which does not exist."),
        ["missing-sector"] = (m => m.Asteroids.Add(SmallMap.Rock(34, 9, 0, 0)), "The asteroid \"rock\" (number 34) is in sector 9, which does not exist. The server refuses this map."),
        ["same-sector-number"] = (m => m.Sectors.Add(SmallMap.Sector(2, "Twin", 3)), "2 sectors have the number 2 (Middle, Twin). The server refuses this map."),
        ["no-position"] = (m => m.Asteroids[0] = SmallMap.Rock(30, 2, float.NaN, 0), "In Middle, the asteroid \"rock\" (number 30) has a position that is not a number. It is not drawn."),
        ["too-many-warps"] = (m => m.Warps.AddRange(Enumerable.Range(0, 9).Select(i => SmallMap.Warp((short)(40 + i), 10, 2, i * 300 - 1200))),
            "Middle has 11 warps. The original game has room for 10 in a sector."),
    };
    public static TheoryData<string> BrokenNames => new(Broken.Keys);

    [Theory, MemberData(nameof(BrokenNames))]
    public void One_wrong_thing_gives_one_warning(string name)
    {
        var map = new SmallMap();
        Broken[name].Break(map);
        var report = map.Report();
        var w = Assert.Single(report.Warnings);
        Assert.Equal((name.Split(' ')[0], Broken[name].Text), (w.Kind, w.Text));
        AssertGoodPage(MapPage.Write(report));
    }

    [Fact]
    public void Sides_with_no_way_to_each_other_are_named()
    {
        var map = new SmallMap();
        map.Warps.RemoveAll(w => w.WarpId == 13);   // Omega can be entered, but not left
        map.Warps[2] = map.Warps[2] with { DestinationId = 3 };   // a sector number also works, as in the server
        Assert.Equal(["Side 2 cannot fly to any base of side 1: no chain of warps leads there."], map.Report().Warnings.Select(w => w.Text));
        Assert.Equal([new MapLink(1, 2, true), new MapLink(2, 3, false)], map.Report().Links);
    }

    [Fact]
    public void Teams_finds_a_side_the_map_forgot() =>
        Assert.Equal(["Side 3 has no base, so it has no place to start."], new SmallMap().Report(3).Warnings.Select(w => w.Text));

    [SkippableFact, Trait("Requires", "Artwork")]
    public void The_core_gives_base_sizes_and_start_ability()
    {
        Require.Artwork();
        string corePath = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), MapViewCli.DefaultCore);
        var types = StaticCore.Load(IgcReader.ParseFile(corePath)).StationTypes.Values;
        var start = types.First(t => t.HasCapability(DataStationTypeIGC.SabmRestart) && t.Radius > 100);
        var other = types.First(t => !t.HasCapability(DataStationTypeIGC.SabmRestart));
        var map = new SmallMap();
        map.Bases = [map.Bases[0] with { StationTypeId = start.StationTypeId }, map.Bases[1] with { StationTypeId = other.StationTypeId },
            map.Bases[0] with { StationId = 22, StationTypeId = start.StationTypeId, Position = [start.Radius, 0, 0] }];
        var warnings = Open(map, corePath).Warnings;
        Assert.Equal(["no-start-base", "inside-each-other"], warnings.Select(w => w.Kind));
        Assert.Equal("Side 2 has 1 base, but players cannot start at it.", warnings[0].Text);
        Assert.EndsWith($"{start.Radius:0} apart, but they need {2 * start.Radius:0}.", warnings[1].Text);

        map.Bases = [map.Bases[0], map.Bases[1] with { StationTypeId = 9999 }];
        Assert.Contains(Open(map, corePath).Warnings, w => w.Kind == "unknown-base-type");
    }

    private MapReport Open(SmallMap map, string? core)
    {
        string path = Path.Combine(_folder, "small.igc");
        File.WriteAllBytes(path, map.Bytes());
        return MapViewCli.Open(path, core);
    }

    // ── the page ────────────────────────────────────────────────────────

    /// <summary>Well formed drawings, and nothing that is fetched or run.</summary>
    private static void AssertGoodPage(string html)
    {
        Assert.DoesNotMatch(@"<script|<link|<img|<iframe|<[^>]*\ssrc=|url\((?!#)|@import|https?:|<[^>]*\son\w+=", html);
        foreach (Match svg in Regex.Matches(html, "<svg.*?</svg>", RegexOptions.Singleline)) XElement.Parse(svg.Value);
        Assert.DoesNotContain("NaN", html);
        Assert.DoesNotContain("∞", html);
    }

    [Fact]
    public void Names_from_the_file_cannot_change_the_page()
    {
        var map = new SmallMap();
        map.Sectors[1] = map.Sectors[1] with { Name = "<script>x</script>\u001b\u0001" };
        map.Bases[0] = map.Bases[0] with { Name = "\"><img src=x>" };
        string html = MapPage.Write(map.Report());
        AssertGoodPage(html);
        Assert.Contains("&lt;script&gt;x&lt;/script&gt;", html);
        Assert.DoesNotContain('\u001b', html);
    }

    [Fact]
    public void Places_and_sizes_are_to_scale()
    {
        string html = MapPage.Write(new SmallMap().Report());
        // Sector radius 5000 is 194.4 of 210 pixels: x 1000 is 38.9 right of the middle, y 500 is 19.4 above it, radius 200 is 7.8.
        Assert.Contains("<circle class=\"special\" cx=\"248.9\" cy=\"190.6\" r=\"7.8\"/>", html);
        Assert.Contains("<circle class=\"edge\" cx=\"210\" cy=\"210\" r=\"194.4\"/>", html);
    }

    // ── the command ─────────────────────────────────────────────────────

    private (int Exit, string Out, string Error) Run(params string[] args)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        int exit = MapViewCli.Run(args, o, e);
        return (exit, o.ToString(), e.ToString());
    }

    private string Page => Path.Combine(_folder, "page.html");

    [Fact]
    public void Text_and_json_give_the_same_counts_and_write_the_page()
    {
        string path = Path.Combine(_folder, "small.igc");
        File.WriteAllBytes(path, new SmallMap().Bytes());
        var text = Run(path, "--out", Page);
        Assert.Equal((0, ""), (text.Exit, text.Error));
        Assert.StartsWith("small.igc: 3 sectors, 4 warps, 2 bases, 4 asteroids.", text.Out);
        foreach (string kind in new[] { "Helium 3: 1", "Silicon: 1", "Plain, a base fits: 1", "Plain, no use: 1", "0 warnings." }) Assert.Contains(kind, text.Out);
        Assert.StartsWith("<!DOCTYPE html>", File.ReadAllText(Page));

        File.Delete(Page);
        var json = Run(path, "--json", "--out", Page);
        Assert.True(File.Exists(Page));
        var totals = JsonDocument.Parse(json.Out).RootElement.GetProperty("totals");
        Assert.Equal([3, 4, 2, 4, 2], new[] { "sectors", "warps", "bases", "asteroids", "links" }.Select(n => totals.GetProperty(n).GetInt32()));
    }

    [Fact]
    public void A_file_cut_anywhere_gives_one_sentence()
    {
        byte[] whole = new SmallMap().Bytes();
        string path = Path.Combine(_folder, "cut.igc");
        for (int length = 0; length < whole.Length; length++)
        {
            File.WriteAllBytes(path, whole[..length]);
            AssertRefused(Run(path, "--out", Page), "cut.igc is not a map the game can read: the file is cut off or damaged.");
        }
    }

    [Fact]
    public void Damaged_bytes_never_give_a_stack_trace()
    {
        byte[] whole = new SmallMap().Bytes();
        string path = Path.Combine(_folder, "bad.igc");
        var random = new Random(52);
        for (int i = 0; i < 300; i++)
        {
            byte[] bad = [.. whole];
            for (int n = random.Next(1, 6); n > 0; n--) bad[random.Next(i % 2 == 0 ? 120 : bad.Length)] = (byte)random.Next(256);
            File.WriteAllBytes(path, bad);
            var r = Run(path, "--json", "--out", Page);
            if (r.Exit == 0) { JsonDocument.Parse(r.Out).Dispose(); AssertGoodPage(File.ReadAllText(Page)); File.Delete(Page); }
            else AssertRefused(r);
        }
    }

    [Fact]
    public void Things_that_are_not_a_map_give_one_sentence()
    {
        AssertRefused(Run(Path.Combine(_folder, "none.igc"), "--out", Page));
        AssertRefused(Run(_folder, "--out", Page));
        string path = Path.Combine(_folder, "x.igc");
        File.WriteAllText(path, "This is a text file, not a map. It is long enough to have a header.");
        AssertRefused(Run(path, "--out", Page));
        var empty = new SmallMap { Sectors = [], Warps = [], Bases = [] };
        File.WriteAllBytes(path, empty.Bytes());
        AssertRefused(Run(path, "--out", Page), "x.igc has no sectors, so there is nothing to show.");
        byte[] map = new SmallMap().Bytes();
        File.WriteAllBytes(path, [1, 0, 0, 0, .. map]);
        AssertRefused(Run(path, "--out", Page), "x.igc is a core, not a map.");
        File.WriteAllBytes(path, map);
        AssertRefused(Run(path, "--out", Page, "--core", path), "x.igc is a map, not a core.");
        AssertRefused(Run(path, "--out", Path.Combine(_folder, "no", "such", "page.html")));
    }

    private void AssertRefused((int Exit, string Out, string Error) r, string? text = null)
    {
        Assert.Equal((1, ""), (r.Exit, r.Out));
        Assert.Single(r.Error.TrimEnd().Split('\n'));
        Assert.EndsWith(".", r.Error.TrimEnd());
        if (text is not null) Assert.Equal(text, r.Error.TrimEnd());
        Assert.False(File.Exists(Page));
    }

    [Fact]
    public void A_wrong_command_explains_itself_and_never_overwrites_the_map()
    {
        string path = Path.Combine(_folder, "small.igc");
        File.WriteAllBytes(path, new SmallMap().Bytes());
        foreach (string[] args in new string[][] { [], [path, "--what"], [path, "--out"], [path, "--teams", "0"], [path, path], [path, "--out", path] })
        {
            var r = Run(args);
            Assert.Equal((2, ""), (r.Exit, r.Out));
            Assert.Single(r.Error.TrimEnd().Split('\n'));
        }
        Assert.Equal(new SmallMap().Bytes(), File.ReadAllBytes(path));
    }
}
