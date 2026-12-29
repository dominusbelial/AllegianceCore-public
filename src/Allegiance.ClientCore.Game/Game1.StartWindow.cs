using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.State;
using Allegiance.Update;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>LA1 — the first screen of the desktop game: which experience, how good the pictures, which window, how loud, and Play. It has no
/// settings of its own: every row changes what the options in the game change. A port addition; the original has no such window.</summary>
public sealed partial class Game1
{
    public sealed partial class LaunchOptions
    {
        /// <summary>Show the start window before the main menu. Only the desktop program sets it, and only for a player's plain start.</summary>
        public bool StartWindow;
        /// <summary>The window the player saved; null leaves <see cref="WindowWidth"/> and the rest in charge.</summary>
        public WindowChoice? Window;
        /// <summary>A player's plain start: without a saved window the game uses <see cref="WindowRules.DefaultMode"/>.</summary>
        public bool DefaultWindow;
        /// <summary>One start with the plainest settings, for somebody whose own do not work.</summary>
        public bool SafeSettings;
    }

    private readonly StartWindowModel _start = new();
    private bool _startWindowWanted;
    private IntroView _startThen = IntroView.Main;

    // ── the game's window, and the launcher's ───────────────────────────────

    private WindowChoice? _savedWindow;
    private WindowChoice _shownWindow = WindowChoice.Safe;
    /// <summary>What the rows say. Null: nothing was chosen, so it is the default on the monitor the launcher is on.</summary>
    private WindowChoice? _chosenWindow;
    /// <summary>Set by <c>--window</c> and <c>--borderless</c>; null when the default is <see cref="WindowRules.DefaultMode"/>.</summary>
    private WindowChoice? _launchWindow;
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private bool _launcherShown;
    private (bool Fixed, TimeSpan Step)? _gamePace;
    private Task<float>? _desktopScale;
    private string? _startVersion;
    private double _startVersionAskedAt;

    private WindowChoice UntouchedWindow => _launchWindow ?? WindowRules.Default(_monitors, _launcherShown ? Monitors.Under(Window.Handle) : 0);
    private WindowChoice WantedWindow => _chosenWindow ?? UntouchedWindow;

    private void PrepareStartWindow(LaunchOptions opts)
    {
        _startWindowWanted = opts.StartWindow;
        (_vrAsked, _vrLook) = (opts.VrAsked, opts.VrSoftware);
        _savedWindow = opts.Window;
        _shownWindow = new() { Mode = opts.Borderless ? WindowMode.Borderless : WindowMode.Window, Width = opts.WindowWidth ?? WindowChoice.DefaultWidth, Height = opts.WindowHeight ?? WindowChoice.DefaultHeight };
        if (!opts.DefaultWindow) _launchWindow = _shownWindow;
        if (opts.SafeSettings) SaveSafeSettings();
        if (!_startWindowWanted) return;
        // Asked now, needed much later: a desktop that does not answer delays nothing.
        _desktopScale = Task.Run(() => Math.Max(DisplayDensity.DetectDesktopScale(), Monitors.WindowsScale()));
        _systemLook = Task.Run(SystemLooks.Read);
    }

    /// <summary>Before the content is loaded: the targets are then made for the right size.</summary>
    private void ShowSavedWindow()
    {
        if (!_startWindowWanted && _savedWindow is null && _launchWindow is not null) return;
        _monitors = Monitors.Read();
        foreach (string line in WindowRules.Report(_monitors)) Console.WriteLine(line);
        _chosenWindow = _savedWindow is { } saved ? WindowRules.Fit(saved, _monitors) : null;
        if (_startWindowWanted) ShowLauncherWindow();
        else ShowWindow(WantedWindow);
    }

    /// <summary>Always a plain window of moderate size, whatever the game's is.</summary>
    private void ShowLauncherWindow()
    {
        float desktop = _desktopScale is { } asked && asked.Wait(400) ? asked.Result : 1f;
        int monitor = _chosenWindow?.Monitor ?? Monitors.Under(Window.Handle);
        var (scale, size) = LauncherWindow.For(desktop, WindowRules.MonitorOf(new() { Monitor = monitor }, _monitors));
        _launcherScale = scale;
        _launcherShown = true;
        ShowWindow(new() { Width = size.Width, Height = size.Height, Monitor = monitor }, centre: true, fit: false);
        AllowResizing(false);
    }

    private void AllowResizing(bool on) { try { Window.AllowUserResizing = on; } catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { } }

    /// <param name="fit">Off for the launcher, which may be smaller than any window offered for the game.</param>
    private void ShowWindow(WindowChoice choice, bool centre = false, bool fit = true)
    {
        var before = _shownWindow;
        if (fit) choice = WindowRules.Fit(choice, _monitors);
        var monitor = WindowRules.MonitorOf(choice, _monitors);
        try
        {
            // SDL fills the monitor the window lies on, so it goes there first.
            if (_graphics.IsFullScreen) { _graphics.IsFullScreen = false; _graphics.ApplyChanges(); }
            Window.IsBorderless = choice.Mode == WindowMode.Borderless;
            if (choice.Mode != WindowMode.Window) Window.Position = new Point(monitor.X, monitor.Y);
            (_graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight) = (choice.Width, choice.Height);
            // Without a mode switch the desktop knows the window as a full screen and keeps its docks and panels below. A window that only has
            // the monitor's size and no frame stays under them.
            _graphics.HardwareModeSwitch = choice.Mode == WindowMode.FullScreen && new ScreenSize(choice.Width, choice.Height) != monitor.Desktop;
            Monitors.MinimiseWhenLeft(_graphics.HardwareModeSwitch);
            _graphics.IsFullScreen = choice.Mode != WindowMode.Window;
            _graphics.ApplyChanges();
            if (choice.Mode == WindowMode.Window && monitor.Known && (centre || before.Mode != WindowMode.Window || before.Monitor != choice.Monitor))
                Window.Position = new Point(monitor.X + (monitor.Desktop.Width - choice.Width) / 2, monitor.Y + Math.Max(32, (monitor.Desktop.Height - choice.Height) / 2));
        }
        catch (Exception e) when (e is InvalidOperationException or NoSuitableGraphicsDeviceException or ArgumentException)
        {
            Console.WriteLine($"[window] {choice.Mode} {choice.Width}x{choice.Height} cannot be shown: {e.Message}");
        }
        _shownWindow = choice;
        Console.WriteLine($"[window] {(_launcherShown ? "launcher" : choice.Mode)} {choice.Width}x{choice.Height} on monitor {choice.Monitor + 1} of {Math.Max(1, _monitors.Count)}");
    }

