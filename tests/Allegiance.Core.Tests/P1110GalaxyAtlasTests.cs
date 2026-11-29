using System.Buffers.Binary;
using System.Security.Cryptography;
using Allegiance.Core;
using Allegiance.Core.Imaging;
using Allegiance.Core.Rendering;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

public sealed class P1110GalaxyAtlasTests
{
    [Fact]
    public void Fallback_pixels_and_uvs_match_the_original_renderer()
    {
        var legacy = new LegacyAtlas(); legacy.AddFallbackSprites();
        Equal(legacy.BuildAtlas(), GalaxyAtlas.Build(GalaxyAtlas.FallbackSprites()));
    }

    [Fact]
    public void Real_shaped_shelves_including_a_tall_last_row_match_original_pixels_and_uvs()
    {
        // Deliberately varied widths cross multiple shelves. The last tall
        // sprite shares its row with the short LRD (the old maxBottom trap).
        var sprites = Enumerable.Range(0, 233).Select(i =>
        {
            int w = 32 + i * 13 % 97, h = 24 + i * 17 % 105;
            var rgba = new byte[w*h*4];
            for (int p = 0; p < rgba.Length; p++) rgba[p] = (byte)(p * 31 + i * 17);
            return new GalaxySprite(GalaxyAtlas.Premultiply(rgba), w, h);
        }).ToArray();
        var legacy = new LegacyAtlas();
        legacy.Sprites.AddRange(sprites.Select(s => (s.Rgba, s.W, s.H)));
        Equal(legacy.BuildAtlas(), GalaxyAtlas.Build(sprites));
    }

    [Theory]
    [InlineData(1020, 32)]
    [InlineData(64, 128)]
    [InlineData(990, 128)]
    [InlineData(998, 128)]
    public void Lrd_wrap_and_tall_shared_shelf_match_the_original(int width, int height)
    {
        var sprite = new GalaxySprite(new byte[width * height * 4], width, height);
        var legacy = new LegacyAtlas(); legacy.Sprites.Add((sprite.Rgba, width, height));
        Equal(legacy.BuildAtlas(), GalaxyAtlas.Build([sprite]));
    }

    [Fact]
    public void Premultiplication_preserves_original_float_truncation_for_every_channel_and_alpha()
    {
        var raw = new byte[256 * 256 * 4];
        for (int a = 0; a < 256; a++)
        for (int c = 0; c < 256; c++)
        {
            int i = (a * 256 + c) * 4;
            raw[i] = raw[i+1] = raw[i+2] = (byte)c; raw[i+3] = (byte)a;
        }
        var result = GalaxyAtlas.Premultiply(raw);
        for (int a = 0; a < 256; a++)
        for (int c = 0; c < 256; c++)
        {
            int i = (a * 256 + c) * 4;
            float alpha = (byte)a / 255f;
            Assert.Equal((byte)(c * alpha), result[i]);
            Assert.Equal(result[i], result[i+1]); Assert.Equal(result[i], result[i+2]);
            Assert.Equal((byte)a, result[i+3]); Assert.Equal((byte)c, raw[i]);
        }
    }

    [Fact]
    public void Binary_round_trip_preserves_uv_bits_pixels_and_source_identity()
    {
        var atlas = GalaxyAtlas.Build(GalaxyAtlas.FallbackSprites());
        byte[] hash = GalaxyAtlas.SourceHash([("p589gal/a.png", new byte[] { 1, 2, 3 })]);
        using var file = new MemoryStream(); GalaxyAtlas.Write(file, atlas, hash); file.Position = 0;
        Equal(atlas, GalaxyAtlas.Read(file, GalaxyAtlas.AssetName(hash)));
        Assert.Equal(GalaxyAtlas.SourceHash([("b", new byte[] {2}), ("a", new byte[] {1})]),
            GalaxyAtlas.SourceHash([("a", new byte[] {1}), ("b", new byte[] {2})]));
        Assert.NotEqual(hash, GalaxyAtlas.SourceHash([("p589gal/b.png", new byte[] {1,2,3})]));
        Assert.NotEqual(hash, GalaxyAtlas.SourceHash([("p589gal/a.png", new byte[] {1,2,4})]));
    }

