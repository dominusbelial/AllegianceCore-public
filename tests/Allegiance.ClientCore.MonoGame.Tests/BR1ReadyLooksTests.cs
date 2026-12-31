using System.Buffers.Binary;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BR1 — a page draws what the desktop would: the ready files hold the desktop's own numbers.</summary>
public class BR1ReadyLooksTests
{
    [SkippableTheory]
    [InlineData("fig02")]
    [InlineData("ss01")]
    [InlineData("fig12")]
    public void A_ready_ship_has_the_vertices_parts_and_frames_of_its_model(string stem)
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), stem + ".mdl");
        Skip.IfNot(File.Exists(path));
        byte[] model = File.ReadAllBytes(path);
        var file = MdlFile.Parse(model);
        using var ready = new MemoryStream();
        ReadyShip.WriteShip(ready, stem, model, model, _ => true);
        ready.Position = 0;
        var ship = ReadyShip.ReadShip(ready);
        Assert.Equal(file.Frames.Select(f => f.Name), ship.File.Frames.Select(f => f.Name));
        Assert.Equal(file.Frames.SelectMany(f => f.Position.Concat(f.Forward).Concat(f.Up)), ship.File.Frames.SelectMany(f => f.Position.Concat(f.Forward).Concat(f.Up)));
        Assert.Equal(file.LodLevels.Select(l => l.PixelRadius), ship.File.LodLevels.Select(l => l.PixelRadius));
        Assert.Equal(file.Meshes.Select(m => m.TextureStem), ship.File.Meshes.Select(m => m.TextureStem));
        Assert.Equal(EngineSockets.Measure(file.Meshes, file.Frames, EngineSockets.Measure(file)), ship.Sockets);
        Assert.Equal(file.LodLevels.Count + 1, ship.Meshes.Length);
        for (int m = 0; m < ship.Meshes.Length; m++)
        {
            var source = m == 0 ? file.Meshes : file.LodLevels[m - 1].Meshes;
            if (ship.Meshes[m] is not { } mesh) continue;
            NativeShipRenderer.NativeShipGeometry.Merge(source, out var vertices, out var indices);
            var expected = PbrVertex.Build(vertices, indices);   // the directions, as the desktop makes them for a remodel
            ready.Position = 0;
            var (points, order) = ReadyShip.ReadPlain(ready, m);
            Assert.Equal(indices, order);
            Assert.Equal(vertices.Length, points.Length);
            Assert.Equal(source.Select(s => s.TriangleCount), mesh.Parts.Select(p => p.TriangleCount));
            for (int i = 0; i < points.Length; i++)
            {
                Assert.Equal(vertices[i].Position, points[i].Position);
                Assert.Equal(vertices[i].TextureCoordinate.X, points[i].TextureCoordinate.X);
                Assert.Equal(vertices[i].TextureCoordinate.Y, points[i].TextureCoordinate.Y, 1e-4f);
                Assert.True((expected[i].Normal - points[i].Normal).Length() < 1e-3f);
            }
        }
    }

    [SkippableTheory]
    [InlineData("fig02")]
    [InlineData("ss01")]
    public void A_ready_surface_is_small_and_lies_on_the_model(string stem)
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), stem + ".mdl");
        Skip.IfNot(File.Exists(path));
        byte[] model = File.ReadAllBytes(path);
        using var to = new MemoryStream();
        Assert.True(ReadyShip.WriteSurface(to, model));
        to.Position = 0;
        var surface = RayMesh.Read(to);
        Assert.InRange(surface.Triangles, 1, 4 * ReadyShip.SurfaceTriangles);
        var file = MdlFile.Parse(model);
        if (file.Meshes.Sum(m => m.TriangleCount) <= ReadyShip.SurfaceTriangles) Assert.Equal(RayMesh.From(file.Meshes).Triangles, surface.Triangles);
        // The same answer as from a surface made here, along a few lines into the model.
        var made = RayMesh.From(file.LodLevels.Select(l => l.Meshes).Prepend(file.Meshes).First(m => m.Sum(p => p.TriangleCount) is > 0 and <= ReadyShip.SurfaceTriangles));
        int hits = 0;
        for (int i = 0; i < 40; i++)
        {
            var from = new Microsoft.Xna.Framework.Vector3(MathF.Sin(i), MathF.Cos(1.7f * i), MathF.Sin(0.6f * i)) * 1000f;
            bool hit = made.Enter(from, -from, 1f, out float far, out var normal);
            Assert.Equal((hit, far, normal), (surface.Enter(from, -from, 1f, out float alsoFar, out var alsoNormal), alsoFar, alsoNormal));
            if (hit) hits++;
        }
        Assert.True(hits > 0);
    }

    [SkippableFact]
    public void The_skin_of_a_rock_comes_back_from_its_file()
    {
        Require.Artwork();
        var made = RockSkins.Prepare(Assets.AssetSources.Artwork, "bgrnd03bmp");
        using var file = new MemoryStream();
        RockSkins.WriteReady(file, Assets.AssetSources.Artwork, "bgrnd03bmp");
        file.Position = 0;
        var read = RockSkins.ReadReady(file);
        Assert.Equal(file.Length, file.Position);
        Assert.Equal((made.Width, made.Height, made.Mean), (read.Width, read.Height, read.Mean));
        Assert.Equal(made.Levels, read.Levels);
    }

    [Fact]
    public void The_noise_of_the_fire_comes_back_from_its_file()
    {
        using var file = new MemoryStream();
        ExplosionNoise.Write(file);
        file.Position = 0;
        var read = ExplosionNoise.Read(file);
        Assert.Equal(file.Length, file.Position);
        Assert.Equal((byte)MathF.Round(255f * ExplosionNoise.At(5, 9, 33)), read[(33 * ExplosionNoise.Size + 9) * ExplosionNoise.Size + 5].R);
    }

    [Fact]
    public void Block_paint_stays_close_to_the_picture()
    {
        const int Size = 64;
        var picture = new Rgba32[Size * Size];
        for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) picture[y * Size + x] = new((byte)(x * 4), (byte)(y * 2 + 60), (byte)(200 - x * 2), 0);
        byte[] blocks = BlockPaint.Pack(picture, Size, Size);
        Assert.Equal(Size * Size / 2, blocks.Length);
        double sum = 0;
        for (int i = 0; i < picture.Length; i++)
        {
            var got = Texel(blocks, Size, i % Size, i / Size);
            sum += Math.Pow(got.X - picture[i].R, 2) + Math.Pow(got.Y - picture[i].G, 2) + Math.Pow(got.Z - picture[i].B, 2);
        }
        Assert.True(Math.Sqrt(sum / picture.Length / 3) < 4, $"off by {Math.Sqrt(sum / picture.Length / 3):F1}");
        // One colour, and levels smaller than a block.
        byte[] plain = BlockPaint.Pack([new(255, 0, 255, 255), new(255, 0, 255, 255)], 2, 1);
        Assert.Equal(new System.Numerics.Vector3(255, 0, 255), Texel(plain, 4, 1, 0));
    }

    private static System.Numerics.Vector3 Texel(byte[] blocks, int width, int x, int y)
    {
        var block = blocks.AsSpan((y / 4 * (width / 4) + x / 4) * 8, 8);
        ushort first = BinaryPrimitives.ReadUInt16LittleEndian(block), second = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        Assert.True(first >= second);   // else the fourth colour would be black
        int pick = (int)(BinaryPrimitives.ReadUInt32LittleEndian(block[4..]) >> 2 * (y % 4 * 4 + x % 4) & 3);
        Assert.True(first > second || pick == 0);
        return System.Numerics.Vector3.Lerp(BlockPaint.Colour(first), BlockPaint.Colour(second), pick switch { 0 => 0f, 1 => 1f, 2 => 1f / 3f, _ => 2f / 3f });
    }

    [Fact]
    public void A_ready_pack_answers_without_opening_a_file()
    {
        string root = Directory.CreateTempSubdirectory("br1ready").FullName;
        try
        {
            string maps = Path.Combine(root, "textures", "hullbmp");
            Directory.CreateDirectory(maps);
            foreach (string name in HdPack.MapNames) File.WriteAllBytes(Path.Combine(maps, name + ".dds"), []);
            File.WriteAllText(Path.Combine(root, "manifest.json"), """
                {"schema":3,"ready":true,"textures":{"hullbmp":{"native":{"TextureSha256":""},"damageAlpha":true,"maps":
                {"basecolor":[1024,1024,7],"normal":[1024,1024,5],"metallic":[512,512,4],"roughness":[512,512,4],"emission":[1024,512,7]}}}}
                """);
            var pack = new HdPack(root, _ => { });
            var material = pack.Resolve("any", "hullbmp", _ => throw new InvalidOperationException("opened"));
            Assert.True(material is { Compressed: true, DamageAlpha: true });
            Assert.Equal((1024, 512, 7), material!.Sizes!["emission"]);
            Assert.Equal(5, pack.FormatOf("normal"));
            Assert.Equal(11, HdDds.Of(1024, 512, 7).Levels);
        }
        finally { Directory.Delete(root, true); }
    }
}
