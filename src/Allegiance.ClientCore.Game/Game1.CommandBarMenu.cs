using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

// CB2 — the command bar's hover: the name in its pill, its sounds and its wing menu. Desktop and
// browser compile this file; the rules without a game in them are in Rendering/CommandBarHover.cs
// and Rendering/CommandBarWingMenu.cs.
public sealed partial class Game1
{
    private CommandBarHover? _commandBarHoverState;
    private CommandBarHover CommandBarHover => _commandBarHoverState ??= new();
    private CommandBarWingMenu? _wingMenuState;
    private CommandBarWingMenu WingMenu => _wingMenuState ??= new();

    // The menu was open at some time in this frame, so nothing else may read the player's input.
    private bool _wingMenuFrame;

    // The button the mouse is in, as native's panes know it, and whether it could be used.
    private CommandBarButton _commandBarInside;
    private bool _commandBarInsideEnabled;

    private bool CommandBarUsable(float progress) =>
        CommandInputActive && _cameraMode == CameraMode.Command && CommandPaneAllowed && progress >= 0.9f;

    /// <summary>What the mouse is over; asked before this frame's press or release, as native moves
    /// the mouse before it reports a button. Enter sounds:
    /// a recipient or verb when the mouse comes in and it can be used, or when it becomes usable
    /// under the mouse (engine/button.cpp:553-562,663-669; WinTrek/trekmdl.cpp:662-663); the wing
    /// button always (effect/combopane.cpp:331-338; trekmdl.cpp:708). A held button keeps the
    /// mouse, so sliding off and back is silent (button.cpp:677-684), and so does the view while
    /// a selection is being dragged (engine/pane.cpp:685-723).</summary>
    private void TrackCommandBar(MouseState mouse, int width, int height, float progress)
    {
        bool held = _commandBarPressed.Part != CommandBarPart.None;
        if (!held && (_ptrLeftDown || _ptrRightDown)) return;
        var under = CommandBarHit(mouse, width, height, progress, out _);
        int x = mouse.X - (int)CommandBarLayout.Left(width, progress) - CommandBarLayout.VerbsLeft;
        if (!held || _commandBarPressed.Part == CommandBarPart.Verb)
            CommandBarHover.Step(x, held ? under == _commandBarPressed : under.Part == CommandBarPart.Verb, held);
        if (held)
        {
            // Let go beside it, the button no longer holds the mouse: coming back is a new entry.
            _commandBarInside = under == _commandBarPressed ? under : default;
            return;
        }
        bool enabled = under.Part switch
        {
            CommandBarPart.None => false,
            CommandBarPart.Verb when !CommandBarIsJet =>
                (LegalCommandVerbs() & 1 << CommandBarLayout.VerbCommandId(under.Column)) != 0,
            _ => true,
        };
        if (enabled && (under != _commandBarInside || !_commandBarInsideEnabled)) PlayCommandBarOver();
        _commandBarInside = under;
        _commandBarInsideEnabled = enabled;
    }

    /// <summary>The mouse is not on the bar: it is over the map pane, or the bar is not up.</summary>
    private void LeaveCommandBar()
    {
        _commandBarInside = default;
        _commandBarInsideEnabled = false;
        _commandBarHoverState?.Reset();
    }

    /// <summary>One frame of the open menu's mouse. Native closes its popups when the screen or
    /// the view changes (WinTrek/WinTrek.cpp:2304-2306,6672-6675).</summary>
    private void StepWingMenuMouse(MouseState mouse, float progress)
    {
        var menu = WingMenu;
        _wingMenuFrame = menu.IsOpen;
        bool usable = CommandBarUsable(progress);
        if (menu.IsOpen && !usable) menu.Close();
        if (!usable) LeaveCommandBar();
        ChooseWing(menu.StepMouse(mouse));
    }

    private void StepWingMenuKeys(ref KeyboardState keys) => ChooseWing(WingMenu.StepKeys(ref keys));

    /// <summary>A chosen row clicks (effect/combopane.cpp:215-223; WinTrek/trekmdl.cpp:709) and
    /// makes that wing the recipient (WinTrek/console.cpp:1196-1200).</summary>
    private void ChooseWing(int wing)
    {
        if (wing < 0) return;
        PlayCommandBarClick();
        _commandWing = wing;
        _commandRecipientColumn = 4 + wing;
        Console.WriteLine($"[monogame] command wing -> {CommandBarLayout.WingNames[wing]}");
    }

    /// <summary>The open wing menu, above everything else in the window. One pixel is one pixel,
    /// as on the bar.</summary>
    private void DrawWingMenu()
    {
        if (_wingMenuState is not { IsOpen: true } menu || _nativeFonts is not { } fonts) return;
        var (back, ink, marked, light, shadow, dark) = WingMenuColours;
        var font = fonts.Get(NativeFont.SmallFont, 1f).Font;
        int x = menu.X, y = menu.Y, w = CommandBarWingMenu.Width, h = CommandBarWingMenu.Height;
        void Fill(int left, int top, int width, int height, Color colour) =>
            _spriteBatch.Draw(_whitePixel, new Rectangle(left, top, width, height), colour);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        try
        {
            // engine/controls.cpp:201-222 (EdgePane::Paint, up).
            Fill(x, y, w, h, dark);
            Fill(x, y, w - 1, h - 1, shadow);
            Fill(x, y, w - 2, h - 2, light);
            Fill(x + 1, y + 1, w - 3, h - 3, back);
            for (int row = 0; row < CommandBarLayout.WingNames.Length; row++)
            {
                int top = y + CommandBarWingMenu.EdgeNear + row * CommandBarWingMenu.RowHeight;
                if (row == menu.Selected)
                    Fill(x + CommandBarWingMenu.EdgeNear, top, w - CommandBarWingMenu.EdgeNear - CommandBarWingMenu.EdgeFar,
                        CommandBarWingMenu.RowHeight, marked);
                string name = CommandBarLayout.WingNames[row];
                _spriteBatch.DrawString(font, name, new Vector2(
                    x + CommandBarWingMenu.EdgeNear + CommandBarWingMenu.RowBorder + CommandBarWingMenu.TextInset,
                    top + (CommandBarWingMenu.RowHeight - font.LineSpacing) / 2), ink);
            }
        }
        finally { _spriteBatch.End(); }
    }

    // The edge is Windows' own button colours in native (GetSystemColor); these are their defaults.
    private static readonly (Color Back, Color Ink, Color Marked, Color Light, Color Shadow, Color Dark) NativeWingMenuColours =
        (CommandBarWingMenu.Back, CommandBarWingMenu.Ink, CommandBarWingMenu.SelectedBack,
            Color.White, new(160, 160, 160), new(105, 105, 105));
}
