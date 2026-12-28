using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;

namespace Allegiance.ClientCore.MonoGame;

// Shared production intro drawing and main-menu keys; lifecycle/platform services are selected by each target.
public sealed partial class Game1
{
    /// <summary>P1116 — the Android/Quest panel head: offline profile (in-process
    /// skirmish, no LAN rows). Set from <c>LaunchOptions.OfflinePanel</c>; declared
    /// here because this file is shared with the browser head, which never sets it.</summary>
    private bool _offlinePanel = false;

    /// <summary>P1116 — the main menu THIS head offers. Desktop/browser: the full
    /// <see cref="IntroScreenModel.MainLabels"/> list. The Android/Quest panel head
    /// is offline and single-process, so its menu hides the LAN rows
    /// (<see cref="IntroScreenModel.Entries"/> with no hosting and no discovery):
    /// "Play LAN / Find Server", "Host LAN game" and "Host internet game" are not
    /// offered there, and the skirmish runs in-process.</summary>
    private IntroEntry[]? _introEntries;
    private IntroEntry[] IntroEntries => _introEntries ??=
#if SMALLGAME
        IntroScreenModel.Entries(lanHosting: !_offlinePanel, lanDiscovery: !_offlinePanel);
#else
        IntroScreenModel.Entries(lanHosting: !_offlinePanel && HostPlatform.HasSockets, lanDiscovery: !_offlinePanel && HostPlatform.HasSockets,
            recordings: MatchRecordingAvailable, challenges: ChallengesAvailable,
            quickSkirmish: HostPlatform.OfflineBattles ? QuickSkirmishLabel : null, page: OperatingSystem.IsBrowser());
#endif

    private void UpdateIntroMainKeys(bool up, bool down, bool enter, bool tab)
    {
        bool tabAllowed = _identityScreen.Account is null;
        var mainKeys = IntroScreenModel.MainMenuKeys(
            up && !_iUp, down && !_iDown, enter && !_iEnter, tab && !_iTab, tabAllowed);
        if (mainKeys.ToggleFieldFocus) _introEditingPilot = !_introEditingPilot;
        if (mainKeys.SelectionDelta != 0)
            _introIndex = IntroScreenModel.MoveSelection(_introIndex, IntroEntries.Length, mainKeys.SelectionDelta);
        if (mainKeys.Activate) ActivateIntroMain();
    }

    private void DrawIntroTitle(float w, string title, string sub, Color titleCol, Color dimCol)
    {
        var tsz = _hudBig.MeasureString(title);
        _spriteBatch.DrawString(_hudBig, title, new Vector2((w - tsz.X) / 2f, 28f), titleCol);
        if (sub.Length > 0)
        {
            var ssz = _hudSmall.MeasureString(sub);
            _spriteBatch.DrawString(_hudSmall, sub, new Vector2((w - ssz.X) / 2f, 82f), dimCol);
        }
    }

    /// <summary>P1042 — the screen-chrome registry (desktop lifecycle initializes it at
    /// <c>LoadContent</c>; the browser intro keeps a classic fallback because it runs the
    /// shared intro partial without the flight/HUD lifecycle). Published in the same
    /// update-boundary call as the HUD skin and the palette.</summary>
    private ScreenSkinRegistry? _screenSkins;
    private IScreenSkinRenderer? _screenFallback;

    /// <summary>P1042 — install the preloaded screen adapters (desktop lifecycle only;
    /// the browser keeps the classic fallback).</summary>
    private void InstallScreenSkins(ScreenSkinRegistry registry) => _screenSkins = registry;

    /// <summary>P1042 — the active screen chrome (a single reference read per frame).</summary>
    private IScreenSkinRenderer ActiveScreen => _screenSkins?.Active
        ?? (_screenFallback ??= new ClassicScreenSkinRenderer(HudSkinIds.Classic,
            new Rendering.Screens.IntroScreenPainter(_spriteBatch, _whitePixel, _hudSmall, _hudBig),
            null, null, null));

    private void DrawIntroMain(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        // P1042 — the main menu is drawn by the active screen skin. Classic/Modern
        // forward the untouched pre-boundary drawing (IntroScreenPainter); Jet draws
        // vector chrome over the same rows. The frame carries the resolved
        // IntroLayout result, so drawing and hit testing share one geometry source.
        var frame = BuildIntroMainFrame(w, h, titleCol, dimCol, textCol);
        DecorateIntroMain(ref frame);
        ActiveScreen.DrawIntro(frame);
    }

