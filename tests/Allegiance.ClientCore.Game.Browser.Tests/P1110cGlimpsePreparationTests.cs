using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using Allegiance.ClientCore.Browser.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.Game.Browser.Tests;

public sealed class P1110cGlimpsePreparationTests
{
    [Fact]
    public void Planet_rows_match_native_premultiplied_pixels_including_key_threshold_and_pitch()
    {
        byte[] bytes = Surface(19, 23);
        ushort[] edges = [0, 1, 0x20, 0x40, 0x800, 0x1000, 0x18e3, 0xffff];
        for (int i = 0; i < edges.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(76 + i * 2), edges[i]);
        EqualPixels(bytes);
    }

    [SkippableTheory]
    [InlineData("nebplnt01bmp.mdl")]
    [InlineData("nebplnt02bmp.mdl")]
    [InlineData("nebplnt03bmp.mdl")]
    [InlineData("nebplnt04bmp.mdl")]
    [InlineData("nebplnt05bmp.mdl")]
    [InlineData("nebplnt06bmp.mdl")]
    [InlineData("nebplnt07bmp.mdl")]
    [InlineData("nebplnt08bmp.mdl")]
    [InlineData("nebplnt09bmp.mdl")]
    [InlineData("nebplnt10bmp.mdl")]
    [InlineData("nebplnt11bmp.mdl")]
    [InlineData("nebplnt12bmp.mdl")]
    [InlineData("nebplnt16bmp.mdl")]
    [InlineData("nebplnt19bmp.mdl")]
    [InlineData("nebplnt23bmp.mdl")]
    [InlineData("nebplnt24bmp.mdl")]
    [InlineData("nebplnt25bmp.mdl")]
    [InlineData("nebplnt29bmp.mdl")]
    [InlineData("nebplnt30bmp.mdl")]
    [InlineData("nebplnt31bmp.mdl")]
    [InlineData("nebplnt33bmp.mdl")]
    [InlineData("nebplnt35bmp.mdl")]
    [InlineData("nebplnt36bmp.mdl")]
    [InlineData("nebplnt37bmp.mdl")]
    [InlineData("nebplnt40bmp.mdl")]
    [InlineData("nebplnt41bmp.mdl")]
    [InlineData("nebplnt42bmp.mdl")]
    [InlineData("nebplnt43bmp.mdl")]
    [InlineData("nebplnt44bmp.mdl")]
    [InlineData("nebplnt45bmp.mdl")]
    public void Real_planets_match_native_premultiplied_pixels(string name)
    {
        Require.Artwork();
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        string? file = Directory.EnumerateFiles(root).FirstOrDefault(p => string.Equals(Path.GetFileName(p), name, StringComparison.OrdinalIgnoreCase));
        Skip.If(file is null, "P1110c optional native planet artwork is absent");
        EqualPixels(File.ReadAllBytes(file!));
    }

    [Fact]
    public async Task Resident_mapgen_planet_lookup_queues_without_decoding_and_interest_disposes_pending_jobs()
    {
        byte[] bytes = Surface(19, 23);
        var source = await Stage("nebplnt19bmp.mdl", bytes);
        using var pool = new SectorTexturePool(new(1, "fixture", 1, 1, []), source);
        pool.RetainPlanets(["nebplnt19bmp"]);
        for (int i = 0; i < 3; i++)
        {
            Assert.True(source.TryGetTexture("nebplnt19bmp", true, out var texture));
            Assert.Null(texture);
            Assert.Equal(1, pool.PendingTextures);
            Assert.Equal(0, pool.UploadedTextures);
        }
        pool.RetainPlanets([]);
        Assert.Equal(0, pool.PendingTextures);
        Assert.True(source.TryGetTexture("nebplnt19bmp", true, out var dropped)); Assert.Null(dropped);
        Assert.Equal(0, pool.PendingTextures);
        pool.RetainPlanets(["nebplnt19bmp"]);
        Assert.True(source.TryGetTexture("nebplnt19bmp", true, out _)); Assert.Equal(1, pool.PendingTextures);
    }

    [Fact]
    public async Task The_nebula_of_the_dome_is_prepared_in_small_steps_like_a_planet()
    {
        var source = await Stage(["nebplnt19bmp.mdl", "environment3bmp.mdl"], Surface(19, 23));
        using var pool = new SectorTexturePool(new(1, "fixture", 1, 1, []), source);
        Assert.True(source.TryGetTexture("environment3bmp", true, out var texture)); Assert.Null(texture);
        Assert.Equal(0, pool.PendingTextures);   // no interest yet
        pool.RetainPlanets(["nebplnt19bmp", "environment3bmp", "environment3bmp"]);
        Assert.Equal(2, pool.PendingTextures);
        Assert.False(pool.IsSourceReady("environment3bmp.mdl"));
        pool.RetainPlanets(["nebplnt19bmp"]);
        Assert.Equal(1, pool.PendingTextures);
    }

