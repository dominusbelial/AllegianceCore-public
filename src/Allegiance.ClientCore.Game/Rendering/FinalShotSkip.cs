using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HX1 — a player ends the final shot with Esc or Enter. Not with any key or a click: a pilot who is still
/// fighting when the match ends holds keys and fires with the mouse, and would skip it without wanting to. It ends when
/// the key is up again, so the same press does nothing on the screen that follows. Only this player's picture changes:
/// nothing is sent.</summary>
public sealed class FinalShotSkip(KeyboardState keys)
{
    public const string Hint = "Press Esc or Enter to skip";
    /// <summary>A key that stays down is waited for no longer than this.</summary>
    public const double Patience = 0.4;

    private KeyboardState _keys = keys;
    private Keys[] _by = [];
    private double _since = -1;

    /// <summary>One frame. True: go to the result now.</summary>
    public bool Step(KeyboardState now, bool active, double elapsed)
    {
        if (_since >= 0) _since += elapsed;
        else if (active)
        {
            _by = [.. now.GetPressedKeys().Where(k => !_keys.IsKeyDown(k) && Counts(k))];
            if (_by.Length > 0) _since = 0;
        }
        _keys = now;
        return _since >= 0 && (_since > Patience || !_by.Any(now.IsKeyDown));
    }

    private static bool Counts(Keys key) => key is Keys.Escape or Keys.Enter;
}