    /// <summary><c>--borderless</c>: at the top left, for recordings a part of the screen wide. As large as the monitor it covers the desktop.</summary>
    private void ShowBorderlessArgument()
    {
        if (_launcherShown) return;   // --start-window beside it
        if (_monitors.Count == 0) _monitors = Monitors.Read();
        if (WindowRules.Covers(_shownWindow, _monitors) is { } whole) { ShowWindow(whole); return; }
        Window.IsBorderless = true;
        Window.Position = Point.Zero;
    }

    private void SaveWindow(WindowChoice? choice)
    {
        _savedWindow = choice;
        ChangeSoundPreferences(p => p.Window = choice);
        Console.WriteLine(choice is null ? "[window] back to the default (saved)" : "[window] kept (saved)");
    }

    // ── quality ─────────────────────────────────────────────────────────────

    private QualityState QualityNow() => QualityState.From(_upscaling, _visuals.IsOn(VisualFlags.ShipFullDetailKey));

    private void StepQuality(int direction)
    {
        var now = QualityNow();
        var preset = QualityPresets.Which(now);
        var own = preset == QualityPreset.Own ? now : IntroPreferences.Load(_playerPrefsPath).OwnQuality;
        var next = QualityPresets.Step(preset, direction == 0 ? 1 : direction, own is not null);
        ApplyQuality(next == QualityPreset.Own ? own! : QualityPresets.Of(next), own);
    }

    private void ApplyQuality(QualityState quality, QualityState? own)
    {
        quality.CopyTo(_upscaling);
        SyncHdMaterialMode();
        if (_hdMaterials is not null) StepTextureMemory(0);
        ApplyEffectsDetail(_upscaling.Effects);
        SaveGraphicsPanel();
        KeepOverBenchmark(quality);
        bool detail = _visuals.IsOn(VisualFlags.ShipFullDetailKey) != quality.FullShipDetail;
        _visuals.SetToggle(VisualFlags.ShipFullDetailKey, quality.FullShipDetail);
        ChangeSoundPreferences(p =>
        {
            p.OwnQuality = own;
            if (detail) (p.Visuals ??= new()).SetToggle(VisualFlags.ShipFullDetailKey, quality.FullShipDetail);
        });
        Console.WriteLine($"[quality] {QualityPresets.Name(QualityPresets.Which(QualityNow()))} (saved)");
    }

