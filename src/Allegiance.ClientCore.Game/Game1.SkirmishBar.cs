using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>CH1 — the skirmish line at the top (<see cref="SkirmishBarLayout"/>) and the room it takes: every page and every pane is laid
/// out, drawn and clicked in the window below it. Without a skirmish, and in a headset, that window is the whole one.</summary>
public sealed partial class Game1
{
    private const int SpectatorBarHeight = 126;

    /// <summary>The bar of this frame. <paramref name="Box"/> is what it covers.</summary>
    private sealed record SkirmishBar(string[] Rows, SpriteFont Font, float Scale, float Line, Rectangle Box, bool Across, bool Native, bool Failed, bool Spectating);

    private SkirmishBar? _skirmishBar;
    private int _pageTop;            // where the pages begin; kept for the clicks until the next frame
    private bool _belowBar;          // the device's viewport is the pages' window right now
    private Viewport _wholeWindow;
    /// <summary>For the overlap check: the bar keeps its room and is not painted.</summary>
    internal bool SkirmishBarBare { get; set; }

    /// <summary>A result is up and replaces the flight.</summary>
    private bool GameOverUp => (_state is ClientState.Flying or ClientState.ReadyCheck) && _frame.Result is not null && !ResultWaitsForFinalShot;

    /// <summary>Nothing of the flight or the hangar is left in view, no chat either. The original's own panes hang over the view.</summary>
    private bool PageFillsWindow
    {
        get
        {
            if (_helpVisible || _state != ClientState.Flying || GameOverUp) return true;
            bool native = NativePanes is not null, purchase = _investActive || _teleportActive;
            if (DockedLoadoutView && !(native && purchase)) return true;
            return !native && (_creditsVisible || _keyBindVisible || _investActive && _investDefs is not null
                || _dockedActive && !CommandCameraActive && _teleportActive && _teleportModel is not null);
        }
    }

    /// <summary>Before anything of the frame is drawn.</summary>
    private void LayOutSkirmishBar()
    {
        (_skirmishBar, _pageTop) = (null, 0);
        if (SkirmishStatusText() is not { } status) return;
        var view = GraphicsDevice.Viewport;
        bool failed = _skirmish!.Failure is not null, across = PagesInHeadset || PageFillsWindow;
        if (LocalSpectating)
        {
            bool details = !GameOverUp;
            _skirmishBar = new([status], _hudSmall, SkirmishBarLayout.OneRowScale(_hudSmall.MeasureString(status).X, view.Width, true)!.Value, 0f,
                new(0, 0, view.Width, details ? SpectatorBarHeight : SkirmishBarLayout.OneRow), true, false, failed, details);
        }
        else if (HudInk.NativePlaces && _nativeFonts is not null)
        {
            var (font, scale, line) = ClassicLineFont(view);
            float room = SkirmishBarLayout.Room(view.Width, across);
            string[] rows = ClassicWrap(status, room, font, scale);
            _skirmishBar = new(rows, font, scale, line,
                new(0, 0, across ? view.Width : (int)room + 2 * SkirmishBarLayout.Left, (int)MathF.Ceiling(rows.Length * line) + 8), across, true, failed, false);
        }
        else
        {
            float width = _hudSmall.MeasureString(status).X;
            string[] rows = [status];
            if (SkirmishBarLayout.OneRowScale(width, view.Width, across) is not { } scale)
            {
                scale = SkirmishBarLayout.LeastScale;
                while (true)
                {
                    rows = ClassicWrap(status, SkirmishBarLayout.Room(view.Width, across) * SkirmishBarLayout.LeastScale / scale, _hudSmall, SkirmishBarLayout.LeastScale);
                    if (SkirmishBarLayout.Height(rows.Length, _hudSmall.LineSpacing * scale) <= SkirmishBarLayout.MostHeight || scale <= SkirmishBarLayout.SmallestScale) break;
                    scale -= 0.05f;
                }
                width = rows.Max(r => _hudSmall.MeasureString(r).X);
            }
            float line = _hudSmall.LineSpacing * scale;
            _skirmishBar = new(rows, _hudSmall, scale, line, new(0, 0, across ? view.Width : (int)MathF.Ceiling(width * scale) + 2 * SkirmishBarLayout.Left,
                SkirmishBarLayout.Height(rows.Length, line)), across, false, failed, false);
        }
        // The other states have the launcher's pages, which count in the window's own pixels.
        if (!PagesInHeadset && _state is ClientState.Flying or ClientState.ReadyCheck or ClientState.SideSelect or ClientState.Connecting or ClientState.Disconnected) _pageTop = _skirmishBar.Box.Height;
    }

