using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.State;

/// <summary>PF1 — the selected target and the loaded missile, as they are in this picture.</summary>
/// <param name="Locked">The server already counts a lock: its own flower is shown, not this one.</param>
/// <param name="Hull">The target's collision shape where it stands, when known.</param>
public readonly record struct PreLockScene(MissileShot Shot, IgcObjectType Kind, short Id, bool Locked, Collider? Hull = null);

/// <summary>
/// PF1 — port addition: whether the flower is shown in its neutral colour, because a missile fired now would already reach the target
/// although it is beyond native's lock range (<see cref="MissileReach.RestingRange"/>). Display only: nothing here is sent, and the
/// lock, the range and what the server accepts do not know of it.
/// </summary>
/// <remarks>No flicker: it starts with some of the missile's life to spare, holds until the missile no longer reaches at all, and
/// then stays for <see cref="Linger"/>. The flight is worked out once in a step of the simulation, not in every picture.</remarks>
public sealed class MissilePreLock
{
    /// <summary>Seconds the flower outlasts its reason; also covers the way from native's range to the server's first lock.</summary>
    public const double Linger = 0.3;
    /// <summary>The tone is not repeated when the pre-lock was gone for less than this, seconds.</summary>
    public const double ToneRest = 3;

    /// <summary>The part of its life a missile must have left at the touch before the pre-lock starts: a ship can turn, a base cannot.</summary>
    public static float Spare(IgcObjectType kind) => kind == IgcObjectType.Ship ? 0.1f : 0.02f;

    private readonly MissileReach _reach = new();
    private (IgcObjectType Kind, short Id, short Missile) _key = (default, -1, -1);
    private double _asked = double.NegativeInfinity, _good = double.NegativeInfinity, _last = double.NegativeInfinity;
    private bool _tone;

    /// <summary>The neutral flower is up.</summary>
    public bool Shown { get; private set; }

    /// <summary>Once a picture. <paramref name="scene"/> is null when there is nothing to show it for: no target, not loaded, docked.</summary>
    public bool Update(double now, in PreLockScene? scene)
    {
        if (scene is not { } s) { Hide(); return false; }
        var key = (s.Kind, s.Id, s.Shot.Type.ExpendableTypeId);
        if (key != _key) { Hide(); _key = key; _last = double.NegativeInfinity; }
        if (s.Locked) { Hide(); _last = now; return false; }
        if (now < _asked || now - _asked >= MissileReach.Step)
        {
            _asked = now;
            if (Reaches(s, Shown))
            {
                _good = now;
                if (!Shown) _tone = s.Kind == IgcObjectType.Station && !(now - _last < ToneRest);
                Shown = true;
            }
            else if (!(now - _good <= Linger)) Hide();
        }
        if (Shown) _last = now;
        return Shown;
    }

    /// <summary>True once for each pre-lock that begins on a base.</summary>
    public bool TakeTone() { bool tone = _tone; _tone = false; return tone; }

    private void Hide() { Shown = _tone = false; _asked = _good = double.NegativeInfinity; }

    private bool Reaches(in PreLockScene s, bool shown)
    {
        var type = s.Shot.Type;
        var to = s.Shot.TargetPosition - s.Shot.Position;
        float range = MissileReach.RestingRange(type);
        // Inside native's range the server's own lock speaks.
        if (!(to.LengthSquared() >= range * range)) return false;
        // The nose as the full flower wants it (Igc/magazineigc.cpp:148-161). Most missiles, the ones against bases too, have
        // MaxLock 0: their flower does not ask for the nose, and here the flight itself does.
        if (type.MaxLock > 0f && !(to.Normalize() * s.Shot.Nose > MathF.Cos(type.LockAngle))) return false;
        return _reach.TouchTime(s.Shot, s.Hull) <= type.Lifespan * (shown ? 1f : 1f - Spare(s.Kind));
    }
}
