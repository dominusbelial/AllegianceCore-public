// MA-019 — the "memory" mode: what one look and both cost, per ship and for a match.
using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

internal sealed class MemoryReport : Game
{
    private const double MiB = 1048576;

    public MemoryReport() => _ = new GraphicsDeviceManager(this)
        { PreferredBackBufferWidth = 640, PreferredBackBufferHeight = 480, GraphicsProfile = GraphicsProfile.HiDef };

    public void Run(string civs, string[] hulls)
    {
        RunOneFrame();
        var classic = AssetSources.Artwork;
        var look = AssetSources.RemodelOver(classic) ?? throw new InvalidOperationException("ALLEGIANCE_REMODEL_PACK_PATH is not set");
        string packHd = Path.Combine(AssetSources.RemodelPackRoot!, "hd");
        var data = StaticCore.Load(IgcReader.Parse(AssetSources.ReadAllBytes(classic, "PCore001.igc")));
        using var hd = new HdMaterialRenderer(GraphicsDevice, NativeMaterialParts.NativeReader(classic)) { Mode = HdDrawMode.Pbr };
        using var ships = new NativeShipRenderer(GraphicsDevice, classic, hd: hd, remodel: look,
            remodelHdPack: File.Exists(Path.Combine(packHd, "manifest.json")) ? new HdPack(packHd) : null);
        // Code that runs for the first time is slow; load something else first.
        ships.Warm("bom01b", null); ships.Warm("bom01b", null, ShipLook.Remodelled);

        foreach (string hull in hulls)
        {
            var (a, aMs) = Load(ships, hull, null, ShipLook.Classic);
            var (b, bMs) = Load(ships, hull, null, ShipLook.Remodelled);
            Console.WriteLine($"MA019_SHIP {hull}: classic {a / MiB:F2} MiB in {aMs:F1} ms; remodelled {b / MiB:F2} MiB in {bMs:F1} ms ({Split(look, hull)})");
        }

        var models = HdPrewarm.ModelsFor(data, civs.Split(',').Select(short.Parse))
            .Where(m => data.HullTypes.Values.Any(h => string.Equals(h.ModelName?.Trim(), m.Stem, StringComparison.OrdinalIgnoreCase))).ToArray();
        foreach (var which in new[] { ShipLook.Classic, ShipLook.Remodelled })
        {
            var start = ships.LoadedFor(which).Bytes;
            long heap = GC.GetTotalMemory(true);
            var each = models.Select(m => Load(ships, m.Stem, m.Texture, which).Ms).ToArray();
            Console.WriteLine($"MA019_MATCH civs {civs}, {which}: {models.Select(m => m.Stem).Distinct().Count()} models, "
                + $"GPU {(ships.LoadedFor(which).Bytes - start) / MiB:F0} MiB, heap {(GC.GetTotalMemory(true) - heap) / MiB:F0} MiB, "
                + $"load total {each.Sum():F0} ms, median {each.Order().ElementAt(each.Length / 2):F1} ms, worst {each.Max():F1} ms");
        }
        int remodels = models.Select(m => m.Stem).Distinct().Count(s => ships.LookFor(s, ShipLook.Remodelled) == ShipLook.Remodelled);
        long texels = models.Select(m => m.Stem).Distinct().Where(s => ships.LookFor(s, ShipLook.Remodelled) == ShipLook.Remodelled)
            .Select(s => ships.TextureFor(ships.TextureStemFor(s, null, ShipLook.Remodelled)!, ShipLook.Remodelled)!).Distinct().Sum(t => (long)t.Width * t.Height);
        Console.WriteLine($"MA019_MATCH {remodels} of them have a remodel; texels {texels / MiB:F0} M; with five HD maps at that size: {texels * 4 * 4 / 3 / MiB:F0} MiB more (BC7+BC7+BC5+BC4+BC4 with mips)");
    }

    private static (long Bytes, double Ms) Load(NativeShipRenderer ships, string stem, string? texture, ShipLook look)
    {
        long before = ships.LoadedFor(look).Bytes;
        long start = Stopwatch.GetTimestamp();
        ships.Warm(stem, texture, look);
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return (ships.LoadedFor(look).Bytes - before, ms);
    }

    /// <summary>How much of a load needs no GPU, so it could run on another thread.</summary>
    private string Split(LookAssetSource look, string stem)
    {
        long start = Stopwatch.GetTimestamp();
        var file = MdlFile.Parse(AssetSources.ReadAllBytes(look, stem + ".mdl"));
        double parse = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        string texture = HdPrewarm.TextureStems(file, new(stem, null), s => look.Exists(s + ".mdl")).First();
        var pixels = NativeStationTexture.Decode(GraphicsDevice, look, texture);
        double decode = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        using (var surface = new Texture2D(GraphicsDevice, pixels.Width, pixels.Height)) surface.SetData(pixels.Rgba);
        double upload = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        using (NativeShipRenderer.NativeShipGeometry.Build(GraphicsDevice, file.Meshes, file.LodLevels)) { }
        double build = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        foreach (var mesh in file.Meshes)
            PbrVertex.Build(Enumerable.Range(0, mesh.VertexCount).Select(v => new VertexPositionNormalTexture(
                new(mesh.Positions[3 * v], mesh.Positions[3 * v + 1], mesh.Positions[3 * v + 2]), new(mesh.Normals[3 * v], mesh.Normals[3 * v + 1], mesh.Normals[3 * v + 2]),
                new(mesh.TexCoords[2 * v], mesh.TexCoords[2 * v + 1]))).ToArray(), Array.ConvertAll(mesh.Indices, i => (uint)i));
        double tangents = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return $"read and parse {parse:F1}, decode {decode:F1}, texture upload {upload:F1}, mesh build and upload {build:F1}, tangents for HD lighting {tangents:F1}";
    }
}
