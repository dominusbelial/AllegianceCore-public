using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.Core;
using Allegiance.Update.Remodel;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>RP1 — the remodel packs in the client: the offer beside the main menu, the screen, the options rows, and the pause during a match.
/// What it says is in <see cref="RemodelPackScreenModel"/>, the download in <see cref="RemodelPackService"/>. Without a service (tests, tools,
/// Android, benchmarks) nothing here runs, and nothing contacts any address.</summary>
public sealed partial class Game1
{
    public sealed partial class LaunchOptions
    {
        /// <summary>Where the packs come from. Only the desktop client sets it; null = no downloads and no menu for them.</summary>
        public Func<RemodelPackSource>? RemodelPackSource;
        /// <summary>The key that signed manifests are checked with; null = this copy cannot check packs.</summary>
        public string? RemodelPackKey;
    }

    private Func<RemodelPackSource>? _remodelSource;
    private string? _remodelKey;
    private RemodelPackService? _remodels;
    private RemodelPackScreenModel? _remodelScreen;
    private (float W, float H) _remodelWindow;
    /// <summary>0 = none, 1 = the offer, 2 = "Don't show again".</summary>
    private int _remodelFocus;
    private bool _remodelDismissed, _remodelFromOptions, _remodelWaited, _panelMouseDown;

    /// <summary>After the renderers have read the pack: it works, so the one before it may go. A player who just got their first pack wants to
    /// see it, so the ships change over once; the key (MA-020) changes them back.</summary>
    private void NoteRemodelPackOpened()
    {
        if (_nativeShipRenderer is not { HasRemodel: true } || ExternalPaths.Configured(ExternalResourceKind.RemodelPack) is not null
            || AssetSources.InstalledRemodel.Value.Folder is not { } folder) return;
        if (!new RemodelPackStore(Path.GetDirectoryName(folder)!).Opened(folder)) return;
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        prefs.Remodelled = true;
        prefs.Save(_playerPrefsPath);
        Console.WriteLine("[look] first start with a downloaded remodel pack: ships have the remodelled look");
    }

    private void StartRemodelPacks()
    {
        if (_remodelSource is null) return;
        bool own = ExternalPaths.Configured(ExternalResourceKind.RemodelPack) is not null;
        var (folder, problem) = own ? default : AssetSources.InstalledRemodel.Value;
        _remodelDismissed = IntroPreferences.Load(_playerPrefsPath).RemodelOfferDismissed;
        _remodels = new(new()
        {
            Root = ExternalPaths.RemodelPacksFolder(Environment.GetEnvironmentVariable),
            PublicKeyPem = _remodelKey,
            Source = _remodelSource,
            InUse = folder,
            OwnFolder = own,
            Damage = problem ?? "",
            Log = Console.WriteLine,
        });
        if (problem is not null) Console.WriteLine("[look] " + problem);
    }

    /// <summary>Once per frame, in every state. It only reads and sets flags; all work is on the service's own thread.</summary>
    private void UpdateRemodelPacks()
    {
        if (_remodels is not { } packs) return;
        packs.InMatch(_state is ClientState.SideSelect or ClientState.ReadyCheck or ClientState.Flying);
        var status = packs.Status;
        // The main menu needs to know whether there is something to offer. Asked once, and not when the player does not want the offer.
        if (_state == ClientState.Intro && status is { Look: RemodelLook.Unknown, OwnFolder: false }
            && (_introView == IntroView.Main && status.Installed is null && !_remodelDismissed || _introView == IntroView.Settings || _graphicsSettingsVisible))
            packs.Look();
        bool waits = status.Phase == RemodelPhase.PausedForMatch;
        if (waits && !_remodelWaited) _remodelLineUntil = double.PositiveInfinity;
        _remodelWaited = waits;
    }

    private const double RemodelLineSeconds = 10;
    private double _remodelLineUntil;

    /// <summary>The line at the top of a match, in the box of the other start-of-match lines and after them. Its time starts when it is first
    /// seen in the match itself; it goes when the download goes on.</summary>
    private string? RemodelWaitLine()
    {
        if (!_remodelWaited || _nowSeconds >= _remodelLineUntil) return null;
        if (_state == ClientState.Flying && double.IsPositiveInfinity(_remodelLineUntil)) _remodelLineUntil = _nowSeconds + RemodelLineSeconds;
        return $"The download of the remodelled ships waits during the match. {KeyOf("OpenGraphicsSettings").Label}, last row: go on now.";
    }

