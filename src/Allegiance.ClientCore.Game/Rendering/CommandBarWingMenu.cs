using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// CB2 — the menu native's wing button opens (effect/combopane.cpp:359-370): engine/menu.cpp in an
/// engine/popup.cpp. Place, rows, mouse and keys; no drawing and no game state.
/// <para>While it is open it owns every mouse button and key (engine/popup.cpp), so the rest of the
/// client reads the mouse and the keyboard through <see cref="Filter"/> and <see cref="StepKeys"/>:
/// nothing pressed on the menu, or pressed to close it, is seen by anyone else, not even while it
/// is still held after the menu has gone.</para>
/// </summary>
public sealed class CommandBarWingMenu
{
    // engine/controls.cpp:178-240 (EdgePane, up): 1 px above and left, 2 px below and right.
    public const int EdgeNear = 1, EdgeFar = 2;
    // engine/menu.cpp:230-262: a 1 px border around [11 px, text, 2 px, a space, 9 px], and
    // smallFont's 12 px line. "command" is the widest name: 48 px in font.mdl.
    public const int RowBorder = 1, TextInset = 11, RowHeight = 14, NameWidth = 48, AfterName = 2 + 3 + 9;
    public const int Width = EdgeNear + RowBorder + TextInset + NameWidth + AfterName + RowBorder + EdgeFar;
    public static int Height => EdgeNear + CommandBarLayout.WingNames.Length * RowHeight + EdgeFar;

    // engine/menu.cpp:226-229.
    public static readonly Color Back = new(33, 20, 30), Ink = Color.White, SelectedBack = new(197, 0, 41);

    private int _over = -1;           // the row under the mouse
    private int _buttons, _wheel;     // the mouse at the last step
    private int _eatenButtons;
    private KeyboardState _keys, _eatenKeys;
    private bool _holdsKeys;

    public bool IsOpen { get; private set; }
    public int X { get; private set; }
    public int Y { get; private set; }

    /// <summary>The marked row. Native marks the first one when the menu is built
    /// (engine/menu.cpp:600-620) and then whatever the mouse or the arrow keys last touched; it
    /// stays from one opening to the next, chosen or not.</summary>
    public int Selected { get; private set; }

    /// <summary>Opens at the mouse: downward if it fits, else upward, to the left if it would
    /// pass the right edge, and never outside the screen (engine/popup.cpp, OpenPopup).</summary>
    public void Open(MouseState mouse, int width, int height)
    {
        X = Math.Max(0, mouse.X + Width > width ? mouse.X - Width : mouse.X);
        Y = Math.Max(0, mouse.Y + Height > height ? mouse.Y - Height : mouse.Y);
        IsOpen = true;
        _over = -1;
        _buttons = _eatenButtons = Buttons(mouse);
        _wheel = mouse.ScrollWheelValue;
        _eatenKeys = default;
        _holdsKeys = true;
    }

    public void Close() => IsOpen = false;

    public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;

    /// <summary>The row at a screen point, or -1.</summary>
    public int RowAt(int x, int y)
    {
        if (x < X + EdgeNear || x >= X + Width - EdgeFar || y < Y + EdgeNear || y >= Y + Height - EdgeFar) return -1;
        return (y - Y - EdgeNear) / RowHeight;
    }

    /// <summary>One frame of the mouse. Returns the wing chosen, or -1. A row is marked when the
    /// mouse enters it and chosen when the left button is let go on it, wherever it went down
    /// (engine/menu.cpp:141-169,575-583); any button or the wheel outside closes the menu.</summary>
    public int StepMouse(MouseState mouse)
    {
        int buttons = Buttons(mouse), pressed = buttons & ~_buttons, released = _buttons & ~buttons;
        bool wheel = mouse.ScrollWheelValue != _wheel;
        _buttons = buttons;
        _wheel = mouse.ScrollWheelValue;
        if (!IsOpen) { _eatenButtons &= buttons; return -1; }
        _eatenButtons = buttons;
        int row = RowAt(mouse.X, mouse.Y);
        if (row != _over && row >= 0) Selected = row;
        _over = row;
        if ((pressed != 0 || wheel) && !Contains(mouse.X, mouse.Y)) Close();
        else if ((released & 1) != 0 && row >= 0) { Close(); return Selected; }
        return -1;
    }

    /// <summary>A wheel turn that comes as an event (the browser).</summary>
    public void StepWheel(int x, int y) { if (IsOpen && !Contains(x, y)) Close(); }

    /// <summary>One frame of the keyboard: Up and Down go round, Enter chooses, Left and Escape
    /// close, everything else is swallowed (engine/menu.cpp:655-700). <paramref name="keys"/>
    /// becomes what the rest of the client may see.</summary>
    public int StepKeys(ref KeyboardState keys)
    {
        KeyboardState now = keys, before = _keys;
        _keys = now;
        if (!IsOpen && !_holdsKeys) return -1;
        if (!IsOpen)
        {
            keys = Without(now);
            return -1;
        }
        bool Fresh(Keys key) => now.IsKeyDown(key) && !before.IsKeyDown(key);
        int rows = CommandBarLayout.WingNames.Length, chosen = -1;
        if (Fresh(Keys.Down)) Selected = (Selected + 1) % rows;
        if (Fresh(Keys.Up)) Selected = (Selected + rows - 1) % rows;
        if (Fresh(Keys.Enter)) { chosen = Selected; Close(); }
        else if (Fresh(Keys.Left) || Fresh(Keys.Escape)) Close();
        _eatenKeys = now;
        keys = default;
        return chosen;
    }

    /// <summary>True while the menu, or a key still held from it, owns the keyboard.</summary>
    public bool OwnsKeys => IsOpen || _holdsKeys;

    /// <summary>The mouse for everybody else: nowhere while the menu is open, and afterwards
    /// without the buttons still held from it.</summary>
    public MouseState Filter(MouseState mouse)
    {
        if (!IsOpen && _eatenButtons == 0) return mouse;
        int left = IsOpen ? 0 : Buttons(mouse) & ~_eatenButtons;
        ButtonState Of(int bit) => (left & bit) != 0 ? ButtonState.Pressed : ButtonState.Released;
        return new(IsOpen ? -1 : mouse.X, IsOpen ? -1 : mouse.Y, mouse.ScrollWheelValue, Of(1), Of(4), Of(2), Of(8), Of(16));
    }

    private KeyboardState Without(KeyboardState now)
    {
        // Only until the last key from the menu is let go, so the lists are no per-frame cost.
        List<Keys> held = [], kept = [];
        foreach (var key in now.GetPressedKeys()) (_eatenKeys.IsKeyDown(key) ? held : kept).Add(key);
        _holdsKeys = held.Count > 0;
        _eatenKeys = new(held.ToArray());
        return new(kept.ToArray());
    }

    private static int Buttons(MouseState m) =>
        (m.LeftButton == ButtonState.Pressed ? 1 : 0) | (m.RightButton == ButtonState.Pressed ? 2 : 0)
        | (m.MiddleButton == ButtonState.Pressed ? 4 : 0) | (m.XButton1 == ButtonState.Pressed ? 8 : 0)
        | (m.XButton2 == ButtonState.Pressed ? 16 : 0);
}
