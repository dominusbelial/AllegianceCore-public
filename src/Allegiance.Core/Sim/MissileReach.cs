using Allegiance.Core.Collision;

namespace Allegiance.Core.Sim;

/// <summary>PF1 — everything that decides how far a missile gets when it is fired now.</summary>
/// <param name="Type">The missile's own numbers: launch speed, thrust, delay before the thrust, lifetime, turn rate, radius.</param>
/// <param name="TurnRateFactor">The side's <c>c_gaTurnRateMissile</c>, the only side attribute that changes the flight.</param>
/// <param name="Nose">Where the ship points (unit length).</param>
/// <param name="TargetRadius">The target's bounding sphere.</param>
public readonly record struct MissileShot(DataMissileTypeIGC Type, float TurnRateFactor, Vector3 Position, Vector3 Velocity, Vector3 Nose,
    Vector3 TargetPosition, Vector3 TargetVelocity, float TargetRadius);

/// <summary>
/// PF1 — port addition: would a missile that leaves the ship now reach its target before it burns out? It "can reach"; chaff, a target
/// that turns away and the scatter of the launch are not looked at. Native only knows the range of a ship at rest
/// (<c>Igc/magazineigc.cpp:134-143</c>, here <see cref="RestingRange"/>), although a missile keeps the speed of its ship
/// (<c>clintlib/clintlib.cpp:3158</c>).
/// </summary>
/// <remarks>The missile is flown in steps by the law of <see cref="Missile"/> (<c>Igc/missileigc.cpp:354-419</c>), so there is no
/// distance to tune. The answer depends on the arguments alone; the object only keeps scratch bodies, so that a frame allocates
/// nothing. One thread at a time.</remarks>
public sealed class MissileReach
{
    /// <summary>A step of the server's simulation, seconds.</summary>
    public const float Step = 0.05f;
    /// <summary>Never: the missile burns out first.</summary>
    public const float Never = float.PositiveInfinity;
    /// <summary>The launch puts the missile ahead by random(0.1, 0.2) s of its launch speed (<c>clintlib/clintlib.cpp:3157</c>). The least.</summary>
    private const float LaunchAhead = 0.1f;

    private readonly Orientation _heading = new();
    private Collider? _missile;

    /// <summary>Native's lock range, that of a ship and a target at rest: <c>v·t + a·t²/2</c> over the whole life
    /// (<c>Igc/magazineigc.cpp:134-135</c>). <see cref="Ship.UpdateMissileLock"/> has the same line.</summary>
    public static float RestingRange(in DataMissileTypeIGC type) =>
        type.InitialSpeed * type.Lifespan + 0.5f * type.Acceleration * type.Lifespan * type.Lifespan;