    private void StopRemodelPacks()
    {
        _remodels?.Dispose();
        _remodels = null;
    }

    // ── the row in the graphics panel (Ctrl+F6) ─────────────────────────────

    private int RemodelRowCount => _remodels is null ? 0 : 1;
    private int RemodelRow => LookPackFirstRow + LookPackRowCount;

    private string RemodelRowLabel()
    {
        var status = _remodels!.Status;
        string then = _state == ClientState.Intro ? "   (> opens)" : status.Phase == RemodelPhase.PausedForMatch ? "   (> go on now)"
            : status.Phase == RemodelPhase.Paused ? "   (> go on)" : status.Busy ? "   (> pause)" : "";
        return "Remodelled ships: " + RemodelPackScreenModel.Short(status, UsesBundledRemodel) + then;
    }

    /// <summary>In the menus the row opens the screen; in a match it is the choice to go on, or to pause again.</summary>
    private void UseRemodelRow()
    {
        if (_remodels is not { } packs) return;
        if (_state == ClientState.Intro) { _graphicsSettingsVisible = false; EnterRemodels(fromOptions: false); }
        else if (packs.Status.Phase is RemodelPhase.Paused or RemodelPhase.PausedForMatch) packs.Resume();
        else if (packs.Status.Busy) packs.Pause();
    }

    /// <summary>ENTER or a click on the row in the panel. Left and right come with the panel's other rows.</summary>
    private void UpdateRemodelRow(KeyboardState keys)
    {
        var mouse = PageMouse(HudMouse());
        bool click = mouse.LeftButton == ButtonState.Pressed && !_panelMouseDown;
        _panelMouseDown = mouse.LeftButton == ButtonState.Pressed;
        if (_remodels is null) return;
        int row = GraphicsRowFor(RemodelRow), place = row - _graphicsFirstRow;
        int panel = Math.Min(GraphicsPanelHeight(PanelRowCount), PageViewport.Height - 64);
        bool hit = click && place >= 0 && place < Math.Max(1, (panel - 105) / 46)
            && new Rectangle(44, 74 + place * 46, Math.Min(760, PageViewport.Width - 48) - 24, 28).Contains(mouse.Position);
        if (hit) _graphicsRow = row;
        if (hit || _graphicsRow == row && keys.IsKeyDown(Keys.Enter) && !_graphicsPrevious.IsKeyDown(Keys.Enter)) UseRemodelRow();
    }

    // ── the offer beside the main menu ──────────────────────────────────────

    private (string Label, IntroRect Place)[] RemodelOffer(float w, float h)
    {
        if (_remodels is null || w <= 0 || !QuickPlayOffered) return [];
        var (label, dismissable) = RemodelPackScreenModel.MainMenu(_remodels.Status, _remodelDismissed || UsesBundledRemodel);
        if (label is null) return [];
        var places = RemodelPackScreenModel.MainMenuPlaces(w, h, IntroEntries, dismissable ? 2 : 1);
        return places.Length == 0 ? [] : dismissable ? [(label, places[0]), (RemodelPackScreenModel.DismissLabel, places[1])] : [(label, places[0])];
    }

