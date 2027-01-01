using System.Buffers.Binary;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BR1 — a page makes the sky's pictures ready row by row with one table; the colours are those of the ordinary way.</summary>
public sealed class BR1PageSkyTests
{
    private static byte[] Picture(int width, int height, int pitch, uint green = 0x07e0)
    {
        var data = new byte[24 + 16 + 36 + pitch * height];
        void put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at), value);
        put(0, MdlTextureDecoder.MdlMagic);
        uint[] info = [(uint)width, (uint)height, (uint)pitch, 16, 0xf800, green, 0x001f, 0];
        for (int i = 0; i < info.Length; i++) put(40 + i * 4, info[i]);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(76 + y * pitch + x * 2), (ushort)(y * width + x));
        return data;
    }

    [Fact]
    public void Every_colour_comes_out_as_from_the_ordinary_decoder_with_the_skys_key()
    {
        var file = Picture(256, 256, 516);   // all 65,536 colours, with padded rows
        var expected = MdlTextureDecoder.ToPremultipliedRgba(MdlTextureDecoder.Decode(file, flipVertical: false), 10);
        Assert.True(MdlTextureDecoder.TryRgb565Rows(file, out int width, out int height, out int pitch, out int offset));
        Assert.Equal((256, 256, 516), (width, height, pitch));
        var colours = MdlTextureDecoder.KeyedColours(10);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(expected.AsSpan((y * width + x) * 4)),
                    colours[BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset + y * pitch + x * 2))]);
    }

    [Fact]
    public void Another_layout_is_left_to_the_ordinary_decoder()
        => Assert.False(MdlTextureDecoder.TryRgb565Rows(Picture(8, 8, 16, green: 0x03e0), out _, out _, out _, out _));

    [Fact]
    public void The_start_picture_goes_when_nothing_is_being_loaded_or_joined()
        => Assert.Equal("", ((Game1)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game1))).LoadingLine);

    [Fact]
    public void The_start_page_shows_its_own_picture_and_the_links_picture_needs_the_whole_address()
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent!;
        string root = Path.Combine(repo.FullName, "src", "Allegiance.ClientCore.Web", "wwwroot"), page = File.ReadAllText(Path.Combine(root, "index.html"));
        Assert.Contains("content=\"{page-address}preview.jpg\"", page);   // tools/br1-web-site.cjs --address
        Assert.Contains("url(\"./start.jpg\")", File.ReadAllText(Path.Combine(root, "game.css")));
        foreach (string picture in new[] { "preview.jpg", "start.jpg" }) Assert.InRange(new FileInfo(Path.Combine(root, picture)).Length, 20_000, 200_000);
    }
}
