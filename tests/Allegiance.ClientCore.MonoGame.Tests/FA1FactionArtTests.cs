using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FA1 — the faction pictures behind the loadout and the team lobby (<c>visuals.factionArt.look</c>): the setting, native's file
/// names and fallbacks, the marked team, and the preparation of the pictures. Readability, allocations and upload size are measured by
/// <c>fa1-faction-art-proof check</c>, which the last test runs. That <c>off</c> gives the pixels of the build before was compared with
/// <c>fa1-faction-art-proof off</c>; here it is shown that nothing new runs. No test touches a player profile.</summary>
public sealed class FA1FactionArtTests
{
    private static readonly string Repo = FindRepo();
    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
    }

    private static string Art => ExternalPaths.Resolve(ExternalResourceKind.Artwork);
    private static StaticCore Core(string file = "PCore001.igc") => StaticCore.Load(IgcReader.ParseFile(Path.Combine(Art, file)));

    /// <summary>Ga'Taraan with one player, Bios without any.</summary>
    private static ClientWorld World(StaticCore core)
    {
        var world = new ClientWorld { MissionCoreResolver = _ => core };
        world.Apply(new MissionDef { SzIGCStaticFile = "pcore001" });
        world.Apply(new JoinedMission { ShipId = 10 });
        world.Apply(new SideRoster { Sides = [new(0, 3, 1, "Alpha"), new(1, 35, 0, "Bravo")] });
        world.Apply(new PlayerInfo { ShipId = 10, ISide = 0, CharacterName = "Pilot" });
        return world;
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void A_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        Assert.Equal(FactionArtLook.Wall, FactionArt.Of(null));
        var options = new VisualOptions();
        Assert.Equal(FactionArtLook.Wall, FactionArt.Of(options));
        foreach (int index in new[] { -1, 4, 99 })
        {
            options.SetChoice(VisualFlags.FactionArtLookKey, 3);
            Assert.Equal(FactionArtLook.Banner, FactionArt.Of(options));
            options.SetChoice(VisualFlags.FactionArtLookKey, index);
            Assert.Equal(FactionArtLook.Wall, FactionArt.Of(options));
        }
        foreach (string bad in new[] { "\"poster\"", "7", "true", "null" })
            Assert.Equal(FactionArtLook.Wall, FactionArt.Of(JsonSerializer.Deserialize<VisualOptions>($$"""{"factionArt.look":{{bad}}}""")));
        Assert.Equal(Enum.GetValues<FactionArtLook>().Length, VisualFlags.Find(VisualFlags.FactionArtLookKey)!.Choices!.Length);
    }

    [Theory]
    [InlineData("off", FactionArtLook.Off)]
    [InlineData("classic", FactionArtLook.Classic)]
    [InlineData("A", FactionArtLook.Wall)]
    [InlineData("b", FactionArtLook.Banner)]
    public void A_look_is_chosen_by_name_and_survives_the_profile(string name, FactionArtLook look)
    {
        Assert.Equal(look, FactionArt.Of(VisualOptions.Resolve(null, "factionArt.look=" + name, out var warnings)));
        Assert.Empty(warnings);
        var profile = JsonSerializer.Deserialize<VisualOptions>($$"""{"factionArt.look":"{{name}}"}""")!;
        Assert.Equal(look, FactionArt.Of(JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(profile))));
        // A choice nobody made is not written.
        Assert.DoesNotContain("factionArt.look", JsonSerializer.Serialize(new VisualOptions()));
    }

    // ── native's names and fallbacks ────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_faction_of_every_core_has_both_pictures_and_they_are_shipped()
    {
        Require.Artwork();
        var expected = new Dictionary<short, string>
        {
            [1] = "lizards", [2] = "technoflux", [3] = "gataaran", [4] = "dn_faphbk", [5] = "faohbk",
            [18] = "crimson", [25] = "ironleague", [35] = "bios", [101] = "belters", [201] = "rixian",
        };
        Assert.Equal(expected.OrderBy(p => p.Key), Core().Civilizations.Select(p => KeyValuePair.Create((short)p.Key, p.Value.IconName.ToLowerInvariant())).OrderBy(p => p.Key));
        var assets = new DirectoryAssetSource(Art);
        var shipped = File.ReadLines(Path.Combine(Repo, "packaging/artwork-manifest.txt")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var icons = new HashSet<string>();
        foreach (string file in Directory.EnumerateFiles(Art, "*.igc").Where(f => Path.GetFileName(f).Contains("core", StringComparison.OrdinalIgnoreCase)))
        {
            StaticCore core;
            try { core = StaticCore.Load(IgcReader.ParseFile(file)); } catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or KeyNotFoundException) { continue; }
            foreach (var civ in core.Civilizations.Values) if (!string.IsNullOrWhiteSpace(civ.IconName)) icons.Add(civ.IconName.ToLowerInvariant());
        }
        Assert.True(icons.IsSupersetOf(expected.Values));
        foreach (string name in icons.SelectMany(i => new[] { FactionArt.LobbyPicture(i), FactionArt.LoadoutPicture(i)! }).Append(FactionArt.DefaultPicture))
        {
            var picture = FactionArtPictures.Load(assets, name);
            Assert.True(picture is { Width: >= 353, Height: >= 305 }, name);
            Assert.Contains(name + ".mdl", shipped);
        }
        // The darker lower half of the Mars picture is not taken for an emblem, on none of its lines.
        var mars = FactionArtPictures.Load(assets, "p1_lobbybmp")!; var wall = FactionArtPictures.Load(assets, FactionArt.DefaultPicture)!;
        var emblem = FactionArtPictures.Emblem(mars, wall);
        for (int y = 170; y < 300; y++) Assert.True(emblem[y * mars.Width + 40] < 0.1f, $"Mars, line {y}: {emblem[y * mars.Width + 40]}");
    }

    [Fact]
    public void Names_are_lower_case_and_no_faction_means_the_plain_wall()
    {
        Assert.Equal("ironleaguelobbybmp", FactionArt.LobbyPicture("IronLeague"));
        Assert.Equal("ironleagueloadoutpanebmp", FactionArt.LoadoutPicture("IronLeague"));
        Assert.Equal("defaultwatermarkbmp", FactionArt.LobbyPicture(FactionArt.NoFaction));
        Assert.Null(FactionArt.LoadoutPicture(FactionArt.NoFaction));
        var empty = new ClientWorld();
        Assert.Equal((FactionArt.NoFaction, FactionArt.NoFaction, ClientWorld.SideTeamLobby), (FactionArt.IconOf(empty, 0), FactionArt.LobbyIcon(empty, 0), FactionArt.MarkedSide(empty, 0)));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_lobby_follows_the_marked_team_and_falls_back_as_native()
    {
        Require.Artwork();
        var world = World(Core());
        Assert.Equal((0, 1, 0), (FactionArt.MarkedSide(world, 0), FactionArt.MarkedSide(world, 1), FactionArt.MarkedSide(world, 2)));
        Assert.Equal("gataaran", FactionArt.LobbyIcon(world, 0).ToLowerInvariant());
        Assert.Equal(FactionArt.NoFaction, FactionArt.LobbyIcon(world, 1));                               // nobody there
        Assert.Equal("bios", FactionArt.IconOf(world, 1).ToLowerInvariant());                              // the loadout does not ask
        Assert.Equal(FactionArt.NoFaction, FactionArt.LobbyIcon(world, ClientWorld.SideTeamLobby));
        world.Apply(new PlayerInfo { ShipId = 11, ISide = 1, CharacterName = "Second" });
        Assert.Equal("bios", FactionArt.LobbyIcon(world, 1).ToLowerInvariant());
        world.Apply(new ChangeTeamCiv { SideId = 0, CivId = 18, Random = false });
        Assert.Equal("crimson", FactionArt.LobbyIcon(world, 0).ToLowerInvariant());
        world.Apply(new ChangeTeamCiv { SideId = 0, CivId = 18, Random = true });
        Assert.Equal(FactionArt.NoFaction, FactionArt.LobbyIcon(world, 0));                                // random
    }

    // ── the pictures ────────────────────────────────────────────────────

    private sealed class Files(Dictionary<string, byte[]> files) : IAssetSource
    {
        public bool Exists(string path) => files.ContainsKey(path);
        public Stream OpenRead(string path) => new MemoryStream(files[path]);
        public IEnumerable<string> Enumerate(string path) => files.Keys;
    }

    private static byte[] Png(int width, int height, byte[] lines, byte kind)
    {
        var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Part(string name, byte[] data)
        {
            var length = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            file.Write(length); file.Write(System.Text.Encoding.ASCII.GetBytes(name)); file.Write(data); file.Write(new byte[4]);
        }
        var head = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(head, width); BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height); head[8] = 8; head[9] = kind;
        var packed = new MemoryStream(); using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) z.Write(lines);
        Part("IHDR", head); Part("IDAT", packed.ToArray()); Part("IEND", []);
        return file.ToArray();
    }

    [Fact]
    public void All_five_png_filters_are_undone_and_a_bad_file_is_refused()
    {
        // The same three grey pixels 10, 20, 30 in every line, stored once with each filter.
        byte[] lines =
        [
            0, 10, 10, 10, 20, 20, 20, 30, 30, 30,
            1, 10, 10, 10, 10, 10, 10, 10, 10, 10,
            2, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            3, 5, 5, 5, 5, 5, 5, 5, 5, 5,
            4, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        ];
        var file = Png(3, 5, lines, 2);
        var picture = FactionArtPictures.ReadPng(file);
        Assert.Equal((3, 5), (picture.Width, picture.Height));
        for (int i = 0; i < 15; i++) Assert.Equal(((byte)(10 + i % 3 * 10), (byte)255), (picture.Rgba[i * 4 + 1], picture.Rgba[i * 4 + 3]));
        Assert.Throws<EndOfStreamException>(() => FactionArtPictures.ReadPng(file[..40]));
        Assert.Throws<InvalidDataException>(() => FactionArtPictures.ReadPng(new byte[60]));
        Assert.Throws<InvalidDataException>(() => FactionArtPictures.ReadPng(Png(3, 5, lines, 3)));
        var files = new Files(new() { ["xbmp.mdl"] = "ImportImageFromFile(\"x.png\")"u8.ToArray(), ["x.png"] = file, ["ybmp.mdl"] = "ImportImageFromFile(\"y.png\")"u8.ToArray() });
        Assert.Equal(3, FactionArtPictures.Load(files, "xbmp")!.Width);
        Assert.Null(FactionArtPictures.Load(files, "ybmp"));
        Assert.Null(FactionArtPictures.Load(files, "zbmp"));
    }

    [Theory]
    [InlineData(0.40f)]
    [InlineData(0.12f)]   // the palest emblem, Valkyrie, is about this pale
    public void The_wall_divides_out_and_leaves_the_emblem_dark_or_pale(float depth)
    {
        const int w = 60, h = 40;
        var wall = new byte[w * h * 4]; var picture = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float light = 120 + x + (x + y) % 7;
                // The square is the emblem; the lower half is darker as a whole, as in the Mars picture.
                float seen = light * (x is >= 20 and < 40 && y is >= 10 and < 30 ? 1f - depth : 1f) * (y >= 20 ? 0.78f : 1f);
                for (int k = 0; k < 3; k++) { wall[(y * w + x) * 4 + k] = (byte)light; picture[(y * w + x) * 4 + k] = (byte)seen; }
                wall[(y * w + x) * 4 + 3] = picture[(y * w + x) * 4 + 3] = 255;
            }
        var emblem = FactionArtPictures.EmblemPicture(FactionArtPictures.Emblem(new(w, h, picture), new(w, h, wall)), w, h);
        int At(int x, int y) => emblem.Rgba[(y * FactionArtPictures.Fine * emblem.Width + x * FactionArtPictures.Fine) * 4 + 3];
        foreach (int y in new[] { 14, 26 }) Assert.True(At(30, y) > 150, $"emblem at line {y}: {At(30, y)}");
        foreach (int y in new[] { 4, 14, 26, 36 }) { Assert.Equal(0, At(8, y)); Assert.Equal(0, At(52, y)); }
    }

    [Fact]
    public void Emblems_stay_inside_the_window_and_classic_keeps_proportions()
    {
        foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f), (3840f, 2160f), (5120f, 2160f) })
            foreach (var look in new[] { FactionArtLook.Wall, FactionArtLook.Banner })
            {
                var at = FactionArtRenderer.LobbyEmblem(look, w, h);
                Assert.InRange(at.X + at.Z * 423f / 305f / 2f, w / 2f, w);
            }
        foreach (var (w, h) in new[] { (700f, 660f), (1400f, 700f), (400f, 900f) })
        {
            var part = FactionArtRenderer.MiddlePart(w, h, 800, 600);
            Assert.Equal(w / h, part.Width / (float)part.Height, 1);
            Assert.True(part is { X: >= 174, Y: >= 0, Right: <= 628, Bottom: <= 478 }, part.ToString());
        }
    }

    // ── the wiring and the drawn result ─────────────────────────────────

    [Fact]
    public void Off_leaves_before_anything_new_runs()
    {
        string source = File.ReadAllText(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Game1.FactionArt.cs"));
        int body = source.IndexOf("private void UpdateFactionArt()", StringComparison.Ordinal), leave = source.IndexOf("if (look == FactionArtLook.Off", body, StringComparison.Ordinal);
        Assert.InRange(source.IndexOf("new FactionArtRenderer(", StringComparison.Ordinal), leave, int.MaxValue);
        Assert.Contains("_factionArt is { } art && art.DrawLobby(", source);     // no renderer: the lobby keeps its backdrop
        Assert.Contains("if (_factionArt is not { } art) return;", source);      // and the loadout its black
    }

    /// <summary>On a graphics device, for the four hardest factions in every look (the tool's full check takes all of them, up to 5120x2160): the contrast of each kind of text, no emblem lost or cut
    /// off, no allocations, and no frame that hands over more than its share.</summary>
    [Trait("Requires", "Gpu")]
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public async Task Text_stays_readable_over_the_hardest_pictures_and_drawing_allocates_nothing()
    {
        Require.Artwork();
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string tool = Path.Combine(Repo, "tools/fa1-faction-art-proof/bin", configuration, "net10.0/fa1-faction-art-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built fa1-faction-art-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("check"); start.ArgumentList.Add("quick");
        // Offscreen is fine here: the check draws into its own render targets, not into the window.
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment[ExternalPaths.EnvVar(ExternalResourceKind.Artwork)] = Art;
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(170));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("FA1 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("FA1_CHECK_PASS", output);
    }
}