    /// <summary>RIGHT once more from Quick play steps onto the offer, and again onto "Don't show again"; LEFT goes back, UP and DOWN return to
    /// the column. ENTER or a click chooses. True when this frame belonged to it.</summary>
    private bool UpdateRemodelOffer(KeyboardState ks, bool up, bool down, bool enter)
    {
        if (_remodels is null) return false;
        var (w, h) = _quickPlayWindow;
        var offer = RemodelOffer(w, h);
        if (offer.Length == 0) { _remodelFocus = 0; return false; }
        _remodelFocus = Math.Min(_remodelFocus, offer.Length);
        int over = Array.FindIndex(offer, o => Inside(o.Place, _introMouseAt));
        if (over >= 0 && (_introClick || _introPointerMoved))
        {
            (_remodelFocus, _quickPlayFocused) = (over + 1, false);
            if (_introClick) { ChooseRemodelOffer(over); return true; }
        }
        else if (_introPointerMoved && QuickPlayScreenModel.Entry(w, h, IntroEntries) is { } quick && Inside(quick, _introMouseAt)) _remodelFocus = 0;
        bool left = ks.IsKeyDown(Keys.Left) && !_iLeft, right = ks.IsKeyDown(Keys.Right) && !_iRight;
        if (_remodelFocus == 0)
        {
            if (!right || !_quickPlayFocused) return false;
            (_remodelFocus, _quickPlayFocused) = (1, false);
            return true;
        }
        if (up && !_iUp || down && !_iDown) _remodelFocus = 0;
        else if (right) _remodelFocus = Math.Min(_remodelFocus + 1, offer.Length);
        else if (left) _quickPlayFocused = --_remodelFocus == 0;
        else if (enter && !_iEnter) ChooseRemodelOffer(_remodelFocus - 1);
        return !_introClick;   // a click beside it belongs to what lies there
    }

    private void ChooseRemodelOffer(int which)
    {
        if (which == 0) { EnterRemodels(fromOptions: false); return; }
        _remodelDismissed = true;
        _remodelFocus = 0;
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        prefs.RemodelOfferDismissed = true;
        prefs.Save(_playerPrefsPath);
        _optionsPrefsLoaded = false;   // a page that saves its own copy later must not undo it
        Console.WriteLine("[remodel] offer dismissed; the options still have it");
    }

    private void AddRemodelOffer(ref IntroMainFrame frame)
    {
        var offer = RemodelOffer(frame.Width, frame.Height);
        if (offer.Length == 0) return;
        string hint = frame.Hint.Replace("RIGHT quick play", "RIGHT quick play, remodels", StringComparison.Ordinal);
        frame = frame with
        {
            SideButtons = [.. offer.Select((o, i) => new IntroSideButton(o.Label, o.Place, _remodelFocus == i + 1))],
            Selected = _remodelFocus > 0 ? -1 : frame.Selected,
            Hint = hint,
            HintScale = Math.Min(1f, (frame.Width - 40f) / Math.Max(1f, _hudSmall.MeasureString(hint).X)),
        };
    }

    // ── the screen ──────────────────────────────────────────────────────────

    private void EnterRemodels(bool fromOptions)
    {
        if (_remodels is not { } packs) return;
        _remodelFromOptions = fromOptions;
        packs.Look();   // the player asks: look again, also when it was in vain before
        _remodelScreen = new() { CameWithGame = UsesBundledRemodel, LookKey = HasShipLooks ? KeyOf(InputActionCatalog.SwitchShipLook).Label : "" };
        _remodelScreen.Open(packs.Status);
        _remodelWindow = default;
        _introView = IntroView.Remodels;
    }

    private void LeaveRemodels()
    {
        _introView = _remodelFromOptions ? IntroView.Settings : IntroView.Main;
        if (_remodelFromOptions) _iPrivacyKeys = new(Enum.GetValues<Keys>());   // the options keep their own key state: a held key is not a new press
    }

    private void UpdateRemodels(bool up, bool down, bool enter, bool esc)
    {
        if (_remodels is not { } packs || _remodelScreen is not { } screen) { _introView = IntroView.Main; return; }
        if (up && !_iUp) screen.Move(-1);
        if (down && !_iDown) screen.Move(1);
        if (_introWheel != 0) screen.Select(screen.Selected - _introWheel);
        var (w, h) = _remodelWindow;
        int hit = w > 0 ? screen.Hit(_introMouseAt.X, _introMouseAt.Y, w, h) : -1;
        if (hit >= 0 && (_introPointerMoved || _introClick)) screen.Select(hit);
        if (esc && !_iEsc)
        {
            if (screen.Back()) LeaveRemodels();
            return;
        }
        if (!(enter && !_iEnter || hit >= 0 && _introClick)) return;
        switch (screen.Activate())
        {
            case RemodelPackScreenModel.Command.GetStandard: packs.Start(RemodelPackKind.Standard); break;
            case RemodelPackScreenModel.Command.GetFull: packs.Start(RemodelPackKind.Full); break;
            case RemodelPackScreenModel.Command.Pause: packs.Pause(); break;
            case RemodelPackScreenModel.Command.GoOn: packs.Resume(); break;
            case RemodelPackScreenModel.Command.Cancel: packs.Cancel(); break;
            case RemodelPackScreenModel.Command.Remove: packs.Remove(); break;
            case RemodelPackScreenModel.Command.Look: packs.Look(); break;
            case RemodelPackScreenModel.Command.Leave: LeaveRemodels(); break;
        }
    }

