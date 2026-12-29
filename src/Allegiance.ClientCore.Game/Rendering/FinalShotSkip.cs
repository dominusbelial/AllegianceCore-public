using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HX1 — a player ends the final shot with any new key or a click. It ends when that key is up again, so
/// the same press does nothing on the screen that follows. Only this player's picture changes: nothing is sent.</summary>
public sealed class FinalShotSkip(KeyboardState keys, bool click)
{
    public const string Hint = "Press any key to skip";
    /// <summary>A key that stays down is waited for no longer than this.</summary>
    public const double Patience = 0.4;

    private KeyboardState _keys = keys;
    private bool _click = click, _byClick;
    private Keys[] _by = [];
    private double _since = -1;

    /// <summary>One frame. True: go to the result now.</summary>
    public bool Step(KeyboardState now, bool clickNow, bool active, double elapsed)
    {
        if (_since >= 0) _since += elapsed;
        else if (active)
        {
            _by = [.. now.GetPressedKeys().Where(k => !_keys.IsKeyDown(k) && Counts(k))];
            _byClick = clickNow && !_click;
            if (_by.Length > 0 || _byClick) _since = 0;
        }
        (_keys, _click) = (now, clickNow);
        return _since >= 0 && (_since > Patience || !_by.Any(now.IsKeyDown) && !(_byClick && clickNow));
    }

    /// <summary>The keys that hide the HUD or take a picture do not end it.</summary>
    private static bool Counts(Keys key) => key is not (Keys.LeftControl or Keys.RightControl or Keys.LeftAlt or Keys.RightAlt
        or Keys.LeftShift or Keys.RightShift or Keys.PrintScreen or (>= Keys.F1 and <= Keys.F24));
}