    /// <summary>MA007 — the desktop adds its Quick play button here. The browser head has
    /// quick play on its page and implements nothing, so its frame is unchanged.</summary>
    partial void DecorateIntroMain(ref IntroMainFrame frame);

    // ── P1042b — the pre-game sub-view boundary ─────────────────────────────
    /// <summary>The active screen paints one read-only sub-view frame.</summary>
    private void DrawIntroSubView(in IntroViewFrame frame) => ActiveScreen.DrawIntroView(frame);

    /// <summary>Build one sub-view frame from the caller's already-resolved runs.</summary>
    private IntroViewFrame BuildViewFrame(string view, string title, string subtitle,
        List<ScreenRow> rows, List<ScreenTextRun> lines, List<ScreenPlate> plates,
        Color titleCol, Color dimCol, Color textCol)
        => new(GraphicsDevice.Viewport, view, title, subtitle, rows, lines, plates,
            new ScreenInks(titleCol, textCol, dimCol, Color.Orange));

    /// <summary>A centred, IntroLayout-resolved list row (chooser/skirmish/training).</summary>
    private ScreenRow CenteredListRow(float width, string label, bool selected,
        IntroLayoutResult layout, int index, float rowScale, Color titleCol, Color textCol)
    {
        string text = (selected ? "> " : "  ") + label;
        var size = _hudSmall.MeasureString(text);
        var row = layout.Rows[index];
        return new ScreenRow(label, text, new Vector2((width - size.X) / 2f, row.Y + 4f),
            new RectangleF(row.X, row.Y, row.Width, row.Height), rowScale, selected,
            selected ? ScreenInkRole.Title : ScreenInkRole.Body, selected ? titleCol : textCol);
    }

    /// <summary>A left-anchored banded row (options, create game, host, benchmark, find
    /// server): the band is the selection plate's own rectangle.</summary>
    private static ScreenRow BandedRow(string label, string text, float x, float y,
        RectangleF band, bool selected, ScreenInkRole role, Color ink)
        => new(label, text, new Vector2(x, y), band, 1f, selected, role, ink);

    /// <summary>P1042 — the intro main menu as a read-only screen model. Every value is
    /// the model's own; nothing here can move the selection or issue a command.</summary>
    private IntroMainFrame BuildIntroMainFrame(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        bool tabAllowed = _identityScreen.Account is null;
        bool pilotFocus = _introEditingPilot && tabAllowed;
        string pilotText = _pilotBuf.ToString();
        var lay = IntroScreenModel.MainLayout(w, h, IntroEntries);
        var identityLine = _identityScreen.ApprovalLine;
        var identitySize = _hudSmall.MeasureString(identityLine);
        float identityScale = Math.Min(1f, (w - 40f) / Math.Max(1f, identitySize.X));
        string hint = IntroScreenModel.MainHint(tabAllowed);
        var fsz = _hudSmall.MeasureString(hint);
        float hintScale = Math.Min(1f, (w - 40f) / Math.Max(1f, fsz.X));
        return new IntroMainFrame(GraphicsDevice.Viewport,
            "ALLEGIANCE", HostPlatform.HasSockets ? "Choose how to play  -  Single Player or Multiplayer" : "Play online with other pilots",
            IntroEntries.Select(e => e.Label).ToArray(), lay, _introIndex,
            _identityScreen.PilotLabel(pilotText), pilotText, pilotFocus,
            IntroLayout.PilotField(w, h), _hudSmall.MeasureString("Pilot: " + pilotText).X,
            identityLine, identityScale, hint, hintScale,
            new ScreenInks(titleCol, textCol, dimCol, Color.Orange));
    }

    private void DrawIntroChooser(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        var entries = _singlePlayerChooser.Rows;
        var layout = IntroLayout.Compute(w, h, entries.Length);
        var rows = new List<ScreenRow>();
        for (int i = 0; i < entries.Length; i++)
            rows.Add(CenteredListRow(w, entries[i], i == _singlePlayerChooser.Selected, layout, i, 1f,
                titleCol, textCol));
        const string hint = "UP/DOWN select   ENTER choose   ESC back";
        var fsz = _hudSmall.MeasureString(hint);
        var lines = new List<ScreenTextRun>
        {
            new(hint, new Vector2((w - fsz.X) / 2f, layout.FooterY), 1f, ScreenInkRole.Dim, dimCol),
        };
        DrawIntroSubView(BuildViewFrame("singleplayer", "Single Player", "Training or Skirmish",
            rows, lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }


}
