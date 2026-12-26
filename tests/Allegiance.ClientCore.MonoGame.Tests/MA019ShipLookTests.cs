using Allegiance.TestInfra;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-019 — a second look for ships: the art source, the cache key, and (on a GPU) the renderer.</summary>
public sealed class MA019ShipLookTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ma019-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Folder(string name, params string[] files)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;
        foreach (string file in files) File.WriteAllText(Path.Combine(folder, file), name + ":" + file);
        return folder;
    }

    private LookAssetSource Look(string[] look, params string[] classic)
        => new(new DirectoryAssetSource(Folder("look", look)), new DirectoryAssetSource(Folder("classic", classic)), _log.Add);

    private static string Read(IAssetSource source, string path) => Encoding.UTF8.GetString(AssetSources.ReadAllBytes(source, path));

    [Fact]
    public void A_look_replaces_models_and_textures_and_the_rest_falls_through()
    {
        var look = Look(["fig05.mdl", "fig05bmp.mdl", "paint.png"], "fig05.mdl", "fig05bmp.mdl", "paint.png", "bom04.mdl");
        foreach (string file in new[] { "fig05.mdl", "fig05bmp.mdl", "paint.png" })
        {
            Assert.True(look.Provides(file));
            Assert.Equal("look:" + file, Read(look, file));
        }
        Assert.False(look.Provides("bom04.mdl"));
        Assert.Equal("classic:bom04.mdl", Read(look, "bom04.mdl"));
        Assert.False(look.Exists("none.mdl"));
        Assert.Throws<FileNotFoundException>(() => look.OpenRead("none.mdl"));
        Assert.Empty(_log);
    }

    [Theory]
    [InlineData("fig05.cvh")]
    [InlineData("PCore001.igc")]
    [InlineData("fig05.CVH")]
    [InlineData("PCore001.Igc")]
    [InlineData("hull.ogg")]      // an allow-list: anything that is not a model or texture is refused
    [InlineData("noextension")]
    public void Collision_core_and_unknown_files_always_come_from_the_classic_source(string file)
    {
        var look = Look([file], file);
        Assert.False(LookAssetSource.MayReplace(file));
        Assert.False(look.Provides(file));
        Assert.Equal("classic:" + file, Read(look, file));
        Assert.Single(look.Enumerate("."));
    }

    [Theory]
    [InlineData("new.cvh")]
    [InlineData("new.igc")]
    public void A_look_cannot_add_collision_or_core_files(string file)
    {
        var look = Look([file, "fig05.mdl"], "fig05.mdl");
        Assert.False(look.Exists(file));
        Assert.Null(look.ResolveName(file));
        Assert.Throws<FileNotFoundException>(() => look.OpenRead(file));
        Assert.DoesNotContain(look.Enumerate("."), f => f.EndsWith(file, StringComparison.Ordinal));
        Assert.Contains("1 collision or core file(s)", Assert.Single(_log));
    }

    [Fact]
    public void The_cache_key_is_the_look_and_the_name_in_any_case()
    {
        var cache = new Dictionary<LookKey, int> { [new(ShipLook.Classic, "fig05")] = 1, [new(ShipLook.Remodelled, "fig05")] = 2 };
        Assert.Equal(2, cache.Count);
        Assert.Equal(1, cache[new(ShipLook.Classic, "FIG05")]);
        Assert.Equal(2, cache[new(ShipLook.Remodelled, "Fig05")]);
        Assert.False(cache.ContainsKey(new(ShipLook.Remodelled, "fig06")));
    }

    [Fact]
    public void Each_look_uses_its_own_hd_maps()
    {
        HdPack Pack(string stem)
        {
            string folder = Folder("hd-" + stem);
            File.WriteAllText(Path.Combine(folder, "manifest.json"), "{\"schema\":3,\"textures\":{\"" + stem + "\":{\"native\":{\"TextureSha256\":\"00\"}}}}");
            return new HdPack(folder, _log.Add);
        }
        var source = new HdPackSource(Pack("fig05bmp"), _ => Stream.Null, stem => stem == "bom04bmp");
        Assert.True(source.Owns("fig05", "FIG05bmp"));   // listed in the look's own pack
        Assert.True(source.Owns("bom04", "bom04bmp"));   // the look's texture, without HD maps: never the classic maps
        Assert.False(source.Owns("bom05", "bom05bmp"));  // the classic texture, so the classic maps fit
    }

    [Fact]
    public void The_remodel_pack_is_its_own_optional_setting()
    {
        Assert.Equal("ALLEGIANCE_REMODEL_PACK_PATH", ExternalPaths.EnvVar(ExternalResourceKind.RemodelPack));
        Assert.Contains("remodel pack", ExternalPaths.DescribeMissing(ExternalResourceKind.RemodelPack));
        string root = Folder("root"), pack = Folder("pack");
        string Resolve(string? value) => ExternalPaths.Resolve(ExternalResourceKind.RemodelPack, root, root,
            name => name == "ALLEGIANCE_REMODEL_PACK_PATH" ? value : name == "ALLEGIANCE_PLAYER_SETTINGS" ? Path.Combine(root, "player.json") : null);
        File.WriteAllText(Path.Combine(root, "local.env"), "");
        Assert.Equal("", Resolve(null));          // nothing is guessed: no second look by default
        File.WriteAllText(Path.Combine(root, "local.env"), "ALLEGIANCE_REMODEL_PACK_PATH=" + pack);
        Assert.Equal(pack, Resolve(null));
        Assert.Equal("elsewhere", Resolve("elsewhere"));
    }

    [Fact]
    public void Without_a_pack_the_inspector_has_no_looks()
    {
        var ships = (NativeShipRenderer)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer));
        GC.SuppressFinalize(ships);
        Assert.False(ships.HasRemodel);
        Assert.Equal(ShipLook.Classic, ships.LookFor("fig05", ShipLook.Remodelled));
    }

    /// <summary>The renderer on a real GL context, with a made-up pack: both looks loaded at once, fallback, unchanged
    /// positions and collision, each look's own colours in every HD mode, an unchanged classic picture, 100 swaps.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Ship_renderer_keeps_the_look_rules_on_real_gl()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/ma019-look-proof/bin/Debug/net10.0/ma019-look-proof.dll"));
        start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("MA019 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("MA019_GL_PASS", output);
    }
}
