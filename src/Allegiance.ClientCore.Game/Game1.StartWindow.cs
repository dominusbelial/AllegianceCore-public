using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.StartWindow;
using Allegiance.ClientCore.State;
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
        /// <summary>One start with the plainest settings, for somebody whose own do not work.</summary>
        public bool SafeSettings;
    }

    private readonly StartWindowModel _start = new();
    private bool _startWindowWanted;
    private IntroView _startThen = IntroView.Main;
    private WindowChoice? _savedWindow;
    /// <summary>The window as it is, and as the rows have it.</summary>
    private WindowChoice _shownWindow = WindowChoice.Default, _wantedWindow = WindowChoice.Default;
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private long _windowChangedAt;
    private bool _startDragging;
    private PadNav _startPad;
    private (float W, float H) _startSize;

    private void PrepareStartWindow(LaunchOptions opts)
    {
        _startWindowWanted = opts.StartWindow;
        _savedWindow = opts.Window;
        if (opts.SafeSettings) SaveSafeSettings();
        _shownWindow = _wantedWindow = _savedWindow is { Mode: WindowMode.Window } saved ? WindowRules.Fit(saved, [])
            : new() { Mode = opts.Borderless ? WindowMode.Borderless : WindowMode.Window, Width = opts.WindowWidth ?? WindowChoice.DefaultWidth, Height = opts.WindowHeight ?? WindowChoice.DefaultHeight };
    }

    /// <summary>Before the content is loaded: the targets are then made for the right size.</summary>
    private void ShowSavedWindow()
    {
        if (!_startWindowWanted && _savedWindow is null) return;
        _monitors = Monitors.Read();
        if (_savedWindow is not { } saved) return;
        ShowWindow(saved);
        _wantedWindow = _shownWindow;
    }

    /// <param name="asItWas">A window that was there before comes back as it was, even if it would not be offered.</param>
    private void ShowWindow(WindowChoice choice, bool asItWas = false)
    {
        var before = _shownWindow;
        if (!asItWas) choice = WindowRules.Fit(choice, _monitors);
        var monitor = WindowRules.MonitorOf(choice, _monitors);
        try
        {
            // SDL fills the monitor the window lies on, so it goes there first.
            if (_graphics.IsFullScreen) { _graphics.IsFullScreen = false; _graphics.ApplyChanges(); }
            Window.IsBorderless = choice.Mode == WindowMode.Borderless;
            if (choice.Mode != WindowMode.Window) Window.Position = new Point(monitor.X, monitor.Y);
            (_graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight) = (choice.Width, choice.Height);
            _graphics.HardwareModeSwitch = choice.Mode == WindowMode.FullScreen && new ScreenSize(choice.Width, choice.Height) != monitor.Desktop;
            _graphics.IsFullScreen = choice.Mode == WindowMode.FullScreen;
            _graphics.ApplyChanges();
            if (choice.Mode == WindowMode.Borderless) Window.Position = new Point(monitor.X, monitor.Y);
            else if (choice.Mode == WindowMode.Window && monitor.Known && (before.Mode != WindowMode.Window || before.Monitor != choice.Monitor))
                Window.Position = new Point(monitor.X + (monitor.Desktop.Width - choice.Width) / 2, monitor.Y + Math.Max(32, (monitor.Desktop.Height - choice.Height) / 2));
        }
        catch (Exception e) when (e is InvalidOperationException or NoSuitableGraphicsDeviceException or ArgumentException)
        {
            Console.WriteLine($"[window] {choice.Mode} {choice.Width}x{choice.Height} cannot be shown: {e.Message}");
        }
        _shownWindow = choice;
        _windowChangedAt = Environment.TickCount64;
        Console.WriteLine($"[window] {choice.Mode} {choice.Width}x{choice.Height} on monitor {choice.Monitor + 1} of {Math.Max(1, _monitors.Count)}");
    }

    private void SaveWindow(WindowChoice? choice)
    {
        _savedWindow = choice;
        ChangeSoundPreferences(p => p.Window = choice);
        Console.WriteLine(choice is null ? "[window] back to the default (saved)" : "[window] kept (saved)");
    }

    /// <summary>The player pulled the window to another size: that is the one the rows go on from.</summary>
    private void NoteWindowSize()
    {
        if (_start.Asking || _shownWindow.Mode != WindowMode.Window || Environment.TickCount64 - _windowChangedAt < 700) return;
        var target = GraphicsDevice.PresentationParameters;
        var now = _shownWindow with { Width = target.BackBufferWidth, Height = target.BackBufferHeight };
        if (now == _shownWindow) return;
        if (_wantedWindow == _shownWindow) _wantedWindow = now;
        _shownWindow = now;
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
        if (_nativeShipRenderer is { } ships) (ships.HdTexturesEnabled, ships.HdPbrEnabled) = (_upscaling.HdTextures, _upscaling.HdPbr);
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
        prefs.Window = _savedWindow = null;
        prefs.Save(_playerPrefsPath);
        try { _upscaling.Save(UpscalingSettings.DefaultPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"[quality] cannot save graphics preferences: {e.Message}"); }
        Console.WriteLine("[quality] safe settings: 1280x720 in a window, quality Low (saved)");
    }

    // ── the rows ────────────────────────────────────────────────────────────

    private List<StartRow> StartRows()
    {
        if (_start.Asking)
            return [new("Keep this window", null, null, _ => AnswerWindow(true), Button: true), new("Go back", null, null, _ => AnswerWindow(false), Button: true)];
        return _start.Tab == StartWindowModel.Page.Normal ? NormalRows() : AdvancedRows();
    }

    private List<StartRow> NormalRows()
    {
        EnsureOptionsPrefs();
        var look = WhichLook();
        bool original = _classicEffects;   // not the ships: they can be the old ones in an otherwise new look
        string experience = original ? "Classic" : "Modern";
        if (look == WholeLook.Best) experience += ", every effect";
        if (look == WholeLook.Own) experience += ", with your changes";
        var preset = QualityPresets.Which(QualityNow());
        var wanted = _wantedWindow;
        var monitor = WindowRules.MonitorOf(wanted, _monitors);
        List<StartRow> rows =
        [
            new("Play", null, "on to the main menu", _ => PlayFromStart(), Button: true),
            new("Experience", experience, original ? "ships, sky, effects, sounds and HUD as in 2000" : "new ships, sky, effects and sounds", _ => ShowSide(toOriginal: !original)),
            new("Quality", QualityPresets.Name(preset), QualityPresets.Describe(preset), StepQuality),
            new("Window", WindowRules.Name(wanted.Mode), wanted.Mode == WindowMode.Window ? "you can also pull its edges with the mouse" : "fills the monitor",
                d => _wantedWindow = WindowRules.StepMode(wanted, d == 0 ? 1 : d, _monitors)),
            new("Resolution", new ScreenSize(wanted.Width, wanted.Height).ToString(),
                wanted.Mode == WindowMode.Borderless ? "borderless always has the size of the monitor" : "asks whether to keep it, and goes back by itself if you do not answer",
                d => _wantedWindow = WindowRules.StepSize(wanted, d == 0 ? 1 : d, _monitors)),
        ];
        if (_monitors.Count > 1)
            rows.Add(new("Monitor", $"{wanted.Monitor + 1}: {monitor.Name}", null, d => _wantedWindow = WindowRules.StepMonitor(wanted, d == 0 ? 1 : d, _monitors)));
        if (wanted != (_savedWindow ?? WindowChoice.Default))
            rows.Add(new(wanted == _shownWindow ? "Keep this window size" : "Try this window", null, "Play does it, too", _ => UseWantedWindow(thenPlay: false), Button: true));
        var volumes = _optionsPrefs.Volumes;
        for (int i = 0; i < OptionsMenuModel.VolumeLabels.Length; i++)
        {
            int at = i;
            rows.Add(new(OptionsMenuModel.VolumeLabels[i], $"{volumes[i]} %", "volume", d => ChangeOptionsVolumes(volumes.With(at, volumes[at] + d * SoundVolumes.Step)),
                volumes[i], percent => ChangeOptionsVolumes(volumes.With(at, percent))));
        }
        const float least = MouseFlightController.MinMouseSensitivity, most = MouseFlightController.MaxMouseSensitivity;
        float speed = _mouseFlight.MouseSensitivity;
        rows.Add(new("Mouse sensitivity", MouseOptions.Percent(speed), null, d => { if (d != 0) StepMouseSensitivity(d * 5); },
            (int)MathF.Round((speed - least) / (most - least) * 100),
            percent => { int steps = (int)MathF.Round((least + percent / 100f * (most - least) - speed) * 100); if (steps != 0) StepMouseSensitivity(steps); }));
        rows.Add(new("Invert mouse up and down", OptionsMenuModel.OnOff(_mouseFlight.InvertPitch), null, _ => SetInvertMouseY(!_mouseFlight.InvertPitch)));
        bool skip = _optionsPrefs.SkipStartWindow;
        rows.Add(new("Do not show this window again", OptionsMenuModel.OnOff(skip), $"the options in the game have the same settings; {StartRules.AskFor} shows it again",
            _ => ChangeSoundPreferences(p => p.SkipStartWindow = !skip)));
        rows.Add(new("Use safe settings", null, "1280 x 720 in a window and quality Low, for when something does not work", _ => UseSafeSettings(), Button: true));
        rows.Add(new("Quit", null, null, _ => Exit(), Button: true));
        return rows;
    }

    /// <summary>The lines of the options menu and of the graphics panel, made by them and changed by them. A new flag is here by itself.</summary>
    private List<StartRow> AdvancedRows()
    {
        List<StartRow> rows = [new("Show", StartWindowModel.Name(_start.Part), "LEFT and RIGHT change the list", _start.StepPart)];
        if (_start.Part == StartWindowModel.Section.Graphics)
        {
            var lines = GraphicsPanelRows();
            for (int i = 0; i < lines.Count - RemodelRowCount; i++)   // the packs have a screen of their own
            {
                int at = i;
                rows.Add(StartRow.FromMenu(lines[i], null, d => { if (ChangeGraphicsRow(at, d == 0 ? 1 : d)) SaveGraphicsPanel(); }));
            }
            return rows;
        }
        var state = CurrentOptionsState();
        OptionsMenuModel.Page[] pages = _start.Part switch
        {
            StartWindowModel.Section.Pictures => [OptionsMenuModel.Page.Visuals],
            StartWindowModel.Section.Sound => [OptionsMenuModel.Page.Sound],
            _ => [OptionsMenuModel.Page.Game, OptionsMenuModel.Page.Chat, OptionsMenuModel.Page.Mouse],
        };
        if (_start.Part == StartWindowModel.Section.Pictures)
            rows.Add(new("Look", WholeLooks.Name(WhichLook()), WholeLooks.Describe(WhichLook()), _ => NextWholeLook()));
        foreach (var page in pages)
        {
            var menu = OptionsMenuModel.At(page);
            var lines = menu.Rows(state);
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Command is not { } command || OptionsMenuModel.OpensAnotherScreen(command)) continue;
                int at = i;
                rows.Add(StartRow.FromMenu(lines[i].Label, lines[i].Detail, _ => { menu.Row0 = at; RunOptionsCommand(command, menu, state); }));
            }
        }
        return rows;
    }

    // ── what the rows do ────────────────────────────────────────────────────

    private void OpenStartWindow(IntroView then)
    {
        _startWindowWanted = false;
        _startThen = then;
        _introView = IntroView.Start;
        _start.Show(StartWindowModel.Page.Normal);
        Console.WriteLine($"[start] start window ({_monitors.Count} monitors)");
    }

    private void PlayFromStart()
    {
        if (_wantedWindow != _shownWindow) UseWantedWindow(thenPlay: true);
        else LeaveStartWindow();
    }

    private void LeaveStartWindow()
    {
        _introView = _startThen;
        Console.WriteLine("[start] -> main menu");
    }

    private void UseWantedWindow(bool thenPlay)
    {
        if (_wantedWindow == _shownWindow) { SaveWindow(_shownWindow); return; }
        var before = _shownWindow;
        ShowWindow(_wantedWindow);
        _wantedWindow = _shownWindow;
        _start.Ask(before, thenPlay, _nowSeconds);
    }

    private void AnswerWindow(bool keep)
    {
        if (_start.Before is not { } before) return;
        bool play = keep && _start.ThenPlay;
        _start.Answered();
        if (keep) SaveWindow(_shownWindow == WindowChoice.Default ? null : _shownWindow);
        else
        {
            ShowWindow(before, asItWas: true);
            _wantedWindow = _shownWindow;
        }
        if (play) LeaveStartWindow();
    }

    private void UseSafeSettings()
    {
        var now = QualityNow();
        ApplyQuality(QualityPresets.Of(QualityPreset.Low), QualityPresets.Which(now) == QualityPreset.Own ? now : IntroPreferences.Load(_playerPrefsPath).OwnQuality);
        if (_shownWindow != WindowChoice.Default) ShowWindow(WindowChoice.Default);
        _wantedWindow = _shownWindow;
        SaveWindow(null);
    }

    private void UpdateStartWindow(KeyboardState ks, bool up, bool down, bool enter, bool esc, bool tab, PadNav pad)
    {
        NoteWindowSize();
        if (_start.Expired(_nowSeconds)) AnswerWindow(false);
        var was = _startPad;
        _startPad = pad;
        var rows = StartRows();
        var (w, h) = _startSize;
        float scale = StartWindowModel.Scale(w, h);
        float vw = w / scale, vh = h / scale, x = _introMouseAt.X / scale, y = _introMouseAt.Y / scale;
        if (!_start.Asking && (tab && !_iTab || pad.LeftShoulder && !was.LeftShoulder || pad.RightShoulder && !was.RightShoulder
            || _introClick && w > 0 && StartWindowModel.HitTab(x, y, vw) is >= 0 and var clicked && clicked != (int)_start.Tab))
        {
            _start.OtherTab();
            return;
        }
        if (up && !_iUp) _start.Move(-1, rows.Count);
        if (down && !_iDown) _start.Move(1, rows.Count);
        if (_introWheel != 0) _start.Select(_start.Selected - _introWheel, rows.Count);
        int hit = w > 0 ? _start.Hit(x, y, rows.Count, vw, vh) : -1;
        if (hit >= 0 && (_introPointerMoved || _introClick) && !_startDragging) _start.Select(hit, rows.Count);
        if (esc && !_iEsc)
        {
            if (_start.Asking) AnswerWindow(false);
            else if (_start.Tab == StartWindowModel.Page.Advanced) _start.Show(StartWindowModel.Page.Normal);
            else { _wantedWindow = _shownWindow; LeaveStartWindow(); }
            return;
        }
        if (rows.Count == 0) return;
        var row = rows[Math.Clamp(_start.Selected, 0, rows.Count - 1)];
        if (!_introMouseDown) _startDragging = false;
        else if (_introClick && hit >= 0 && row.SetPercent is not null && StartWindowModel.PercentAt(x, vw, false) is not null) _startDragging = true;
        if (_startDragging)
        {
            if (row.SetPercent is { } set && StartWindowModel.PercentAt(x, vw, true) is { } percent && percent != row.Percent) set(percent);
            return;
        }
        bool left = ks.IsKeyDown(Keys.Left) && !_iLeft || pad.Left && !was.Left, right = ks.IsKeyDown(Keys.Right) && !_iRight || pad.Right && !was.Right;
        if (enter && !_iEnter || _introClick && hit >= 0) { if (row.Percent is null) row.Change(0); }
        else if (left != right && !row.Button) row.Change(right ? 1 : -1);
    }

    // ── the picture ─────────────────────────────────────────────────────────

    private void DrawStartWindow(float w, float h, Color title, Color dim, Color text)
    {
        _startSize = (w, h);
        float scale = StartWindowModel.Scale(w, h);
        (w, h) = (w / scale, h / scale);
        var rows = StartRows();
        var (first, count) = _start.Window(rows.Count, h);
        var frameRows = new List<ScreenRow>();
        var lines = new List<ScreenTextRun>();
        var plates = new List<ScreenPlate>();
        float Wide(string value) => _hudSmall.MeasureString(value).X;
        string Fit(string value, float room) => TeamPaneRenderer.Fit(FontText.Safe(_hudSmall, value), _hudSmall, room);
        void Centred(string value, float y, ScreenInkRole role, Color ink) => lines.Add(new(value, new Vector2(MathF.Round((w - Wide(value)) / 2f), y), 1f, role, ink));

        if (!_start.Asking)
            for (int i = 0; i < 2; i++)
            {
                var place = StartWindowModel.TabPlace(i, w);
                bool open = i == (int)_start.Tab;
                string name = ((StartWindowModel.Page)i).ToString();
                plates.Add(new(new RectangleF(place.X, place.Y, place.Width, place.Height), ScreenPlateRole.Selection, new Color(0.08f, 0.35f, 0.33f, 0.55f) * (open ? 1f : 0.35f)));
                lines.Add(new(name, new Vector2(MathF.Round(place.X + (place.Width - Wide(name)) / 2f), place.Y + 5), 1f, open ? ScreenInkRole.Title : ScreenInkRole.Dim, open ? title : dim));
            }
        for (int i = 0; i < count; i++)
        {
            var row = rows[first + i];
            bool selected = first + i == _start.Selected;
            var at = StartWindowModel.RowPlace(i, w);
            var band = new RectangleF(at.X, at.Y, at.Width, at.Height);
            if (selected) plates.Add(new(band, ScreenPlateRole.Selection, new Color(0.08f, 0.35f, 0.33f, 0.55f)));
            var (role, ink) = selected ? (ScreenInkRole.Title, title) : (ScreenInkRole.Body, text);
            float value = StartWindowModel.ValueX(w), y = at.Y + 3;
            string label = Fit(row.Label, row.Value is null ? at.Width - 24 : value - at.X - 24);
            frameRows.Add(BandedRow(row.Label, label, at.X + 12, y, band, selected, role, ink));
            if (row.Value is { } shown)
                lines.Add(new(Fit(selected && row.Percent is null ? $"< {shown} >" : shown, at.Right - value - 12), new Vector2(value, y), 1f, role, ink));
            if (row.Percent is not { } percent) continue;
            var bar = StartWindowModel.Bar(i, w);
            plates.Add(new(new RectangleF(bar.X, bar.Y + bar.Height / 2 - 1, bar.Width, 2), ScreenPlateRole.UnderlineIdle, new Color(0.2f, 0.45f, 0.45f)));
            if (percent > 0)
                plates.Add(new(new RectangleF(bar.X, bar.Y, bar.Width * percent / 100f, bar.Height), selected ? ScreenPlateRole.UnderlineActive : ScreenPlateRole.UnderlineIdle,
                    selected ? title : new Color(0.2f, 0.55f, 0.55f)));
        }
        string more = (first > 0 ? "^ more above   " : "") + (first + count < rows.Count ? "v more below" : "");
        if (more.Length > 0) lines.Add(new(more.Trim(), new Vector2(StartWindowModel.RowPlace(0, w).X + 12, h - 88), 1f, ScreenInkRole.Dim, dim));
        if (_start.Asking) Centred($"It goes back by itself in {_start.SecondsLeft(_nowSeconds)} s", h - 62, ScreenInkRole.Warning, Color.Orange);
        else if (rows.Count > 0 && rows[Math.Clamp(_start.Selected, 0, rows.Count - 1)].Detail is { Length: > 0 } detail) Centred(Fit(detail, w - 60), h - 62, ScreenInkRole.Body, text);
        Centred(_start.Asking ? "UP/DOWN or mouse select   ENTER or click choose   ESC go back"
            : _start.Tab == StartWindowModel.Page.Normal ? "UP/DOWN select   LEFT/RIGHT or click change   TAB advanced   ESC main menu"
            : "UP/DOWN select   LEFT/RIGHT or click change   TAB or ESC normal", h - 34, ScreenInkRole.Dim, dim);
        DrawIntroSubView(new IntroViewFrame(new Viewport(0, 0, (int)MathF.Round(w), (int)MathF.Round(h)), "start",
            _start.Asking ? "Keep this window?" : "ALLEGIANCE", _start.Asking ? $"{WindowRules.Name(_shownWindow.Mode)}, {new ScreenSize(_shownWindow.Width, _shownWindow.Height)}" : "",
            frameRows, lines, plates, new ScreenInks(title, text, dim, Color.Orange)));
    }
}
