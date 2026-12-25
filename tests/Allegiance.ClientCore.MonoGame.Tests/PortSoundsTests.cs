using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class PortSoundsTests
{
    [Theory]
    [InlineData(ExplosionType.Missile, 3000, true, false, BigBlast.Nova)]
    [InlineData(ExplosionType.Missile, 60, true, false, BigBlast.None)]       // an ordinary round with blast
    [InlineData(ExplosionType.Missile, 3000, false, false, BigBlast.None)]    // a missile: heard elsewhere
    [InlineData(ExplosionType.BigShip, 800, false, true, BigBlast.Aleph)]
    [InlineData(ExplosionType.BigShip, 300, false, false, BigBlast.None)]     // a capital ship
    [InlineData(ExplosionType.SmallShip, 20, false, true, BigBlast.None)]     // a fighter beside the bombed aleph
    public void Only_the_largest_weapons_have_sounds_of_their_own(int type, float scale, bool round, bool atAleph, BigBlast expected) =>
        Assert.Equal(expected, BigBlastRules.Of(new ExplosionSoundEntity(type, 1, new Vector3(0, 0, 0), scale, round), atAleph));

    [Fact]
    public void The_build_up_starts_once_and_never_half_way()
    {
        Assert.False(BigBlastRules.ChargeDue(8));
        Assert.True(BigBlastRules.ChargeDue(6.05));
        Assert.False(BigBlastRules.ChargeDue(3));
        Assert.True(BigBlastRules.Volume(0) > 0.9f && BigBlastRules.Volume(6000) > 0.4f && BigBlastRules.Volume(20000) == 0);
    }

    [Fact]
    public void The_player_can_have_the_original_sounds_back()
    {
        Assert.True(new IntroPreferences().NewEffects);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<IntroPreferences>("{\"NewEffects\":false}")!.NewEffects);
    }

    [Fact]
    public void Every_sound_is_in_the_content_list()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AllegianceCore.slnx"))) root = Path.GetDirectoryName(root)!;
        string content = Path.Combine(root, "src", "Allegiance.ClientCore.MonoGame", "Content"), list = File.ReadAllText(Path.Combine(content, "Content.mgcb"));
        var files = Directory.GetFiles(Path.Combine(content, "Sounds"), "port_*.ogg");
        Assert.Equal(13, files.Length);
        Assert.All(files, f => Assert.Contains($"/build:Sounds/{Path.GetFileName(f)}", list));
    }
}
