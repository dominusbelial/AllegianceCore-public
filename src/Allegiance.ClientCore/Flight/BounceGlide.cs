using Allegiance.Core.Collision;

namespace Allegiance.ClientCore.Flight;

/// <summary>
/// OS4 — how far the own ship is drawn from where it is, just after a bounce. The rules do not only turn a ship round,
/// they also push it clear of the shape (<c>Igc/shipIGC.cpp:514-616</c>), and off a large rock that is tens of metres at
/// once. The picture starts at the wall and glides after the ship. Native draws the jump.
/// </summary>
/// <remarks>Presentation only: nothing here is read by the simulation, the wire, the shots or the aim.</remarks>
public struct BounceGlide
{
    /// <summary>Length of the glide, in seconds of the player's clock.</summary>
    public const float Seconds = 0.2f;
    /// <summary>A push shorter than this (metres) is drawn as it is.</summary>
    public const float LeastPush = 1f;

    private Vector3 _from;
    private float _left;                                     // share of the glide still to come, 1 to 0

    public readonly bool Active => _left > 0f;

    /// <summary>Real place minus drawn place. Falls fast at first and ends without speed: never past the ship.</summary>
    public readonly Vector3 Offset => _from * (_left * _left);

    public void Clear() => this = default;

    /// <summary>Something solid is in the way: go on from <paramref name="share"/> of the offset, and never back.</summary>
    public void Cut(float share) => _from *= share;

    /// <summary>One picture later. <paramref name="push"/> is how far bounces moved the ship since the last one: that part
    /// has not begun to fade.</summary>
    public void Advance(float seconds, Vector3 push)
    {
        _left = MathF.Max(0f, _left - seconds / Seconds);
        if (!(push.LengthSquared() >= LeastPush * LeastPush)) return;
        // What is left of the last push goes on from here. A row of contacts never adds up to more than its largest.
        var rest = Offset;
        float most = MathF.Max(rest.Length(), push.Length());
        var sum = rest + push;
        float length = sum.Length();
        _from = length > most ? sum * (most / length) : sum;
        _left = 1f;
    }
}
