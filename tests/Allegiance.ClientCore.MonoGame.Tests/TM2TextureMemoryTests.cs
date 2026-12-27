using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class TM2TextureMemoryTests
{
    [Theory]
    [InlineData(null, 512)]
    [InlineData(1024L, 512)]
    [InlineData(2048L, 512)]
    [InlineData(4096L, 1024)]
    [InlineData(4000L, 1024)]    // a card that keeps a little for itself
    [InlineData(6144L, 1536)]
    [InlineData(8192L, 2048)]
    [InlineData(16384L, 2048)]
    public void Automatic_is_a_quarter_of_the_card_within_limits(long? cardMib, int mib)
        => Assert.Equal(mib, TextureMemory.Automatic(cardMib << 20));

    [Fact]
    public void The_environment_wins_over_the_player_and_the_player_over_the_card()
    {
        const long card = 16L << 30;
        Assert.Equal(700L << 20, TextureMemory.BytesFor("700", 1024, card));
        Assert.Equal(1024L << 20, TextureMemory.BytesFor(null, 1024, card));
        Assert.Equal(1024L << 20, TextureMemory.BytesFor(" ", 1024, card));
        Assert.Equal(2048L << 20, TextureMemory.BytesFor(null, 0, card));
        Assert.Equal(512L << 20, TextureMemory.BytesFor(null, 0, null));
        Assert.Equal(2048L << 20, TextureMemory.BytesFor(null, 777, card));   // a size that is not offered
    }

    [Fact]
    public void The_row_steps_round_and_says_what_is_used()
    {
        Assert.Equal(512, TextureMemory.Step(0, 1));
        Assert.Equal(4096, TextureMemory.Step(0, -1));
        Assert.Equal(0, TextureMemory.Step(4096, 1));
        Assert.Equal("Texture memory: Automatic (2048 MB), 100 MB in use", TextureMemory.Label(null, 0, 2048L << 20, 100L << 20));
        Assert.Equal("Texture memory: 1024 MB, 0 MB in use", TextureMemory.Label(null, 1024, 1024L << 20, 0));
        Assert.Equal("Texture memory: 700 MB (set by ALLEGIANCE_HD_TEXTURE_MIB), 0 MB in use", TextureMemory.Label("700", 1024, 700L << 20, 0));
    }

    [Fact]
    public void The_choice_is_saved_and_a_bad_one_becomes_automatic()
    {
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            new UpscalingSettings { TextureMemoryMib = 1536 }.Save(file);
            Assert.Equal(1536, UpscalingSettings.Load(file).TextureMemoryMib);
            File.WriteAllText(file, """{"TextureMemoryMib": 99, "HdPbr": false}""");
            Assert.Equal(0, UpscalingSettings.Load(file).TextureMemoryMib);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Linux_tells_the_card_from_its_files()
    {
        var folder = Directory.CreateTempSubdirectory("tm2-");
        try
        {
            void Card(string name, string file, string text)
            {
                string device = Path.Combine(folder.FullName, name, "device");
                Directory.CreateDirectory(device); File.WriteAllText(Path.Combine(device, file), text);
            }
            Assert.Null(TextureMemory.FromLinux(folder.FullName));
            Assert.Null(TextureMemory.FromLinux(Path.Combine(folder.FullName, "none")));
            Card("card0", "resource", "0x0000000000000000 0x000000000fffffff 0x000000000014220c\n");   // 256 MiB: only a window
            Card("card0-DP-1", "resource", "0x0 0xffffffffff 0x0\n");
            Assert.Null(TextureMemory.FromLinux(folder.FullName));
            Card("card1", "resource", "0x000000a802000000 0x000000a802ffffff 0x000000000014220c\n0x0 0x0 0x0\n0x000000a000000000 0x000000a3ffffffff 0x000000000014220c\n");
            Assert.Equal(16L << 30, TextureMemory.FromLinux(folder.FullName));
            Card("card2", "mem_info_vram_total", "8573157376\n");
            Assert.Equal(8573157376L, TextureMemory.FromLinux(folder.FullName));   // the smaller of two
        }
        finally { folder.Delete(true); }
    }
}