    [Theory]
    [InlineData("globe3", "environment3bmp")]
    [InlineData("globe10", "environment10bmp")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("globe", null)]
    public void The_dome_names_its_nebula(string? poster, string? expected) => Assert.Equal(expected, NativeSkyRenderer.EnvironmentStem(poster));

    [Fact]
    public void The_original_look_has_the_native_dust_stars_and_flare()
    {
        var original = WholeLooks.Of(WholeLook.Original).Visuals!;
        foreach (string key in new[] { VisualFlags.SubtleDustKey, VisualFlags.SimStarsKey, VisualFlags.SimGlareKey, VisualFlags.SunKey, VisualFlags.AlephGlimpseKey })
            Assert.False(original.IsOn(key), key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Late_base_bytes_queue_from_interest_or_lookup_without_a_synchronous_decode(bool lookup)
    {
        var source = await Stage("core.igc", [1]);
        using var pool = new SectorTexturePool(new(1, "fixture", 1, 1, []), source);
        pool.RetainPlanets(["nebplnt19bmp"]);
        Assert.Equal(0, pool.PendingTextures);
        source.Merge(await Stage("nebplnt19bmp.mdl", Surface(19, 23)));
        if (lookup) { Assert.True(source.TryGetTexture("nebplnt19bmp", true, out var texture)); Assert.Null(texture); }
        else pool.RetainPlanets(["nebplnt19bmp"]);
        Assert.Equal(1, pool.PendingTextures);
        Assert.Equal(0, pool.UploadedTextures);
        Assert.False(pool.IsSourceReady("nebplnt19bmp.mdl"));
    }

    [Fact]
    public async Task Interest_is_bounded_and_missing_or_ascii_planets_never_fall_through_to_synchronous_lookup()
    {
        var names = Enumerable.Range(19, 100).Select(i => $"nebplnt{i}bmp").ToArray();
        var source = await Stage(names.Select(n => n + ".mdl"), "use \"model\"; fixture = ImportImageFromFile(\"fixture.png\", false);"u8.ToArray());
        using var pool = new SectorTexturePool(new(1, "fixture", 1, 1, []), source);
        pool.RetainPlanets(names);
        Assert.True(source.TryGetTexture("nebplnt19bmp", true, out var texture)); Assert.Null(texture);
        Assert.Equal(SectorTexturePool.MaximumPlanetPosters, pool.PendingTextures); // Fallbacks have not opened/decoded their PNGs.
        foreach (string name in names) { Assert.True(source.TryGetTexture(name, true, out _)); }
        Assert.Equal(SectorTexturePool.MaximumPlanetPosters, pool.PendingTextures);
        pool.Dispose(); Assert.Equal(0, pool.PendingTextures);
    }

    [Fact]
    public void Glimpse_interest_uses_the_existing_size_fade_inside_disc_and_nearest_six_gates()
    {
        var visible = new GlimpseTarget(new DataWarpIGC { WarpId = 1, Radius = 20 }, 2, default, 1000 * 1000);
        var candidates = new List<GlimpseTarget>
        {
            visible,
            visible with { Warp = visible.Warp with { WarpId = 2 }, DistSq = 10000 * 10000 },
            visible with { Warp = visible.Warp with { WarpId = 3, Radius = 1000 }, DistSq = 1 },
            visible with { Warp = visible.Warp with { WarpId = 4, Radius = 0 } },
        };
        var output = new List<GlimpseTarget>();
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(65), 1, 1, 20000);
        AlephGlimpseRenderer.CollectPreparationTargets(candidates, projection, 800, _ => 0, output);
        Assert.Equal(new short[] { 1 }, output.Select(t => t.Warp.WarpId));
        candidates = Enumerable.Range(1, 10).Select(i => visible with { DestSector = (short)i, DistSq = 1000000 + i }).ToList();
        AlephGlimpseRenderer.CollectPreparationTargets(candidates, projection, 800, _ => 0, output);
        Assert.Equal(6, output.Count);
        Assert.Equal(Enumerable.Range(1, 6).Select(i => (short)i), output.Select(t => t.DestSector));
    }

    [Fact]
    public async Task P1123_disabled_glimpse_retires_queued_destination_rows_before_the_next_pump()
    {
        var source = await Stage(["nebplnt01bmp.mdl", "nebplnt02bmp.mdl", "nebplnt03bmp.mdl"], Surface(19, 23));
        using var pool = new SectorTexturePool(new(1, "fixture", 1, 1, []), source);
        var world = new Allegiance.ClientCore.State.ClientWorld();
        foreach (var (id, name) in new[] { (1, "nebplnt01bmp"), (2, "nebplnt02bmp"), (3, "nebplnt03bmp") })
            world.Apply(new Allegiance.Core.Wire.ExportCluster { Cluster = new DataClusterIGC { ClusterId = (short)id, PlanetName = name } });
        var effects = new Allegiance.ClientCore.MonoGame.BrowserSceneEffects();
        effects.Glimpses.Add(new(new DataWarpIGC { WarpId = 10, Radius = 30 }, 2, world.Clusters[2], 1000 * 1000));
        effects.Visuals.SetToggle(VisualFlags.AlephGlimpseKey, true);
        var preparation = new List<GlimpseTarget>(); var planets = new List<string>();
        var projection = Matrix.CreatePerspectiveFieldOfView(1, 1, 1, 20000);
        effects.CollectPlanetInterest(world, 1, 3, projection, 800, preparation, planets);
        pool.RetainPlanets(planets); Assert.Equal(3, pool.PendingTextures);

        // This is the same retention step Game1 runs immediately BEFORE Pump.
        effects.Visuals.SetToggle(VisualFlags.AlephGlimpseKey, false);
        effects.CollectPlanetInterest(world, 1, 3, default, 800, preparation, planets);
        pool.RetainPlanets(planets);
        Assert.Empty(preparation);
        Assert.Equal(new[] { "nebplnt01bmp", "nebplnt03bmp" }, planets);
        Assert.Equal(2, pool.PendingTextures); // current sky and normal navigation remain.
        Assert.True(source.TryGetTexture("nebplnt02bmp", true, out var texture)); Assert.Null(texture);
        Assert.Equal(2, pool.PendingTextures); // a stale destination lookup cannot restart preparation.
    }

    private static void EqualPixels(byte[] bytes)
    {
        var surface = new IncrementalSurface(bytes);
        var rows = new byte[surface.Width * 4 * SectorTexturePool.RowsPerFrame];
        var actual = new byte[surface.Width * surface.Height * 4];
        while (!surface.Complete)
        {
            int first = surface.Row;
            int count = surface.DecodeRows(rows, SectorTexturePool.RowsPerFrame, colorKey: true);
            Assert.InRange(count, 1, SectorTexturePool.RowsPerFrame);
            rows.AsSpan(0, count * surface.Width * 4).CopyTo(actual.AsSpan(first * surface.Width * 4));
        }
        var reference = MdlTextureDecoder.ToPremultipliedRgba(MdlTextureDecoder.Decode(bytes, flipVertical: false), 10);
        Assert.True(reference.AsSpan().SequenceEqual(actual), "Incremental planet pixels differ from the native poster decoder");
    }
    private static byte[] Surface(int width, int height)
    {
        int pitch = (width * 2 + 3) & ~3;
        var bytes = new byte[76 + pitch * height];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, MdlTextureDecoder.MdlMagic);
        foreach (var (offset, value) in new[] { (40, width), (44, height), (48, pitch), (52, 16), (56, 0xf800), (60, 0x7e0), (64, 0x1f) })
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
        new Random(1110).NextBytes(bytes.AsSpan(76)); return bytes;
    }
    private static Task<StagedAssetSource> Stage(string name, byte[] bytes) => Stage([name], bytes);
    private static async Task<StagedAssetSource> Stage(IEnumerable<string> names, byte[] bytes)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var http = new HttpClient(new Handler(bytes)) { BaseAddress = new("http://localhost/") };
        return await new AssetStager(http, new MemoryCache()).StageAsync(new(2,
            names.Select(name => new StagedAsset(name, "packs/" + hash, bytes.Length, hash, "application/octet-stream", "fixture", [])).ToArray()));
    }
    private sealed class Handler(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentType = new("application/octet-stream");
            return Task.FromResult(response);
        }
    }
    private sealed class MemoryCache : IImmutableAssetCache
    {
        public ValueTask<byte[]?> ReadAsync(string hash, CancellationToken token) => ValueTask.FromResult<byte[]?>(null);
        public ValueTask RemoveAsync(string hash, CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask<bool> PutAsync(StagedAsset asset, byte[] bytes, CancellationToken token) => ValueTask.FromResult(false);
        public ValueTask CommitManifestAsync(string identity, string[] hashes, CancellationToken token) => ValueTask.CompletedTask;
    }
}
