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
}
