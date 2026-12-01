namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>
/// P1115 — the menu button's two meanings on one physical button: a short press
/// opens the menu, a press HELD past <see cref="HoldSeconds"/> recentres the
/// view (the brief's "hold menu or a chosen button"). Edge-detected here so the
/// presenter only asks the session to recentre once per hold, and so the same
/// rule can be tested without a headset.
///
/// <para>On the Touch and Mixed Reality profiles either thumbstick click also
/// recentres directly (<see cref="VrActionCatalog"/>), so the hold is the
/// fallback for the simple controller, whose only spare button is the menu.</para>
///
/// <para>Fed once per polled frame with the seconds since the last poll; a
/// non-positive delta is ignored, and a hold that ends the frame it starts is a
/// tap.</para>
/// </summary>
public sealed class VrMenuButton
{
    /// <summary>How long the menu button must be held to recentre instead of
    /// opening the menu. Long enough that a deliberate tap never trips it, short
    /// enough to reach for in flight.</summary>
    public const double HoldSeconds = 0.8;

    private bool _down;
    private double _heldSeconds;
    private bool _recenterSent;

    /// <summary>Tell the button this frame's state. Returns which edges fired:
    /// at most a menu tap (on release) or one recenter (while held), never both
    /// from one press.</summary>
    public Edges Observe(bool down, double deltaSeconds)
    {
        bool menu = false, recenter = false;
        if (down)
        {
            if (!_down)
            {
                _down = true;
                _heldSeconds = 0;
                _recenterSent = false;
            }
            else if (deltaSeconds > 0)
            {
                _heldSeconds += deltaSeconds;
            }
            if (!_recenterSent && _heldSeconds >= HoldSeconds)
            {
                _recenterSent = true;
                recenter = true;
            }
        }
        else if (_down)
        {
            _down = false;
            menu = !_recenterSent;
            _heldSeconds = 0;
            _recenterSent = false;
        }
        return new Edges(menu, recenter);
    }

    /// <summary>Which edges this frame produced.</summary>
    public readonly record struct Edges(bool Menu, bool Recenter);
}
