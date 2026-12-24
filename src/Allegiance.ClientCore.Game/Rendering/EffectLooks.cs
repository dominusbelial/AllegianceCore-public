using System;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX3 — how a shield hit is drawn (<c>visuals.shieldHits.look</c>), in the order of its choices.</summary>
public enum ShieldHitLook
{
    /// <summary>Native's lens on the shield (NG2B, NG2C), unchanged.</summary>
    Classic,
    /// <summary>A — a net of hexagons that a ring of light runs over.</summary>
    Cells,
    /// <summary>B — ripples and threads of energy.</summary>
    Threads,
}

/// <summary>FX3 — how a mining ship's beam is drawn (<c>visuals.miningBeam.look</c>), in the order of its choices.</summary>
public enum MiningBeamLook
{
    /// <summary>Native's bolt (MB1), unchanged.</summary>
    Classic,
    /// <summary>A — a pale blue arc with threads that writhe around it.</summary>
    Arc,
    /// <summary>B — a steady golden beam that two threads wind around.</summary>
    Drill,
}

/// <summary>FX3 — which look is live. Looks only: when, where and how often either effect starts does not read them.</summary>
public static class EffectLooks
{
    public static ShieldHitLook ShieldHits(VisualOptions? options) => (ShieldHitLook)Choice(options, VisualFlags.ShieldHitsLookKey);

    public static MiningBeamLook MiningBeam(VisualOptions? options) => (MiningBeamLook)Choice(options, VisualFlags.MiningBeamLookKey);

    private static int Choice(VisualOptions? options, string key)
        => options?.Choice(key) ?? VisualFlags.Find(key)?.DefaultChoiceIndex ?? 0;

    internal static float Smooth(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
