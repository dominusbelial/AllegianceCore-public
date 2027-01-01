using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.MonoGame.Vr;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.Vr;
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
        Assert.DoesNotContain("Window", names); Assert.DoesNotContain("OwnQuality", names); Assert.DoesNotContain("SkipStartWindow", names); Assert.DoesNotContain("LauncherTheme", names);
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
    public void Asked_for_VR_the_game_starts_at_once_and_wins_over_the_saved_switch()
    {
        StartRules Rules(params string[] args) => StartRules.Take(ref args, ["ALLEGIANCE_VR", "ALLEGIANCE_OPENXR_LOADER"]);
        // As before: --vr goes straight to the headset. Only who also asks for the start window gets it, and VR then waits for Play.
        Assert.False(Rules().ShowsBefore(vrAsked: true, false));
        Assert.True(Rules(StartRules.AskFor).ShowsBefore(true, false));
        Assert.True(Rules().ShowsBefore(false, false)); Assert.False(Rules().ShowsBefore(false, switchedOff: true));
        foreach (bool asked in new[] { false, true })
            foreach (bool saved in new[] { false, true })
            {
                Assert.Equal(asked || saved, Rules().VrAtOnce(asked, saved, startWindow: false, possible: true));
                Assert.Equal(asked, Rules().VrAtOnce(asked, saved, false, possible: false));
                Assert.False(Rules().VrAtOnce(asked, saved, startWindow: true, true));
                Assert.False(Rules(StartRules.Safe).VrAtOnce(asked, saved, false, true));
            }
        Assert.False(new IntroPreferences().VrHeadset);
    }

    [Fact]
    public void The_look_for_VR_reads_what_the_headsets_software_registered_and_tells_the_truth()
    {
        string File_(string name, string text) { string path = Path.Combine(_dir, name); File.WriteAllText(path, text); return path; }
        string library = File_("libruntime.so", "");
        string named = File_("a.json", """{"file_format_version":"1.0.0","runtime":{"name":"Monado","library_path":"./libruntime.so"}}""");
        string nameless = File_("steamxr.json", JsonSerializer.Serialize(new { runtime = new { library_path = library } }));
        string gone = File_("gone.json", """{"runtime":{"name":"Gone","library_path":"./not-there.so"}}""");
        string broken = File_("broken.json", "{");
        Assert.Equal("Monado", OpenXrProbe.Runtime([Path.Combine(_dir, "none.json"), broken, gone, named, nameless]));
        Assert.Equal("SteamVR", OpenXrProbe.Runtime([nameless]));
        Assert.Null(OpenXrProbe.Runtime([gone, broken, File_("list.json", "[]"), File_("empty.json", "{}")]));
        Assert.Equal(["/x/own.json"], OpenXrProbe.Manifests(n => n == OpenXrProbe.RuntimeVariable ? "/x/own.json" : null));
        if (OperatingSystem.IsLinux())
        {
            var places = OpenXrProbe.Manifests(n => n switch { "HOME" => "/h", "XDG_CONFIG_DIRS" => "/one:/two", _ => null });
            Assert.StartsWith("/h/.config/openxr/1/active_runtime.", places[0]);
            Assert.Equal(["/h/.config", "/one", "/two", "/usr/local/etc", "/etc"], places.Select(p => p[..p.IndexOf("/openxr/1/")]).Distinct());
            Assert.StartsWith("/c/openxr/1/", OpenXrProbe.Manifests(n => n switch { "HOME" => "/h", "XDG_CONFIG_HOME" => "/c", _ => null })[0]);
        }
        Assert.StartsWith("no VR software found", new VrSoftware(true, "x", null).Describe());
        Assert.StartsWith("ready: Monado", new VrSoftware(true, "x", "Monado").Describe());
        Assert.Contains("openxr_loader.dll", new VrSoftware(false, "openxr_loader.dll", "SteamVR").Describe());
    }

    [Fact]
    public void Tests_and_tools_that_make_the_game_themselves_do_not_get_it()
    {
        var options = new Game1.LaunchOptions();
        Assert.False(options.StartWindow); Assert.False(options.SafeSettings); Assert.False(options.DefaultWindow); Assert.Null(options.Window);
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
    public void Without_a_choice_the_game_is_borderless_on_the_launchers_monitor()
    {
        MonitorInfo[] both = [Wide, Small];
        Assert.Equal(Choice(WindowMode.Borderless, 5120, 2160), WindowRules.Default(both, 0));
        Assert.Equal(Choice(WindowMode.Borderless, 1366, 768, 1), WindowRules.Default(both, 1));
        Assert.Equal(WindowChoice.Safe, WindowRules.Default([], 0));   // nobody tells the monitors
        Assert.Equal(Choice(WindowMode.Window, 1280, 720), WindowChoice.Safe);
    }

    [Fact]
    public void Only_a_frameless_window_of_the_monitors_size_covers_the_desktop()
    {
        MonitorInfo[] both = [new("side", 5120, 0, new(1366, 768), []), new("main", 0, 0, new(5120, 2160), [])];
        Assert.Equal(new WindowChoice { Mode = WindowMode.Borderless, Width = 5120, Height = 2160, Monitor = 1 }, WindowRules.Covers(new() { Width = 5120, Height = 2160 }, both));
        Assert.Null(WindowRules.Covers(new() { Width = 3840, Height = 2160 }, both));   // a recording as high as the screen
        Assert.Null(WindowRules.Covers(new() { Width = 1366, Height = 768 }, both));
        Assert.Null(WindowRules.Covers(new() { Width = 5120, Height = 2160 }, []));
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

    [Fact]
    public void A_single_size_has_no_arrows_and_the_line_below_says_what_to_do()
    {
        WindowChoice? chosen = null;
        StartRow Row(WindowMode mode, MonitorInfo monitor, int w, int h) => WindowRules.SizeRow(Choice(mode, w, h), [monitor], c => chosen = c);
        var whole = Row(WindowMode.Borderless, Wide, 5120, 2160);
        Assert.Equal((true, "5120 x 2160 (your monitor)", "Borderless always fills the monitor. For another size choose Full screen or In a window."), (whole.Fixed, whole.Value, whole.Detail));
        whole.Change(1); Assert.Null(chosen);
        var item = new LauncherItem(ItemKind.Fixed, new(0, 0, 400, 30), whole);
        Assert.False(item.Steps);
        // The monitor itself has only one: Full screen says so, a window has more.
        var one = new MonitorInfo("one", 0, 0, new(1920, 1080), [new(1920, 1080)]) { Reported = 3 };
        Assert.True(Row(WindowMode.FullScreen, one, 1920, 1080) is { Fixed: true, Detail: "The monitor offers no other size for Full screen. For another size choose In a window." });
        var window = Row(WindowMode.Window, one, 1280, 720);
        Assert.False(window.Fixed); window.Change(1); Assert.Equal(1366, chosen!.Width);
        Assert.False(Row(WindowMode.Borderless, MonitorInfo.Unknown, 1280, 720).Fixed);   // nothing is known: every size can be tried
        Assert.Equal(["[window] monitor 1: 1920x1080, SDL reports 3 modes; 1 sizes for Full screen"], WindowRules.Report([one]));
    }

    // ── the launcher ────────────────────────────────────────────────────

    [Theory]
    [InlineData(1280, 720, 1f, 1f)] [InlineData(1280, 720, 2f, 1f)] [InlineData(1366, 768, 1.25f, 1f)] [InlineData(1920, 1080, 1.25f, 1.25f)] [InlineData(1920, 1080, 2f, 1.5f)]
    [InlineData(2560, 1440, 1.5f, 1.5f)] [InlineData(3840, 2160, 2f, 2f)] [InlineData(5120, 2160, 1f, 1f)] [InlineData(5120, 2160, 3f, 3f)] [InlineData(5120, 2160, 1.7f, 1.5f)] [InlineData(5120, 2160, 0f, 1f)]
    public void The_launcher_is_a_moderate_window_that_fits(int width, int height, float desktop, float scale)
    {
        var (found, size) = LauncherWindow.For(desktop, new("", 0, 0, new(width, height), []));
        Assert.Equal(scale, found);
        Assert.True(size.Width < width && size.Height <= height - 80, size.ToString());
        Assert.True(size.Width / found >= LauncherWindow.LeastWidth && size.Height / found >= LauncherWindow.LeastHeight, size.ToString());
        string fonts = Path.Combine(Repo(), "src/Allegiance.ClientCore.MonoGame/Content/Fonts/Launcher");
        foreach (string font in new[] { "Text", "Bold", "Title", "Name" }) Assert.True(File.Exists(Path.Combine(fonts, font + LauncherWindow.Step(found) + ".spritefont")));
    }

    [Theory]
    [InlineData("1.0.0", "59804c99b0123", null, "Version 1.0.0")]
    [InlineData("v1.0.0", null, "1.0.0", "Version 1.0.0")]                      // the same one is no news
    [InlineData("1.0.1", null, "1.0.0", "Version 1.0.1")]
    [InlineData("1.0.0", null, "1.0.1", "Version 1.0.0 (1.0.1 available)")]
    [InlineData("1.0.0", null, "soon", "Version 1.0.0")]
    [InlineData("0.0.0", "59804C99b0123", "1.0.1", "Development build 59804c9")]
    [InlineData("0.0.0", "unknown", null, "Development build")]                  // no hash: a branch or a path is not shown
    [InlineData(null, null, null, "Development build")]
    [InlineData("", "", "", "Development build")]
    [InlineData("nonsense", null, null, "Development build")]
    public void The_version_is_the_installed_one_or_a_development_build(string? installed, string? commit, string? staged, string text)
        => Assert.Equal(text, ClientVersionText.Of(installed, commit, staged));

    [Theory]
    [InlineData(960, 600)] [InlineData(1180, 640)] [InlineData(1248, 640)]
    public void Everything_lies_inside_the_launcher_and_nothing_on_top_of_something_else(float width, float height)
    {
        StartRow Row(string name, int? percent = null) => new(name, "value", null, _ => { }, percent);
        StartRow[] tabs = [Row("a"), Row("b")], links = [Row("c"), Row("d")];
        LauncherGroup Group(string name, int rows) => new(name, [.. Enumerable.Range(0, rows).Select(i => Row(name + i, i % 2 == 0 ? 50 : null))]);
        LauncherContent[] pages =
        [
            new(tabs, 0, Row("Play"), null, [Row("Settings")], [], [], 0),
            new(tabs, 0, null, Row("Back"), links, [Group("Picture", 4), Group("Sound", 5), Group("Mouse", 2), Group("This window", 1)], [], 0),   // with a second monitor
            new(tabs, 1, null, Row("Back"), links, [Group("Sky", 40)], [.. LauncherSections.Names.Select(n => Row(n))], 0),
            new([.. tabs, Row("e")], 1, null, Row("Back"), [Row("c")], [new("Keys", [.. Enumerable.Range(0, 40).Select(i => Row("key" + i) with { Key = "key" + i })])], [.. Enumerable.Range(0, 20).Select(i => Row("s" + i))], 0, Row("Find"), Row("Clear")),
            new([.. tabs, Row("e")], 1, null, Row("Back"), [Row("c")], [new("Nothing found", [])], [.. Enumerable.Range(0, 20).Select(i => Row("s" + i))], -1, Row("Find")),
        ];
        foreach (var page in pages)
            for (int first = 0; first < 40; first += 13)
            {
                var layout = LauncherLayout.Of(page, width, height, first);
                foreach (var item in layout.Items)
                {
                    var p = item.Place;
                    Assert.True(p.X >= 0 && p.Right <= width && p.Y >= 0 && p.Bottom <= layout.Note.Y + 0.01f, $"{item.Id} {p}");
                    Assert.Equal(item, layout.Items[layout.Hit(p.CenterX, p.CenterY)]);
                    Assert.DoesNotContain(layout.Items, o => o != item && o.Place.X < p.Right - .01f && p.X < o.Place.Right - .01f && o.Place.Y < p.Bottom - .01f && p.Y < o.Place.Bottom - .01f);
                    if (item.Kind == ItemKind.Slider) Assert.Equal((0, 100), (LauncherLayout.PercentAt(item, 0), LauncherLayout.PercentAt(item, width)));
                    // The ship stays clear of everything but the buttons below it.
                    if (page.Play is not null) Assert.True(p.Right < layout.Ship.CenterX - layout.Ship.Width * LauncherShip.Reach, $"{item.Id} is behind the ship");
                    else if (item.Kind is not ItemKind.Button) Assert.True(p.Right <= layout.Ship.X + 8, $"{item.Id} is behind the ship");
                }
                if (page.Play is not null && layout.Ship is var ship)
                    Assert.True(ship.CenterX + ship.Width * LauncherShip.Reach <= width - 16 && ship.CenterY - ship.Width * LauncherShip.ReachUp >= 12 && ship.CenterY + ship.Width * LauncherShip.ReachDown <= height - 12,
                        "the turning ship leaves the window: " + ship);
                // The version: inside, and on nothing that has a text; on the first page the name ends above it.
                var v = layout.Version;
                Assert.True(v.X >= 0 && v.Right <= width && v.Width >= 230 && v.Y >= (page.Play is null ? 0 : 96) && v.Bottom <= layout.Note.Y, v.ToString());
                Assert.All(layout.Items.Select(i => i.Place).Concat(layout.Panels.Select(p => p.Place)), p => Assert.False(p.X < v.Right && v.X < p.Right && p.Y < v.Bottom && v.Y < p.Bottom, $"{p} is on the version"));
                Assert.All(layout.Panels, p => Assert.True(p.Place.Bottom <= layout.Note.Y && p.Place.Right <= layout.Ship.X, p.ToString()));
            }
    }

    [Fact]
    public void Every_known_flag_has_a_section_and_an_unknown_one_is_not_lost()
    {
        Assert.All(VisualFlags.Definitions, flag => Assert.True(LauncherSections.OfFlag(flag.Key) != LauncherSections.More, flag.Key));
        Assert.Equal(LauncherSections.More, LauncherSections.OfFlag("somethingNew"));
        Assert.Equal(VisualFlags.Definitions.Count, VisualFlags.Definitions.Select(f => f.Label).Distinct().Count());
    }

    [Fact]
    public void The_questions_begin_with_the_careful_answer_and_only_the_window_has_a_clock()
    {
        var model = new StartWindowModel();
        model.Ask(StartQuestion.KeepWindow, 100);
        Assert.Equal((StartQuestion.KeepWindow, false, 15), (model.Question, model.YesChosen, model.SecondsLeft(100)));
        Assert.False(model.Expired(114.9)); Assert.True(model.Expired(115));
        model.Answered();
        Assert.False(model.Expired(1000));
        model.Ask(StartQuestion.Defaults, 100);
        Assert.False(model.YesChosen); Assert.False(model.Expired(1000));
    }

    // ── keys ────────────────────────────────────────────────────────────

    private static ControlsPage KeyPage(Action? save = null) => new(new KeyBindingController(new ActionMap(InputActionCatalog.Definitions), save));

    [Fact]
    public void The_controls_tab_has_every_action_of_the_key_page_once()
    {
        var page = KeyPage();
        Assert.Equal(page.Keys.Actions, page.Groups.SelectMany(page.ActionsOf));
        Assert.Equal(InputActionCatalog.Definitions.Count, page.Keys.Actions.Count);
        Assert.Equal(page.Groups.Length, page.Groups.Select(ControlsPage.Short).Distinct().Count());
        Assert.Equal("Queued orders", ControlsPage.Short("QUEUED ORDERS (RECEIVED COMMAND)"));
        Assert.All(page.Keys.Actions, a => { Assert.DoesNotContain("[", page.Explain(a, withGroup: true)); Assert.EndsWith("nternal name: " + a, page.Explain(a, withGroup: true)); });
    }

    [Theory] [InlineData(true)] [InlineData(false)]
    public void Every_action_has_a_name_that_a_player_can_read(bool remodelPack)
    {
        var all = InputActionCatalog.For(remodelPack);
        Assert.All(all, a =>
        {
            Assert.True(a.Title.Length is > 3 and <= 40, $"{a.Name}: \"{a.Title}\"");
            Assert.DoesNotMatch(@"[\[\]_]|[a-z][A-Z]|opt-in|unbound|debug|\bP\d|V2|idm|TK|LOD\b", a.Title);
            Assert.True(char.IsUpper(a.Title[0]) && a.Title == a.Title.Trim() && a.Title.All(c => c is >= ' ' and < '\x7f'), a.Title);
            Assert.True(a.Title != a.Name || a.Name is "Help" or "Scoreboard" or "Credits", a.Name);
        });
        // Two rows with one name could not be told apart, in the list or in the question about a swap.
        Assert.Empty(all.GroupBy(a => a.Title.ToLowerInvariant()).Where(g => g.Count() > 1).Select(g => string.Join(" and ", g.Select(a => a.Name)) + ": " + g.Key));
        Assert.Empty(InputActionNames.Named.Except(all.Select(a => a.Name)));
    }

    [Fact]
    public void The_key_page_and_the_tab_use_the_same_names()
    {
        var page = KeyPage();
        Assert.All(page.Keys.Actions, a => Assert.Equal(page.Keys.TitleOf(a), page.NameOf(a)));
        Assert.Equal("Select weapon 3 / group", page.NameOf("ToggleWeapon3"));
        Assert.Equal("", page.Keys.ExplanationOf("ToggleWeapon3"));   // nothing more to say
        Assert.StartsWith("Promote turret gunner seat 1 to command; ", page.Explain("PromoteTurret1", withGroup: false));
        foreach (string text in new[] { "ToggleWeapon3", "weapon 3", "PromoteTurret1", "turret gunner 1", "seat 1" }) Assert.NotEmpty(page.Find(text));
        Assert.True(page.Keys.Pick("Help"));
        Assert.Contains("for Help ", page.Keys.Message);
        page.Keys.Cancel(); page.Keys.Pick("PromoteTurret1");
        Assert.Contains("Give the command to turret gunner 1", page.Keys.Message);
    }

    [Theory]
    [InlineData("ThrustForward", "Thrust forward")]
    [InlineData("ThrustBackward", "Thrust backward")]
    public void Held_thrust_is_not_called_a_throttle(string action, string name)
    {
        // The original's names (trekinput.cpp:1448-1449). Neither key changes the throttle that is set, but a player may look there.
        var page = KeyPage();
        Assert.Equal(name, page.NameOf(action));
        Assert.Contains("while held; the ship then returns to the set throttle", page.Explain(action, withGroup: false));
        Assert.Contains(action, page.Find("throttle"));
        string flight = string.Join(" ", HelpManualModel.BuildTopics(page.Keys.Map).First(t => t.Id == "hlpFlight").Lines);
        Assert.Contains("thrust forward/backward while held", flight);
        Assert.DoesNotContain("throttle up/down", flight);
    }

    [Fact]
    public void A_search_finds_keys_first_and_then_words()
    {
        var page = KeyPage();
        string help = page.KeyOf("Help"), keys = page.KeyOf("OpenKeyBindings");
        Assert.Equal("Help", page.Find(help.ToLowerInvariant())[0]);
        Assert.Equal("OpenKeyBindings", page.Find(keys)[0]);
        // One letter is a key: everything found is on it, alone or with Ctrl, Alt or Shift.
        Assert.NotEmpty(page.Find("k"));
        Assert.All(page.Find("k"), a => Assert.Contains(page.Keys.Map.AlternatesOf(a).Select(k => k.Label).Prepend(page.KeyOf(a)), l => l == "K" || l.EndsWith("+ K")));
        Assert.Contains("Help", page.Find("  HELP "));
        Assert.Empty(page.Find("")); Assert.Empty(page.Find("no such thing"));
        page.Keys.Map.SetBinding("Help", new(Microsoft.Xna.Framework.Input.Keys.T, InputModifiers.Control | InputModifiers.Alt), force: true);
        foreach (string way in new[] { page.KeyOf("Help"), page.KeyOf("Help").Replace(" ", ""), page.KeyOf("Help").Replace("+", "").ToLowerInvariant() }) Assert.Equal("Help", page.Find(way)[0]);
        Assert.All(page.Find("fire missile"), a => Assert.Contains("missile", (page.NameOf(a) + page.Explain(a, withGroup: true)).ToLowerInvariant()));
    }

    [Fact]
    public void A_taken_key_can_be_swapped_and_the_question_says_who_gets_what()
    {
        var page = KeyPage();
        var map = page.Keys.Map;
        var (help, keys) = (map.BindingOf("Help"), map.BindingOf("OpenKeyBindings"));
        void Press() => page.Keys.CaptureKey(keys.Key, keys.Modifiers.HasFlag(InputModifiers.Control), keys.Modifiers.HasFlag(InputModifiers.Alt), keys.Modifiers.HasFlag(InputModifiers.Shift));
        Assert.False(page.Keys.Pick("no such action"));
        Assert.True(page.Keys.Pick("Help")); Press();
        Assert.Equal(KeyBindPhase.Conflict, page.Keys.Phase);
        Assert.Equal(($"{keys.Label} is used by \"Controls: change the keys\".", $"\"Help\" gets {keys.Label},\n\"Controls: change the keys\" gets {help.Label}."), page.Conflict());
        page.Keys.Answer(false);
        Assert.Equal((help, keys, false), (map.BindingOf("Help"), map.BindingOf("OpenKeyBindings"), map.HasOwnKeys));
        Assert.True(page.Keys.Pick("Help")); Press(); page.Keys.Answer(true);
        Assert.Equal((keys, help, true), (map.BindingOf("Help"), map.BindingOf("OpenKeyBindings"), map.HasOwnKeys));
        // What is saved is what the next start reads.
        var next = new ActionMap(InputActionCatalog.Definitions); next.ApplyJson(map.ToJson());
        Assert.Equal((keys, help), (next.BindingOf("Help"), next.BindingOf("OpenKeyBindings")));
        page.Keys.RequestReset(); page.Keys.Answer(false); Assert.True(map.HasOwnKeys);
        page.Keys.RequestReset(); page.Keys.Answer(true); Assert.False(map.HasOwnKeys);
    }

    [Fact]
    public void The_key_page_of_the_game_takes_keys_again_when_it_is_opened_again()
    {
        var keys = KeyPage(() => { }).Keys;
        foreach (var close in new Action[] { keys.Commit, keys.Close })
        {
            close(); Assert.Equal(KeyBindPhase.Closed, keys.Phase);
            keys.Open(); Assert.Equal(KeyBindPhase.Browse, keys.Phase);
        }
        keys.Pick("Help"); keys.Open();
        Assert.Equal(KeyBindPhase.Capture, keys.Phase);
    }

    [Fact]
    public void The_tabs_go_round_and_each_remembers_its_section()
    {
        var model = new StartWindowModel();
        model.Show(StartPage.Normal);
        Assert.Equal((StartPage.Controls, StartPage.Advanced), (model.Beside(1), model.Beside(-1)));
        model.Show(StartPage.Advanced); model.ShowSection(3);
        Assert.Equal((StartPage.Normal, StartPage.Controls), (model.Beside(1), model.Beside(-1)));
        model.Show(StartPage.Controls); Assert.Equal(0, model.Section);
        model.Find("fire"); Assert.Equal((" fire".Trim(), StartWindowModel.SearchField), (model.Search, model.Selected));
        model.Find(new string('x', 40)); Assert.Equal("fire", model.Search);
        model.ShowSection(5); Assert.Equal("", model.Search);
        model.Show(StartPage.Advanced); Assert.Equal(3, model.Section);
    }

    // ── theme ───────────────────────────────────────────────────────────

    [Fact]
    public void Text_is_readable_in_both_themes()
    {
        foreach (var ink in new[] { LauncherPalette.Light, LauncherPalette.Dark })
        {
            foreach (var ground in new[] { ink.Ground, ink.Glow, ink.Panel, ink.Control, ink.Hover }) Assert.InRange(LauncherPalette.Contrast(ink.Text, ground), 7, 21);
            foreach (var ground in new[] { ink.Ground, ink.Glow, ink.Panel, ink.Control }) Assert.InRange(LauncherPalette.Contrast(ink.Dim, ground), 4.5, 21);
            Assert.InRange(LauncherPalette.Contrast(ink.OnAccent, ink.Accent), 4.5, 21);
            Assert.InRange(LauncherPalette.Contrast(ink.Warning, ink.Panel), 4.5, 21);
            Assert.InRange(LauncherPalette.Contrast(ink.Accent, ink.Ground), 3, 21);
        }
        Assert.Equal(21, LauncherPalette.Contrast(Microsoft.Xna.Framework.Color.White, Microsoft.Xna.Framework.Color.Black), 3);
    }

    [Theory]
    [InlineData("(<<uint32 1>>,)\n", true)] [InlineData("(<<uint32 2>>,)", false)] [InlineData("(<<uint32 0>>,)", false)] [InlineData("(<<uint32 9>>,)", null)] [InlineData("Error: no portal", null)] [InlineData(null, null)]
    public void The_portals_answer_is_understood(string? answer, bool? dark) => Assert.Equal(dark, SystemLooks.FromPortal(answer));

    [Theory]
    [InlineData("'prefer-dark'\n", true)] [InlineData("'prefer-light'", false)] [InlineData("'default'", false)] [InlineData("No such schema", null)] [InlineData(null, null)]
    public void The_settings_answer_is_understood(string? answer, bool? dark) => Assert.Equal(dark, SystemLooks.FromGsettings(answer));

    [Fact]
    public void The_players_choice_wins_and_an_unknown_desktop_is_dark()
    {
        Assert.True(SystemLooks.IsDark(ThemeChoice.System, default));
        Assert.False(SystemLooks.IsDark(ThemeChoice.System, new(false, false)));
        Assert.True(SystemLooks.IsDark(ThemeChoice.Dark, new(false, false)));
        Assert.False(SystemLooks.IsDark(ThemeChoice.Light, new(true, false)));
    }

    [SkippableFact]
    public void A_desktop_that_hangs_or_is_missing_is_given_up()
    {
        Assert.Null(SystemLooks.Ask("no-such-program-la1"));
        Skip.If(OperatingSystem.IsWindows());
        var clock = Stopwatch.StartNew();
        Assert.Null(SystemLooks.Ask("sleep", "60"));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), clock.Elapsed.ToString());
        Assert.Null(SystemLooks.Ask("false"));
        Assert.Equal("yes", SystemLooks.Ask("echo", "yes")?.Trim());
    }

    // ── the Host page (HO1) ─────────────────────────────────────────────

    [Theory]
    [InlineData(960, 540)] [InlineData(960, 600)] [InlineData(1180, 640)]
    public void The_first_page_and_a_page_of_texts_fit_a_small_launcher(float width, float height)
    {
        StartRow Button(string name) => new(name, null, null, _ => { }, Button: true);
        StartRow Text(string name) => new(name, "", null, _ => { }, Entry: true);
        var first = LauncherLayout.Of(new([Button("Modern"), Button("Classic")], 0, Button("Play"), null, [Button("Host a game"), Button("Settings")], [], [], 0), width, height, 0);
        Assert.All(first.Items, i => Assert.True(i.Place.Y >= first.Version.Bottom && i.Place.Bottom <= first.Note.Y));
        var page = LauncherLayout.Of(new([Button("Home network"), Button("Internet")], 1, null, Button("Back"), [Button("Host and play"), Button("Only host")],
            [new("The game", [Text("Game name"), Text("Password"), Text("Lobby address")]), new("The battle", [.. Enumerable.Range(0, 5).Select(i => Text("b" + i))]), new("More", [Text("Port"), Text("After")])], [], 0), width, height, 0);
        Assert.All(page.Items, i => Assert.True(i.Place.Bottom <= page.Note.Y && i.Place.Right <= width));
        foreach (var a in page.Items) foreach (var b in page.Items)
            if (!ReferenceEquals(a, b)) Assert.False(a.Place.X < b.Place.Right && b.Place.X < a.Place.Right && a.Place.Y < b.Place.Bottom && b.Place.Y < a.Place.Bottom, a.Id + " lies over " + b.Id);
        Assert.Equal(10, page.Items.Count(i => i.Kind == ItemKind.Entry));
        // A text row is never taken for a switch, whatever was typed.
        Assert.Null(Text("Password") with { Value = "on" } is var row ? row.On : true);
    }

    // ── back to the defaults ────────────────────────────────────────────

    [Fact]
    public void The_reset_keeps_the_player_and_nothing_else()
    {
        var names = typeof(IntroPreferences).GetProperties().Select(p => p.Name).ToArray();
        Assert.All(SettingsReset.KeptPreferences, name => Assert.Contains(name, names));
        Assert.All(SettingsReset.KeptHud, name => Assert.Contains(name, typeof(HudSettings).GetProperties().Select(p => p.Name)));
        var prefs = new IntroPreferences
        {
            Pilot = "Keeps", Server = "example.org", Recent = ["a"], LookPacks = ["pack"], RecordMatches = true, RecordingLimitMb = 100, FinishedTraining = true, Remodelled = true,
            MouseSensitivity = 1f, SkipStartWindow = true, LauncherTheme = "Light", Window = WindowChoice.Safe, Visuals = VisualOptions.Parse("space.sun=off", out _), Music = false,
        };
        SettingsReset.Reset(prefs, SettingsReset.KeptPreferences);
        Assert.Equal(("Keeps", "example.org", true, 100, true, true), (prefs.Pilot, prefs.Server, prefs.RecordMatches, prefs.RecordingLimitMb, prefs.FinishedTraining, prefs.Remodelled));
        Assert.Equal(["a"], prefs.Recent); Assert.Equal(["pack"], prefs.LookPacks);
        prefs.Host = new(GameName: "Friday"); SettingsReset.Reset(prefs, SettingsReset.KeptPreferences); Assert.Equal("Friday", prefs.Host?.GameName);   // HO1
        Assert.Equal((new IntroPreferences().MouseSensitivity, false, null, null, null, true), (prefs.MouseSensitivity, prefs.SkipStartWindow, prefs.LauncherTheme, prefs.Window, prefs.Visuals, prefs.Music));
    }

    [Fact]
    public void Own_settings_are_noticed_and_what_the_line_says_anyway_is_not()
    {
        bool Own(Action<IntroPreferences, HudSettings, UpscalingSettings> change)
        {
            var (prefs, hud, graphics) = (new IntroPreferences(), new HudSettings(), new UpscalingSettings());
            change(prefs, hud, graphics);
            return SettingsReset.HasOwn(prefs, hud, graphics);
        }
        Assert.False(Own((_, _, _) => { }));
        Assert.False(Own((p, h, g) => { p.Pilot = "x"; p.Window = WindowChoice.Safe; p.ClassicEffects = true; h.Skin = "classic"; QualityPresets.Of(QualityPreset.Low).CopyTo(g); g.Sky = "native"; }));
        Assert.True(Own((p, _, _) => p.InvertMouseY = true));
        Assert.True(Own((p, _, _) => p.Volumes = p.Volumes.With(0, 50)));
        Assert.True(Own((p, _, _) => p.Visuals = VisualOptions.Parse("viewRange=12000", out _)));
        Assert.True(Own((_, h, _) => h.RoundRadar = true));
        Assert.True(Own((_, _, g) => g.Debris = 0));
        Assert.True(Own((_, _, g) => g.Sky = "black"));
    }

    [Fact]
    public void A_menu_line_is_split_into_name_value_and_explanation()
    {
        var row = StartRow.FromMenu("New sun: on - a sun with a corona", "a sun with a corona", _ => { });
        Assert.Equal(("New sun", "on", "a sun with a corona", false), (row.Label, row.Value, row.Detail, row.Button));
        Assert.True(StartRow.FromMenu("Music Volume Up", null, _ => { }).Button);
        var remark = StartRow.FromMenu("Radar labels shown: 10 (nearest, after priority)", null, _ => { });
        Assert.Equal(("Radar labels shown", "10", "nearest, after priority"), (remark.Label, remark.Value, remark.Detail));
        Assert.True(StartRow.FromMenu("Muted colours: on (inactive: needs HDR) - x", "x", _ => { }).On);
        Assert.Null(StartRow.FromMenu("Faction art: off", null, _ => { }, choice: true).On);   // one of several names
        Assert.Null(StartRow.FromMenu("HUD style: one", null, _ => { }).On);
    }

    // ── the window itself ───────────────────────────────────────────────

    /// <summary>The real client: every row by keys, pointer and pad, the files, the question, the next start, safe settings.</summary>
    [Trait("Requires", "Gpu")]
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")] // Starts the real client; longer than the Fast tier allows.
    [SkippableFact]
    public Task The_start_window_works_in_the_real_client() => Proof("check");

    /// <summary>HO1 — "Only host" and "Host and play" from the start window, with real games and their bots.</summary>
    [Trait("Requires", "Gpu")]
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public Task Both_ways_to_host_work_in_the_real_client() => Proof("host-check");

    private static async Task Proof(string what)
    {
        Require.Artwork();
        string repo = Repo();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/la1-start-proof/bin/Debug/net10.0/la1-start-proof.dll"));
        start.ArgumentList.Add(what);
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null"; start.Environment["SDL_AUDIODRIVER"] = "dummy";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(300));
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
