using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>LA1 — the menus follow the window's height. What is drawn and clicked at each size is checked by <c>la1-start-proof check</c>
/// (<see cref="LA1StartWindowTests"/>).</summary>
public class MenuZoomTests
{
    [Theory]
    [InlineData(800, 600, 1f)]
    [InlineData(1024, 768, 1f)]
    [InlineData(1280, 720, 1f)]
    [InlineData(1920, 1080, 1f)]
    [InlineData(5120, 1080, 1f)]
    [InlineData(2560, 1440, 4 / 3f)]
    [InlineData(3840, 2160, 2f)]
    [InlineData(5120, 2160, 2f)]
    [InlineData(7680, 4320, 2f)]      // no sharp font beyond that
    [InlineData(1440, 2560, 1.125f)]  // upright: the width decides
    [InlineData(1000, 3000, 1f)]
    public void The_size_follows_the_height_and_leaves_enough_width(int width, int height, float zoom)
    {
        Assert.Equal(zoom, MenuZoom.For(width, height), 4);
        var page = MenuZoom.Page(new Viewport(0, 0, width, height), zoom);
        Assert.True(page.Width >= Math.Min(width, 1280) && page.Height >= Math.Min(height, 1080), $"{page.Width}x{page.Height}");
        Assert.InRange(page.Width * zoom, width, width + zoom);
        Assert.InRange(page.Height * zoom, height, height + zoom);
    }

    [Theory]
    [InlineData(1024, 768)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3840, 2160)]
    [InlineData(5120, 2160)]
    public void Every_row_has_its_place_in_the_window_and_under_the_mouse(int width, int height)
    {
        float zoom = MenuZoom.For(width, height);
        var page = MenuZoom.Page(new Viewport(0, 0, width, height), zoom);
        foreach (int count in new[] { 1, 6, 14, 17 })
        {
            var rows = IntroLayout.Compute(page.Width, page.Height, count).Rows;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                Assert.True(row.X >= 0 && row.Y >= 0 && row.Right * zoom <= width && row.Bottom * zoom <= height, $"row {i} of {count}: {row}");
                var mouse = Game1.OnPage(new MouseState((int)(row.CenterX * zoom), (int)(row.CenterY * zoom), 7, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released), zoom);
                Assert.Equal(i, IntroScreenModel.HitRow(rows, mouse.X, mouse.Y));
                Assert.Equal((ButtonState.Pressed, 7), (mouse.LeftButton, mouse.ScrollWheelValue));
            }
        }
        Assert.True(PreFlightTapsFit(page), "the tap targets of the team lobby");

        static bool PreFlightTapsFit(Viewport page)
        {
            var ready = PreFlightTaps.ReadyToggleRect(page.Width, page.Height);
            return ready.X >= 0 && ready.Y >= 0 && ready.X + ready.Width <= page.Width && ready.Y + ready.Height <= page.Height;
        }
    }

    [Fact]
    public void Only_a_page_is_enlarged_and_what_is_around_it_never()
    {
        Assert.Equal(1f, MenuZoom.Now);
        using (MenuZoom.Use(2f))
        {
            Assert.Equal(2f, MenuZoom.Now);
            using (MenuZoom.Use(1f)) Assert.Equal(1f, MenuZoom.Now);
            Assert.Equal(2f, MenuZoom.Now);
        }
        Assert.Equal(1f, MenuZoom.Now);
    }

    /// <summary>A raw call in one of these files would be drawn at the old size, and clicked somewhere else.</summary>
    [Fact]
    public void Pages_draw_through_the_helpers()
    {
        string root = Path.Combine(RepositoryRoot(), "src/Allegiance.ClientCore.Game");
        foreach (string file in new[] { "Rendering/Screens/IntroScreenPainter.cs", "Rendering/Screens/PanelScreenPainter.cs", "Rendering/Jet/JetVectorPainter.cs",
            "Rendering/CareerScreenRenderer.cs", "Rendering/KeyBindingRenderer.cs", "Rendering/HelpOverlayRenderer.cs", "Rendering/CreditsOverlayRenderer.cs",
            "Rendering/SideSelectOverlayRenderer.cs", "Rendering/ReadyCheckOverlayRenderer.cs", "Rendering/ConnectionLostScreenRenderer.cs", "Rendering/TeamPaneRenderer.cs",
            "Game1.IntroScreen.cs", "Game1.IntroMenu.cs", "Game1.OptionsMenu.cs", "Game1.QuickPlay.cs", "Game1.Slideshow.cs", "Game1.GpuBudget.cs", "Game1.LookPacks.cs",
            "Game1.Benchmark.cs", "Game1.BenchmarkSharing.cs", "Game1.Session.cs" })
        {
            string text = File.ReadAllText(Path.Combine(root, file));
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(_sb|sb|_batch|_spriteBatch)\.(Begin|DrawString)\("), file);
        }
    }

    [Fact]
    public void The_sky_sways_slowly_and_never_shows_its_sun()
    {
        var look = Rendering.Sky.SectorLook.From(Game1.MenuSector);
        var sun = new Vector3(look.SunDirection.X, look.SunDirection.Y, look.SunDirection.Z);
        Vector3 Ahead(double seconds) => Matrix.Invert(Game1.MenuSkyView(Game1.ComputedCloud, seconds)).Forward;
        // 53 degrees from the middle to the corner of a window 21:9 wide.
        for (int s = 0; s < 600; s++)
        {
            Assert.True(Vector3.Dot(Ahead(s), sun) < MathF.Cos(MathHelper.ToRadians(65f)), $"the sun comes into view after {s} s: {Vector3.Dot(Ahead(s), sun)}");
            Assert.True(Vector3.Dot(Ahead(s), Ahead(s + 1)) > MathF.Cos(MathHelper.ToRadians(0.4f)), "too fast to read before it");
        }
    }

    [Fact]
    public void The_texture_memory_row_says_the_rest_beside_the_value()
    {
        Assert.Equal(("Automatic (2048 MB)", "100 MB in use"), TextureMemory.Row(null, 0, 2048L << 20, 100L << 20));
        Assert.Equal(("1024 MB", "0 MB in use"), TextureMemory.Row(null, 1024, 1024L << 20, 0));
        Assert.Equal(("700 MB", "set by ALLEGIANCE_HD_TEXTURE_MIB; 0 MB in use"), TextureMemory.Row("700", 1024, 700L << 20, 0));
    }

    private static string RepositoryRoot()
    {
        string? at = AppContext.BaseDirectory;
        while (at is not null && !Directory.Exists(Path.Combine(at, "src/Allegiance.ClientCore.Game"))) at = Path.GetDirectoryName(at);
        return at ?? throw new DirectoryNotFoundException("no repository above the tests");
    }
}
