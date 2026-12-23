using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// SZ1 — a ship's farthest vertex lies at half its hull's length (<c>effect/thinggeo.cpp:1053,1187</c>,
/// <c>engine/geometry.cpp:408-418</c>, <c>Igc/shipIGC.cpp:1419</c>). This file is compiled into the Desktop and the Browser test
/// project; each supplies <see cref="ClientScale"/>, the scale its own Game1 gives hull, glow and trail.
/// </summary>
public sealed partial class SZ1ShipSizeTests
{
    private static readonly Lazy<StaticCore> Core = new(() => StaticCore.Load(IgcReader.ParseFile(Art("PCore001.igc"))));

    private static partial float ClientScale(DataHullTypeIGC hull, NativeShipRenderer renderer);

    private static string Art(string file) => Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), file);
    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    /// <summary>A ship renderer that already holds the model, so that no graphics device is needed. The old radius is
    /// there too: a client that still used it would fail.</summary>
    private static NativeShipRenderer RendererWith(string stem, MdlFile model)
    {
        var geometry = (NativeShipRenderer.NativeShipGeometry)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer.NativeShipGeometry));
        void Set(string name, float value) => typeof(NativeShipRenderer.NativeShipGeometry).GetProperty(name)!.SetValue(geometry, value);
        Set("MeshRadius", NativeShipResolver.MergedRadius(model.Meshes));
        Set("MaxVertexRadius", NativeShipResolver.MaxVertexRadius(model.Meshes, NativeShipResolver.LevelsForRadius(stem, model)));
        var renderer = (NativeShipRenderer)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer));
        SetField(renderer, "_models", new Dictionary<LookKey, NativeShipRenderer.NativeShipGeometry> { [new(ShipLook.Classic, stem)] = geometry });
        SetField(renderer, "_parsed", new Dictionary<LookKey, MdlFile> { [new(ShipLook.Classic, stem)] = model });
        SetField(renderer, "_assets", new DirectoryAssetSource(Art("")));
        return renderer;
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]      // in parts: reading all 179 models at once is slow on a busy machine
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Every_hull_is_drawn_at_natives_size(int part)
    {
        Require.Artwork();
        var wrong = new List<string>();
        int hulls = 0;
        foreach (var group in Core.Value.HullTypes.Values.GroupBy(h => h.ModelName.Trim()).OrderBy(g => g.Key, StringComparer.Ordinal).Where((_, i) => i % 6 == part))
        {
            var model = MdlFile.Parse(Art(group.Key + ".mdl"));
            var renderer = RendererWith(group.Key, model);
            double reach = 0;
            // RZ1 — the one exception: the miner utl19 is drawn at the size of its hit shape, because its coarsest level is 1.75
            // times too large. Native counts that level.
            foreach (var mesh in group.Key == "utl19" ? model.Meshes : model.Meshes.Concat(model.LodLevels.SelectMany(l => l.Meshes)))
                for (int i = 0; i < mesh.Positions.Length; i += 3)
                    reach = Math.Max(reach, new SimVec(mesh.Positions[i], mesh.Positions[i + 1], mesh.Positions[i + 2]).Length());
            foreach (var hull in group)
            {
                hulls++;
                double ratio = ClientScale(hull, renderer) * reach / (.5 * hull.Length);
                if (Math.Abs(ratio - 1) > 1e-4) wrong.Add($"{hull.HullId} {hull.Name} {group.Key}: {ratio:0.000}");
            }
        }
        Assert.True(hulls > 40, $"only {hulls} hulls");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>Where the collision file's radius equals the mesh radius, the drawn gun is where the shot starts. The Heavy
    /// Scout's was 21 % of the ship's radius away.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("fig05")]
    [InlineData("bom04")]
    [InlineData("cap01")]
    public void Shots_start_at_the_drawn_guns(string stem)
    {
        Require.Artwork();
        var hull = Core.Value.HullTypes.Values.First(h => h.ModelName.Trim() == stem);
        var model = MdlFile.Parse(Art(stem + ".mdl"));
        var fired = HullWeaponPositions.Compute(hull, CvhReader.Parse(File.ReadAllText(Art(stem + ".cvh"))));
        float scale = ClientScale(hull, RendererWith(stem, model));
        int guns = 0;
        for (int i = 0; i < hull.MaxWeapons; i++)
            if (model.Frames.FirstOrDefault(f => f.Name == hull.Hardpoints[i].FrameName) is { } frame)
            {
                guns++;
                var drawn = NativeFrameAnchors.WorldOffset(new(frame.Position[0], frame.Position[1], frame.Position[2]), scale, Orientation.Identity);
                Assert.InRange((drawn - fired[i]).Length() / (.5f * hull.Length), 0f, .002f);
            }
        Assert.True(guns > 0);
    }
}
