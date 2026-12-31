using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

public class MenuPictureTests
{
    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(1920, 1080)]
    [InlineData(5120, 2160)]   // wider than the picture
    [InlineData(1280, 1024)]   // narrower
    [InlineData(1081, 1920)]
    public void The_picture_covers_the_window_and_keeps_its_shape(int width, int height)
    {
        Rectangle r = Game1.MenuPictureCover(width, height, 3840, 2160);
        Assert.True(r.Left <= 0 && r.Top <= 0 && r.Right >= width && r.Bottom >= height, r.ToString());
        Assert.Equal(16 / 9f, r.Width / (float)r.Height, 2);
        Assert.InRange(r.Center.X, width / 2 - 1, width / 2 + 1);
        Assert.InRange(r.Center.Y, height / 2 - 1, height / 2 + 1);
        Assert.True(r.Width <= width + 1 || r.Height <= height + 1);
    }

    [Theory]
    [InlineData(true, true, true, false, "OwnPicture")]
    [InlineData(true, true, false, false, "OwnPicture")]   // the player's own does not depend on the switch
    [InlineData(false, true, true, false, "ShippedPicture")]
    [InlineData(false, true, false, false, "Sky")]   // switched off, or the original's look
    [InlineData(false, false, true, false, "Sky")]   // the file is gone
    [InlineData(false, true, true, true, "Sky")]   // a headset
    public void The_players_picture_comes_first_then_the_games_then_the_sky(bool own, bool shipped, bool on, bool headset, string expected)
        => Assert.Equal(expected, Game1.MenuBackOf(own, shipped, on, headset).ToString());

    [Fact]
    public void The_games_picture_is_beside_the_game()
    {
        using var file = File.OpenRead(Game1.ShippedMenuPicturePath);
        Assert.Equal((0xFF, 0xD8), (file.ReadByte(), file.ReadByte()));   // a JPEG
    }

    /// <summary>The ship and the bright middle of the aleph, in parts of the picture.</summary>
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(5120, 2160)]
    [InlineData(3440, 1440)]
    public void Ship_and_aleph_stay_in_a_wide_window(int width, int height)
    {
        Rectangle r = Game1.MenuPictureCover(width, height, 3840, 2160);
        foreach (var (x, y) in new[] { (.03f, .38f), (.35f, .83f), (.67f, .13f), (.99f, .73f) })
        {
            Assert.InRange(r.X + x * r.Width, 0, width);
            Assert.InRange(r.Y + y * r.Height, 0, height);
        }
    }
}
