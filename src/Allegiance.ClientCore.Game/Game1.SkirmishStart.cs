using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>SS2 — a skirmish of the player's own starts outside in a scout, and the main menu's Quick Skirmish row.</summary>
public sealed partial class Game1
{
    private ScoutStartRun? _scoutStart;
    /// <summary>The side seat was asked for at this time (<see cref="_nowSeconds"/>); a start in a scout does not wait for it for ever.</summary>
    private double _skirmishSeatAskedAt;
    private const double SkirmishSeatPatienceSeconds = 20;
    /// <summary>A boost key held since before the launch does nothing until it is released once.</summary>
    private bool _scoutBoostHeld;

    // ── the start in a scout ───────────────────────────────────────────────
    /// <summary>The first match and every next one begin the same way. A change of seat, a death and a dock do not.</summary>
    private void ArmScoutStart()
    {
        _scoutStart = _skirmish is { Options.Start: SkirmishStart.Scout, PlayerSide: not null } && _benchmark is null && !_localSpectating
            ? new ScoutStartRun(() => Environment.TickCount64, () => _session, DockedShopNow, SkirmishScout.Is) : null;
    }

    /// <summary>The docked ship's shop, or null until the wallet and the techs are in.</summary>
    private ShopModel? DockedShopNow()
    {
        var world = _session.World;
        // Asked every frame while waiting: build nothing until the wallet and techs are in.
        if (world.MyMoney is null || world.MySideId is not { } side || world.DevelopmentTechsFor(side) is null) return null;
        return world.MyShipId is { } me && world.Ships.TryGetValue(me, out var ship) && ship.StationId >= 0
            ? BuildDockedShop(world, ship, out _) : null;
    }

    /// <summary>On the ready screen of a match that runs: true while the scout is still being bought and launched. After it
    /// the caller's ordinary hand-over to flight follows, which is also the way into the hangar.</summary>
    private bool ScoutStartHoldsReadyScreen()
    {
        if (_scoutStart is not { } run) return false;
        run.Update();
        if (run.State == ScoutStartRun.Outcome.Running) return true;
        _scoutStart = null;
        // As quick play: the hangar, if it is the last stop, opens fresh from the server's present state.
        _dockedActive = false;
        _shopModel = null;
        _launchSent = false;
        _quickPlayNotice = run.Reason;
        _scoutBoostHeld = run.State == ScoutStartRun.Outcome.Flying;
        Console.WriteLine(run.State == ScoutStartRun.Outcome.Flying
            ? $"[skirmish] start: flying '{run.Ship}' on side {_session.World.MySideId}" : $"[skirmish] start: hangar, {run.Reason}");
        return false;
    }

    /// <summary>What the ready screen says while a scout start is under way.</summary>
    private string? ScoutStartLine => _scoutStart is { } run && _state is ClientState.ReadyCheck && _session.World.GameOverResult is null
        ? run.Text(_session.World.CountdownRemainingSeconds()) : null;

    /// <summary>The seat never came: back to the menu with one line, instead of an empty screen.</summary>
    private void GiveUpSkirmishSeat(string why)
    {
        bool quick = _quickSkirmish;
        Console.WriteLine($"[skirmish] no seat: {why}");
        StopSkirmish();
        _skirmishError = why;
        _introView = quick ? IntroView.QuickSkirmish : IntroView.SkirmishSetup;
    }

    // ── Quick Skirmish ─────────────────────────────────────────────────────
    /// <summary>The running or starting match came from the main menu's row.</summary>
    private bool _quickSkirmish;
    private SkirmishSize? _quickSkirmishSize;
    private bool _quickLeftWas, _quickRightWas;
    private SkirmishProfile QuickSkirmishProfile => SkirmishProfile.For(_offlinePanel);

    /// <summary>The size of this row alone, remembered apart from the skirmish screen's.</summary>
    private SkirmishSize QuickSkirmishSize => _quickSkirmishSize ??=
        IntroPreferences.Load().QuickSkirmishSize is { } size && Enum.IsDefined(size) ? QuickSkirmishProfile.ClampSize(size) : QuickSkirmishProfile.DefaultSize;

    private string QuickSkirmishLabel => IntroScreenModel.QuickSkirmishLabel + ": " + SkirmishScreenModel.SizeText(QuickSkirmishSize);

    private bool OnQuickSkirmishRow => IntroScreenModel.Activate(IntroEntries, _introIndex) == IntroCommand.QuickSkirmish;

    private void StepQuickSkirmishSize(int delta)
    {
        _quickSkirmishSize = QuickSkirmishProfile.NextSize(QuickSkirmishSize, delta);
        _introEntries = null;   // the row's words carry the size
        var preferences = IntroPreferences.Load();
        preferences.QuickSkirmishSize = _quickSkirmishSize;
        preferences.Save();
    }

