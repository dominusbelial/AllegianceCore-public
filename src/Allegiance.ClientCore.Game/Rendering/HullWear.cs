using Allegiance.ClientCore.MonoGame.Flight;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// DW1 — how worn a remodelled hull looks at a damage level. The level is the damage-smoke vent
/// count (<see cref="DamageDebrisTracker.DamageFrameCount"/>, native
/// <c>effect/thinggeo.cpp:1358-1395</c>), eased by <see cref="HullWearLevels"/>. The wear itself is a
/// port addition: native hulls never change their texture. <c>Shaders/NativePbr.fx</c> applies these
/// four amounts to the masks baked into the HD pack.
/// </summary>
/// <param name="Seams">How far the panel seams show.</param>
/// <param name="Edges">How far wear has spread from the sharpest edges to all of them.</param>
/// <param name="Heavy">From gently worn paint to bare metal over the whole wear mask.</param>
/// <param name="Molten">Glow of the deepest wear, flicker included.</param>
public readonly record struct HullWearLook(float Seams, float Edges, float Heavy, float Molten)
{
    /// <summary>The last vent any living hull opens: ten vents need a hull of exactly zero,
    /// which reads as destroyed. The final stage is therefore complete at nine.</summary>
    private const float FinalLevel = DamageDebrisTracker.MaxDamageFrames - 1;

    public bool Visible => Seams > 0f || Edges > 0f || Heavy > 0f || Molten > 0f;

    /// <summary>
    /// The look at <paramref name="level"/> vents. 1–5: seams fade in, first scuffs. 6–8: seams
    /// full, wear reaches every edge. 9: bare metal and molten cracks.
    /// <para>Stations use the same amounts. Their colour map already carries light wear, and these
    /// are blended over it, so damage starts from the baked look and only adds.</para>
    /// </summary>
    public static HullWearLook For(float level, float flicker = 1f)
    {
        if (!(level > 0f)) return default;
        float final = Math.Clamp(level - (FinalLevel - 1f), 0f, 1f);
        return new(
            Seams: Ramp(level, 0.35f, 6f, 1f),
            Edges: level <= 5f ? Ramp(level, 0.10f, 5f, 0.35f) : Math.Min(1f, 0.35f + 0.65f * (level - 5f) / 3f),
            Heavy: final,
            Molten: final * flicker);
    }

    /// <summary>The look on a hull drawn at <paramref name="opacity"/>. A cloaking hull loses its
    /// wear by half opacity: the molten glow is brighter than white, so through a thin cloak it
    /// would outline a ship that classic players can barely see.</summary>
    public HullWearLook Through(float opacity)
    {
        float left = Math.Clamp(2f * opacity - 1f, 0f, 1f);
        return new(Seams * left, Edges * left, Heavy * left, Molten * left);
    }

    /// <summary>0 at level 0, <paramref name="first"/> at level 1, then straight to
    /// <paramref name="value"/> at <paramref name="full"/>.</summary>
    private static float Ramp(float level, float first, float full, float value)
        => level <= 1f ? first * level : Math.Min(value, first + (value - first) * (level - 1f) / (full - 1f));

    /// <summary>A slight, uneven flicker in 0.8–1, different for each hull.</summary>
    public static float Flicker(double seconds, short id)
    {
        double t = seconds + (id & 0xFF) * 0.37;
        double wave = Math.Sin(t * 7.3) * 0.5 + Math.Sin(t * 17.9 + 1.3) * 0.3 + Math.Sin(t * 31.7) * 0.2;
        return (float)(0.9 + 0.1 * wave);
    }
}

/// <summary>
/// DW1 — the eased wear level of each hull, for ships or for stations. Every vent has its own
/// 0.3 s fade, so an opening vent brings its wear step in with it and a big hit fades all its steps
/// together. A closing vent fades out over the same time, inside the 0.35 s its last smoke puffs
/// live. The level holds no other memory of past damage.
/// </summary>
public sealed class HullWearLevels
{
    public const float FadeSeconds = 0.3f;

    private sealed class Entry
    {
        public readonly float[] Steps = new float[DamageDebrisTracker.MaxDamageFrames];
        public float Level;
        public short Kind;
        public double Seconds;
        public long Frame;
    }

    private readonly Dictionary<short, Entry> _entries = [];
    private long _frame;

    /// <summary>Call before each frame's observations.</summary>
    public void BeginFrame() => _frame++;

    /// <summary>
    /// Record this frame's vent count for a hull. A hull that was not observed on the previous
    /// frame (first sight, respawn, launch), or that changed <paramref name="kind"/> (an escape pod
    /// keeps its ship's id), takes its level at once instead of fading from an old one.
    /// Observing twice in one frame changes nothing.
    /// </summary>
    public float Observe(short id, int vents, double seconds, short kind = 0)
    {
        bool known = _entries.TryGetValue(id, out var entry);
        if (!known) _entries[id] = entry = new Entry();
        float move = known && entry!.Kind == kind && _frame - entry.Frame <= 1
            ? (float)Math.Max(0, seconds - entry.Seconds) / FadeSeconds
            : 1f;
        float level = 0f;
        for (int i = 0; i < entry!.Steps.Length; i++)
        {
            float step = entry.Steps[i];
            step = i < vents ? Math.Min(1f, step + move) : Math.Max(0f, step - move);
            entry.Steps[i] = step;
            level += step;
        }
        entry.Kind = kind;
        entry.Seconds = seconds;
        entry.Frame = _frame;
        return entry.Level = level;
    }

    /// <summary>What to draw this frame; nothing for a hull not observed in it.</summary>
    public HullWearLook Look(short id, double seconds)
        => _entries.TryGetValue(id, out var entry) && entry.Frame == _frame && entry.Level > 0f
            ? HullWearLook.For(entry.Level, HullWearLook.Flicker(seconds, id))
            : default;

    /// <summary>A new mission reuses ids.</summary>
    public void Reset() => _entries.Clear();
}
