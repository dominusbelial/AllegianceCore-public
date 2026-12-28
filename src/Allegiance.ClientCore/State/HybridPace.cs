namespace Allegiance.ClientCore.State;

/// <summary>
/// HX1 — how long a hybrid explosion (<c>visuals.explosions.ejecta</c>) lasts. Flash, growth, colour and the amount of
/// smoke and sparks are the same in every variant until its end draws near; only the end comes sooner. The shock ring,
/// the sound and the simple explosions do not ask here.
/// <para>A test copy chooses with <see cref="Variable"/> = A, B or C. It is not a player setting.</para>
/// </summary>
/// <param name="Share">All is over at this share of the original's length of the blast; 0 is FX2's own end.</param>
/// <param name="Tail">Seconds a fireball's smoke outlives its film.</param>
public sealed record HybridPace(string Name, float Share, float Tail)
{
    public const string Variable = "ALLEGIANCE_HYBRID_LENGTH";

    /// <summary>FX2: smoke hangs on for two seconds after the original's last film.</summary>
    public static readonly HybridPace Long = new("A", 0f, VolumetricExplosionSampler.SmokeTailSeconds);
    /// <summary>Over when the original's explosion is over.</summary>
    public static readonly HybridPace Native = new("B", 1f, 1.2f);
    /// <summary>A quick end: about three seconds for a small ship.</summary>
    public static readonly HybridPace Short = new("C", 0.7f, 0.9f);

    public static HybridPace Current { get; set; } = Of(Environment.GetEnvironmentVariable(Variable));

    public static HybridPace Of(string? name) => name?.Trim().ToUpperInvariant() switch { "B" => Native, "C" => Short, _ => Long };

    /// <summary>When a blast is over, in seconds after it began; infinite for <see cref="Long"/>.</summary>
    public float End(float nativeSeconds) => Share > 0f ? Share * nativeSeconds : float.PositiveInfinity;

    /// <summary>The time in which the last smoke fades. Less would look like a light being switched off.</summary>
    public static float FadeSeconds(float end) => MathF.Min(0.9f, 0.35f * end);

    /// <summary>The fireball as the shader must see it to be gone at <paramref name="end"/>; null if it would start too late to
    /// grow. The shader thins a ball by its age after its film, over FX2's tail, so a shorter tail is an age that runs faster
    /// from there on.</summary>
    public VolumetricSubUnit? Fit(in VolumetricSubUnit u, float end)
    {
        if (Share <= 0f) return u;
        float film = MathF.Min(u.FilmLife, end - FadeSeconds(end) - u.Born);
        if (film < MathF.Min(0.4f, 0.25f * end)) return null;
        float age = u.Elapsed - u.Born, tail = MathF.Min(Tail, end - u.Born - film);
        if (age > film) age = film + (age - film) * VolumetricExplosionSampler.SmokeTailSeconds / tail;
        return u with { FilmLife = film, Elapsed = u.Born + age };
    }

    /// <summary>What is left of a smoke puff's opacity at <paramref name="age"/> seconds after the blast, on top of its own
    /// thinning: 1 until shortly before its end. <paramref name="spread"/> (0..1) keeps the puffs from going all at once.</summary>
    public float Smoke(float age, float spread, float end)
    {
        if (Share <= 0f) return 1f;
        float fade = FadeSeconds(end), over = end - (1f - spread) * 0.7f * fade;
        float left = Math.Clamp((over - age) / fade, 0f, 1f);
        return left * left * (3f - 2f * left);
    }
}