    private void DrawRemodels(float w, float h, Color title, Color dim, Color text)
    {
        if (_remodels is not { } packs || _remodelScreen is not { } screen) return;
        _remodelWindow = (w, h);
        screen.Show(packs.Status);
        var rows = new List<ScreenRow>();
        var lines = new List<ScreenTextRun>();
        var plates = new List<ScreenPlate>();
        void Centred(string value, float y, ScreenInkRole role, Color ink, float most = 1f)
        {
            value = Rendering.FontText.Safe(_hudSmall, value);
            float wide = _hudSmall.MeasureString(value).X, scale = Math.Min(most, (w - 40f) / Math.Max(1f, wide));
            lines.Add(new(value, new Vector2((w - wide * scale) / 2f, y), scale, role, ink));
        }

        var bar = screen.BarPlace(w, h);
        var paragraphs = screen.Lines().Select(l => (l.Tone, Parts: WrapText(Rendering.FontText.Safe(_hudSmall, l.Text), Math.Min(w - 80f, 900f)))).ToArray();
        float at = RemodelPackScreenModel.TextTop(h), room = bar.Y - 8f - at;
        int count = paragraphs.Sum(p => p.Parts.Count);
        // As the challenge screen: closer and smaller lines where a long text would run into what is below.
        float step = Math.Min(RemodelPackScreenModel.TextStep, (room - paragraphs.Length * RemodelPackScreenModel.Gap) / Math.Max(1, count));
        foreach (var (tone, parts) in paragraphs)
        {
            var (role, ink) = tone switch
            {
                RemodelPackScreenModel.Tone.Strong => (ScreenInkRole.Title, title),
                RemodelPackScreenModel.Tone.Dim => (ScreenInkRole.Dim, dim),
                RemodelPackScreenModel.Tone.Warning => (ScreenInkRole.Warning, Color.Orange),
                _ => (ScreenInkRole.Body, text),
            };
            foreach (string part in parts) { Centred(part, at, role, ink, Math.Min(1f, step / 20f)); at += step; }
            at += RemodelPackScreenModel.Gap;
        }

        if (screen.Bar is { } share)
        {
            plates.Add(new(new RectangleF(bar.X, bar.Bottom, bar.Width, 2), ScreenPlateRole.UnderlineIdle, HudInk.Of(new Color(0.2f, 0.45f, 0.45f))));
            if (share > 0) plates.Add(new(new RectangleF(bar.X, bar.Y, bar.Width * share, bar.Height), ScreenPlateRole.UnderlineActive, title));
        }
        for (int i = 0; i < screen.Buttons.Count; i++)
        {
            bool selected = i == screen.Selected;
            var place = screen.Row(i, w, h);
            var band = new RectangleF(place.X, place.Y, place.Width, place.Height);
            plates.Add(new(band, ScreenPlateRole.Selection, HudInk.Of(new Color(0.08f, 0.35f, 0.33f, 0.55f)) * (selected ? 1f : 0.35f)));
            string label = screen.Buttons[i].Label;
            rows.Add(BandedRow(label, label, band.X + (band.Width - _hudSmall.MeasureString(label).X) / 2f, band.Y + 4f, band, selected,
                selected ? ScreenInkRole.Title : ScreenInkRole.Body, selected ? title : text));
        }
        Centred("UP/DOWN or mouse select   ENTER or click choose   ESC back", h - 40f, ScreenInkRole.Dim, dim);
        DrawIntroSubView(BuildViewFrame("remodels", RemodelPackScreenModel.Title, screen.Subtitle, rows, lines, plates, title, dim, text));
    }
}
