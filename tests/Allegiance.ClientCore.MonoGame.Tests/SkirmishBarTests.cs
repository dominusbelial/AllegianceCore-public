using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>CH1 — the skirmish line at the top covers nothing: not the chat, not a page, and SYSTEMS does not cover ROLL.</summary>
[Collection("LiveNetwork")]
public sealed class SkirmishBarTests
{
    public static TheoryData<int> Widths => [800, 1024, 1280, 1600, 1920, 2560, 3650, 3840, 5120];

    [Theory, MemberData(nameof(Widths))]
    public void Over_the_view_it_ends_before_the_chat(int width)
    {
        float end = SkirmishBarLayout.Left + SkirmishBarLayout.Room(width, across: false);
        Assert.True(end < ChatPaneLayout.Left(width), $"{end} at {width}");
        for (float text = 100; text < 6000; text += 50)
        {
            if (SkirmishBarLayout.OneRowScale(text, width, across: false) is not { } scale) continue;
            Assert.InRange(scale, SkirmishBarLayout.LeastScale, 1f);
            Assert.True(text * scale <= SkirmishBarLayout.Room(width, false) + 0.01f);
        }
    }

    [Theory, MemberData(nameof(Widths))]
    public void Over_a_page_it_is_always_one_row_of_the_window(int width)
    {
        for (float text = 100; text < 20000; text += 100)
            Assert.True(text * SkirmishBarLayout.OneRowScale(text, width, across: true)!.Value <= width - 2 * SkirmishBarLayout.Left + 0.01f);
        Assert.Equal(width - 2 * SkirmishBarLayout.Left, SkirmishBarLayout.Room(width, across: true));
    }

    [Fact]
    public void Its_height_holds_all_its_rows()
    {
        Assert.Equal(SkirmishBarLayout.OneRow, SkirmishBarLayout.Height(1, 14f));
        for (int rows = 2; rows < 6; rows++) Assert.True(SkirmishBarLayout.Height(rows, 14.4f) >= 6 + rows * 14.4f);
    }

    [Fact]
    public void A_page_below_it_is_clicked_where_it_is_drawn()
    {
        MouseState At(int x, int y) => new(x, y, 7, ButtonState.Pressed, ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Assert.Equal((100, 170), (Game1.OnPage(At(100, 200), 1f, 30).X, Game1.OnPage(At(100, 200), 1f, 30).Y));
        Assert.Equal((50, 85), (Game1.OnPage(At(100, 200), 2f, 30).X, Game1.OnPage(At(100, 200), 2f, 30).Y));
        Assert.Equal(-1, Game1.OnPage(At(100, 29), 2f, 30).Y);   // on the line, not on the page
        Assert.Equal(ButtonState.Pressed, Game1.OnPage(At(1, 1), 1f, 30).LeftButton);
        Assert.Equal(At(100, 200), Game1.OnPage(At(100, 200), 1f));
    }

    /// <summary>The real client with an offline battle, in both HUDs: the view, the hangar and every page and pane.</summary>
    [Trait("Tier", "Live")] // Starts the real client; longer than the Fast tier allows.
    [SkippableTheory, Trait("Requires", "Gpu"), Trait("Requires", "Artwork")]
    [InlineData("800x600")]
    [InlineData("1280x720")]
    [InlineData("1920x1080")]
    [InlineData("3290x1850")]   // here ROLL lay inside SYSTEMS
    public async Task Nothing_lies_under_it_in_the_real_client(string size)
    {
        Require.Artwork();
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo is not null && !File.Exists(Path.Combine(repo.FullName, "AllegianceCore.slnx"))) repo = repo.Parent;
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string pictures = Directory.CreateTempSubdirectory("ch1-overlaps-").FullName;
        try
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo!.FullName,
                ArgumentList = { Path.Combine(repo.FullName, "tools", "ch1-classic-hud-proof", "bin", configuration, "net10.0", "ch1-classic-hud-proof.dll"),
                    pictures, "--size", size, "--overlaps" },
            };
            start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null"; start.Environment["SDL_AUDIODRIVER"] = "dummy";
            using var child = Process.Start(start)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(400));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { child.Kill(true); Assert.Fail("the overlap check timed out"); }
            string log = await stdout + await stderr;
            Require.GraphicsDevice(log);
            string failed = string.Join('\n', log.Split('\n').Where(l => l.Contains("CHECK_FAILED")));
            Assert.True(failed.Length == 0, failed);
            Assert.True(child.ExitCode == 0 && log.Contains("CH1_PASS"), log);
        }
        finally { Directory.Delete(pictures, true); }
    }
}
