using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.SinglePlayer.Challenges;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-037 — the weekly challenge in the client: its screens, starting it as a local match, and taking the
/// result when the judge has decided. What it says is in <see cref="ChallengeScreenModel"/>.</summary>
public sealed partial class Game1
{
    /// <summary>How long the decision stays on the match line before the result screen opens. When the match itself is
    /// over, the native result screen is up and gets a little longer.</summary>
    private const double ChallengeNoticeSeconds = 4, ChallengeGameOverSeconds = 8;

    private readonly ChallengeScreenModel _challenges = new();
    private Dictionary<string, ChallengeResult>? _challengeBest;
    private double _challengeDecidedAt = -1;
    /// <summary>The sizes the screen was last drawn with; zero means no pointer yet.</summary>
    private (float W, float H) _challengeWindow;

    /// <summary>Desktop only: the browser has no local match and the Quest panel its own menu.</summary>
    private bool ChallengesAvailable => !_offlinePanel && !OperatingSystem.IsAndroid() && HostPlatform.OfflineBattles;

    /// <summary>The folder beside player.json, so an isolated profile has its own.</summary>
    internal static string ChallengesFolder(string settingsPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "challenges");

    private void EnterChallenges()
    {
        _challenges.Load([.. ChallengeLibrary.Shipped(DateTime.UtcNow),
            .. ChallengeLibrary.FromFolder(ChallengesFolder(_playerPrefsPath ?? IntroPreferences.FilePath))]);
        _challengeBest = IntroPreferences.Load(_playerPrefsPath).Challenges;
        _skirmishError = "";
        _challengeWindow = default;
        _introView = IntroView.Challenge;
    }

    private void UpdateChallenges(KeyboardState ks, bool up, bool down, bool enter, bool esc)
    {
        if (_skirmishStart is not null)
        {
            if (esc && !_iEsc) _skirmishCancel?.Cancel();
            return;
        }
        if (up && !_iUp) _challenges.Move(-1);
        if (down && !_iDown) _challenges.Move(1);
        var (w, h) = _challengeWindow;
        int page = ChallengeScreenModel.VisibleRows(h);
        if (ks.IsKeyDown(Keys.PageUp) && !_iPgUp) _challenges.Step(-page);
        if (ks.IsKeyDown(Keys.PageDown) && !_iPgDn) _challenges.Step(page);
        if (_introWheel != 0) _challenges.Step(-_introWheel);
        bool open = enter && !_iEnter;
        int hit = w > 0 ? _challenges.Hit(_introMouseAt.X, _introMouseAt.Y, w, h) : -1;
        if (hit >= 0 && (_introPointerMoved || _introClick)) _challenges.Select(hit);
        if (hit >= 0 && _introClick) open = true;
        if (esc && !_iEsc)
        {
            if (_challenges.Back()) LeaveChallenges();
            return;
        }
        if (!open) return;
        _skirmishError = "";
        switch (_challenges.Activate())
        {
            case ChallengeScreenModel.Command.Start: StartChallenge(); break;
            case ChallengeScreenModel.Command.Leave: LeaveChallenges(); break;
        }
    }

    private void LeaveChallenges()
    {
        _introView = IntroView.Main;
        _introIndex = Math.Max(0, Array.FindIndex(IntroEntries, e => e.Command == IntroCommand.Challenge));
    }

    private void StartChallenge()
    {
        if (_challenges.Challenge is not { } challenge) return;
        _challengeDecidedAt = -1;
        // A challenge brings its own settings; the player's own skirmish choices stay as they are.
        _skirmishNotRemembered = true;
        BeginSkirmish(challenge.ToOptions(), _pilotBuf is { Length: > 0 } ? _pilotBuf.ToString() : _playerName);
    }

    /// <summary>Every frame of a match: once the judge has decided, keep the result and, after a moment, show it. The
    /// match itself is left alone until then.</summary>
    private void UpdateChallengeMatch()
    {
        if (_skirmish?.Options.Challenge is not { } challenge || _skirmish.ChallengeStatus is not { Decided: true } status) return;
        double now = Environment.TickCount64 / 1000d;
        if (_challengeDecidedAt < 0)
        {
            _challengeDecidedAt = now;
            Console.WriteLine($"[challenge] '{challenge.Name}' {status.Outcome} after {ChallengeResult.Clock(status.Facts.Seconds)}: {status.Reason}");
            KeepChallengeResult(challenge, status, _skirmish.ChallengeStartCode ?? "");
        }
        if (now - _challengeDecidedAt < (status.Facts.Over ? ChallengeGameOverSeconds : ChallengeNoticeSeconds)) return;
        StopSkirmish();
        _challenges.Open(ChallengeScreenModel.View.Result);
        // Keys and buttons still held from the flight must not press "Try again".
        _iUp = _iDown = _iEnter = _iEsc = true;
    }

    private void KeepChallengeResult(Challenge challenge, ChallengeStatus status, string startCode)
    {
        var result = ChallengeResult.From(challenge, status);
        var prefs = IntroPreferences.Load(_playerPrefsPath);
        prefs.Challenges ??= [];
        bool best = ChallengeBook.Keep(prefs.Challenges, challenge, result);
        if (best) prefs.Save(_playerPrefsPath);
        _optionsPrefsLoaded = false;   // a page that saves its own copy later must not lose the result
        _challengeBest = prefs.Challenges;
        _challenges.ShowResult(status, result, best, startCode);
    }

    private string? ChallengeMatchLine() => _skirmish is { Options.Challenge: { } challenge, ChallengeStatus: { } status }
        ? ChallengeScreenModel.MatchLine(challenge, status) + (status.Decided ? "" : "   Ctrl+P Pause   Ctrl+F10 End") : null;

    // ── pointer and gamepad on the intro ────────────────────────────────────

