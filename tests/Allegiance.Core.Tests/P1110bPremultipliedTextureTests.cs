using System.Buffers.Binary;
using System.Security.Cryptography;
using Allegiance.Core;
using Allegiance.Core.Imaging;
using Allegiance.Core.Rendering;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

public sealed class P1110bPremultipliedTextureTests
{
    private const string Source = "p589obj/fixture.png";
    private static readonly byte[] Hash = GalaxyAtlas.SourceHash([(Source, new byte[] { 1, 2, 3 })]);
    private static byte[] FileBytes()
    {
        using var stream = new MemoryStream();
        PremultipliedTexture.Write(stream, new(2, 1, [3, 1, 0, 7, 0, 1, 2, 3]), Hash);
        return stream.ToArray();
    }

    [Fact]
    public void Roundtrip_has_frozen_header_exact_pixels_and_source_name()
    {
        byte[] file = FileBytes();
        Assert.Equal(60, file.Length);
        Assert.Equal("PMULRGBA"u8.ToArray(), file[..8]);
        Assert.Equal(new byte[] {1,0,0,0,2,0,0,0,1,0,0,0}, file[8..20]);
        Assert.Equal(Hash, file[20..52]);
        string name = PremultipliedTexture.AssetName(Source, Hash);
        Assert.Equal(Source, PremultipliedTexture.SourceName(name));
        var data = PremultipliedTexture.Read(new MemoryStream(file), name);
        Assert.Equal(2, data.Width); Assert.Equal(1, data.Height);
        Assert.Equal(file[52..], data.Rgba);
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(8, 2)] [InlineData(12, 0)] [InlineData(12, 1025)]
    [InlineData(16, -1)] [InlineData(16, int.MaxValue)] [InlineData(20, 1)]
    public void Corrupt_header_is_rejected_before_pixel_allocation(int offset, int value)
    {
        byte[] file = FileBytes(); BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(offset), value);
        Assert.Throws<InvalidDataException>(() => PremultipliedTexture.Read(new MemoryStream(file), PremultipliedTexture.AssetName(Source, Hash)));
    }

    [Fact]
    public void Truncation_trailing_data_and_other_source_commitment_are_rejected()
    {
        byte[] file = FileBytes(); string name = PremultipliedTexture.AssetName(Source, Hash);
        for (int n = 0; n < file.Length; n++)
        {
            var ex = Record.Exception(() => PremultipliedTexture.Read(new MemoryStream(file[..n]), name));
            Assert.True(ex is InvalidDataException or EndOfStreamException, $"Unexpected truncation result at {n}: {ex}");
        }
        Assert.Throws<InvalidDataException>(() => PremultipliedTexture.Read(new MemoryStream([..file, 0]), name));
        Assert.Throws<InvalidDataException>(() => PremultipliedTexture.Read(new MemoryStream(file), PremultipliedTexture.AssetName(Source, new byte[32])));
        using var unseekable = new NonSeekable([..file, 0]);
        Assert.Throws<InvalidDataException>(() => PremultipliedTexture.Read(unseekable, name));
    }

    [Fact]
    public void Names_and_writer_are_bounded()
    {
        foreach (string name in new[] {"other.rgba", "p589obj/x.rgba", "p589obj/x-"+new string('g',64)+".rgba",
            "p589obj/../x-"+new string('a',64)+".rgba", "p589obj/-"+new string('a',64)+".rgba"})
        { Assert.False(PremultipliedTexture.IsAssetName(name)); Assert.Throws<InvalidDataException>(() => PremultipliedTexture.SourceName(name)); }
        Assert.Throws<ArgumentException>(() => PremultipliedTexture.AssetName(Source, [0]));
        Assert.Throws<ArgumentException>(() => PremultipliedTexture.AssetName("p589obj/../x.png", Hash));
        using var stream = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => PremultipliedTexture.Write(stream, new(1025, 1, []), Hash));
        Assert.Throws<InvalidDataException>(() => PremultipliedTexture.Write(stream, new(1, 1, [1]), Hash));
    }

    [Fact]
    public void Fixed_low_alpha_derived_pixels_preserve_float_truncation()
    {
        byte[] premultiplied = GalaxyAtlas.Premultiply([120,60,30,7, 254,128,64,3, 255,255,255,1]);
        using var stream = new MemoryStream();
        PremultipliedTexture.Write(stream, new(3,1,premultiplied), Hash); stream.Position = 0;
        var data = PremultipliedTexture.Read(stream, PremultipliedTexture.AssetName(Source, Hash));
        Assert.Equal(new byte[] {3,1,0,7, 2,1,0,3, 1,1,1,1}, data.Rgba);
    }

    [SkippableFact]
    public void Real_helix_derived_pixels_match_DesktopGL_fingerprint_and_low_alpha_samples()
    {
        Require.Artwork();
        string path = Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "p589obj", "helix-nebula.png");
        Skip.IfNot(File.Exists(path), "P1110b optional p589obj artwork is absent");
        byte[] png = System.IO.File.ReadAllBytes(path);
        var image = RgbPng.Decode(png, maxDimension:1024, texture:true);
        var texture = new PremultipliedTextureData(image.Width, image.Height, GalaxyAtlas.Premultiply(image.Rgba));
        byte[] hash = GalaxyAtlas.SourceHash([("p589obj/helix-nebula.png", png)]);
        using var file = new MemoryStream(); PremultipliedTexture.Write(file, texture, hash); file.Position = 0;
        var decoded = PremultipliedTexture.Read(file, PremultipliedTexture.AssetName("p589obj/helix-nebula.png", hash));
        Assert.Equal("6ab7687323ebbb155c476de82a5d88827b6aad77dab819683b6aee8a0c9b4f51", Convert.ToHexStringLower(SHA256.HashData(decoded.Rgba)));
        Assert.Equal(new byte[] {2,1,1,3}, decoded.Rgba.AsSpan(1830*4,4).ToArray());
        Assert.Equal(new byte[] {1,0,0,9}, decoded.Rgba.AsSpan(4730*4,4).ToArray());
        Assert.Equal(new byte[] {1,0,1,10}, decoded.Rgba.AsSpan(4971*4,4).ToArray());
    }

    private sealed class NonSeekable(byte[] bytes) : MemoryStream(bytes)
    { public override bool CanSeek => false; }
}
