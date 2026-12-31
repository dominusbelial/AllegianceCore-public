using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Audio;

/// <summary>SD1 — the numbers of the new mix. Levels are in dB on top of each wave, and nearly every shipped wave reaches
/// full scale. Native turns effects down by 8 dB unless the player says otherwise (<c>WinTrek/WinTrek.cpp:2926-2927</c>) and
/// the cockpit hum by another 15 (<c>sounddef.mdl:1012</c>); today's mix plays both at full level.</summary>
public static class BattleMixRules
{
    /// <summary>Voices and warnings keep today's level, always.</summary>
    public const float VoiceDb = 0;
    public const float OwnGunDb = -11, HitShieldDb = -8, HitHullDb = 0, NearGunDb = -7, BoltDb = -9, ThreatBoltDb = -7,
        BigBlastDb = -3, BlastDb = -6, SmallBlastDb = -8, HitOtherDb = -11, HitTargetDb = -7, MissileDb = -11, WorldLoopDb = -20, CrowdDb = -5, JumpDb = -10;
    // The own ship: native's distances between the loops, all of it far below the guns.
    public const float EngineDb = -19, HumDb = -31, TurnDb = -23, SideThrustDb = -22, ExteriorDb = -20, BoostDb = -17, AmbienceDb = -10;

    /// <summary>How far others step back while a voice or warning sounds, and the own ship's bed for anything that matters.</summary>
    public const float BedDuckDb = -10, CrowdDuckDb = -7, EffectsDuckDb = -4;

    /// <summary>The same wave does not start again sooner than this: closer together, starts melt into a buzz.</summary>
    public const float SameWaveGap = 0.09f, MyHitGap = 0.07f, SameGunGap = 0.07f, AlertGap = 0.25f;
    public const float StealFade = 0.12f;

    public static float Gain(float db) => MathF.Pow(10, db / 20);

    public static float TrimDb(SoundCategory category) => category switch
    {
        SoundCategory.WeaponBurst or SoundCategory.WeaponFire => OwnGunDb,
        SoundCategory.ExplosionBig => BigBlastDb,
        SoundCategory.ExplosionShip => BlastDb,
        SoundCategory.ExplosionDetonation => SmallBlastDb,
        SoundCategory.HitMine => HitShieldDb,
        SoundCategory.HitOther => HitOtherDb,
        SoundCategory.MissileAmbient => MissileDb,
        SoundCategory.WorldAmbient => WorldLoopDb,
        SoundCategory.ProjectileAmbient => BoltDb,
        SoundCategory.EngineBed => EngineDb,
        SoundCategory.Interface => -8,
        _ => VoiceDb,
    };

    /// <summary>How many of a kind keep their own sound at once; the others join the distant battle.</summary>
    public static int Cap(SoundCategory category) => category switch
    {
        SoundCategory.ExplosionBig => 3,
        SoundCategory.ExplosionShip => 4,
        SoundCategory.ExplosionDetonation => 3,
        SoundCategory.HitMine => 3,
        SoundCategory.HitOther => 3,
        SoundCategory.WeaponFire => 6,
        SoundCategory.ProjectileAmbient => 5,
        SoundCategory.MissileAmbient => 3,
        SoundCategory.WorldAmbient => 3,
        _ => int.MaxValue,
    };

    /// <summary>Distance takes the highs away: open up to about 200 m, 5 kHz at 1200 m, 1.3 kHz at 6 km.</summary>
    public static float LowPassHz(float distance) => distance <= 200 ? 0 : 20_000f / (1 + (distance - 200) / 400);

    /// <summary>How near a shot, hit or blast must be to keep its own sound. All of a small fight does (6 km is as far as
    /// today's curves reach); at 60 events a second only what is within 900 m.</summary>
    public static float NearRadius(float eventsPerSecond)
    {
        float t = Math.Clamp(MathF.Log(MathF.Max(eventsPerSecond, 1) / 10f) / MathF.Log(6f), 0, 1);
        return 6000f * MathF.Pow(900f / 6000f, t);
    }
}

/// <summary>SD1 — the distant battle: everything that has no sound of its own, gathered by kind and by the six directions of
/// space around the listener. Pure arithmetic, no allocation; <see cref="SoundManager"/> plays one soft loop per cell.</summary>
public sealed class DistantBattle
{
    public const int Fire = 0, Blasts = 1, Kinds = 2, Directions = 6, Cells = Kinds * Directions;
    // A blast is over in an instant; it stays in the sum this long.
    private const float EventSeconds = 0.7f, Rise = 0.25f, Fall = 1.4f;
    /// <summary>Twice the shots are 2 dB more, not 3, so that a skirmish far away is still heard.</summary>
    private const float Slope = 0.33f;
    /// <summary>This much is full level: some fifteen bolts within 200 m, or two hundred at 750 m.</summary>
    private const float FullEnergy = 15f;

    private readonly float[] _events = new float[Cells], _steady = new float[Cells], _level = new float[Cells], _far = new float[Cells];
    private readonly Vector3[] _toward = new Vector3[Cells];

    public float Level(int cell) => _level[cell];
    public float Distance(int cell) => _far[cell];
    public Vector3 Toward(int cell) => _toward[cell];