    private Point _introMouseAt;
    private bool _introPointerMoved, _introClick, _introMouseDown = true;
    private int _introWheel, _introWheelAt;
    private long _introPointerRead;

    /// <summary>Read on every intro frame, whichever view is up, so a button still held from the last screen is never a
    /// new click. After a match or another screen the first frame only takes the state over.</summary>
    private void ReadIntroPointer()
    {
        var mouse = _quickPlayMouse ?? PointerMouse;
        if (_introView != IntroView.Start) mouse = PageMouse(mouse);   // LA1 — the launcher counts in real pixels
        long now = Environment.TickCount64;
        bool fresh = now - _introPointerRead > 1000;
        _introPointerRead = now;
        bool down = mouse.LeftButton == ButtonState.Pressed;
        var at = new Point(mouse.X, mouse.Y);
        _introPointerMoved = !fresh && at != _introMouseAt;
        // A click into another window that lies over this one is not ours.
        _introClick = !fresh && down && !_introMouseDown && (_quickPlayMouse is not null || IsActive);
        _introWheel = fresh ? 0 : Math.Sign(mouse.ScrollWheelValue - _introWheelAt);
        _introMouseAt = at;
        _introMouseDown = down;
        _introWheelAt = mouse.ScrollWheelValue;
    }

    /// <summary>A click on a main-menu row opens it, as a tap does.</summary>
    private bool ClickIntroMain()
    {
        var (w, h) = _quickPlayWindow;
        if (!_introClick || w <= 0) return false;
        int hit = IntroScreenModel.HitRow(IntroScreenModel.MainLayout(w, h, IntroEntries).Rows, _introMouseAt.X, _introMouseAt.Y);
        if (hit < 0) return false;
        _introIndex = hit;
        ActivateIntroMain();
        return true;
    }

    // ── drawing (every screen style, through the shared sub-view frame) ─────

    private void DrawChallenges(float w, float h, Color title, Color dim, Color text)
    {
        _challengeWindow = (w, h);
        var rows = new List<ScreenRow>();
        var lines = new List<ScreenTextRun>();
        var plates = new List<ScreenPlate>();
        string Safe(string value) => FontText.Safe(_hudSmall, value);
        void Centred(string value, float y, ScreenInkRole role, Color ink, float most = 1f)
        {
            value = Safe(value);
            float wide = _hudSmall.MeasureString(value).X, scale = Math.Min(most, (w - 40f) / Math.Max(1f, wide));
            lines.Add(new(value, new Vector2((w - wide * scale) / 2f, y), scale, role, ink));
        }

        bool list = _challenges.Current == ChallengeScreenModel.View.List;
        float at = ChallengeScreenModel.TextTop(h);
        var paragraphs = _challenges.Lines(_challengeBest).Select(l => (l.Tone, Parts: WrapText(Safe(l.Text), Math.Min(w - 80f, 900f)))).ToArray();
        var (step, gap, size) = _challenges.TextFit(paragraphs.Sum(p => p.Parts.Count), paragraphs.Length, h);
        foreach (var (tone, parts) in paragraphs)
        {
            var (role, ink) = tone switch
            {
                ChallengeScreenModel.Tone.Strong => (ScreenInkRole.Title, title),
                ChallengeScreenModel.Tone.Dim => (ScreenInkRole.Dim, dim),
                ChallengeScreenModel.Tone.Warning => (ScreenInkRole.Warning, Color.Orange),
                _ => (ScreenInkRole.Body, text),
            };
            foreach (string part in parts) { Centred(part, at, role, ink, size); at += step; }
            at += gap;
        }

        var (first, count) = _challenges.Window(h);
        for (int i = 0; i < count; i++)
        {
            int index = first + i;
            bool selected = index == _challenges.Selected;
            var place = _challenges.Row(i, w, h);
            var band = new RectangleF(place.X, place.Y, place.Width, place.Height);
            if (selected) plates.Add(new(band, ScreenPlateRole.Selection, HudInk.Of(new Color(0.08f, 0.35f, 0.33f, 0.55f))));
            var role = selected ? ScreenInkRole.Title : ScreenInkRole.Body;
            var ink = selected ? title : text;
            float y = band.Y + 3f;
            if (list && index < _challenges.Entries.Count)
            {
                var (name, note) = ChallengeScreenModel.ListRow(_challenges.Entries[index], _challengeBest);
                float wide = _hudSmall.MeasureString(Safe(note)).X;
                lines.Add(new(Safe(note), new Vector2(band.X + band.Width - wide - 8f, y), 1f, ScreenInkRole.Dim, dim));
                name = TeamPaneRenderer.Fit(Safe(name), _hudSmall, band.Width - wide - 40f);
                rows.Add(BandedRow(name, name, band.X + 8f, y, band, selected, role, ink));
                continue;
            }
            string label = list ? "Back" : _challenges.Buttons[index].Label;
            float x = list ? band.X + 8f : band.X + (band.Width - _hudSmall.MeasureString(label).X) / 2f;
            rows.Add(BandedRow(label, label, x, y, band, selected, role, ink));
        }
        if (list) Centred(ChallengeScreenModel.FolderNote, h - 66f, ScreenInkRole.Dim, dim);
        if (_skirmishStart is not null) Centred("Starting the match... ESC cancels", h - 40f, ScreenInkRole.Warning, Color.Orange);
        else if (_skirmishError.Length > 0) Centred(_skirmishError, h - 40f, ScreenInkRole.Warning, Color.Orange);
        else Centred(_challenges.Hint, h - 40f, ScreenInkRole.Dim, dim);
        DrawIntroSubView(BuildViewFrame("challenge", Safe(_challenges.Title), Safe(_challenges.Subtitle), rows, lines, plates, title, dim, text));
    }
}
