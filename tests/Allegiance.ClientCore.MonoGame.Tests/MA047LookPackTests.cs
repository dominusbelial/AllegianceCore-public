using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.LookPacks;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-047 — local look packs: what is found, refused and layered, the player's saved choice, hostile packs, and (on a
/// GPU) the pictures. All art is made by <see cref="PackMaker"/>.</summary>
[Collection("LiveNetwork")]
public sealed class MA047LookPackTests : IDisposable
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ma047-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly Dictionary<string, string?> _environment = new();
    private readonly List<string> _log = [];
    private string Packs => Path.Combine(_dir, "look-packs");
    private string Art => Path.Combine(_dir, "art");
    private string Profile => Path.Combine(_dir, "player.json");

    public MA047LookPackTests()
    {
        foreach (var (name, file) in new[] { ("PLAYER", "player.json"), ("HUD", "hud.json"), ("GRAPHICS", "graphics.json") })
        {
            string variable = $"ALLEGIANCE_{name}_SETTINGS";
            _environment[variable] = Environment.GetEnvironmentVariable(variable);
            Environment.SetEnvironmentVariable(variable, Path.Combine(_dir, file));
        }
        PackMaker.WriteArt(Art);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _environment) Environment.SetEnvironmentVariable(name, value);
        Directory.Delete(_dir, true);
    }

    private LookArtIndex Game() => new(new DirectoryAssetSource(Art), stem => stem is "pulselaser" or "accelsmall");
    private string Pack(string id, params (string Name, byte[] Data)[] files) => Pack(id, PackMaker.Manifest, files);
    private string Pack(string id, string? manifest, params (string Name, byte[] Data)[] files)
    {
        string dir = PackMaker.Folder(Packs, id, manifest);
        foreach (var (name, data) in files) File.WriteAllBytes(Path.Combine(dir, name), data);
        return dir;
    }
    private static byte[] Hull(string texture = "hullbmp", float radius = 10) => PackMaker.Model("hull", [PackMaker.Ball(texture, radius, spikes: true)]);
    private static byte[] Text(string text) => Encoding.ASCII.GetBytes(text);
    private LookPackList List(params string[] on) => new(Packs, on, Game, _log.Add);
    private LookPackReport Check(string id) => LookPackCheck.Run(LookPack.Read(new(Path.Combine(Packs, id))), Game());
    private static byte[] Read(IAssetSource source, string name) => AssetSources.ReadAllBytes(source, name);

    // ── absent, good, partial ───────────────────────────────────────────

    [Fact]
    public void Without_the_folder_there_is_nothing_and_none_is_made()
    {
        var packs = List();
        Assert.Equal(0, packs.Count);
        packs.CheckAll();
        Assert.False(packs.Finish());
        Assert.Null(packs.Active);
        Assert.Empty(_log);
        Assert.False(Directory.Exists(Packs));
        Assert.Equal(Packs, LookPackList.DefaultFolder);
        IntroPreferences.Load(Profile).Save(Profile);
        Assert.DoesNotContain("LookPacks", File.ReadAllText(Profile));
    }

    [Fact]
    public void A_good_pack_is_off_until_it_is_turned_on_and_off_again_leaves_nothing()
    {
        Pack("good", ("hull.mdl", Hull("paintbmp")), ("paint.png", PackMaker.Png((0, 0, 255))), ("paintbmp.mdl", Text("ImportImageFromFile(\"paint.png\", true)")),
            ("station.png", PackMaker.Png((0, 0, 255))), ("pulselaser.wav", PackMaker.Wave(.2, 440)));
        var packs = List();
        Assert.False(packs.Finish());
        Assert.Null(packs.Active);
        Assert.StartsWith("Look pack: Off - Test pack", packs.Row(0).Label);

        packs.Toggle(0);
        Assert.False(packs.Update() && packs.Active is null);   // never waits
        Assert.True(packs.Active is not null || packs.Finish());
        var set = packs.Active!;
        Assert.Equal(("Look pack: On - Test pack", "Version 1.0 by Nobody, licence CC0.", false), packs.Row(0));   // every file is used
        Assert.True(set.HasModel("HULL") && set.HasTexture("paintbmp") && set.HasTexture("stationbmp"));
        Assert.False(set.HasModel("station") || set.HasTexture("hullbmp"));
        Assert.Equal((byte)255, set.ReadTexture("stationbmp")!.Rgba[2]);
        Assert.Equal((byte)255, set.ReadTexture("paintbmp")!.Rgba[2]);
        Assert.Equal(["pulselaser"], set.Sounds.Keys);

        packs.Toggle(0);
        Assert.True(packs.Update());                             // off is at once
        Assert.Null(packs.Active);
        Assert.Empty(packs.On);
    }

    [Fact]
    public void A_partial_pack_changes_its_files_and_nothing_else()
    {
        Pack("partial", ("hullbmp.mdl", PackMaker.Texture("hullbmp", (0, 0, 255))), ("notused.png", PackMaker.Png((1, 2, 3))));
        var packs = List("partial");
        Assert.True(packs.Finish());
        Assert.False(packs.Active!.HasModel("hull"));
        Assert.True(packs.Active.HasTexture("hullbmp"));
        foreach (string file in new[] { "hull.mdl", "station.mdl", "station.png", "hull.cvh", "core.igc" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(Art, file)), Read(packs.Active.Art, file));
        Assert.Contains("1 of 2 files change nothing in this game: notused.png.", packs.Row(0).Note);
    }

    // ── the hit shape ───────────────────────────────────────────────────

    /// <summary>The check refuses a hit shape, and if one came through all the same the art source would not give it out.</summary>
    [Fact]
    public void A_pack_never_supplies_a_hit_shape_or_core_data()
    {
        Pack("cheat", ("hull.mdl", Hull()), ("hull.cvh", Text("tiny")));
        Assert.Contains("'hull.cvh' is not a model, texture or sound", Check("cheat").Problem);
        string dir = Pack("later", ("hull.mdl", Hull()));
        var pack = LookPack.Read(new(dir));
        var report = LookPackCheck.Run(pack, Game());
        Assert.Null(report.Problem);
        File.WriteAllText(Path.Combine(dir, "hull.cvh"), "tiny");
        var set = new LookPackSet([(pack, report)], Game());
        Assert.Equal("the original hit shape", Encoding.ASCII.GetString(Read(set.Art, "hull.cvh")));
        Assert.Equal([1, 2, 3], Read(set.Art, "core.igc"));
        Assert.False(LookAssetSource.MayReplace("hull.cvh") || LookAssetSource.MayReplace("core.igc"));
    }

    [Theory]
    [InlineData(5f, "50%")]
    [InlineData(20f, "200%")]
    public void A_model_that_would_mislead_about_its_hit_shape_is_refused(float radius, string size)
    {
        Pack("size", ("hull.mdl", Hull(radius: radius)));
        Assert.Contains($"has {size} of the original's size", Check("size").Problem);
    }

    // ── forbidden and broken ────────────────────────────────────────────

    [Theory]
    [InlineData("hull.cvh")]
    [InlineData("pcore001.igc")]
    [InlineData("run.sh")]
    [InlineData("mod.dll")]
    [InlineData("tool.exe")]
    [InlineData("README.txt")]
    [InlineData(".hidden")]
    [InlineData("two.dots.mdl")]
    [InlineData("..mdl")]
    [InlineData("..%2fhull.mdl")]
    [InlineData("sp ace.mdl")]
    [InlineData("h\u00fcll.mdl")]
    public void One_file_that_is_not_allowed_refuses_the_whole_pack(string name)
    {
        Pack("bad", ("hull.mdl", Hull()), (name, [1, 2, 3]));
        var pack = LookPack.Read(new(Path.Combine(Packs, "bad")));
        Assert.NotNull(pack.Problem);
        Assert.EndsWith(".", pack.Problem);
        Assert.Empty(pack.Files);
        var packs = List("bad");
        Assert.False(packs.Finish());
        Assert.Null(packs.Active);
        Assert.StartsWith("Look pack: Refused", packs.Row(0).Label);
        Assert.True(packs.Row(0).Bad);
    }

    [Fact]
    public void Links_folders_and_empty_files_refuse_the_pack()
    {
        string outside = Path.Combine(_dir, "secret.png");
        File.WriteAllBytes(outside, PackMaker.Png((9, 9, 9)));
        string link = Pack("link", ("hull.mdl", Hull()));
        File.CreateSymbolicLink(Path.Combine(link, "station.png"), outside);
        string folder = Pack("folder", ("hull.mdl", Hull()));
        Directory.CreateDirectory(Path.Combine(folder, "more"));
        Pack("empty", ("hull.mdl", []));
        Directory.CreateSymbolicLink(Path.Combine(Packs, "whole"), Art);
        Pack("nothing");
        Pack("twice", ("pulselaser.wav", PackMaker.Wave(.1, 440)), ("pulselaser.ogg", [1]));
        string manifest = PackMaker.Folder(Packs, "manifest", null);
        File.WriteAllText(Path.Combine(_dir, "other.json"), PackMaker.Manifest);
        File.CreateSymbolicLink(Path.Combine(manifest, "pack.json"), Path.Combine(_dir, "other.json"));
        var problems = LookPack.ReadAll(Packs).ToDictionary(p => p.Id, p => p.Problem ?? "");
        Assert.Contains("'station.png' is a link", problems["link"]);
        Assert.Contains("'more' is a folder", problems["folder"]);
        Assert.Contains("'hull.mdl' is empty", problems["empty"]);
        Assert.Contains("is a link", problems["whole"]);
        Assert.Contains("no model, texture or sound", problems["nothing"]);
        Assert.Contains("same thing twice", problems["twice"]);
        Assert.Contains("pack.json is a link", problems["manifest"]);
    }

    [Theory]
    [InlineData(null, "has no pack.json")]
    [InlineData("", "empty")]
    [InlineData("{", "not valid JSON")]
    [InlineData("[]", "not a list of fields")]
    [InlineData("""{"name":"a","version":"1","author":"b"}""", "no 'licence'")]
    [InlineData("""{"name":"a","name":"b","version":"1","author":"b","licence":"c"}""", "'name' twice")]
    [InlineData("""{"name":1,"version":"1","author":"b","licence":"c"}""", "not a text")]
    [InlineData("""{"name":"a\nb","version":"1","author":"b","licence":"c"}""", "one line")]
    [InlineData("""{"name":"\ud800","version":"1","author":"b","licence":"c"}""", "not valid JSON")]
    [InlineData("""{"name":"a","version":"1","author":"b","licence":"c","script":"x"}""", "unknown field 'script'")]
    public void A_bad_manifest_refuses_the_pack(string? manifest, string why)
    {
        Pack("bad", manifest, ("hull.mdl", Hull()));
        Assert.Contains(why, Check("bad").Problem);
    }

    [Fact]
    public void Manifest_limits_and_the_other_spelling()
    {
        Pack("long", PackMaker.Manifest.Replace("Nobody", new string('x', 61)), ("hull.mdl", Hull()));
        Assert.Contains("1 to 60 characters", Check("long").Problem);
        Pack("huge", PackMaker.Manifest + new string(' ', LookPack.MaxManifestBytes), ("hull.mdl", Hull()));
        Assert.Contains("larger than 16 KB", Check("huge").Problem);
        Pack("us", "\ufeff" + PackMaker.Manifest.Replace("licence", "license"), ("hull.mdl", Hull()));
        Assert.Null(Check("us").Problem);
    }

    /// <summary>Damage in every place: no exception, no long wait, and the reason names the file.</summary>
    [Fact]
    public void Broken_and_hostile_files_are_refused_without_a_crash()
    {
        byte[] model = Hull(), png = PackMaker.Png((1, 2, 3)), wave = PackMaker.Wave(.1, 440);
        byte[] Changed(byte[] data, int at, uint value) { var copy = (byte[])data.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(at), value); return copy; }
        byte[] Huge(int side)
        {
            var copy = (byte[])png.Clone();
            BinaryPrimitives.WriteInt32BigEndian(copy.AsSpan(16), side); BinaryPrimitives.WriteInt32BigEndian(copy.AsSpan(20), side);
            return copy;
        }
        var nan = PackMaker.Ball("hullbmp", 10); nan.Positions[4] = float.NaN;
        var far = PackMaker.Ball("hullbmp", 10); far.Indices[5] = 60_000;
        var cases = new (string Name, byte[] Data, string Why)[]
        {
            ("station.png", Huge(100_000), "larger than 4096 x 4096"),
            ("station.png", Huge(4000), "is damaged"),
            ("station.png", png[..(png.Length / 2)], "is damaged"),
            ("station.png", model, "% of the original's size"),
            ("hull.mdl", model[..(model.Length / 2)], "is damaged"),
            ("hull.mdl", Changed(model, 8, 0x7fffffff), "is damaged"),
            ("hull.mdl", Changed(model, 12, 0xffffffff), "is damaged"),
            ("hull.mdl", PackMaker.Model("hull", [nan]), "is damaged"),
            ("hull.mdl", PackMaker.Model("hull", [far]), "is damaged"),
            ("hull.mdl", Hull("nowherebmp"), "names the texture 'nowherebmp'"),
            ("hull.mdl", PackMaker.Texture("hull", (1, 2, 3)), "the game has a model of that name"),
            ("hull.mdl", Text("System.Run(\"x\")"), "is not a model or a texture"),
            ("hullbmp.mdl", Hull(), "is a model, but the game has a picture"),
            ("hullbmp.mdl", Text("ImportImageFromFile(\"../../secret.png\", true)"), "outside the pack"),
            ("hullbmp.mdl", Text("ImportImageFromFile(\"gone.png\", true)"), "not in the pack"),
            ("hullbmp.mdl", PackMaker.Texture("hullbmp", (1, 2, 3))[..200], "is damaged"),
            ("pulselaser.wav", wave[..60], "is damaged"),
            ("pulselaser.wav", Changed(wave, 24, 400_000), "is damaged"),
            ("pulselaser.wav", Changed(wave, 40, 0xfffffff0), "is damaged"),
            ("pulselaser.wav", PackMaker.Wave(61, 440, rate: 8000), "is damaged"),
            ("pulselaser.ogg", [.. "OggS"u8, .. new byte[500]], "is damaged"),
        };
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < cases.Length; i++)
        {
            Pack("case" + i, (cases[i].Name, cases[i].Data));
            string? problem = Check("case" + i).Problem;
            Assert.True(problem is not null && cases[i].Why.Split('|').Any(problem.Contains), $"case {i} {cases[i].Name}: {problem ?? "accepted"}; wanted {cases[i].Why}");
            Assert.Contains(cases[i].Name, problem);
        }
        Assert.True(clock.Elapsed.TotalSeconds < 20, "hostile files took " + clock.Elapsed);
    }

    /// <summary>Random damage to a good model: refused or accepted, never an exception, a hang or a memory grab.</summary>
    [Fact]
    public void Randomly_damaged_models_and_pictures_never_escape_the_check()
    {
        var random = new Random(47);
        byte[][] good = [Hull(), PackMaker.Texture("hullbmp", (1, 2, 3), 16), PackMaker.Png((1, 2, 3)), PackMaker.Wave(.02, 440),
            File.ReadAllBytes(Path.Combine(Repo(), "src/Allegiance.ClientCore.MonoGame/Content/Sounds/mouseover.ogg"))];
        string[] names = ["hull.mdl", "hullbmp.mdl", "station.png", "pulselaser.wav", "pulselaser.ogg"];
        string dir = PackMaker.Folder(Packs, "fuzz");
        var game = Game();
        int refused = 0;
        long before = GC.GetTotalAllocatedBytes();
        for (int i = 0; i < 500; i++)
        {
            int kind = i % 5;
            var data = (byte[])good[kind].Clone();
            for (int hits = random.Next(1, 6); hits > 0; hits--)
                data[random.Next(2) == 0 ? random.Next(Math.Min(200, data.Length)) : random.Next(data.Length)] = (byte)random.Next(256);
            foreach (string old in Directory.GetFiles(dir, "*.*").Where(f => !f.EndsWith("pack.json"))) File.Delete(old);
            File.WriteAllBytes(Path.Combine(dir, names[kind]), data);
            if (LookPackCheck.Run(LookPack.Read(new(dir)), game).Problem is not null) refused++;
        }
        Assert.InRange(refused, 100, 500);
        Assert.True((GC.GetTotalAllocatedBytes() - before) / 500 < 64 << 20, "a damaged file made the reader allocate for sizes it only claims");
    }

    [Fact]
    public void A_file_that_changes_after_its_check_is_not_read()
    {
        string dir = Pack("late", ("station.png", PackMaker.Png((0, 0, 255))));
        var packs = List("late");
        Assert.True(packs.Finish());
        File.WriteAllBytes(Path.Combine(dir, "station.png"), PackMaker.Png((0, 0, 255), (0, 255, 0)));
        Assert.Throws<IOException>(() => packs.Active!.ReadTexture("stationbmp"));
        // Off and on reads it afresh.
        packs.Toggle(0); packs.Update(); packs.Toggle(0);
        Assert.True(packs.Finish());
        Assert.NotNull(packs.Active!.ReadTexture("stationbmp"));
    }

    // ── two packs ───────────────────────────────────────────────────────

    [Fact]
    public void The_pack_turned_on_last_wins_and_the_list_says_so()
    {
        Pack("a", PackMaker.NamedManifest("Blue"), ("station.png", PackMaker.Png((0, 0, 255))), ("hullbmp.mdl", PackMaker.Texture("hullbmp", (0, 0, 255))),
            ("pulselaser.wav", PackMaker.Wave(.1, 440)));
        Pack("b", PackMaker.NamedManifest("Green"), ("stationbmp.mdl", PackMaker.Texture("stationbmp", (0, 255, 0))), ("pulselaser.wav", PackMaker.Wave(.2, 880)));
        var packs = List("a", "b");
        Assert.True(packs.Finish());
        Assert.Equal(255, packs.Active!.ReadTexture("stationbmp")!.Rgba[1]);
        Assert.Equal(255, packs.Active.ReadTexture("hullbmp")!.Rgba[2]);
        Assert.Equal(2 * 2 * 2205, packs.Active.Sounds["pulselaser"].Data.Length);
        Assert.StartsWith("'Green' was turned on later and wins for 2 file(s).", packs.Row(0).Note);
        Assert.DoesNotContain("wins", packs.Row(1).Note);

        // Off and on again puts Blue on top.
        packs.Toggle(0); packs.Toggle(0);
        Assert.True(packs.Finish());
        Assert.Equal(["b", "a"], packs.On);
        Assert.Equal(255, packs.Active!.ReadTexture("stationbmp")!.Rgba[2]);
        Assert.Contains("'Blue' was turned on later", packs.Row(1).Note);

        // Without Blue, Green is what remains.
        packs.Toggle(0);
        Assert.True(packs.Update());
        Assert.Equal(255, packs.Active!.ReadTexture("stationbmp")!.Rgba[1]);
        Assert.False(packs.Active.HasTexture("hullbmp"));
    }

    [Fact]
    public void A_refused_pack_does_not_stop_the_others_and_is_named_in_the_log()
    {
        Pack("bad", ("station.png", [1, 2, 3]));
        Pack("good", ("station.png", PackMaker.Png((0, 0, 255))));
        var packs = List("good", "bad", "away");
        Assert.True(packs.Finish());
        Assert.True(packs.Active!.HasTexture("stationbmp"));
        Assert.Contains(_log, l => l.Contains("'bad' refused. 'station.png' is damaged"));
        Assert.Contains(_log, l => l.Contains("'away' is turned on but is not in the folder"));
        Assert.DoesNotContain(_log, l => l.Contains(_dir));
        Assert.Equal(["good", "bad", "away"], packs.On);
    }

    // ── the panel, in both HUD styles ───────────────────────────────────

    [Theory]
    [InlineData(HudSkinIds.Classic)]
    [InlineData(HudSkinIds.Modern)]
    public void The_rows_switch_packs_and_save_the_order(string hud)
    {
        Pack("a", PackMaker.NamedManifest("Blue"), ("station.png", PackMaker.Png((0, 0, 255))));
        Pack("b", PackMaker.NamedManifest("Green"), ("station.png", PackMaker.Png((0, 255, 0))));
        var game = NewGame(hud, List());
        Assert.Equal(26, Rows(game));                       // 24, then one for each pack
        void Press(int row, Keys key)
        {
            Set(game, "_graphicsSettingsVisible", true); Set(game, "_graphicsRow", row); Set(game, "_graphicsPrevious", new KeyboardState());
            Call(game, "UpdateGraphicsSettings", new KeyboardState(key));
        }
        Call(game, "EnsureOptionsPrefs", Profile);          // a snapshot from before the switch
        Press(25, Keys.Right); Press(24, Keys.Right);
        Assert.Equal(["b", "a"], IntroPreferences.Load(Profile).LookPacks!);
        Assert.False(File.Exists(Path.Combine(_dir, "graphics.json")));
        Call(game, "SaveMousePreferences");                 // another option does not undo it
        Assert.Equal(["b", "a"], IntroPreferences.Load(Profile).LookPacks!);
        Press(23, Keys.Right);                              // the row above is still the mouse
        Assert.Equal(["b", "a"], IntroPreferences.Load(Profile).LookPacks!);

        var again = List(IntroPreferences.Load(Profile).LookPacks!);   // a restart
        Assert.True(again.Finish());
        Assert.Equal(255, again.Active!.ReadTexture("stationbmp")!.Rgba[2]);

        Press(24, Keys.Left); Press(25, Keys.Left);
        Assert.Null(IntroPreferences.Load(Profile).LookPacks);
        Assert.DoesNotContain("LookPacks", File.ReadAllText(Profile));
    }

    [Theory]
    [InlineData(HudSkinIds.Classic)]
    [InlineData(HudSkinIds.Modern)]
    public void Without_packs_the_panel_is_as_before(string hud) => Assert.Equal(24, Rows(NewGame(hud, null)));

    // ── the original art still reads ────────────────────────────────────

    /// <summary>The limits against hostile files must not refuse any original, and the index must find what the names say.</summary>
    [SkippableFact]
    public void Every_original_model_passes_the_limits()
    {
        Require.Artwork();
        var art = new DirectoryAssetSource(ExternalPaths.Require(ExternalResourceKind.Artwork));
        int models = 0;
        foreach (string path in art.Enumerate(".").Where(p => p.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)))
        {
            byte[] data = Read(art, path);
            if (data.Length < 4 || BitConverter.ToUInt32(data) != MdlTextureDecoder.MdlMagic) continue;
            var (_, imports) = MdlFile.ReadNames(data);
            Assert.Equal(imports, MdlFile.ReadNames(data[..Math.Min(data.Length, 16 * 1024)]).Imports);
            if (!imports.Contains("MeshGeo")) continue;
            models++;
            Assert.True(data.Length < LookPackCheck.MaxModelBytes);
            var file = MdlFile.Parse(data);
            Assert.True(file.Meshes.Sum(m => m.TriangleCount) < LookPackCheck.MaxTriangles, path);
        }
        Assert.True(models > 600, models + " models");
        var game = new LookArtIndex(art, _ => false);
        Assert.True(game.IsModel("fig05") && !game.IsTexture("fig05"));
        Assert.Contains("ss303bmp", game.TexturesOf("ss303.png"));
        Assert.True(game.IsTexture("ss303bmp"));
    }

    // ── pictures ────────────────────────────────────────────────────────

    /// <summary>On a real GL context: original, packs, overlap, off again, detail levels, depth, memory and hostile timing.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Packs_draw_and_leave_without_a_trace_on_real_gl()
    {
        string repo = Repo();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/ma047-pack-proof/bin/Debug/net10.0/ma047-pack-proof.dll"));
        start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("MA047 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("MA047_GL_PASS", output);
    }

    // ── harness ─────────────────────────────────────────────────────────

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }
    private static int Rows(Game1 game) => (int)typeof(Game1).GetProperty("PanelRowCount", Hidden)!.GetValue(game)!;
    private static void Set(object owner, string name, object? value) => owner.GetType().GetField(name, Hidden)!.SetValue(owner, value);
    private static void Call(Game1 game, string name, params object?[] args) => typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, args);

    private Game1 NewGame(string hud, LookPackList? packs)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1)); GC.SuppressFinalize(game);
        Set(game, "_lookPacks", packs);
        Set(game, "_playerPrefsPath", Profile);
        Set(game, "_hudSettings", new HudSettings { Skin = hud });
        Set(game, "_pilotProfile", new PilotInfoLayout.ProfileEditor());
        Set(game, "_flightGc", new FlightGcLatency(false));
        Set(game, "_upscaling", new UpscalingSettings()); Set(game, "_resolutionController", new DynamicResolutionController());
        Set(game, "_mouseFlight", new Flight.MouseFlightController());
        Set(game, "_optionsPrefs", new IntroPreferences());
        return game;
    }
}
