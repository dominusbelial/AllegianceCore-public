namespace Allegiance.ClientCore.State;

/// <summary>
/// HX1 — a hybrid explosion (<c>visuals.explosions.ejecta</c>) is over when the original's is: at
/// <see cref="ExplosionPreset.TotalDurationSeconds"/>. FX2 let the smoke hang on for two seconds more. Every film starts when the
/// original's does, and nothing changes until the end draws near; then all of it fades in one go. The shock ring, the sound and the
/// simple explosions do not ask here.
/// </summary>
public static class HybridLength
{
    /// <summary>The most seconds a fireball's smoke outlives its film.</summary>
    public const float Tail = 1.2f;

    /// <summary>When it is over, in seconds after it began.</summary>
    public static float End(ExplosionPreset preset) => preset.TotalDurationSeconds;

    /// <summary>The time in which the last fire and smoke fade: most of the last film, so that film, which the original starts late, has
    /// shown its fire before and no new one lights up in the fade.</summary>
    public static float Fade(ExplosionPreset preset)
        => MathF.Min(1f, 0.6f * preset.Films[(preset.CountDecals - 1) % preset.Films.Length].FrameCount / VolumetricExplosionSampler.FramesPerSecond);

    /// <summary>The fireball as the shader must see it to be gone at the end. The shader thins a ball by its age after its film, over
    /// <see cref="VolumetricExplosionSampler.SmokeTailSeconds"/>, so a shorter tail is an age that runs faster from there on.</summary>
    public static VolumetricSubUnit Fit(in VolumetricSubUnit u, float end, float fade)
    {
        float film = MathF.Min(u.FilmLife, end - fade - u.Born);
        float age = u.Elapsed - u.Born, tail = MathF.Min(Tail, end - u.Born - film);
        if (age > film) age = film + (age - film) * VolumetricExplosionSampler.SmokeTailSeconds / tail;
        return u with { FilmLife = film, Elapsed = u.Born + age };
    }

    /// <summary>What is left of a smoke puff's opacity <paramref name="age"/> seconds after the blast, on top of its own thinning: 1 until
    /// the fade. <paramref name="spread"/> (0..1) keeps the puffs from going all at once.</summary>
    public static float Smoke(float age, float spread, float end, float fade)
    {
        float left = Math.Clamp((end - (1f - spread) * 0.7f * fade - age) / fade, 0f, 1f);
        return left * left * (3f - 2f * left);
    }

    /// <summary>The same for embers, debris and what they trail.</summary>
    public static float Embers(float age, float end) => Math.Clamp((end - age) / 0.5f, 0f, 1f);
}