    /// <summary>Seconds from the launch to the touch, or <see cref="Never"/>.</summary>
    /// <param name="hull">The target's collision shape where it stands, when it is known; else its bounding sphere is hit.</param>
    public float TouchTime(in MissileShot shot, Collider? hull = null)
    {
        var type = shot.Type;
        float life = type.Lifespan, thrust = type.Acceleration, touch = shot.TargetRadius + type.Radius;
        if (!(life > 0f) || !float.IsFinite(shot.TargetPosition.LengthSquared())) return Never;
        // Nothing the missile does takes it further than all its speed and thrust in one line: most targets end here.
        var between = shot.TargetVelocity - shot.Velocity;
        float farthest = type.InitialSpeed * (LaunchAhead + life + Step) + 0.5f * thrust * (life + Step) * (life + Step) + between.Length() * (life + Step);
        if ((shot.TargetPosition - shot.Position).Length() - touch > farthest) return Never;

        bool steers = thrust > 0f && type.TurnRate > 0f;
        if (!(shot.Nose.LengthSquared() > 0f)) return Never;
        _heading.Set(shot.Nose);
        // One that cannot turn hits only where it is pointed. Its launch scatters by up to 0.75 of its dispersion
        // (clintlib/clintlib.cpp:3145-3152): within that, some of its launches hit.
        if (!steers && type.Dispersion > 0f) _heading.TurnTo(BestAim(shot), 0.75f * type.Dispersion);
        var forward = _heading.GetForward();
        var position = shot.Position + forward * (type.InitialSpeed * LaunchAhead);
        var velocity = shot.Velocity + forward * type.InitialSpeed;
        var target = shot.TargetPosition;
        // Igc/missileigc.cpp:104-115, the first guess of the time to the target.
        float impact = thrust > 0f ? type.ReadyTime + MathF.Sqrt(2f / thrust * (target - position + type.ReadyTime * (shot.TargetVelocity - velocity)).Length()) : 0f;
        if (hull is not null && (_missile is null || _missile.EffectiveRadius != type.Radius))
            _missile = new(null, Vector3.Zero, Vector3.Zero, new Orientation(), null, type.Radius, isStatic: false);

        int steps = (int)MathF.Ceiling(life / Step - 1e-3f);
        for (int i = 0; i < steps; i++)
        {
            float before = i * Step, after = before + Step;
            if (after > type.ReadyTime)
            {
                float active = after - MathF.Max(type.ReadyTime, before);
                if (steers)
                {
                    // Beyond the resting range the lock is 0, and the missile leaves with it: it aims as if the target stood still
                    // (Igc/missileigc.cpp:386, magazineigc.cpp:136).
                    var to = target - position;
                    impact = MissileIntercept.Solve(to, -velocity, thrust, impact);
                    var aim = to - impact * velocity;
                    if (aim.LengthSquared() > 0f) _heading.TurnTo(aim, type.TurnRate * active * shot.TurnRateFactor);
                    forward = _heading.GetForward();
                }
                var push = forward * (thrust * active);
                velocity += push;
                if (type.ReadyTime > before) position += push * (type.ReadyTime - before);
                impact -= active;
            }
            float t = Sweep(position, velocity, target, shot.TargetVelocity, touch, hull);
            if (t <= Step) return before + t <= life ? before + t : Never;
            position += velocity * Step;
            target += shot.TargetVelocity * Step;
        }
        return Never;
    }

    /// <summary>When the two touch within one step; <see cref="Never"/> when they do not.</summary>
    private float Sweep(Vector3 position, Vector3 velocity, Vector3 target, Vector3 targetVelocity, float touch, Collider? hull)
    {
        var from = position - target;
        var way = velocity - targetVelocity;
        float a = way.LengthSquared(), b = from * way, c = from.LengthSquared() - touch * touch;
        float t = 0f;
        if (c > 0f)
        {
            float root = b * b - a * c;
            if (!(b < 0f) || root < 0f) return Never;
            t = (-b - MathF.Sqrt(root)) / a;
            if (!(t <= Step)) return Never;
        }
        if (hull is null) return t;
        // Inside the bounding sphere: the shape itself, which can lie far behind it.
        (_missile!.Position, _missile.Velocity) = (position, velocity);
        var test = NarrowPhase.TestPair(_missile, hull, Step);
        return test.Found ? MathF.Max(0f, test.TCollision) : Never;
    }

    /// <summary>Where to point a missile that flies straight: at the place where it meets the target's centre, or where it is
    /// nearest to doing so when it burns out.</summary>
    private static Vector3 BestAim(in MissileShot shot)
    {
        var type = shot.Type;
        var to = shot.TargetPosition - shot.Position;
        var drift = shot.TargetVelocity - shot.Velocity;
        for (float t = Step; t < type.Lifespan; t += Step)
        {
            float thrusting = MathF.Max(0f, t - type.ReadyTime);
            float flown = type.InitialSpeed * (LaunchAhead + t) + 0.5f * type.Acceleration * thrusting * thrusting;
            var there = to + drift * t;
            if (there.LengthSquared() <= flown * flown) return there;
        }
        return to + drift * type.Lifespan;
    }
}
