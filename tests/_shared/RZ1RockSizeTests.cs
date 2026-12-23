using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// RZ1 — a rock's farthest vertex, levels of detail included, lies at its radius (<c>effect/thinggeo.cpp:1053,1187</c>,
/// <c>engine/geometry.cpp:408-418,1748-1758</c>, <c>Igc/asteroidigc.cpp:39</c>), and the miner <c>utl19</c> is drawn at the size of its
/// hit shape. Compiled into the Desktop and the Browser test project.
/// </summary>
public sealed partial class RZ1RockSizeTests
{
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "AllegianceCore.slnx"))) folder = folder.Parent!;
        return folder.FullName;
    }

    private static string Art(string file) => Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), file);

    private static double Reach(IEnumerable<MdlMesh> meshes) => meshes.Max(m => Enumerable.Range(0, m.VertexCount)
        .Max(i => Math.Sqrt(Math.Pow(m.Positions[3 * i], 2) + Math.Pow(m.Positions[3 * i + 1], 2) + Math.Pow(m.Positions[3 * i + 2], 2))));

    /// <summary>A loaded model without a graphics device. The old radius is there too, so that using it would fail.</summary>
    private static NativeShipRenderer.NativeShipGeometry Geometry(MdlFile model)
    {
        var geometry = (NativeShipRenderer.NativeShipGeometry)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer.NativeShipGeometry));
        void Set(string name, float value) => typeof(NativeShipRenderer.NativeShipGeometry).GetProperty(name)!.SetValue(geometry, value);
        Set("MeshRadius", NativeShipResolver.MergedRadius(model.Meshes));
        Set("MaxVertexRadius", NativeShipResolver.MaxVertexRadius(model.Meshes, model.LodLevels));
        return geometry;
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_rock_is_drawn_at_natives_size_in_both_passes()
    {
        Require.Artwork();
        var stems = Directory.EnumerateFiles(Art(""), "*.cvh").Select(p => Path.GetFileNameWithoutExtension(p)!)
            .Where(n => Regex.IsMatch(n, "^(n?bgrnd[0-9]+|drgrock|tacrock)$")).ToArray();
        Assert.Equal(14, stems.Length);
        foreach (string stem in stems)
        {
            var model = MdlFile.Parse(Art(stem + ".mdl"));
            double native = Reach(model.Meshes.Concat(model.LodLevels.SelectMany(l => l.Meshes)));
            var geometry = Geometry(model);
            var renderer = (NativeAsteroidRenderer)RuntimeHelpers.GetUninitializedObject(typeof(NativeAsteroidRenderer));
            typeof(NativeAsteroidRenderer).GetField("_models", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(renderer, new Dictionary<string, NativeShipRenderer.NativeShipGeometry> { [stem] = geometry });
            Assert.Equal(1, geometry.ScaleForRadius(200) * native / 200, 4);                                                       // colour
            Assert.Equal(1, NativeAsteroidResolver.ScaleForRadius(200, renderer.MeshRadius(stem)) * native / 200, 4);     // depth
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_miner_is_as_large_as_its_hit_shape_at_every_distance()
    {
        Require.Artwork();
        var model = MdlFile.Parse(Art("utl19.mdl"));
        float radius = NativeShipResolver.MaxVertexRadius(model.Meshes, NativeShipResolver.LevelsForRadius("utl19", model));
        Assert.Equal(1, CvhReader.Parse(File.ReadAllText(Art("utl19.cvh"))).Radius / radius, 3);
        Assert.Contains(model.LodLevels, l => Reach(l.Meshes) / radius > 1.7);          // the fault in the file
        foreach (var level in model.LodLevels)
            Assert.InRange(Reach(NativeShipResolver.FittedLevel("utl19", model, level)) / radius, .9, 1.001);
    }

    /// <summary>The exception is for one model: <c>bom20</c> has a level 1.11 times too large and stays as native.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Another_model_with_a_large_level_stays_native()
    {
        Require.Artwork();
        var model = MdlFile.Parse(Art("bom20.mdl"));
        Assert.Same(model.LodLevels, NativeShipResolver.LevelsForRadius("bom20", model));
        Assert.All(model.LodLevels, l => Assert.Same(l.Meshes, NativeShipResolver.FittedLevel("bom20", model, l)));
        Assert.Contains(model.LodLevels, l => Reach(l.Meshes) / Reach(model.Meshes) > 1.1);
    }

    /// <summary>The camera on a target backs off by the target's own radius (<c>WinTrek/WinTrek.cpp:7105,7513</c>). It used to take 25
    /// for a rock, which put it inside the larger ones.</summary>
    [Fact]
    public async Task A_camera_on_a_rock_knows_its_radius()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        await using var session = new Allegiance.ClientCore.Session.ConnectionSession();
        session.World.Apply(new Allegiance.Core.Wire.ExportAsteroid { Asteroid = new DataAsteroidIGC(10f, [0f, 0f, 0f], [0f, 1f, 0f], [0f, 0f, 1f],
            [0f, 1f, 0f, 0f], 0, 0, 0, 5, 100f, 640, "bgrnd05", "", "meteoricon", 1, "R5", 255) });
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        typeof(Game1).GetField(SessionField, hidden)!.SetValue(game, session);
        typeof(Game1).GetField("_autoTarget", hidden)!.SetValue(game, new Game1.AutopilotTarget(Game1.TargetKind.Asteroid, 5, "R5", -1, true, -1));
        Assert.Equal(640f, (float)typeof(Game1).GetMethod("TargetRadiusHint", hidden)!.Invoke(game, null)!);
    }

    /// <summary>The colour pass of each client asks the shared function.</summary>
    [Fact]
    public void The_client_draws_rocks_with_the_shared_scale()
    {
        string source = File.ReadAllText(Path.Combine(Root(), "src", ClientSource));
        Assert.Contains(RockScaleCall, source);
    }
}