    /// <summary>A benchmark result the player took over is applied again at every start; it must not undo a preset chosen after it.</summary>
    private static void KeepOverBenchmark(QualityState quality)
    {
        var saved = Allegiance.SinglePlayer.Benchmark.BenchmarkPreferences.Load();
        if (saved.Applied is not { } applied) return;
        applied = applied with { EffectsQuality = quality.Effects, HdTextures = quality.HdTextures, HdPbr = quality.HdLighting, Bloom = quality.Effects != EffectsDetail.Low };
        try { (saved with { Applied = applied }).Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"[quality] cannot save the benchmark settings: {e.Message}"); }
    }

    /// <summary>Before anything is loaded: written to the files, so that the rest of the start reads them. The player's own mix is kept.</summary>
    private void SaveSafeSettings()
    {
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        bool detail = (prefs.Visuals ?? new()).IsOn(VisualFlags.ShipFullDetailKey);
        var now = QualityState.From(_upscaling, detail);
        if (QualityPresets.Which(now) == QualityPreset.Own) prefs.OwnQuality = now;
        var low = QualityPresets.Of(QualityPreset.Low);
        low.CopyTo(_upscaling);
        (prefs.Visuals ??= new()).SetToggle(VisualFlags.ShipFullDetailKey, low.FullShipDetail);
        KeepOverBenchmark(low);
        prefs.Window = _savedWindow = WindowChoice.Safe;
        prefs.VrHeadset = _vrAsked = false;
        prefs.Save(_playerPrefsPath);
        try { _upscaling.Save(UpscalingSettings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"[quality] cannot save graphics preferences: {e.Message}"); }
        Console.WriteLine("[quality] safe settings: 1280x720 in a window, quality Low, VR off (saved)");
    }

    // ── the rows ────────────────────────────────────────────────────────────

    private StartRow ExperienceRow(bool original) => new(original ? "Classic" : "Modern", null, original ? "ships, sky, effects, sounds and HUD as in 2000" : "new ships, sky, effects and sounds",
        _ => { if (_classicEffects != original) ShowSide(toOriginal: original); _startSummary = null; }, Button: true);

    private LauncherContent StartContent()
    {
        if (_start.Page == StartPage.First)
            return new([ExperienceRow(false), ExperienceRow(true)], _classicEffects ? 1 : 0, new("Play", null, null, _ => PlayFromStart(), Button: true), null,
                [new("Host a game", null, null, _ => OpenHostPage(), Button: true), new("Settings", null, null, _ => _start.Show(StartPage.Normal), Button: true)], [], [], 0);
        if (_start.Page == StartPage.Host) return HostContent();
        StartRow Tab(StartPage page) => new(page.ToString(), null, page switch { StartPage.Normal => "the settings most players need", StartPage.Controls => "keys, mouse and joystick", _ => "every setting of the game" }, _ => _start.Show(page), Button: true);
        StartRow back = new("Back", null, WindowUnsaved ? "to the first page; the window is saved when you press Play, everything else already" : "to the first page; everything is saved already", _ => { _startSummary = null; _start.Show(StartPage.First); }, Button: true);
        StartRow[] tabs = [Tab(StartPage.Normal), Tab(StartPage.Controls), Tab(StartPage.Advanced)],
            links =
            [
                new("Back to default settings", null, "everything on these pages; your name, passwords, keys, recordings and look packs stay", _ => _start.Ask(StartQuestion.Defaults, _nowSeconds), Button: true),
                new("Use safe settings", null, "1280 x 720 in a window, quality Low and VR off, for when something does not work", _ => UseSafeSettings(), Button: true),
            ];
        if (_start.Page == StartPage.Normal) return new(tabs, 0, null, back, links, NormalGroups(), [], 0);
        if (_start.Page == StartPage.Controls) return ControlsContent(tabs, back);
        var rows = AdvancedRows();
        int[] filled = [.. Enumerable.Range(0, rows.Length).Where(i => rows[i].Count > 0)];   // "More" is there only for a flag nobody sorted yet
        return new(tabs, 2, null, back, links, [new(LauncherSections.Names[_start.Section], rows[_start.Section])],
            [.. filled.Select(i => new StartRow(LauncherSections.Names[i], null, null, _ => _start.ShowSection(i), Button: true))], Array.IndexOf(filled, _start.Section));
    }

    /// <summary>The window was changed here and not used yet. It is kept once the player has seen it: at Play, and for a full screen after a question.</summary>
    private bool WindowUnsaved => _chosenWindow is { } chosen && (_savedWindow is not { } saved || WindowRules.Fit(chosen, _monitors) != WindowRules.Fit(saved, _monitors));

    private List<LauncherGroup> NormalGroups()
    {
        EnsureOptionsPrefs();
        var preset = QualityPresets.Which(QualityNow());
        var wanted = WantedWindow;
        List<StartRow> picture =
        [
            new("Quality", QualityPresets.Name(preset), QualityPresets.Describe(preset), StepQuality),
            new("Show the game", WindowRules.Name(wanted.Mode), "used when you press Play; this window here stays as it is",
                d => _chosenWindow = WindowRules.StepMode(wanted, d == 0 ? 1 : d, _monitors)),
            WindowRules.SizeRow(wanted, _monitors, choice => _chosenWindow = choice),
        ];
        if (_monitors.Count > 1)
            picture.Add(new("Monitor", $"{wanted.Monitor + 1}: {WindowRules.MonitorOf(wanted, _monitors).Name}", "used when you press Play",
                d => _chosenWindow = WindowRules.StepMonitor(wanted, d == 0 ? 1 : d, _monitors)));
        picture.AddRange(VrRows());
        var volumes = _optionsPrefs.Volumes;
        var sound = OptionsMenuModel.VolumeLabels.Select((name, at) => new StartRow(name, $"{volumes[at]} %", "volume",
            d => ChangeOptionsVolumes(volumes.With(at, volumes[at] + d * SoundVolumes.Step)), volumes[at], percent => ChangeOptionsVolumes(volumes.With(at, percent)))).ToArray();
        var theme = ChosenTheme;
        StartRow colours = new("Colours", theme.ToString(), "System follows your desktop's light or dark theme", d => ChangeTheme((ThemeChoice)(((int)theme + (d == 0 ? 1 : d) + 3) % 3)));
        return [new("Picture", picture), new("Sound", sound), new("Mouse", MouseRows()), new("This window", [colours])];
    }

    /// <summary>On the Normal and on the Controls tab.</summary>
    private StartRow[] MouseRows()
    {
        const float least = MouseFlightController.MinMouseSensitivity, most = MouseFlightController.MaxMouseSensitivity;
        float speed = _mouseFlight.MouseSensitivity;
        return
        [
            new("Mouse sensitivity", MouseOptions.Percent(speed), "how far the ship turns when the mouse moves", d => { if (d != 0) StepMouseSensitivity(d * 5); },
                (int)MathF.Round((speed - least) / (most - least) * 100),
                percent => { int steps = (int)MathF.Round((least + percent / 100f * (most - least) - speed) * 100); if (steps != 0) StepMouseSensitivity(steps); }),
            new("Invert mouse up and down", OptionsMenuModel.OnOff(_mouseFlight.InvertPitch), "the mouse forward raises the nose, or lowers it", _ => SetInvertMouseY(!_mouseFlight.InvertPitch)),
        ];
    }

    /// <summary>The lines of the options menu and of the graphics panel, made by them and changed by them, sorted into sections. A new
    /// flag is here by itself.</summary>
    private List<StartRow>[] AdvancedRows()
    {
        var sections = LauncherSections.Names.Select(_ => new List<StartRow>()).ToArray();
        EnsureOptionsPrefs();
        sections[LauncherSections.Sky].Add(new("Whole look", WholeLooks.Name(WhichLook()), WholeLooks.Describe(WhichLook()), _ => NextWholeLook()));
        var state = CurrentOptionsState();
        void Menu(OptionsMenuModel.Page page, int section)
        {
            var menu = OptionsMenuModel.At(page);
            var lines = menu.Rows(state);
            for (int i = 0; i < lines.Count; i++)
            {
                void Run(int line) { if (lines[line].Command is { } command) { menu.Row0 = line; RunOptionsCommand(command, menu, state); } }
                int at = i;
                if (page == OptionsMenuModel.Page.Visuals)
                {
                    string? key = menu.VisualKeyAt(i, state);
                    int to = key is not null ? LauncherSections.OfFlag(key) : lines[i].Command == OptionsMenuModel.OptionsCommand.CycleAntialiasing ? LauncherSections.Graphics : LauncherSections.Sky;
                    if (lines[i].Command is null)   // a number: its value, then a line to raise and one to lower it
                    {
                        sections[to].Add(StartRow.FromMenu(lines[i].Label, lines[i].Detail, d => Run(d < 0 ? at + 2 : at + 1)));
                        i += 2;
                    }
                    else sections[to].Add(lines[i].Command == OptionsMenuModel.OptionsCommand.CycleAntialiasing
                        ? new("Antialiasing", AntialiasingOptions.Describe(_upscaling.Antialiasing), "smooth edges; costs the graphics card time", _ => Run(at), Choice: true)
                        : StartRow.FromMenu(lines[i].Label, lines[i].Detail, _ => Run(at),
                            choice: lines[i].Command == OptionsMenuModel.OptionsCommand.CycleSunGlare || key is not null && VisualFlags.Find(key) is { Kind: VisualFlagKind.Choice }));
                    continue;
                }
                if (lines[i].Command is not { } it || OptionsMenuModel.OpensAnotherScreen(it) || it == OptionsMenuModel.OptionsCommand.MusicVolumeDown) continue;
                if (it == OptionsMenuModel.OptionsCommand.MusicVolumeUp)
                    sections[section].Add(new("Music level", $"{(_music?.Volume ?? _optionsPrefs.MusicLevel) * 100:F0} %", "before the volumes on the Normal tab", d => { if (d < 0) OptionsMusic?.VolumeDown(); else OptionsMusic?.VolumeUp(); }));
                else if (it == OptionsMenuModel.OptionsCommand.ToggleFilterChatsToAll)   // the menu names what the line does, as the original's
                    sections[section].Add(new("Hide chat sent to everyone", OptionsMenuModel.OnOff(state.FilterChatsToAll), "messages to all players of the server are not shown while you are in a match", _ => Run(at)));
                else if (it == OptionsMenuModel.OptionsCommand.ToggleMuteChatSender) continue;   // about somebody who wrote just now: nobody has
                else sections[section].Add(StartRow.FromMenu(lines[i].Label, lines[i].Detail, _ => Run(at)));
            }
        }
        Menu(OptionsMenuModel.Page.Visuals, LauncherSections.More);
        Menu(OptionsMenuModel.Page.Sound, LauncherSections.Sound);
        Menu(OptionsMenuModel.Page.Game, LauncherSections.Controls);
        Menu(OptionsMenuModel.Page.Chat, LauncherSections.Controls);
        var panel = GraphicsPanelRows();
        for (int i = 0; i < panel.Count - RemodelRowCount; i++)   // the packs have a screen of their own
        {
            int at = i;
            var row = StartRow.FromMenu(panel[i], null, d => { if (ChangeGraphicsRow(at, d == 0 ? 1 : d)) SaveGraphicsPanel(); });
            if (row.Label.Contains("ouse")) continue;   // on the Normal tab
            if (row.Label == "Texture memory")
            {
                var (value, detail) = TextureMemory.Row(_textureMemoryAsked, _upscaling.TextureMemoryMib, _hdMaterials.BudgetBytes, _hdMaterials.ResidentBytes);
                row = row with { Value = value, Detail = detail };
            }
            sections[LauncherSections.OfPanelLine(row.Label)].Add(row);
        }
        bool skip = _optionsPrefs.SkipStartWindow;
        sections[LauncherSections.Launcher].Add(new("Show this window at every start", OptionsMenuModel.OnOff(!skip), $"off: straight to the main menu; {StartRules.AskFor} shows it again",
            _ => ChangeSoundPreferences(p => p.SkipStartWindow = !skip)));
        return sections;
    }

    // ── the theme ───────────────────────────────────────────────────────────

    private Task<SystemLook>? _systemLook;
    private SystemLook _systemLookNow;
    private double _systemLookAskedAt;

    private ThemeChoice ChosenTheme => Enum.TryParse<ThemeChoice>(_optionsPrefs?.LauncherTheme, true, out var theme) && Enum.IsDefined(theme) ? theme : ThemeChoice.System;
    private void ChangeTheme(ThemeChoice theme) => ChangeSoundPreferences(p => p.LauncherTheme = theme == ThemeChoice.System ? null : theme.ToString());

    /// <summary>Takes the desktop's answer when it is there and asks again now and then, so that a change is followed.</summary>
    private void FollowSystemLook()
    {
        if (_systemLook is { IsCompletedSuccessfully: true } answered) (_systemLookNow, _systemLook, _systemLookAskedAt) = (answered.Result, null, _nowSeconds);
        else if (_systemLook is null && IsActive && ChosenTheme == ThemeChoice.System && _nowSeconds - _systemLookAskedAt > 5) _systemLook = Task.Run(SystemLooks.Read);
    }

    /// <summary>The updater works on its own while the launcher is open, so its file is looked at again now and then.</summary>
    private string StartVersion()
    {
        if (_startVersion is null || _nowSeconds - _startVersionAskedAt > 5)
        {
            string root = AppContext.BaseDirectory;
            string? staged = File.Exists(UpdateState.PendingPath(root)) ? UpdateState.ReadPending(root)?.Version : null;
            (_startVersion, _startVersionAskedAt) = (ClientVersionText.Of(InstalledClientVersion, CrashLog.Commit, staged), _nowSeconds);
        }
        return _startVersion;
    }

    // ── what the rows do ────────────────────────────────────────────────────

    private void OpenStartWindow(IntroView then)
    {
        _startWindowWanted = false;
        _startThen = then;
        _introView = IntroView.Start;
        _startSummary = null;
        _start.Show(StartPage.First);
        EnsureOptionsPrefs();
        LauncherPace(true);
        Console.WriteLine($"[start] start window ({_monitors.Count} monitors)");
    }

    /// <summary>Sixty pictures a second are enough for a page of buttons, whatever the monitor and the options say.</summary>
    private void LauncherPace(bool on)
    {
        if (on) { _gamePace ??= (IsFixedTimeStep, TargetElapsedTime); (IsFixedTimeStep, TargetElapsedTime) = (true, TimeSpan.FromSeconds(1 / 60.0)); }
        else if (_gamePace is { } pace) { (IsFixedTimeStep, TargetElapsedTime) = pace; _gamePace = null; }
    }

    private void PlayFromStart()
    {
        bool chosen = _chosenWindow is not null;
        var wanted = WindowRules.Fit(WantedWindow, _monitors);
        bool accepted = !chosen || _savedWindow is { } saved && wanted == WindowRules.Fit(saved, _monitors);
        _launcherShown = false;
        AllowResizing(true);
        ShowWindow(wanted, centre: true);
        // A plain window cannot leave anybody in front of a black screen.
        if (!accepted && wanted.Mode != WindowMode.Window)
        {
            // The question has to fit a small full screen, too.
            _launcherScale = LauncherWindow.For(_launcherScale, new("", 0, 0, new(wanted.Width, wanted.Height), [])).Scale;
            _start.Ask(StartQuestion.KeepWindow, _nowSeconds);
            return;
        }
        if (!accepted) SaveWindow(wanted);
        LeaveStartWindow();
    }

    private void LeaveStartWindow()
    {
        LauncherPace(false);
        _introView = _startThen;
        _launcherShip?.Dispose(); _launcherPainter?.Dispose();
        (_launcherShip, _launcherPainter) = (null, null);
        Console.WriteLine("[start] -> main menu");
        StartVrForPlay();
        PlayHostedGame();
    }

    private void Answer(bool yes)
    {
        var question = _start.Question;
        _start.Answered();
        if (question == StartQuestion.Defaults) { if (yes) ResetSettings(); return; }
        if (AnswerAboutKeys(question, yes) || AnswerAboutHost(question, yes)) return;
        if (!yes) _hostThenPlay = null;
        if (yes) { SaveWindow(_shownWindow); LeaveStartWindow(); return; }
        _chosenWindow = _savedWindow is { } saved ? WindowRules.Fit(saved, _monitors) : null;
        ShowLauncherWindow();
        _startSummary = null;
        _start.Show(StartPage.First);
    }

    private void UseSafeSettings()
    {
        var now = QualityNow();
        ApplyQuality(QualityPresets.Of(QualityPreset.Low), QualityPresets.Which(now) == QualityPreset.Own ? now : IntroPreferences.Load(_playerPrefsPath).OwnQuality);
        SwitchVrOff();
        SaveWindow(WindowChoice.Safe);
        _chosenWindow = WindowRules.Fit(WindowChoice.Safe, _monitors);
    }

    /// <summary>Everything the start window offers, as it came. At once and saved; <see cref="SettingsReset"/> says what stays.</summary>
    private void ResetSettings()
    {
        ApplyLook(WholeLooks.Of(WholeLook.New), _ => { });
        foreach (var flag in VisualFlags.Definitions)
        {
            var plain = new VisualOptions();
            if (flag.Kind == VisualFlagKind.Toggle) { _visuals.SetToggle(flag.Key, plain.IsOn(flag.Key)); ApplyOptionsRemoteTimeline(flag.Key, plain.IsOn(flag.Key)); }
            else if (flag.Kind == VisualFlagKind.Range) _visuals.SetValue(flag.Key, plain.Value(flag.Key));
            else _visuals.SetChoice(flag.Key, plain.Choice(flag.Key));
        }
        SettingsReset.Reset(_upscaling, []);
        SelectSkyTier(_upscaling.Sky);
        _debrisGeo.Density = _upscaling.Debris;
        SettingsReset.Reset(_hudSettings, SettingsReset.KeptHud);
        ApplyQuality(QualityPresets.Of(QualityPreset.Best), null);
        ChangeSoundPreferences(p => SettingsReset.Reset(p, SettingsReset.KeptPreferences));
        var prefs = _optionsPrefs;
        MouseOptions.Apply(_mouseFlight, prefs);
        (_mouseFlight.LinearControls, _mouseFlight.Deadzone) = (false, MouseFlightController.DeadZone);
        _mouseFlightEnabled = InputLayouts.MouseFlightByDefault(_keyBindLayoutSeen);
        if (_mouseFlightEnabled) _mouseFlight.Enable(); else _mouseFlight.Reset();
        ForceFeedback.SetEnabled(prefs.EnableForceFeedback);
        ApplySoundPreferences(prefs);
        if (_sound is { } sound) { UseNewEffects(sound, prefs.NewEffects); (sound.Quality, sound.Sound3DEnabled) = (prefs.AudioQuality, prefs.Enable3DSound); }
        _music?.Restore(prefs.Music, prefs.MusicLevel);
        ApplyVoiceCaptions(prefs.VoiceCaptions);
        (_onlineMusic, _botChatter, _bombProposals, _chatFilterChatsToAll, _chatHistoryVisible) = (prefs.OnlineMusic, prefs.BotChatter, prefs.BombRunProposals, prefs.FilterChatsToAll, true);
        ApplyOptionsChatFilter();
        SaveVrComfort(prefs.VrVignette, prefs.VrSnapTurn);
        _vrAsked = false;   // the saved switch is off by now
        (_savedWindow, _chosenWindow, _startSummary) = (null, null, null);
        Console.WriteLine("[start] back to default settings (saved)");
    }

    // ── keys, pointer and pad ───────────────────────────────────────────────

    private float _launcherScale = 1f;
    private bool _startDragging;
    private PadNav _startPad;

    private (float W, float H) StartSize()
    {
        var target = GraphicsDevice.PresentationParameters;
        return (target.BackBufferWidth / _launcherScale, target.BackBufferHeight / _launcherScale);
    }

    private LauncherLayout StartLayout(LauncherContent content) { var (w, h) = StartSize(); return LauncherLayout.Of(content, w, h, _start.First); }

    private static int IndexOf(LauncherLayout layout, string id)
    {
        for (int i = 0; i < layout.Items.Count; i++) if (layout.Items[i].Id == id) return i;
        return -1;
    }

    private void UpdateStartWindow(KeyboardState ks, bool up, bool down, bool enter, bool esc, bool tab, PadNav pad)
    {
        FollowSystemLook();
        LookForVr();
        LookForSticks();
        FollowHostedGame();
        if (UpdateTakenKey(ks, cancel: esc && !_iEsc || _introClick)) { _startPad = pad; return; }
        var was = _startPad;
        _startPad = pad;
        int dx = (ks.IsKeyDown(Keys.Right) && !_iRight || pad.Right && !was.Right ? 1 : 0) - (ks.IsKeyDown(Keys.Left) && !_iLeft || pad.Left && !was.Left ? 1 : 0);
        int dy = (down && !_iDown ? 1 : 0) - (up && !_iUp ? 1 : 0);
        bool go = enter && !_iEnter;
        float x = _introMouseAt.X / _launcherScale, y = _introMouseAt.Y / _launcherScale;
        if (dx != 0 || dy != 0 || go) _start.ByKeys = true;
        else if (_introPointerMoved || _introClick) _start.ByKeys = false;

        if (_start.Question != StartQuestion.None)
        {
            if (_start.Expired(_nowSeconds) || esc && !_iEsc) { Answer(false); return; }
            var (w, h) = StartSize();
            var (_, yes, no) = StartWindowModel.QuestionPlaces(w, h);
            bool On(IntroRect r) => x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom;
            if (dx != 0 || dy != 0) _start.YesChosen = !_start.YesChosen;
            else if ((_introPointerMoved || _introClick) && (On(yes) || On(no))) _start.YesChosen = On(yes);
            if (go || _introClick && (On(yes) || On(no))) Answer(_start.YesChosen);
            return;
        }
        if (StopTyping(enter && !_iEnter, up && !_iUp || down && !_iDown || tab && !_iTab, esc && !_iEsc)) return;
        if (esc && !_iEsc)
        {
            if (_start.Page == StartPage.First) { Exit(); return; }
            if (Hosting) { AskToStopHost(); return; }
            if (_start.Page == StartPage.Host) KeepHostChoices();
            if (_start.Search.Length > 0) { _start.Find(""); return; }
            _startSummary = null;
            _start.Show(StartPage.First);
            return;
        }
        if (_start.Page is not (StartPage.First or StartPage.Host) && (tab && !_iTab || pad.LeftShoulder && !was.LeftShoulder || pad.RightShoulder && !was.RightShoulder))
        {
            bool back = pad.LeftShoulder || tab && (ks.IsKeyDown(Keys.LeftShift) || ks.IsKeyDown(Keys.RightShift));
            _start.Show(_start.Beside(back ? -1 : 1));
            return;
        }

        var content = StartContent();
        var layout = StartLayout(content);
        int hit = layout.Hit(x, y);
        if (_introWheel != 0 && content.Sections.Count > 0) { Scroll(content, layout, -_introWheel * 2); return; }
        if (!_introMouseDown) _startDragging = false;
        if (hit >= 0 && !_startDragging && (_introPointerMoved || _introClick)) _start.Selected = layout.Items[hit].Id;
        int at = IndexOf(layout, _start.Selected);
        if (at < 0) at = Math.Max(0, IndexOf(layout, _start.Page == StartPage.First ? "Play:Play" : _start.Page == StartPage.Host ? StartWindowModel.HostAndPlay : $"Tab:{_start.Page}"));
        var item = layout.Items[at];
        if (_introClick && hit >= 0 && item.Row.SetPercent is not null && x >= LauncherLayout.Bar(item).X - 10) _startDragging = true;
        if (_startDragging)
        {
            if (item.Row.SetPercent is { } set && LauncherLayout.PercentAt(item, x) is var percent && percent != item.Row.Percent) set(percent);
            return;
        }
        if (_introClick) _start.Editing = null;
        if (_introClick) { if (hit >= 0 && item.Row.Percent is null && item.Kind != ItemKind.Field) item.Row.Change(item.Kind == ItemKind.Stepper ? LauncherLayout.Side(item, x) : 0); }
        else if (go) { if (item.Row.Percent is null) item.Row.Change(0); }
        else if (dx != 0 && item.Steps) item.Row.Change(dx);
        else if (dx != 0 || dy != 0)
            _start.Selected = dy != 0 && content.Sections.Count > 0 && item.Kind is not (ItemKind.Tab or ItemKind.Section or ItemKind.Button or ItemKind.Field or ItemKind.Clear) ? InList(content, layout, at, dy) : layout.Items[layout.Next(at, dx, dy)].Id;
    }

    private void Scroll(LauncherContent content, LauncherLayout layout, int lines)
        => _start.First = Math.Clamp(_start.First + lines, 0, content.Groups[0].Rows.Count - layout.RowsShown);

    /// <summary>One line up or down in a long list; the list follows at its ends.</summary>
    private string InList(LauncherContent content, LauncherLayout layout, int at, int dy)
    {
        var rows = content.Groups[0].Rows;
        int line = Enumerable.Range(0, rows.Count).First(i => ReferenceEquals(rows[i], layout.Items[at].Row)) + dy;
        if (line < 0 || line >= rows.Count) return layout.Items[layout.Next(at, 0, dy)].Id;
        if (line < _start.First) _start.First = line;
        else if (line >= _start.First + layout.RowsShown) _start.First = line - layout.RowsShown + 1;
        return StartLayout(content).Items.First(i => ReferenceEquals(i.Row, rows[line])).Id;
    }

    // ── the picture ─────────────────────────────────────────────────────────

    private LauncherPainter? _launcherPainter;
    private LauncherShip? _launcherShip;
    private string? _startSummary;
    private int _startFrames;

    /// <summary>What Play starts: "Modern, Best, borderless 5120 x 2160".</summary>
    private string StartSummary()
    {
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        var look = WhichLook();
        var preset = QualityPresets.Which(QualityNow());
        var parts = new List<string> { _classicEffects ? "Classic" : "Modern" };
        if (look == WholeLook.Best) parts.Add("every effect");
        if (preset != QualityPreset.Own) parts.Add(QualityPresets.Name(preset));
        if (preset == QualityPreset.Own || look == WholeLook.Own || SettingsReset.HasOwn(prefs, _hudSettings, _upscaling)) parts.Add("own settings");
        var window = WantedWindow;
        if (VrWanted) parts.Add("VR headset");
        parts.Add($"{WindowRules.Name(window.Mode).ToLowerInvariant()} {new ScreenSize(window.Width, window.Height)}");
        return string.Join(", ", parts);
    }

    private void DrawStartWindow()
    {
        bool dark = SystemLooks.IsDark(ChosenTheme, _systemLookNow);
        var ink = dark ? LauncherPalette.Dark : LauncherPalette.Light;
        var content = StartContent();
        var layout = StartLayout(content);
        var (w, h) = StartSize();
        bool asking = _start.Question == StartQuestion.KeepWindow;
        // The window first: the ship is loaded once there is something to look at.
        if (++_startFrames > 3 && !asking)
            (_launcherShip ??= new()).Draw(GraphicsDevice, _nativeShipRenderer, _classicEffects ? ShipLook.Classic : ShipLook.Remodelled, dark, _systemLookNow.Still || Hosting,
                (int)MathF.Round(layout.Ship.Width * _launcherScale), _nowSeconds);
        if (_launcherPainter?.Scale != _launcherScale) { _launcherPainter?.Dispose(); _launcherPainter = new(GraphicsDevice, _spriteBatch, Content, _launcherScale); }
        var paint = _launcherPainter!;
        paint.Begin();
        try
        {
            paint.Plate(new IntroRect(0, 0, w + 1, h + 1), 0, ink.Ground);
            if (!asking)
            {
                var ship = layout.Ship;
                paint.Glow(new(ship.X - ship.Width * .25f, ship.Y - ship.Height * .25f, ship.Width * 1.5f, ship.Height * 1.5f), ink.Glow);
                if (_launcherShip?.Picture is { } picture) paint.Picture(picture, ship, _launcherShip.Opacity);
                DrawLauncherPage(paint, ink, content, layout);
            }
            if (_start.Question != StartQuestion.None) DrawLauncherQuestion(paint, ink, w, h);
        }
        finally { paint.End(); }
    }

    private void DrawLauncherPage(LauncherPainter paint, LauncherPalette ink, LauncherContent content, LauncherLayout layout)
    {
        bool first = content.Play is not null;
        if (first) paint.Write(paint.Name, "ALLEGIANCE", new(layout.Items[0].Place.X, 40, 420, 56), ink.Text);
        paint.Write(paint.Text, StartVersion(), layout.Version, ink.Dim, first ? 0 : 1);
        foreach (var panel in layout.Panels)
        {
            paint.Plate(panel.Place, 10, ink.Panel, ink.Edge);
            paint.Write(paint.Bold, panel.Title, new(panel.Place.X + 14, panel.Place.Y + 4, panel.Place.Width - 28, 28), ink.Text);
        }
        var tabs = layout.Items.Where(i => i.Kind == ItemKind.Tab).ToArray();
        if (tabs.Length > 0) paint.Plate(new(tabs[0].Place.X, tabs[0].Place.Y, tabs[^1].Place.Right - tabs[0].Place.X, tabs[0].Place.Height), 18, ink.Control, ink.Edge);
        if (layout.Track is { } track && layout.Thumb is { } thumb) { paint.Plate(track, 3, ink.Control); paint.Plate(thumb, 3, ink.Dim); }

        LauncherItem? selected = null;
        foreach (var item in layout.Items)
        {
            bool on = item.Id == _start.Selected;
            if (on) selected = item;
            if (on && _start.ByKeys && _start.Question == StartQuestion.None)   // a frame for the keys and the pad
            {
                var r = item.Place;
                paint.Plate(new IntroRect(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6), item.Kind == ItemKind.Tab ? 21 : item.Kind == ItemKind.Play ? 17 : 11, item.Kind == ItemKind.Play ? ink.Text : ink.Accent);
                if (item.Kind == ItemKind.Tab) paint.Plate(r, 18, ink.Control);
            }
            DrawLauncherItem(paint, ink, item, on);
        }
        string? note = StartTakesKey ? _startKeyNote ?? $"Press the new key for \"{_startControls!.NameOf(_startControls.Keys.CapturingAction!)}\", alone or together with Ctrl, Alt or Shift. ESC or a click cancels." : first ? _startSummary ??= StartSummary() : selected?.Row.Detail ?? (selected?.Row.Value is { Length: > 20 } cut ? cut : null);
        bool wrong = _start.Page == StartPage.Host && _hostError is not null;
        if (_start.Page == StartPage.Host) { DrawHostTitle(paint, ink, layout); note = _hostError ?? note ?? HostNote(); }
        if (note is not null) paint.Write(paint.Text, note, layout.Note, wrong ? ink.Warning : ink.Dim);
    }

    private void DrawLauncherItem(LauncherPainter paint, LauncherPalette ink, LauncherItem item, bool on)
    {
        var (place, row) = (item.Place, item.Row);
        switch (item.Kind)
        {
            case ItemKind.Play:
                paint.Plate(place, 14, on ? Color.Lerp(ink.Accent, ink.Text, .12f) : ink.Accent);
                paint.Write(paint.Title, row.Label, place, ink.OnAccent, .5f);
                return;
            case ItemKind.Tab:
                if (item.Chosen) paint.Plate(place, 18, ink.Panel, ink.Accent, 1.5f);
                paint.Write(item.Chosen ? paint.Bold : paint.Text, row.Label, place, item.Chosen || on ? ink.Text : ink.Dim, .5f);
                return;
            case ItemKind.Section:
                if (item.Chosen) paint.Plate(place, 8, ink.Panel, ink.Edge);
                else if (on) paint.Plate(place, 8, ink.Control);
                if (item.Chosen) paint.Plate(new IntroRect(place.X + 1, place.Y + 8, 3, place.Height - 16), 1, ink.Accent);
                paint.Write(item.Chosen ? paint.Bold : paint.Text, row.Label, new(place.X + 14, place.Y, place.Width - 20, place.Height), item.Chosen || on ? ink.Text : ink.Dim);
                return;
            case ItemKind.Field:
                bool typing = on && _start.ByKeys || row.Value is { Length: > 0 };
                paint.Plate(place, 7, ink.Ground, on ? ink.Accent : ink.Edge);
                paint.Write(paint.Text, typing ? row.Value + (_nowSeconds % 1 < .6 ? "|" : "") : "Find an action or a key", new(place.X + 10, place.Y, place.Width - 16, place.Height), typing ? ink.Text : ink.Dim);
                return;
            case ItemKind.Clear:
                paint.Plate(place with { X = place.X + 4, Width = place.Width - 4 }, 7, on ? ink.Hover : ink.Control, ink.Edge);
                paint.Write(paint.Text, "x", place with { X = place.X + 4, Width = place.Width - 4 }, ink.Text, .5f);
                return;
            case ItemKind.Button when place.Height > LauncherLayout.RowHeight - .5f && place.Width < 400:
                if (row.Main) paint.Plate(place, 9, on ? Color.Lerp(ink.Accent, ink.Text, .12f) : ink.Accent);
                else paint.Plate(place, 9, on ? ink.Hover : ink.Control, ink.Edge);
                if (row.Label == "Back") paint.Arrow(place.X + 20, place.CenterY, -1, ink.Text);
                paint.Write(place.Height > 40 ? paint.Bold : paint.Text, row.Label, row.Label == "Back" ? place with { X = place.X + 14 } : place, row.Main ? ink.OnAccent : ink.Text, .5f);
                return;
        }

        if (on) paint.Plate(place, 7, ink.Control);
        var control = LauncherLayout.Control(item);
        float room = control.X - place.X - 16;
        paint.Write(paint.Text, row.Label, new(place.X + 8, place.Y, room, place.Height), ink.Text);
        switch (item.Kind)
        {
            case ItemKind.Key:
                bool waits = StartTakesKey && _startControls!.Keys.CapturingAction == row.Key;
                paint.Plate(control, 7, waits ? ink.Accent : on ? ink.Hover : ink.Control, waits ? ink.Accent : ink.Edge);
                paint.Write(paint.Text, waits ? "Press a key" : row.Value is { Length: > 0 } key ? key : "no key", control with { X = control.X + 6, Width = control.Width - 12 },
                    waits ? ink.OnAccent : row.Value is { Length: > 0 } ? ink.Text : ink.Dim, .5f);
                break;
            case ItemKind.Switch:
                bool lit = row.On == true;
                var body = new IntroRect(control.X, control.CenterY - 11, control.Width, 22);
                paint.Plate(body, 11, lit ? ink.Accent : ink.Panel, lit ? ink.Accent : ink.Dim, 1.5f);
                paint.Plate(new IntroRect(lit ? body.Right - 18 : body.X + 4, body.Y + 4, 14, 14), 7, lit ? ink.OnAccent : ink.Dim);
                break;
            case ItemKind.Slider:
                var bar = LauncherLayout.Bar(item);
                float filled = bar.Width * Math.Clamp(row.Percent ?? 0, 0, 100) / 100f;
                paint.Plate(bar, 2, on ? ink.Hover : ink.Control);
                if (on) paint.Plate(bar, 2, ink.Edge);
                paint.Plate(bar with { Width = filled }, 2, ink.Accent);
                paint.Plate(new IntroRect(bar.X + filled - 8, bar.CenterY - 8, 16, 16), 8, ink.Accent);
                paint.Write(paint.Text, row.Value ?? "", new(bar.Right + 6, control.Y, control.Right - bar.Right - 6, control.Height), ink.Text, 1);
                break;
            case ItemKind.Entry:
                bool writes = _start.Editing == item.Id;
                paint.Plate(control, 7, ink.Ground, writes || on ? ink.Accent : ink.Edge);
                // The end of a long text is what is being typed.
                string typed = row.Value ?? "";
                while (writes && typed.Length > 0 && paint.Wide(paint.Text, typed + "|") > control.Width - 16) typed = typed[1..];
                paint.Write(paint.Text, writes ? typed + (_nowSeconds % 1 < .6 ? "|" : "") : typed.Length > 0 ? typed : "none", new(control.X + 8, control.Y, control.Width - 12, control.Height), writes || typed.Length > 0 ? ink.Text : ink.Dim);
                break;
            case ItemKind.Fixed:
                paint.Write(paint.Text, row.Value ?? "", control, ink.Text, 1);
                break;
            case ItemKind.Stepper:
                paint.Plate(control, 7, on ? ink.Hover : ink.Control);
                paint.Arrow(control.X + 15, control.CenterY, -1, ink.Text);
                paint.Arrow(control.Right - 15, control.CenterY, 1, ink.Text);
                paint.Write(paint.Text, row.Value ?? "", new(control.X + 28, control.Y, control.Width - 56, control.Height), ink.Text, .5f);
                break;
            default:
                paint.Plate(control, 7, on ? ink.Hover : ink.Control, ink.Edge);
                paint.Write(paint.Text, "Change", control, ink.Text, .5f);
                break;
        }
    }

    private void DrawLauncherQuestion(LauncherPainter paint, LauncherPalette ink, float w, float h)
    {
        bool window = _start.Question == StartQuestion.KeepWindow;
        if (!window) paint.Plate(new IntroRect(0, 0, w + 1, h + 1), 0, Color.Black * .55f);
        var (box, yes, no) = StartWindowModel.QuestionPlaces(w, h);
        paint.Plate(box, 12, ink.Panel, ink.Edge);
        var ask = QuestionText();
        IntroRect Line(float y) => new(box.X + 24, box.Y + y, box.Width - 48, 28);
        paint.Write(paint.Title, ask.Title, Line(20), ink.Text);
        paint.Write(paint.Text, ask.What, Line(56), ink.Text);
        string[] then = ask.Then.Split('\n');
        for (int i = 0; i < then.Length; i++) paint.Write(paint.Text, then[i], Line(84 + 24 * i), window ? ink.Warning : ink.Dim);
        void Choice(IntroRect place, string text, bool on)
        {
            paint.Plate(place, 9, on ? ink.Accent : ink.Control, on ? ink.Accent : ink.Edge);
            paint.Write(paint.Bold, text, place, on ? ink.OnAccent : ink.Text, .5f);
        }
        Choice(yes, ask.Yes, _start.YesChosen);
        Choice(no, ask.No, !_start.YesChosen);
    }

    private (string Title, string What, string Then, string Yes, string No) QuestionText()
    {
        switch (_start.Question)
        {
            case StartQuestion.SwapKeys:
                var (taken, swap) = StartControls.Conflict();
                return ("Swap the keys?", taken, swap, "Swap", "Cancel");
            case StartQuestion.StandardKeys:
                return ("Back to the standard keys?", "Every key you changed goes back.", "All other settings stay.", "Back to standard", "Cancel");
            case StartQuestion.OtherLayout:
                return ("Change the standard keys?", $"The {LayoutName(InputLayouts.Next(StartControls.Keys.Map.Layout))} takes the place of all keys.", "The keys you changed yourself are lost.", "Change them", "Cancel");
            case StartQuestion.StopHost or StartQuestion.CloseHost:
                return HostQuestion();
            case StartQuestion.Defaults:
                return ("Back to default settings?", "Look, quality, window, VR, sound, mouse and Advanced.", "Your name, passwords, keys, recordings and look packs stay.", "Back to defaults", "Cancel");
            default:
                return ("Keep this window?", $"{WindowRules.Name(_shownWindow.Mode)}, {new ScreenSize(_shownWindow.Width, _shownWindow.Height)}",
                    $"It goes back by itself in {_start.SecondsLeft(_nowSeconds)} s", "Keep it", "Go back");
        }
    }
}