    /// <summary>After everything else, over the view.</summary>
    private void DrawSkirmishStatus()
    {
        if (_skirmishBar is not { } bar || SkirmishBarBare) return;
        float alpha = bar.Spectating ? 1f : DirectorBarAlpha(string.Concat(bar.Rows), bar.Failed || _skirmish is { Paused: true });   // DH1
        if (alpha <= 0f) return;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        if (bar.Across && !bar.Spectating && !PagesInHeadset) _spriteBatch.Draw(_whitePixel, bar.Box, Color.Black * alpha);
        else if (!bar.Native) _spriteBatch.Draw(_whitePixel, bar.Box, new Color(0, 0, 0, 210) * alpha);
        for (int i = 0; i < bar.Rows.Length; i++)
        {
            if (bar.Native) ClassicText(bar.Font, bar.Rows[i], new(SkirmishBarLayout.Left, 4f + i * bar.Line), (bar.Failed ? Color.Red : HudInk.CortText) * alpha, bar.Scale);
            else _spriteBatch.DrawString(bar.Font, bar.Rows[i], new Vector2(SkirmishBarLayout.Left, 6 + i * bar.Line), (bar.Failed ? Color.OrangeRed : HudInk.Cyan) * alpha,
                0, Vector2.Zero, bar.Scale, SpriteEffects.None, 0);
        }
        if (bar.Spectating) DrawSpectatorLines();
        _spriteBatch.End();
    }

    private bool _aiLinesDrawn;
    private float _aiLinesGone;   // DH1 — 0: they are there
    private float AiLinesAlpha => 1f - _aiLinesGone;

    /// <summary>AP1, AC1 — the lines of the AI pilot and the AI commander, once in a frame: at the first place where the picture has come to them.</summary>
    private void DrawAiLines()
    {
        if (_aiLinesDrawn) return;
        _aiLinesDrawn = true;
        _aiLinesGone = 1f - DirectorLinesAlpha();   // DH1
        DrawAiPilotLine();
        DrawAiCommanderLine();
    }

    // ── the pages' window ───────────────────────────────────────────────────

    /// <summary>Where the pages are. The same answer while they are drawn and when they are clicked.</summary>
    private Viewport PagesWindow
    {
        get
        {
            var window = HudViewport;
            return _belowBar || _pageTop <= 0 || PagesInHeadset ? window : new Viewport(0, _pageTop, window.Width, Math.Max(1, window.Height - _pageTop));
        }
    }

    /// <summary>The first line of the window that is being drawn to, on the screen.</summary>
    private int PageOrigin => _belowBar ? _pageTop : 0;

    private void BeginPagesBelowBar()
    {
        if (_belowBar || _pageTop <= 0) return;
        _wholeWindow = GraphicsDevice.Viewport;
        GraphicsDevice.Viewport = PagesWindow;
        _belowBar = true;
    }

    private void EndPagesBelowBar()
    {
        if (!_belowBar) return;
        _belowBar = false;
        GraphicsDevice.Viewport = _wholeWindow;
    }

    /// <summary>The mouse as a page sees it that is not enlarged (<see cref="PageMouse"/> is for the others).</summary>
    private MouseState BelowBar(MouseState mouse) => OnPage(mouse, 1f, _pageTop);

    private List<(float X, float Y)> TapsBelowBar()
    {
        var taps = TouchReleasedPointsNow();
        if (_pageTop > 0) for (int i = 0; i < taps.Count; i++) taps[i] = (taps[i].X, taps[i].Y - _pageTop);
        return taps;
    }
}
