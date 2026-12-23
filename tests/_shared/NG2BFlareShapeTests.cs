using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// NG2B — side and size of the shield flare, from the real lens30 cap and real hulls. This file is
/// compiled into the Desktop and the Browser test project; each supplies <see cref="ClientShape"/>
/// from its own Game1. Both must give the same literal sizes, so the two clients agree.
/// </summary>
public sealed partial class NG2BFlareShapeTests
{
    private static readonly SimVec Center = new(1000f, 500f, -200f);
    private static readonly Lazy<StaticCore> Core = new(() => StaticCore.Load(IgcReader.ParseFile(Art("PCore001.igc"))));

    /// <summary>The shield ellipse and mesh radius this client gives a flare on <paramref name="hull"/>.</summary>
    private static partial (SimVec Ellipse, float MeshRadius) ClientShape(DataHullTypeIGC hull, NativeShipRenderer renderer, float radius);

    private static string Art(string file) => Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), file);
    private static MdlMesh Cap() => DirectXMeshFile.Parse(File.ReadAllText(Art("lens30.x")));
    private static DataHullTypeIGC Hull(string name) => Core.Value.HullTypes.Values.First(h => h.Name.Trim() == name);
    private static MdlFile Model(DataHullTypeIGC hull) => MdlFile.Parse(Art(hull.ModelName.Trim() + ".mdl"));

    /// <summary>A ship renderer that already holds the hull's model, so that no graphics device is needed.</summary>
    private static NativeShipRenderer RendererWith(DataHullTypeIGC hull)
    {
        var model = Model(hull);
        string stem = hull.ModelName.Trim();
        var geometry = (NativeShipRenderer.NativeShipGeometry)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer.NativeShipGeometry));
        typeof(NativeShipRenderer.NativeShipGeometry).GetProperty("MaxVertexRadius")!.SetValue(geometry, NativeShipResolver.MaxVertexRadius(model.Meshes, model.LodLevels));
        var renderer = (NativeShipRenderer)RuntimeHelpers.GetUninitializedObject(typeof(NativeShipRenderer));
        SetField(renderer, "_models", new Dictionary<LookKey, NativeShipRenderer.NativeShipGeometry> { [new(ShipLook.Classic, stem)] = geometry });
        SetField(renderer, "_parsed", new Dictionary<LookKey, MdlFile> { [new(ShipLook.Classic, stem)] = model });
        return renderer;
    }

    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    /// <summary>The flare's world vertices, relative to the ship, for a hit on the ship's
    /// <paramref name="localSide"/>.</summary>
    private static SimVec[] Flare(DataHullTypeIGC hull, SimVec localSide, Orientation ship)
    {
        float radius = 0.5f * hull.Length;
        var (ellipse, meshRadius) = ClientShape(hull, RendererWith(hull), radius);
        var pool = new ShieldFlareParticles();
        pool.Emit(7, Center, ship, Center + ship.Times(localSide) * radius, ellipse, radius, meshRadius);
        var f = pool.Enumerate().Single();
        var cap = Cap();
        var world = new float[cap.Positions.Length];
        ShieldFlareCapMath.TransformCapMesh(cap.Positions, world, f.ShipOrientation, f.Center, f.HitWorldPos, f.Ellipse, f.Radius, f.MeshRadius);
        return Enumerable.Range(0, cap.VertexCount)
            .Select(v => new SimVec(world[3 * v], world[3 * v + 1], world[3 * v + 2]) - Center).ToArray();
    }

    private static float Width(SimVec[] flare) => flare.Max(a => flare.Max(b => (a - b).Length()));

    /// <summary>The importer gives native's own compiled cap: same positions and same winding.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Loaded_cap_matches_the_shipped_lens_mdl()
    {
        Require.Artwork();
        // lens.mdl holds lens30 first: 37 vertices of 8 floats (position, texture, normal), then 324 indices.
        var mdl = (ReadOnlySpan<byte>)File.ReadAllBytes(Art("lens.mdl"));
        int at = mdl.IndexOf((ReadOnlySpan<byte>)[37, 0, 0, 0, 0x44, 1, 0, 0]) + 8;
        var cap = Cap();
        Assert.Equal((37, 324), (cap.VertexCount, cap.Indices.Length));
        for (int v = 0; v < 37; v++)
            for (int axis = 0; axis < 3; axis++)
            {
                Assert.Equal(BinaryPrimitives.ReadSingleLittleEndian(mdl[(at + 32 * v + 4 * axis)..]), cap.Positions[3 * v + axis], 2e-5f);
                Assert.Equal(BinaryPrimitives.ReadSingleLittleEndian(mdl[(at + 32 * v + 20 + 4 * axis)..]), cap.Normals[3 * v + axis], 2e-5f);
            }
        for (int i = 0; i < 324; i++)
            Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(mdl[(at + 37 * 32 + 2 * i)..]), cap.Indices[i]);
    }

    /// <summary>After the mirror every triangle must still be there facing both ways, whatever the culling.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_cap_triangle_faces_both_ways()
    {
        Require.Artwork();
        var index = Cap().Indices;
        static (int, int, int) Key(int a, int b, int c) =>      // the same winding from any starting corner
            a < b && a < c ? (a, b, c) : b < c ? (b, c, a) : (c, a, b);
        var faces = index.Chunk(3).Select(t => Key(t[0], t[1], t[2])).ToHashSet();
        Assert.Equal(108, faces.Count);
        Assert.All(faces, f => Assert.Contains(Key(f.Item1, f.Item3, f.Item2), faces));
    }

    /// <summary>The whole flare is on the side that was hit, and its middle is where the shield
    /// ellipsoid meets the hit direction.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("Adv Fighter", 1f, 0f, 0f)]
    [InlineData("Adv Fighter", -1f, 0f, 0f)]
    [InlineData("Adv Fighter", 0f, 0f, 1f)]
    [InlineData("Adv Fighter", 0f, 0f, -1f)]
    [InlineData("Destroyer", 1f, 0f, 0f)]
    [InlineData("Destroyer", -1f, 0f, 0f)]
    [InlineData("Destroyer", 0f, 0f, 1f)]
    public void A_hit_lights_the_near_side(string name, float x, float y, float z)
    {
        Require.Artwork();
        var hull = Hull(name);
        var side = new SimVec(x, y, z);
        var turned = new Orientation();
        turned.Yaw(0.7f);
        turned.Pitch(0.4f);
        foreach (var ship in new[] { new Orientation(), turned })
        {
            var flare = Flare(hull, side, ship);
            var outward = ship.Times(side);
            Assert.All(flare, v => Assert.True(v * outward > 0f, "part of the flare is on the far side"));

            // Native, transcribed: the model's half-extents times radius / mesh radius (thinggeo.cpp:1187).
            var model = Model(hull);
            var extents = NativeShipResolver.MergedExtents(model.Meshes);
            float scale = 0.5f * hull.Length / NativeShipResolver.MaxVertexRadius(model.Meshes, model.LodLevels);
            float reach = scale * (MathF.Abs(x) * extents.X + MathF.Abs(y) * extents.Y + MathF.Abs(z) * extents.Z);
            Assert.True((flare[0] - outward * reach).Length() < 1e-3f * hull.Length);   // vertex 0 is the cap's middle
        }
    }

    /// <summary>Same model, longer ship: the flare grows with it (thinggeo.cpp:1187, :1485).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("Adv Fighter")]
    [InlineData("Destroyer")]
    public void Flare_width_scales_with_the_ship_radius(string name)
    {
        Require.Artwork();
        var hull = Hull(name);
        float width = Width(Flare(hull, new SimVec(1, 0, 0), new Orientation()));
        float tripled = Width(Flare(hull with { Length = 3f * hull.Length }, new SimVec(1, 0, 0), new Orientation()));
        Assert.Equal(3f, tripled / width, 3);
    }

    /// <summary>The same literal sizes on both clients, for a small and a capital hull.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("Adv Fighter", 3.723f, 3.429f, 7.770f, 7.675f)]
    [InlineData("Destroyer", 20.227f, 40.745f, 79.249f, 78.365f)]
    public void Both_clients_give_the_same_flare(string name, float x, float y, float z, float width)
    {
        Require.Artwork();
        var hull = Hull(name);
        var (ellipse, meshRadius) = ClientShape(hull, RendererWith(hull), 0.5f * hull.Length);
        Assert.Equal(0.5f * hull.Length, meshRadius);
        Assert.Equal(x, ellipse.X, 2e-3f);
        Assert.Equal(y, ellipse.Y, 2e-3f);
        Assert.Equal(z, ellipse.Z, 2e-3f);
        Assert.Equal(width, Width(Flare(hull, new SimVec(1, 0, 0), new Orientation())), 5e-3f);
    }

    [Fact]
    public void A_ship_without_a_usable_model_gets_a_sphere_of_its_own_radius()
    {
        var sphere = (new SimVec(12f, 12f, 12f), 12f);
        Assert.Equal(sphere, ShieldFlareCapMath.WorldShape(SimVec.Zero, 0f, 12f));
        Assert.Equal(sphere, ShieldFlareCapMath.WorldShape(new SimVec(3f, 0f, 3f), 4f, 12f));
    }
}
