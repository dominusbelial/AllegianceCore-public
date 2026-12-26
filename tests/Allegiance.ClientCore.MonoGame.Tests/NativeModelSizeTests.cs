using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>Native scales the model of a missile, a 3D round and a pickup to the radius of its type (<c>effect/thinggeo.cpp:1185-1187</c>).
/// The port drew them at their files' size until 2026-12-26: the Quickfire missile 11 times too large, a dropped gun 10 times too small.</summary>
public class NativeModelSizeTests
{
    [Theory]
    [InlineData(2f, 5.73f, 0.349f)]     // Dumbfire
    [InlineData(125f, 250f, 0.5f)]      // a cruiser's laser
    [InlineData(3000f, 1f, 1f)]         // the drone's round
    [InlineData(0f, 5f, 1f)]
    [InlineData(2f, 0f, 1f)]            // no model: the fallback keeps its size
    public void The_type_says_how_large_its_model_is(float radius, float mesh, float scale) =>
        Assert.Equal(scale, NativeModelSize.Scale(radius, mesh), 3);

    [Trait("Requires", "Artwork")]
    [Fact]
    public void Every_missile_reaches_exactly_the_radius_of_its_type()
    {
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        int seen = 0;
        foreach (var (id, type) in core.MissileTypes)
        {
            string file = Path.Combine(art, MissileModelSource.ResolveModelName(id, core.MissileTypes) + ".mdl");
            if (!File.Exists(file)) continue;
            float mesh = NativeModelSize.MeshRadius(MdlFile.Parse(File.ReadAllBytes(file)));
            Assert.Equal(type.Radius, mesh * NativeModelSize.Scale(type.Radius, mesh), 3);
            seen++;
        }
        Assert.True(seen > 30, $"only {seen} missile types have a model");
        float beam = NativeModelSize.MeshRadius(MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, "dn_ptlascan1.mdl"))));
        Assert.Equal(250f, beam, 0);
    }
}