    /// <summary>LEFT/RIGHT on the row, on the keyboard or the pad, and a click or tap on its arrows. True when this frame
    /// was the row's; ENTER, a click on the row itself and everything else go the main menu's ordinary way.</summary>
    private bool UpdateQuickSkirmishRow(KeyboardState ks)
    {
        var pad = GamePadNavNow();
        bool left = ks.IsKeyDown(Keys.Left) || pad.Left, right = ks.IsKeyDown(Keys.Right) || pad.Right;
        int step = (right && !_quickRightWas ? 1 : 0) - (left && !_quickLeftWas ? 1 : 0);
        (_quickLeftWas, _quickRightWas) = (left, right);
        if (_introClick && HitQuickSkirmishArrow(_introMouseAt.X, _introMouseAt.Y, _quickPlayWindow.W, _quickPlayWindow.H)) return true;
        if (step == 0 || _quickPlayFocused || !OnQuickSkirmishRow) return false;
        StepQuickSkirmishSize(step);
        return true;
    }

    private bool HitQuickSkirmishArrow(float x, float y, float w, float h)
    {
        if (w <= 0 || h <= 0 || IntroScreenModel.QuickSkirmishArrows(w, h, IntroEntries) is not { } arrows) return false;
        int step = arrows.Hit(x, y);
        if (step == 0) return false;
        _introIndex = IntroScreenModel.IndexOf(IntroEntries, IntroCommand.QuickSkirmish);
        _quickPlayFocused = false;
        StepQuickSkirmishSize(step);
        return true;
    }

    /// <summary>What the row starts: the remembered skirmish, or the defaults, in this row's size and always flying.</summary>
    internal static SkirmishOptions QuickSkirmishOptions(SkirmishPrefs? remembered, IReadOnlyList<SkirmishCore> cores, SkirmishProfile profile, SkirmishSize size)
        => profile.Apply((remembered ?? new SkirmishPrefs()).ToOptions(cores) with { Size = size, Start = SkirmishStart.Scout });

    private void StartQuickSkirmish()
    {
        if (_skirmish is not null || _skirmishStart is not null) return;
        PrepareSkirmishScreen();
        _skirmishError = "";
        _skirmishNotRemembered = true;   // it changes nothing on the skirmish screen
        _introView = IntroView.QuickSkirmish;
        BeginSkirmish(QuickSkirmishOptions(IntroPreferences.Load().Skirmish, _skirmishScreen.Cores, QuickSkirmishProfile, QuickSkirmishSize).OnDrawnSide(),
            _pilotBuf is { Length: > 0 } ? _pilotBuf.ToString() : _playerName);
        _quickSkirmish = true;
    }

    /// <summary>The loading screen: one row, which cancels while loading and goes back after a failure.</summary>
    private void UpdateQuickSkirmish(bool enter, bool esc)
    {
        var vp = PageViewport;
        bool clicked = _introClick && IntroScreenModel.HitRow(IntroLayout.Compute(vp.Width, vp.Height, 1).Rows, _introMouseAt.X, _introMouseAt.Y) >= 0;
        if (enter && !_iEnter || esc && !_iEsc || clicked) LeaveQuickSkirmish();
    }

    private void LeaveQuickSkirmish()
    {
        if (_skirmishStart is not null) { _skirmishCancel?.Cancel(); return; }
        _skirmishError = "";
        ReturnToIntroMain(IntroCommand.QuickSkirmish);
    }

    private void DrawQuickSkirmish(float w, float h, Color title, Color dim, Color text)
    {
        var layout = IntroLayout.Compute(w, h, 1);
        bool loading = _skirmishStart is not null;
        var rows = new List<ScreenRow> { CenteredListRow(w, loading ? "Cancel" : "Back", true, layout, 0, 1f, title, text) };
        var lines = new List<ScreenTextRun>();
        float y = layout.Rows[0].Bottom + 36f;
        foreach (string line in Wrapped(loading ? "Loading your match. You start flying a scout." : _skirmishError, w - 80f))
        {
            string safe = FontText.Safe(_hudSmall, line);
            lines.Add(new(safe, new Vector2((w - _hudSmall.MeasureString(safe).X) / 2f, y), 1f,
                loading ? ScreenInkRole.Body : ScreenInkRole.Warning, loading ? text : Color.Orange));
            y += _hudSmall.LineSpacing;
        }
        DrawIntroSubView(BuildViewFrame("quickskirmish", IntroScreenModel.QuickSkirmishLabel, SkirmishScreenModel.SizeText(QuickSkirmishSize),
            rows, lines, new List<ScreenPlate>(), title, dim, text));
    }

    /// <summary>Back on the main menu with the cursor on the row that was opened, wherever this head shows it.</summary>
    private void ReturnToIntroMain(IntroCommand from)
    {
        _introView = IntroView.Main;
        _introIndex = IntroScreenModel.IndexOf(IntroEntries, from);
    }
}
