using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.State;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>LA1 — the start window: presets, the saved window, which starts show it, and (on a GPU) the window itself.</summary>
[Collection("LiveNetwork")]
public sealed class LA1StartWindowTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "la1-" + Guid.NewGuid().ToString("N"))).FullName;
    private string Profile => Path.Combine(_dir, "player.json");
    public void Dispose() => Directory.Delete(_dir, true);

    // ── presets ─────────────────────────────────────────────────────────

    [Fact]
    public void Modern_and_Best_are_what_a_new_player_has()
    {
        var graphics = new UpscalingSettings();
        var prefs = new IntroPreferences();
        var visuals = prefs.Visuals ?? new VisualOptions();
        Assert.Equal(QualityPresets.Of(QualityPreset.Best), QualityState.From(graphics, visuals.IsOn(VisualFlags.ShipFullDetailKey)));
        Assert.Equal(QualityPreset.Best, QualityPresets.Which(QualityState.From(graphics, VisualFlags.Find(VisualFlags.ShipFullDetailKey)!.DefaultOn)));
        Assert.False(prefs.ClassicEffects);

        // Applying Best to a new profile changes no byte of either file.
        string before = JsonSerializer.Serialize(graphics);
        QualityPresets.Of(QualityPreset.Best).CopyTo(graphics);
        Assert.Equal(before, JsonSerializer.Serialize(graphics));
        // Modern is the look that changes no flag from its definition.
        var modern = WholeLooks.Of(WholeLook.New);
        Assert.All(VisualFlags.Definitions, flag => Assert.Equal(VisualOptions.DescribeValue(flag, new VisualOptions()), VisualOptions.DescribeValue(flag, modern.Visuals)));
        Assert.Equal((prefs.ClassicEffects, new LookState().Sky), (modern.ClassicEffects, modern.Sky));
    }

    [Fact]
    public void Every_preset_only_takes_away()
    {
        var best = QualityPresets.Of(QualityPreset.Best);
        Assert.Equal(best with { FullShipDetail = false }, QualityPresets.Of(QualityPreset.High));
        Assert.Equal(QualityPresets.Of(QualityPreset.High) with { TextureMemoryMib = TextureMemory.Automatic(0), Effects = EffectsDetail.Low }, QualityPresets.Of(QualityPreset.Medium));
        Assert.Equal(QualityPresets.Of(QualityPreset.Medium) with { HdTextures = false }, QualityPresets.Of(QualityPreset.Low));
        foreach (var preset in new[] { QualityPreset.Best, QualityPreset.High, QualityPreset.Medium, QualityPreset.Low })
        {
            // As the settings file keeps it: a preset has to be recognised at the next start.
            var graphics = new UpscalingSettings();
            QualityPresets.Of(preset).CopyTo(graphics);
            Assert.Equal(preset, QualityPresets.Which(QualityState.From(graphics, QualityPresets.Of(preset).FullShipDetail)));
        }
        Assert.Equal(QualityPreset.Own, QualityPresets.Which(best with { HdLighting = true }));
    }

    [Fact]
    public void An_own_mix_is_offered_only_while_there_is_one()
    {
        Assert.Equal(QualityPreset.Best, QualityPresets.Step(QualityPreset.Low, 1, false));
        Assert.Equal(QualityPreset.Own, QualityPresets.Step(QualityPreset.Low, 1, true));
        Assert.Equal(QualityPreset.Own, QualityPresets.Step(QualityPreset.Best, -1, true));
        Assert.Equal(QualityPreset.Low, QualityPresets.Step(QualityPreset.Best, -1, false));
    }

    // ── the profile ─────────────────────────────────────────────────────

    [Fact]
    public void An_existing_profile_gets_nothing_new()
    {
        new IntroPreferences { Pilot = "Old", MouseSensitivity = 0.4f }.Save(Profile);
        string text = File.ReadAllText(Profile);
        var names = JsonNode.Parse(text)!.AsObject().Select(p => p.Key).ToArray();
        Assert.DoesNotContain("Window", names); Assert.DoesNotContain("OwnQuality", names); Assert.DoesNotContain("SkipStartWindow", names);
        IntroPreferences.Load(Profile).Save(Profile);
        Assert.Equal(text, File.ReadAllText(Profile));
    }

    [Fact]
    public void The_choices_survive_the_file()
    {
        var window = new WindowChoice { Mode = WindowMode.Borderless, Width = 2560, Height = 1440, Monitor = 1 };
        var own = new QualityState { Effects = EffectsDetail.High, Antialiasing = Antialiasing.Msaa4, HdLighting = true };
        new IntroPreferences { Window = window, OwnQuality = own, SkipStartWindow = true }.Save(Profile);
        var read = IntroPreferences.Load(Profile);
        Assert.Equal((window, own, true), (read.Window, read.OwnQuality, read.SkipStartWindow));
    }

    [Fact]
    public void An_unknown_window_mode_loses_nothing_else()
    {
        new IntroPreferences { Pilot = "Keeps", Window = new() { Width = 1600, Height = 900 } }.Save(Profile);
        var json = JsonNode.Parse(File.ReadAllText(Profile))!;
        json["Window"]!["Mode"] = "Hologram";
        File.WriteAllText(Profile, json.ToJsonString());
        var read = IntroPreferences.Load(Profile);
        Assert.Equal(("Keeps", WindowMode.Window, 1600), (read.Pilot, read.Window!.Mode, read.Window.Width));
    }

    // ── which starts show it ────────────────────────────────────────────

    [Theory]
    [InlineData("", "", true)]
    [InlineData("", "HOME,ALLEGIANCE_ARTWORK_PATH,ALLEGIANCE_PLAYER_SETTINGS,ALLEGIANCE_KEYMAP", true)]
    [InlineData("--window 1920x1080", "", false)]
    [InlineData("--borderless", "", false)]
    [InlineData("--server 127.0.0.1", "", false)]
    [InlineData("allegiance://join/abc", "", false)]
    [InlineData("--whatever-comes-next", "", false)]
    [InlineData("", "ALLEGIANCE_BENCHMARK", false)]
    [InlineData("", "ALLEGIANCE_SOMETHING_NEW", false)]
    [InlineData("--start-window", "", true)]
    [InlineData("--start-window --window 1920x1080", "", true)]
    [InlineData("--safe-settings", "", true)]
    public void Only_a_plain_start_shows_it(string arguments, string environment, bool shows)
    {
        string[] args = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rules = StartRules.Take(ref args, environment.Split(',', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(shows, rules.Shows(switchedOff: false));
        Assert.DoesNotContain(StartRules.AskFor, args); Assert.DoesNotContain(StartRules.Safe, args);
    }

    [Fact]
    public void Do_not_show_again_counts_unless_it_is_asked_for()
    {
        string[] none = [], asked = [StartRules.AskFor], safe = [StartRules.Safe];
        Assert.False(StartRules.Take(ref none, []).Shows(true));
        Assert.True(StartRules.Take(ref asked, []).Shows(true));
        Assert.True(StartRules.Take(ref safe, []).Shows(true));
    }

    [Fact]
    public void Tests_and_tools_that_make_the_game_themselves_do_not_get_it()
    {
        var options = new Game1.LaunchOptions();
        Assert.False(options.StartWindow); Assert.False(options.SafeSettings); Assert.Null(options.Window);
    }

    // ── windows and monitors ────────────────────────────────────────────

    private static readonly MonitorInfo Wide = new("Wide", 0, 0, new(5120, 2160), [new(640, 480), new(1920, 1080), new(5120, 2160)]);
    private static readonly MonitorInfo Small = new("Small", 5120, 0, new(1366, 768), [new(1366, 768), new(1280, 720)]);
    private static WindowChoice Choice(WindowMode mode, int width, int height, int monitor = 0) => new() { Mode = mode, Width = width, Height = height, Monitor = monitor };

    [Fact]
    public void A_choice_always_ends_at_something_that_can_be_shown()
    {
        MonitorInfo[] both = [Wide, Small];
        Assert.Equal(Choice(WindowMode.Window, 1920, 1080), WindowRules.Fit(Choice(WindowMode.Window, 1920, 1080, 7), both));          // that monitor is gone
        Assert.Equal(Choice(WindowMode.Window, 1366, 768, 1), WindowRules.Fit(Choice(WindowMode.Window, 1920, 1080, 1), both));        // too large
        Assert.Equal(Choice(WindowMode.Window, 1280, 720), WindowRules.Fit(Choice(WindowMode.Window, -5, 90_000, -3), both));          // nonsense
        Assert.Equal(Choice(WindowMode.FullScreen, 5120, 2160), WindowRules.Fit(Choice(WindowMode.FullScreen, 1234, 777), both));      // no such mode
        Assert.Equal(Choice(WindowMode.FullScreen, 1920, 1080), WindowRules.Fit(Choice(WindowMode.FullScreen, 1920, 1080), both));
        Assert.Equal(Choice(WindowMode.Borderless, 1366, 768, 1), WindowRules.Fit(Choice(WindowMode.Borderless, 800, 600, 1), both));
        Assert.Equal(Choice(WindowMode.Window, 1920, 1080), WindowRules.Fit(Choice(WindowMode.Window, 1920, 1080), []));               // nobody tells the monitors
    }

    [Fact]
    public void Stepping_goes_through_every_size_and_comes_back()
    {
        MonitorInfo[] both = [Wide, Small];
        foreach (var mode in Enum.GetValues<WindowMode>())
            for (int monitor = 0; monitor < 2; monitor++)
            {
                var sizes = WindowRules.Sizes(mode, both[monitor]);
                Assert.All(sizes, s => Assert.True(s.Width >= 800 && s.Height >= 600 && s.Width <= both[monitor].Desktop.Width));
                var start = Choice(mode, sizes[0].Width, sizes[0].Height, monitor);
                var now = start;
                for (int i = 0; i < sizes.Count; i++) { now = WindowRules.StepSize(now, 1, both); Assert.Equal(now, WindowRules.Fit(now, both)); }
                Assert.Equal(start, now);
            }
        // A size the player pulled lies between two of the list.
        Assert.Equal(1366, WindowRules.StepSize(Choice(WindowMode.Window, 1300, 700), 1, both).Width);
        Assert.Equal(1280, WindowRules.StepSize(Choice(WindowMode.Window, 1300, 700), -1, both).Width);
        // From a full 5120x2160 back to a window that leaves room for its title.
        Assert.Equal(Choice(WindowMode.Window, 1280, 720), WindowRules.StepMode(Choice(WindowMode.FullScreen, 5120, 2160), 1, both));
        Assert.Equal(Choice(WindowMode.Borderless, 1366, 768, 1), WindowRules.StepMonitor(Choice(WindowMode.Borderless, 5120, 2160), 1, both));
    }

    // ── the model ───────────────────────────────────────────────────────

    [Fact]
    public void The_question_answers_itself_after_fifteen_seconds()
    {
        var model = new StartWindowModel();
        model.Ask(WindowChoice.Default, true, 100);
        Assert.Equal((true, 1, 15), (model.Asking, model.Selected, model.SecondsLeft(100)));   // "Go back" is selected
        Assert.False(model.Expired(114.9)); Assert.True(model.Expired(115));
        model.Answered();
        Assert.False(model.Expired(1000));
    }

    [Theory]
    [InlineData(800, 600)] [InlineData(1280, 720)] [InlineData(1920, 1080)] [InlineData(1080, 1920)] [InlineData(5120, 2160)]
    public void The_selected_row_is_always_in_the_picture_and_under_the_pointer(int width, int height)
    {
        float scale = StartWindowModel.Scale(width, height), w = width / scale, h = height / scale;
        var model = new StartWindowModel();
        foreach (int i in Enumerable.Range(0, 60).Concat(Enumerable.Range(0, 60).Reverse()))
        {
            model.Select(i, 60);
            var (first, count) = model.Window(60, h);
            Assert.InRange(i, first, first + count - 1);
            var row = StartWindowModel.RowPlace(i - first, w);
            Assert.True(row.X >= 0 && row.Right <= w && row.Bottom <= h - 88);
            Assert.Equal(i, model.Hit(row.CenterX, row.CenterY, 60, w, h));
        }
        Assert.Equal(0, StartWindowModel.PercentAt(StartWindowModel.Bar(0, w).X, w, false));
        Assert.Equal(100, StartWindowModel.PercentAt(w * 2, w, true));
        Assert.Null(StartWindowModel.PercentAt(StartWindowModel.RowPlace(0, w).X, w, false));
    }

    [Fact]
    public void A_menu_line_is_split_into_name_value_and_explanation()
    {
        var row = StartRow.FromMenu("New sun: on - a sun with a corona", "a sun with a corona", _ => { });
        Assert.Equal(("New sun", "on", "a sun with a corona", false), (row.Label, row.Value, row.Detail, row.Button));
        Assert.True(StartRow.FromMenu("Music Volume Up", null, _ => { }).Button);
    }

    // ── the window itself ───────────────────────────────────────────────

    /// <summary>The real client: every row by keys, pointer and pad, the files, the question, the next start, safe settings.</summary>
    [Trait("Requires", "Gpu")]
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public async Task The_start_window_works_in_the_real_client()
    {
        Require.Artwork();
        string repo = Repo();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/la1-start-proof/bin/Debug/net10.0/la1-start-proof.dll"));
        start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null"; start.Environment["SDL_AUDIODRIVER"] = "dummy";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(240));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("LA1 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("LA1_PASS", output);
    }

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }
}