    public static int Direction(Vector3 v)
    {
        float x = MathF.Abs(v.X), y = MathF.Abs(v.Y), z = MathF.Abs(v.Z);
        return x >= y && x >= z ? (v.X >= 0 ? 0 : 1) : y >= z ? (v.Y >= 0 ? 2 : 3) : v.Z >= 0 ? 4 : 5;
    }

    /// <summary>One short event (a hit, a blast, a shot), or a steady source counted anew every frame (a bolt in flight).</summary>
    public void Add(int kind, Vector3 fromListener, float gain, bool steady = false)
    {
        float distance = fromListener.Length();
        if (gain <= 0 || distance < 1e-3f) return;
        int cell = kind * Directions + Direction(fromListener);
        float energy = gain * gain;
        (steady ? _steady : _events)[cell] += energy;
        float share = Math.Clamp(energy / (energy + _events[cell] + _steady[cell]), 0.02f, 1);
        _toward[cell] = Vector3.Lerp(_toward[cell], fromListener / distance, share);
        _far[cell] += (distance - _far[cell]) * share;
    }

    public void Update(float seconds)
    {
        float keep = MathF.Exp(-seconds / EventSeconds), rise = 1 - MathF.Exp(-seconds / Rise), fall = 1 - MathF.Exp(-seconds / Fall);
        float sum = 0;
        for (int i = 0; i < Cells; i++)
        {
            float want = MathF.Pow((_events[i] + _steady[i]) / FullEnergy, Slope);
            _level[i] += (want - _level[i]) * (want > _level[i] ? rise : fall);
            if (_level[i] < 1e-4f) _level[i] = 0;
            sum += _level[i] * _level[i];
            _events[i] *= keep;
            _steady[i] = 0;
        }
        // However large the battle, all the cells together are never louder than one at full level.
        if (sum > 1) { float all = 1 / MathF.Sqrt(sum); for (int i = 0; i < Cells; i++) _level[i] *= all; }
    }

    public void Clear() { Array.Clear(_events); Array.Clear(_steady); Array.Clear(_level); }

    /// <summary>The sound of one kind: some hundred scraps of the game's own waves, each with a soft beginning and end, at
    /// many pitches, laid over each other into a loop. It has their colour, and no single start the ear could pick out.</summary>
    public static SoundPcm Texture(IReadOnlyList<SoundPcm> sources, int seed, float seconds = 7, float rmsDb = -20)
    {
        const int rate = 22_050;
        int frames = (int)(seconds * rate);
        var sum = new float[frames];
        var random = new Random(seed);
        int scraps = (int)(seconds * 22);
        for (int n = 0; n < scraps; n++)
        {
            var source = sources[n % sources.Count];
            var wave = MemoryMarshal.Cast<byte, short>(source.Data);
            double step = source.SampleRate / (double)rate * (0.55 + 0.6 * random.NextDouble());
            int length = Math.Min((int)(rate * (0.25 + 0.35 * random.NextDouble())), (int)((source.Frames - 2) / step));
            if (length < 64) continue;
            // Even spacing with a little disorder: no gaps, no clumps, no beat.
            int at = (int)((n + random.NextDouble()) * frames / scraps);
            double from = random.NextDouble() * (source.Frames - 2 - length * step);
            for (int i = 0; i < length; i++)
            {
                float window = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / length);
                sum[(at + i) % frames] += window * wave[(int)(from + i * step) * source.Channels];
            }
        }
        double power = 0;
        foreach (float v in sum) power += (double)v * v;
        float gain = power <= 0 ? 0 : BattleMixRules.Gain(rmsDb) * 32768f / (float)Math.Sqrt(power / frames);
        var data = new byte[frames * 2];
        for (int i = 0; i < frames; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)Math.Clamp(sum[i] * gain, short.MinValue, short.MaxValue));
        return new SoundPcm(data, rate, 1);
    }
}

/// <summary>The classic mix plays a signal once a frame. Native starts "new ship in sight" for every ship (<c>WinTrek/trekigc.cpp:2087-2094</c>);
/// at a launch among forty friends that was one wave forty times on the same sample: no other sound, only far over full scale.</summary>
public sealed class CuesOfAFrame
{
    private readonly HashSet<object> _started = new(ReferenceEqualityComparer.Instance);
    public bool First(object cue) => _started.Add(cue);
    public void NextFrame() => _started.Clear();
}

/// <summary>SD1 — "a new enemy is in sight" (native <c>newShipSound</c>, <c>WinTrek/trekigc.cpp:2087-2094</c>, where a comment
/// already asks for a limit). It lasts two seconds, and in a battle ships come and go all the time, so it became a steady
/// tone of 489 and 810 Hz. One contact sounds at once; more of them only after a pause that grows while they keep coming.</summary>
public sealed class ContactCueGate
{
    public const double FirstPause = 3, LongestPause = 15;
    private double _next = double.NegativeInfinity, _last = double.NegativeInfinity, _pause = FirstPause;

    public bool Allow(double now)
    {
        if (now - _last > LongestPause) _pause = FirstPause;   // it has been quiet
        _last = now;
        if (now < _next) return false;
        _next = now + _pause;
        _pause = Math.Min(LongestPause, _pause * 2);
        return true;
    }
}
