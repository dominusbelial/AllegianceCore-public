using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA030 — a stereo frame's HUD image is 1280 by 720 at every window
/// size, so Classic keeps its zones, and every pointer is read in that image's
/// pixels. The last test runs the real game through its VR path.</summary>
public sealed class MA030VrHudAnySizeTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    /// <summary>What the base commit (5281669f4) placed for a 1280 by 720 image.</summary>
    public static TheoryData<string, int, int, int, int, float, float, float, float, float> BasePlacements => new()
    {
        { "target notices", 481, 389, 318, 142, -23.903954f, -9.588592f, 23.562832f, 29.955227f, 1f },
        { "comms", 400, 0, 480, 310, -9.408524f, 12.19957f, 16f, 29.955227f, 1f },
        { "port lines", 0, 418, 256, 268, 12.379639f, 23.903955f, 17.890709f, 29.955227f, 1f },
        { "target", 481, 531, 318, 189, -14f, 14f, -40.64151f, -24f, 1.9559407f },
        { "minimap", 933, 490, 333, 217, -40.174057f, -25.183441f, -33.76866f, -24f, 1f },
        { "location", 1080, 30, 200, 76, -25.003374f, -16.000002f, -27.421282f, -24f, 1f },
        { "orders and badges", 0, 24, 330, 172, -38.23833f, -23.382767f, -41.781662f, -34.03876f, 1f },
        { "camera", 0, 686, 160, 34, -23.2027f, -16.000002f, -35.569336f, -34.03876f, 1f },
        { "systems", 882, 120, 398, 267, 19.646366f, 37.56308f, -36.0195f, -24f, 1f },
        { "systems low", 801, 387, 479, 99, 16f, 37.56308f, -40.47617f, -36.0195f, 1f },
    };

    [Theory]
    [MemberData(nameof(BasePlacements))]
    public void The_accepted_placements_are_the_base_commits(string name, int x, int y, int width, int height,
        float left, float right, float bottom, float top, float scale)
    {
        var placements = VrHudZones.ClassicLayout(VrHudZones.ImageWidth, VrHudZones.ImageHeight, out var reason);
        Assert.True(placements is not null, reason);
        Assert.Equal(BasePlacements.Count, placements!.Count);
        var p = Assert.Single(placements, p => p.Cutout.Name == name);
        Assert.Equal(new Rectangle(x, y, width, height), p.Cutout.Source);
        Assert.Equal(left, p.Where.Left, 4);
        Assert.Equal(right, p.Where.Right, 4);
        Assert.Equal(bottom, p.Where.Bottom, 4);
        Assert.Equal(top, p.Where.Top, 4);
        Assert.Equal(scale, p.Scale, 4);
    }

    public static TheoryData<int, int> Windows => new()
    {
        { 800, 480 }, { 1024, 768 }, { 1280, 720 }, { 1366, 768 }, { 1920, 1080 }, { 1920, 1200 },
        { 2560, 1440 }, { 3440, 1440 }, { 3840, 2160 },
    };

    [Theory]
    [MemberData(nameof(Windows))]
    public void The_window_is_stretched_over_the_whole_hud_image(int width, int height)
    {
        Assert.Equal(Vector2.Zero, VrScreenPointer.OnHudImage(Vector2.Zero, width, height));
        var middle = VrScreenPointer.OnHudImage(new Vector2(width / 2f, height / 2f), width, height);
        Assert.Equal(640f, middle.X, 3);
        Assert.Equal(360f, middle.Y, 3);
        var last = VrScreenPointer.OnHudImage(new Vector2(width - 1, height - 1), width, height);
        Assert.InRange(last.X, 1278f, 1279.99f);
        Assert.InRange(last.Y, 718f, 719.99f);
        // A point off the window stays off the image.
        Assert.True(VrScreenPointer.OnHudImage(new Vector2(-1, height), width, height) is { X: < 0f, Y: >= 720f });
    }

    [Fact]
    public void A_window_of_the_images_own_size_and_a_minimised_one_leave_the_point_alone()
    {
        foreach (var at in new[] { new Vector2(0, 0), new Vector2(17, 401), new Vector2(1279, 719) })
        {
            Assert.Equal(at, VrScreenPointer.OnHudImage(at, 1280, 720));
            Assert.Equal(at, VrScreenPointer.OnHudImage(at, 0, 0));
        }
    }

    [Fact]
    public void The_mouse_keeps_its_buttons_and_wheels_on_the_hud_image()
    {
        var mouse = new MouseState(1919, 1079, 240, ButtonState.Pressed, ButtonState.Released, ButtonState.Pressed,
            ButtonState.Released, ButtonState.Pressed, 120);
        var map = typeof(Game1).GetMethod("OnHudImage", Private)!;
        Assert.Equal(new MouseState(1279, 719, 240, ButtonState.Pressed, ButtonState.Released, ButtonState.Pressed,
            ButtonState.Released, ButtonState.Pressed, 120), (MouseState)map.Invoke(null, [mouse, 1920, 1080])!);
        // Left of the window stays left of it, not on the first column.
        var outside = new MouseState(-1, 5, 0, default, default, default, default, default);
        Assert.Equal(-1, ((MouseState)map.Invoke(null, [outside, 1920, 1080])!).X);
    }

    /// <summary>The game's own pointer after a stereo frame. It is given no
    /// graphics device, so reading the window's size here would throw.</summary>
    [Theory]
    [InlineData(640, 100)]
    [InlineData(40, 360)]
    [InlineData(1270, 700)]
    public void The_games_pointer_after_a_stereo_frame_is_in_the_hud_images_pixels(int x, int y)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        var (tl, tr, bl, _) = VrScreenPointer.ModalCorners(1280, 720);
        var host = new VrFrameSinkHost(new Pacing(), _ => { });
        host.Attach(new Sink
        {
            Controllers = VrControllerState.None with
            {
                AimValid = true, Select = true,
                AimDirection = Vector3.Normalize(tl + (tr - tl) * ((x + .5f) / 1280f) + (bl - tl) * ((y + .5f) / 720f)),
            }
        });
        typeof(Game1).GetField("_vrHost", Private)!.SetValue(game, host);
        typeof(Game1).GetField("_dockedActive", Private)!.SetValue(game, true);
        typeof(Game1).GetField("_vrEyesDrawn", Private)!.SetValue(game, true);
        var viewport = (Viewport)typeof(Game1).GetProperty("HudViewport", Private)!.GetValue(game)!;
        Assert.Equal((1280, 720), (viewport.Width, viewport.Height));
        var mouse = (MouseState?)typeof(Game1).GetMethod("ReadVrPointerMouse", Private)!.Invoke(game, null);
        Assert.Equal((x, y, ButtonState.Pressed), (mouse!.Value.X, mouse.Value.Y, mouse.Value.LeftButton));
    }

    /// <summary>The wiring, in the real game with a fake headset: at each window
    /// size the zones are used and are the same, the same elements show, the HUD's
    /// targets are kept, menus open whole, the controller's ray hits what it points
    /// at, and everything is released with the headset. The proof prints each miss.</summary>
    [SkippableTheory, Trait("Requires", "Gpu"), Trait("Requires", "Artwork"), Trait("Tier", "Live")]
    [InlineData("1280x720,800x480,1366x768,1920x1080")]
    [InlineData("1280x720,2560x1440,3440x1440,1024x768")]
    [InlineData("1920x1080,1280x720,1920x1200,3840x2160")]
    public async Task The_game_shows_classic_in_its_zones_at_every_window_size(string sizes)
    {
        Require.Artwork();
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var output = Directory.CreateTempSubdirectory("ma030-");
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                WorkingDirectory = repo!.FullName, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { Path.Combine(repo.FullName, "tools", "ma030-vr-hud-proof", "bin", configuration, "net10.0",
                    "ma030-vr-hud-proof.dll"), output.FullName, "--sizes", sizes }
            };
            start.Environment["SDL_VIDEODRIVER"] = "offscreen";
            start.Environment["ALSOFT_DRIVERS"] = "null";
            start.Environment["LIBGL_ALWAYS_SOFTWARE"] = "1";
            using var child = Process.Start(start)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { child.Kill(true); Assert.Fail("VR HUD proof timed out"); }
            string log = await stdout + await stderr;
            Require.GraphicsDevice(log);
            Assert.True(child.ExitCode == 0, log);
            Assert.Contains("MA030_PASS", log);
            Assert.DoesNotContain("HUD zones do not hold", log);
        }
        finally { output.Delete(true); }
    }

    private sealed class Pacing : IVrPacingTarget
    {
        public bool FixedTimeStep { get; set; } = true;
        public TimeSpan InactiveSleep { get; set; } = TimeSpan.FromMilliseconds(20);
        public void DisableVsync() { }
    }

    private sealed class Sink : IVrFrameSink
    {
        public VrControllerState Controllers { get; set; } = VrControllerState.None;
        public bool Failed => false;
        public VrStereoFrame? BeginFrame() => null;
        public void SubmitFrame(int backBufferWidth, int backBufferHeight, VrEyeImages eyes) { }
        public void Dispose() { }
    }
}
