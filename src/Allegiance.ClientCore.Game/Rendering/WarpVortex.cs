using System;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// Native aleph star scale and bomb countdown (effect/alephgeo.cpp:157-186).
/// Native transits do not animate the star; the port optionally reuses this
/// curve for ship transits under visuals.aleph.transitSwell (P1123).
/// </summary>
public static class WarpVortex
{
    /// <summary>First star decal's rotation rate in rad/s (alephgeo.cpp:197:
    /// <c>0.25f * m_time</c>).</summary>
    public const float StarRateA = 0.25f;

    /// <summary>Second star decal's rotation rate in rad/s, counter-rotating
    /// (alephgeo.cpp:207: <c>-0.375f * m_time</c>).</summary>
    public const float StarRateB = -0.375f;

    /// <summary>The base star size as a FRACTION of the funnel's unit rim
    /// radius (alephgeo.cpp:160, <c>fScale = 0.1f</c> — "the size of the star
    /// on the aleph by default").</summary>
    public const float StarBaseScaleFraction = 0.1f;

    /// <summary>Post-explosion decay window (alephgeo.cpp:162,
    /// <c>fPostExplosionDuration = 0.25f</c>).</summary>
    public const float PostExplosionDuration = 0.25f;

    /// <summary>Number of resonant pulses during the swell (alephgeo.cpp:176,
    /// <c>fNumPulses = 8.0f</c>).</summary>
    public const float SwellPulses = 8f;

    /// <summary>Peak swell multiple over the base star (alephgeo.cpp:166,
    /// <c>fMaxSwellSize = 6.0f − fScale</c>).</summary>
    public const float MaxSwellSize = 6f;

    /// <summary>
    /// Native star-scale curve (alephgeo.cpp:158-188). <paramref name="now"/>
    /// is the current clock; <paramref name="triggerTime"/> the instant the
    /// swell began; <paramref name="explodeDuration"/> how long the
    /// 8-pulse swell phase runs before the 0.25 s decay. Returns the star's
    /// current scale as a fraction of the funnel rim radius (0.1 idle, up to
    /// ~6–10 during the swell), which the renderer multiplies by the aleph's
    /// world rim radius to size the two f02 decals.
    /// </summary>
    public static float StarScale(float now, float triggerTime, float explodeDuration,
        float baseScale = StarBaseScaleFraction)
    {
        return StarScaleCountdown(triggerTime + explodeDuration - now, explodeDuration, baseScale);
    }

    /// <summary>The star at the height of a transit swell, as a share of the rim radius.</summary>
    public const float TransitSwellSize = 0.8f;

    /// <summary>A transit swell never looks larger than this share of the distance to it: about 20 degrees.</summary>
    public const float TransitSwellOfDistance = 0.35f;

    /// <summary>The star while a ship passes (<c>aleph.transitSwell</c>, a port option): the beat of the bomb swell at a small
    /// size. Native swells the star for a bombed aleph only. With that size on every transit, a busy aleph filled the
    /// screen with white again and again. <paramref name="rims"/> is the viewer's distance in rim radii.</summary>
    public static float TransitStarScale(float now, float triggerTime, float duration, float rims)
    {
        // The curve ends at base + 1.8 * (MaxSwellSize - base).
        float share = (StarScale(now, triggerTime, duration) - StarBaseScaleFraction) / (1.8f * (MaxSwellSize - StarBaseScaleFraction));
        float scale = StarBaseScaleFraction + Math.Clamp(share, 0f, 1f) * (TransitSwellSize - StarBaseScaleFraction);
        return MathF.Max(StarBaseScaleFraction, MathF.Min(scale, rims * TransitSwellOfDistance));
    }

    /// <summary>Native pending-bomb countdown and 0.25 s collapse. Duration is
    /// captured at receipt, never recomputed as the remaining time shrinks.
    /// effect/alephgeo.cpp:68-72,157-186; Igc/warpIGC.h:143-161.</summary>
    public static float StarScaleCountdown(double remainingSeconds, double durationSeconds,
        float baseScale = StarBaseScaleFraction)
    {
        float fScale = baseScale;
        float delta = (float)remainingSeconds;                 // how long 'til the swell climax

        if (delta <= -PostExplosionDuration)             // idle: no imminent/just-finished swell
            return fScale;

        float maxSwell = MaxSwellSize - baseScale;
        if (delta >= 0f)
        {
            // Swell pending: progress 0 → 1 across the explode duration.
            float dur = durationSeconds > 0 ? (float)durationSeconds : 1e-3f;
            float progress = 1f - delta / dur;
            float newScale = progress * progress * maxSwell;
            // Native's "resonant pulse": |sin(π·(numPulses+0.5)·progress)|.
            float cosine = MathF.Abs(MathF.Sin(MathF.PI * (SwellPulses + 0.5f) * progress));
            fScale += (newScale * cosine * cosine) + (newScale * 0.8f);
        }
        else
        {
            // Swell just peaked: decay from 1 → 0 over PostExplosionDuration.
            float progress = 1f + delta / PostExplosionDuration;
            fScale += progress * progress * maxSwell;
        }

        return fScale;
    }
}