    [Theory]
    [InlineData(0, 0)] // magic
    [InlineData(8, 2)] // version
    [InlineData(12, 0)] // width
    [InlineData(16, int.MaxValue)] // height: reject before allocation
    [InlineData(20, 0)] // count
    [InlineData(24, 0)] // LRD index
    [InlineData(28, 123)] // source hash
    [InlineData(60, 2139095040)] // infinity UV
    [InlineData(64, -1082130432)] // negative UV
    public void Invalid_header_or_uv_fails_closed(int offset, int value)
    {
        var (file, name) = Encoded();
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(offset), value);
        Assert.Throws<InvalidDataException>(() => GalaxyAtlas.Read(new MemoryStream(file), name));
    }

    [Fact]
    public void Truncated_trailing_and_unbound_source_names_fail_closed()
    {
        var (file, name) = Encoded();
        Assert.Throws<InvalidDataException>(() => GalaxyAtlas.Read(new MemoryStream(file[..^1]), name));
        Assert.Throws<InvalidDataException>(() => GalaxyAtlas.Read(new MemoryStream([..file, 0]), name));
        Assert.Throws<InvalidDataException>(() => GalaxyAtlas.Read(new MemoryStream(file), GalaxyAtlas.AssetName(new byte[32])));
        Assert.False(GalaxyAtlas.IsAssetName("p589gal/atlas-" + new string('g', 64) + ".rgba"));
        Assert.False(GalaxyAtlas.IsAssetName("p589gal/atlas-" + new string('a', 64) + ".png"));
    }

    [SkippableFact]
    public void Real_library_matches_legacy_layout_and_the_verified_DesktopGL_fingerprint()
    {
        Require.Artwork();
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        string dir = Path.Combine(root, "p589gal");
        Skip.IfNot(Directory.Exists(dir), "P1110 optional p589gal artwork is absent");
        var sources = Directory.EnumerateFiles(dir).Where(p => p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .Select(p => (Name: "p589gal/" + Path.GetFileName(p), Bytes: File.ReadAllBytes(p))).OrderBy(s => s.Name, StringComparer.Ordinal).ToArray();
        Skip.If(sources.Length == 0, "P1110 optional galaxy sprite library is absent");
        var sprites = sources.Select(s => { var p = RgbPng.Decode(s.Bytes, texture: true); return new GalaxySprite(GalaxyAtlas.Premultiply(p.Rgba), p.Width, p.Height); }).ToArray();
        var legacy = new LegacyAtlas(); legacy.Sprites.AddRange(sprites.Select(s => (s.Rgba, s.W, s.H)));
        var atlas = GalaxyAtlas.Build(sprites); Equal(legacy.BuildAtlas(), atlas);
        Assert.Equal(233, atlas.SpriteCount); Assert.Equal(1820, atlas.Height);
        Assert.Equal("41fdc63fa9c42262904b005fe839a3e602a2ecd99a4cad6117e50c1da286fb4a", Convert.ToHexStringLower(SHA256.HashData(atlas.Rgba)));
        Assert.Equal(new byte[] {1,0,0,4}, atlas.Rgba.AsSpan(21943*4, 4).ToArray());
        Assert.Equal(new byte[] {1,1,0,6}, atlas.Rgba.AsSpan(22964*4, 4).ToArray());
        Assert.Equal(new byte[] {2,2,1,7}, atlas.Rgba.AsSpan(22965*4, 4).ToArray());
    }

    private static void Equal(GalaxyAtlasData a, GalaxyAtlasData b)
    {
        Assert.Equal(a.Width, b.Width); Assert.Equal(a.Height, b.Height);
        Assert.Equal(a.Rgba, b.Rgba); Assert.Equal(a.Uvs, b.Uvs);
        Assert.Equal(a.LrdIndex, b.LrdIndex);
    }
    private static (byte[] Bytes, string Name) Encoded()
    {
        byte[] hash = SHA256.HashData("P1110 fixture"u8);
        using var file = new MemoryStream(); GalaxyAtlas.Write(file, GalaxyAtlas.Build(GalaxyAtlas.FallbackSprites()), hash);
        return (file.ToArray(), GalaxyAtlas.AssetName(hash));
    }

    // Frozen pre-P1110 renderer algorithm. Keep this independent of the shared
    // builder so an accidental layout/LRD/pixel change cannot update both sides.
    private sealed class LegacyAtlas
    {
        private const int AtlasWidth = 1024, Gap = 2;
        private readonly List<(byte[] Rgba, int W, int H)> _sprites = [];
        public List<(byte[] Rgba, int W, int H)> Sprites => _sprites;
        private readonly List<(float, float, float, float)> _uvs = [];
        private int _lrdAtlasIdx;
        private readonly record struct Rectangle(int X, int Y, int Width, int Height);
        private readonly record struct Color(byte R, byte G, byte B, byte A);
    public void AddFallbackSprites()
    {
        foreach (var (ex, ey) in new[] { (1f, 1f), (1.6f, 0.6f), (0.6f, 1.6f), (1.3f, 0.85f) })
        {
            const int S = 64;
            var rgba = new byte[S * S * 4];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float nx = (x - S / 2f) / (S / 2f), ny = (y - S / 2f) / (S / 2f);
                float rr = MathF.Sqrt((nx / ex) * (nx / ex) + (ny / ey) * (ny / ey));
                // bright core + soft falloff (rough galaxy profile)
                float core = MathF.Exp(-rr * rr * 5f);
                float halo = MathF.Exp(-rr * rr * 1.2f);
                float v = Math.Clamp(0.25f * halo + 0.75f * core, 0f, 1f);
                int i = (y * S + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)(v * 255);
                rgba[i + 3] = (byte)(v * 255); // premultiplied
            }
            _sprites.Add((rgba, S, S));
        }
    }

    public GalaxyAtlasData BuildAtlas()
    {
        int x = Gap, y = Gap, rowH = 0;
        var pixRects = new List<Rectangle>();
        int maxBottom = Gap;
        foreach (var (_, w, h) in _sprites)
        {
            if (x + w + Gap > AtlasWidth)
            {
                x = Gap;
                y += rowH + Gap;
                rowH = 0;
            }
            pixRects.Add(new Rectangle(x, y, w, h));
            x += w + Gap;
            rowH = Math.Max(rowH, h);
            maxBottom = Math.Max(maxBottom, y + h);
        }

        // Little Red Dot sprite: 24x24 soft bright-core white dot (tinted red
        // per-instance via vertex colour). Placed in the same shelf flow.
        const int lrd = 24;
        var lrdRgba = BuildLrdSprite(lrd);
        int lrdX = x, lrdY = y;
        if (lrdX + lrd + Gap > AtlasWidth) { lrdX = Gap; lrdY = y + rowH + Gap; }
        maxBottom = Math.Max(maxBottom, lrdY + lrd);

        // Atlas height must cover EVERY blitted region (a row may be taller
        // than the 24px LRD that shares it) — use the true max bottom.
        int atlasH = maxBottom + Gap;
        var atlasData = new Color[AtlasWidth * atlasH];

        _uvs.Clear();
        for (int i = 0; i < _sprites.Count; i++)
        {
            var r = pixRects[i];
            Blit(atlasData, AtlasWidth, r, _sprites[i].Rgba, _sprites[i].W, _sprites[i].H);
            _uvs.Add((
                r.X / (float)AtlasWidth, r.Y / (float)atlasH,
                (r.X + r.Width) / (float)AtlasWidth, (r.Y + r.Height) / (float)atlasH));
        }

        var lrdRect = new Rectangle(lrdX, lrdY, lrd, lrd);
        Blit(atlasData, AtlasWidth, lrdRect, lrdRgba, lrd, lrd);
        _lrdAtlasIdx = _uvs.Count;
        _uvs.Add((
            lrdRect.X / (float)AtlasWidth, lrdRect.Y / (float)atlasH,
            (lrdRect.X + lrdRect.Width) / (float)AtlasWidth, (lrdRect.Y + lrdRect.Height) / (float)atlasH));

        var bytes = new byte[atlasData.Length * 4];
        for (int i = 0; i < atlasData.Length; i++)
        { bytes[4*i] = atlasData[i].R; bytes[4*i+1] = atlasData[i].G; bytes[4*i+2] = atlasData[i].B; bytes[4*i+3] = atlasData[i].A; }
        return new(AtlasWidth, atlasH, bytes, _uvs.Select(u => new GalaxyUv(u.Item1, u.Item2, u.Item3, u.Item4)).ToArray());
    }

    private static byte[] BuildLrdSprite(int size)
    {
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x - size / 2f) / (size / 2f), dy = (y - size / 2f) / (size / 2f);
            float rr = MathF.Sqrt(dx * dx + dy * dy);
            float core = MathF.Exp(-rr * rr * 18f);   // bright compact core
            float halo = MathF.Exp(-rr * rr * 3f);    // faint extended halo
            float v = Math.Clamp(0.35f * halo + 0.65f * core, 0f, 1f);
            int i = (y * size + x) * 4;
            rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)(v * 255);
            rgba[i + 3] = (byte)(v * 255);
        }
        return rgba;
    }

    private static void Blit(Color[] atlas, int atlasW, Rectangle r, byte[] rgba, int sw, int sh)
    {
        for (int yy = 0; yy < sh; yy++)
        {
            int dstBase = (r.Y + yy) * atlasW + r.X;
            int srcBase = yy * sw;
            for (int xx = 0; xx < sw; xx++)
            {
                int si = (srcBase + xx) * 4;
                atlas[dstBase + xx] = new Color(rgba[si], rgba[si + 1], rgba[si + 2], rgba[si + 3]);
            }
        }
    }

    }
}
