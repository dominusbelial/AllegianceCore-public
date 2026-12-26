using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The two particle kinds a missile exhaust emits every frame —
/// native's fire and smoke particle types (thinggeo.cpp, AddThrustParticles'
/// "rocket" frame case: AddFire / AddSmoke).</summary>
public enum TrailParticleKind
{
    /// <summary>The short-lived bright flame at the nozzle (AddFire).</summary>
    Fire,

    /// <summary>The longer-lived expanding smoke (AddSmoke).</summary>
    Smoke,
}

/// <summary>A single live particle's state as the pure pool enumerates it for
/// rendering. <see cref="Position"/> is the particle's current world position;
/// <see cref="Size"/> is its world quad size (the native <c>m_fSize</c>);
/// <see cref="RemainingFrac"/> is <c>(duration − age) / duration</c> in (0, 1],
/// so the renderer can fade/scale by remaining lifetime without owning the
/// pool's clock; <see cref="Seed"/> is the particle's own number, the same in every frame (DS1).</summary>
public readonly record struct TrailParticleView(
    Vector3 Position,
    float Size,
    TrailParticleKind Kind,
    float RemainingFrac,
    uint Seed = 0);

/// <summary>The randomness seam that keeps <see cref="MissileTrailParticles"/>
/// pure and unit-testable. The live client wires a <see cref="System.Random"/>-
/// backed implementation; tests inject a fixed-value stub.</summary>
public interface ITrailRandom
{
    /// <summary>A uniform random float in [min, max] (native <c>random(a,b)</c>).</summary>
    float Range(float min, float max);

    /// <summary>A uniformly-random unit vector (native <c>Vector::RandomDirection()</c>,
    /// vector.cpp:37-49) — used for the start-position jitter.</summary>
    Vector3 Direction();
}

/// <summary>A live missile the pool should emit a trail from.</summary>
/// <param name="Position">Where it is drawn now.</param>
/// <param name="Forward">Its heading; the exhaust leaves the other way (<c>Igc/missileigc.cpp:394,416</c>).</param>
/// <param name="Orientation">The orientation its mesh is drawn with, which also turns the points of <paramref name="Exhaust"/>.</param>
/// <param name="Velocity">Its velocity. The wire carries none: <see cref="MissileMotionSmoother"/> measures it.</param>
/// <param name="AgeSeconds">Time since it was fired; infinite for one first seen in flight.</param>
/// <param name="ReadySeconds">Its motor lights after this time (<c>Igc/missileigc.cpp:104,363</c>).</param>
/// <param name="Distance">From the camera: near missiles come first when the pool is full.</param>
/// <param name="Scale">Of its drawn model. It moves the nozzles; the smoke keeps its size, as native takes that from the model before
/// it is scaled (<c>Igc/missileigc.cpp:53,72</c>).</param>
public readonly record struct TrailMissile(
    short Id,
    Vector3 Position,
    Vector3 Forward,
    Orientation Orientation,
    Vector3 Velocity,
    MissileExhaust Exhaust,
    double AgeSeconds = double.PositiveInfinity,
    float ReadySeconds = 0f,
    float Distance = 0f,
    float Scale = 1f);

/// <summary>
/// The pure, MonoGame-free exhaust-particle pool for the missile trail (P235, DS1): a fixed ring of particles that every live
/// missile adds <see cref="TrailParticleKind.Fire"/> and <see cref="TrailParticleKind.Smoke"/> pairs to, with native's formulas.
/// </summary>
/// <remarks>
/// <para><b>Native.</b> Missiles use the ships' exhaust (<c>AddThrustParticles</c>, <c>effect/thinggeo.cpp:758-917</c>) with a
/// size of <c>0.25 + radius * 0.1</c>, fire of 0.33 s and smoke of 2 s (<c>Igc/missileigc.cpp:53-55</c>) at full power (<c>:416</c>).
/// Every "rocket" frame of the model lets go up to three pairs per picture, by the distance flown (<c>:763-775</c>). DS1: the
/// number per second is what that gives at 60 pictures a second (<see cref="NativeSmoke"/>). A model without such a frame has no
/// trail.</para>
/// <para><b>Fire</b> — <c>ComputeFireParticleParameters</c> (<c>:537-579</c>) with ejection 9 to 12 and start variance 0.2.
/// <b>Smoke</b> — <c>ComputeSmokeParticleParameters</c> (<c>:582-616</c>) with ejection 18 to 24 and start variance 0.1. Both keep
/// the missile's velocity and have no acceleration of their own (<c>:833-836,857-860</c>).</para>
/// <para><b>Left out:</b> native takes the missile's acceleration times at most one picture's time off that velocity
/// (<c>:577,615</c>), 1.7 units a second at most. The client does not know the acceleration.</para>
/// </remarks>
public sealed class MissileTrailParticles
{
    /// <summary>Ejection speed per size, units/s (thinggeo.cpp:823-824,849-850).</summary>
    public const float FireEjectMin = 9f, FireEjectMax = 12f, SmokeEjectMin = 18f, SmokeEjectMax = 24f;
    /// <summary>Particle lifetimes, seconds (missileigc.cpp:54-55).</summary>
    public const float FireDuration = 0.33f, SmokeDuration = 2.0f;
    /// <summary>Start-position variance per size (thinggeo.cpp:826,851).</summary>
    public const float FireStartVariance = 0.2f, SmokeStartVariance = 0.1f;
    /// <summary>The size jitter around <c>m_sizeSmoke</c> (thinggeo.cpp:809).</summary>
    public const float SizeJitterMin = 0.875f, SizeJitterMax = 1.125f;

