using System;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BP1 — how a booster's exhaust is drawn (<c>visuals.booster.look</c>), in the order of its choices.</summary>
public enum BoosterLook
{
    /// <summary>The port's picture since P358: one fire and smoke pair from behind the hull's centre, on every hull.</summary>
    Standard,
    /// <summary>Native, exact (<see cref="BoosterClassicParticles"/>). A hull without a "smoke" or "rocket" frame shows nothing.</summary>
    Classic,
    /// <summary>A — a clean white-hot jet with shock diamonds in every nozzle, and thin smoke.</summary>
    Jet,
    /// <summary>B — torn, licking flame with a heavier body of smoke.</summary>
    Blaze,
}

/// <summary>BP1 — the numbers of looks A and B. Looks only: thrust, fuel, speed and sound do not read them. Lengths are in game
/// units; R is the ship's radius, r a nozzle's.</summary>
public static class BoosterShape
{
    public static BoosterLook Of(VisualOptions? options)
        => (BoosterLook)(options?.Choice(VisualFlags.BoosterLookKey) ?? VisualFlags.Find(VisualFlags.BoosterLookKey)?.DefaultChoiceIndex ?? 0);

    /// <summary>How long a puff lives.</summary>
    public static float SmokeSeconds(BoosterLook look) => look == BoosterLook.Blaze ? 1.5f : 0.9f;

    /// <summary>Length of the smoke behind the ship, in flame lengths.</summary>
    public static float SmokeLengths(BoosterLook look) => look == BoosterLook.Blaze ? 6f : 4.5f;

    /// <summary>The flame's width: the measured nozzle, but not so thin or thick that it stops fitting the hull.</summary>
    public static float FlameRadius(float nozzle, float shipRadius)
        => Math.Clamp(nozzle * 1.25f, MathF.Min(0.060f * shipRadius, nozzle * 2.2f), 0.13f * shipRadius);

    /// <summary>The flame's length at full power. Larger ships get a longer flame, but not in proportion.</summary>
    public static float FlameLength(BoosterLook look, float flameRadius, float shipRadius)
        => (8f * flameRadius + 0.95f * shipRadius * MathF.Pow(10f / MathF.Max(shipRadius, 2f), 0.25f)) * (look == BoosterLook.Blaze ? 1.1f : 1f);

    /// <summary>What the thrust power leaves of the length: a dying flame gets shorter as well as dimmer.</summary>
    public static float Reach(float power) => 0.30f + 0.70f * Math.Clamp(power, 0f, 1f);

    /// <summary>What the thrust power leaves of the light.</summary>
    public static float Light(float power) => EffectLooks.Smooth(0f, 0.75f, power);

    /// <summary>The kick when a booster lights: 1 at once, a tenth after 0.35 s, nothing after 0.6 s.</summary>
    public static float Kick(float secondsLit) => secondsLit >= 0.6f ? 0f : MathF.Exp(-secondsLit / 0.15f) * (1f - secondsLit / 0.6f);

    /// <summary>How much longer the kick makes the flame.</summary>
    public const float KickLength = 0.45f;

    public static float PuffRadius(BoosterLook look, float age, float port, float shipRadius)
    {
        float wide = shipRadius * MathF.Pow(10f / MathF.Max(shipRadius, 2f), 0.25f);
        var (from, to) = look == BoosterLook.Blaze ? (1.5f * port, 0.50f * wide) : (1.15f * port, 0.27f * wide);
        return from + (MathF.Max(to, from * 1.3f) - from) * MathF.Pow(age, 0.7f);
    }

    /// <summary>How dense a puff is over its life (0 to 1): nothing where the flame starts and nothing at its end, so that no
    /// puff comes or goes with a step.</summary>
    /// <param name="flames">How far behind the nozzle it is, in flame lengths.</param>
    public static float PuffDensity(BoosterLook look, float age, float flames)
        => (look == BoosterLook.Blaze ? 0.34f : 0.13f) * EffectLooks.Smooth(0.15f, 0.85f, flames) * MathF.Pow(MathF.Max(1f - age, 0f), 1.4f);

    /// <summary>What is left of the fire in the smoke.</summary>
    public static float PuffHeat(BoosterLook look, float flames)
        => MathF.Exp(-MathF.Max(flames - 0.35f, 0f) * (look == BoosterLook.Blaze ? 1.7f : 2.4f));
}
