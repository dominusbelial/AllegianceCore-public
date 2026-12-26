using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FS1 — the camera of the final shot: behind the ship that wins the match, then behind its missile, then on the base while it
/// blows up. It only ever goes forward through these three, so it cannot jump back and forth. A base that is captured or built, and a flag that
/// comes home, are filmed the same way (FS2); a ship is <see cref="FinalKillCamera"/>'s.</summary>
/// <param name="baseFrom">The base is in the picture from this many seconds after the event (negative: before it).</param>
public class FinalShotCamera(double baseFrom = FinalShotCamera.BaseFrom)
{
    public enum Part { Ship, Missile, Base }

    /// <summary>What there is to film. A place that is not known is null; that of the base, or of the ship that is hit, always is known.</summary>
    public readonly record struct Scene(Vector3 Base, float BaseRadius, Vector3? Ship, float ShipRadius, Vector3? Missile);

    /// <summary>Seconds of the match before and after the base falls.</summary>
    public const double Before = 8, After = 4.5;
    /// <summary>The base is in the picture from this many seconds before it falls.</summary>
    public const double BaseFrom = -1.6;
    /// <summary>The same for a ship that flies into the base: until it is inside it stays the subject.</summary>
    public const double DockFrom = -0.35;
    /// <summary>The same for a base that rises out of a rock.</summary>
    public const double BuildFrom = -4;
    private const double SlowFrom = -0.6, SlowTo = 2.2;
    private const float Slow = 0.4f, TurnPerSecond = 0.07f;

    private Vector3 _side, _from;
    private bool _placed;
    private float _turned;
    public Part Now { get; protected set; }

    /// <summary>How fast the match runs at <paramref name="time"/> seconds after the base fell (negative: before).</summary>
    public static double Rate(double time) => time is > SlowFrom and < SlowTo ? Slow : 1;

    /// <param name="time">Seconds after the base fell; negative before.</param>
    /// <param name="seconds">Real seconds since the last picture.</param>
    public virtual ExternalView Step(double time, float seconds, in Scene scene)
    {
        if (time >= baseFrom || Now != Part.Base && scene.Ship is null && scene.Missile is null) Now = Part.Base;
        else if (Now == Part.Ship && scene.Missile is not null || scene.Ship is null && Now == Part.Ship) Now = Part.Missile;
        else if (Now == Part.Missile && scene.Missile is null) Now = Part.Base;   // it hit; the last one is still to come
        if ((scene.Missile ?? scene.Ship) is { } seen && Now != Part.Base) _from = seen;

        if (Now == Part.Base)
        {
            if (!_placed)
            {
                // From the attackers' side, so that their shots go into the picture and the base is lit as they saw it.
                var way = _from == Vector3.Zero ? Vector3.Backward : _from - scene.Base;
                _side = Vector3.Normalize(way.LengthSquared() > 1f ? way : Vector3.Backward);
                _placed = true;
            }
            _turned += seconds * TurnPerSecond;
            var (right, up) = Across(_side);
            var out_ = Vector3.Normalize(_side + right * (0.55f + MathF.Sin(_turned)) + up * 0.35f);
            return new(scene.Base + out_ * (scene.BaseRadius * 3.4f + 120f), scene.Base, Vector3.Up);
        }
        bool missile = Now == Part.Missile;
        var at = (missile ? scene.Missile : scene.Ship)!.Value;
        float size = missile ? 14f : MathF.Max(scene.ShipRadius, 10f);
        var toBase = scene.Base - at;
        toBase = toBase.LengthSquared() > 1f ? Vector3.Normalize(toBase) : Vector3.Forward;
        var (across, above) = Across(-toBase);
        // The subject stands low and to one side; the base is behind it, in the middle.
        var eye = at - toBase * (size * 5f) + above * (size * 1.7f) + across * (size * 1.5f);
        return new(eye, Vector3.Lerp(at, scene.Base, 0.35f), above);
    }

    protected static (Vector3 Right, Vector3 Up) Across(Vector3 way)
    {
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(way.Y) > 0.95f ? Vector3.Right : Vector3.Up, way));
        return (right, Vector3.Cross(way, right));
    }
}