    /// <summary>One fast missile has up to 420 particles alive. When all together need more than this, the near ones keep theirs
    /// (<see cref="SmokeShare"/>). Native has 768 places for all smoke, fire and sparks together, and the oldest goes first
    /// (<c>effect/particlegeo.cpp:266,320-327</c>).</summary>
    public const int DefaultCapacity = 6144;

    private struct Slot
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Size;
        public TrailParticleKind Kind;
        public float AgeSec;
        public float DurationSec;
        public uint Seed;
    }

    private readonly Slot[] _buffer;
    private readonly Slot[] _scratch;   // same length; compaction scratch in Advance
    private int _start;                 // ring index of the oldest live particle
    private int _count;                 // number of live particles
    private double _now;
    private uint _born;
    private readonly SmokeShare _share;

    /// <summary>Construct an empty pool. <paramref name="capacity"/> must be &gt; 0.</summary>
    public MissileTrailParticles(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "capacity must be > 0");
        _buffer = new Slot[capacity];
        _scratch = new Slot[capacity];
        _share = new SmokeShare(capacity);
    }

    /// <summary>Fixed pool capacity (upper bound on <see cref="ActiveCount"/>).</summary>
    public int Capacity => _buffer.Length;

    /// <summary>Number of currently live particles in the pool.</summary>
    public int ActiveCount => _count;

    /// <summary>One frame: move and age the live particles, then add what every missile let go in the last
    /// <paramref name="dtSec"/>.</summary>
    public void Update(float dtSec, List<TrailMissile> missiles, ITrailRandom rng)
    {
        Advance(dtSec);
        foreach (var missile in missiles) Emit(missile, dtSec, rng);
    }

    /// <summary>The live particles, oldest first.</summary>
    public IEnumerable<TrailParticleView> Enumerate()
    {
        for (int i = 0; i < _count; i++) yield return View(i);
    }

    /// <summary><see cref="Enumerate"/> into a list, without garbage.</summary>
    public void CopyTo(List<TrailParticleView> views)
    {
        views.Clear();
        for (int i = 0; i < _count; i++) views.Add(View(i));
    }

    private TrailParticleView View(int i)
    {
        ref readonly var s = ref _buffer[(_start + i) % _buffer.Length];
        return new(s.Position, s.Size, s.Kind, Math.Max(0f, (s.DurationSec - s.AgeSec) / s.DurationSec), s.Seed);
    }

    /// <summary>Drop every particle.</summary>
    public void Reset()
    {
        _start = 0;
        _count = 0;
        _share.Reset();
    }

    /// <summary>Constant-velocity motion; survivors are packed from slot 0 on.</summary>
    private void Advance(float dtSec)
    {
        _now += dtSec;
        _share.Settle();
        int k = 0;
        for (int i = 0; i < _count; i++)
        {
            var s = _buffer[(_start + i) % _buffer.Length];
            s.Position += s.Velocity * dtSec;
            s.AgeSec += dtSec;
            if (s.AgeSec < s.DurationSec)
                _scratch[k++] = s;
        }
        Array.Copy(_scratch, _buffer, k);
        _start = 0;
        _count = k;
    }

    private void Emit(in TrailMissile m, float dtSec, ITrailRandom rng)
    {
        var rockets = m.Exhaust.Rockets;
        if (rockets.Count == 0 || !(m.AgeSeconds > m.ReadySeconds)) return;
        float perSecond = NativeSmoke.ExhaustPerSecond(m.Velocity.Length(), m.Exhaust.Size);
        perSecond *= _share.Of(m.Distance, perSecond * (FireDuration + SmokeDuration) * rockets.Count);
        var exhaust = -m.Forward.Normalize();
        for (int r = 0; r < rockets.Count; r++)
        {
            // Native starts from the place of the last picture (thinggeo.cpp:802).
            var nozzle = m.Position + rockets[r] * m.Scale * m.Orientation - m.Velocity * (1f / NativeSmoke.Fps);
            int births = NativeSmoke.Births(_now, dtSec, perSecond, NativeSmoke.Phase(m.Id, r), out float newest);
            for (int p = births - 1; p >= 0; p--)
            {
                float age = newest + p / perSecond;
                if (age >= SmokeDuration || m.AgeSeconds - age <= m.ReadySeconds) continue;
                float size = m.Exhaust.Size * rng.Range(SizeJitterMin, SizeJitterMax);   // thinggeo.cpp:809
                float jitter = rng.Range(0f, 1f) / perSecond;                            // :812
                var origin = nozzle - m.Velocity * age;
                if (age < FireDuration)
                {
                    // It still ends where a straight flight would (:565-575).
                    var thrust = exhaust * (rng.Range(FireEjectMin, FireEjectMax) * size);
                    var start = origin + thrust * jitter;
                    var from = start + rng.Direction() * (FireStartVariance * size);
                    Add(TrailParticleKind.Fire, from, (start + thrust * FireDuration - from) * (1f / FireDuration) + m.Velocity, size, age, FireDuration);
                }
                var push = exhaust * (rng.Range(SmokeEjectMin, SmokeEjectMax) * size);
                Add(TrailParticleKind.Smoke, origin + push * jitter + rng.Direction() * (SmokeStartVariance * size), push + m.Velocity, size, age, SmokeDuration);
            }
        }
    }

    /// <summary>Append a particle to the ring, evicting the oldest when it is full.</summary>
    private void Add(TrailParticleKind kind, Vector3 start, Vector3 velocity, float size, float age, float duration)
    {
        var slot = new Slot { Kind = kind, Position = start + velocity * age, Velocity = velocity, Size = size, AgeSec = age, DurationSec = duration, Seed = ++_born };
        if (_count < _buffer.Length)
        {
            _buffer[(_start + _count) % _buffer.Length] = slot;
            _count++;
        }
        else
        {
            _buffer[_start] = slot;
            _start = (_start + 1) % _buffer.Length;
        }
    }
}
