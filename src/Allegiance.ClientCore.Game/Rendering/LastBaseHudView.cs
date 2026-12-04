using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The objective shares the player's existing bracket and bearing renderer.</summary>
public sealed record LastBaseHudView(string Text, TargetSelectionView? Bracket, Vector2? Bearing, string BearingLabel)
{
    private TargetSelectionView? _bracket = Bracket;
    private Vector2? _bearing = Bearing;
    public TargetSelectionView? Bracket { get => _bracket; init => _bracket = value; }
    public Vector2? Bearing { get => _bearing; init => _bearing = value; }

    // Like HudChat's animation clock, projections belong to the current frame.
    // Keep the public record constructor/init/with/deconstruct contract while
    // advancing moving-camera geometry without allocating a wrapper per RAF.
    internal void AdvanceProjection(TargetSelectionView? bracket, Vector2? bearing)
    { _bracket = bracket; _bearing = bearing; }
}
