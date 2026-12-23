using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>NG4 — the side-coloured engine glow (<c>visuals.engine.factionTint</c>, default on since 2026-12-22;
/// native's ramp is the same for every side, <c>effect/thinggeo.cpp:440-460</c>). It replaces one parity
/// glow with two layers at the same nozzle: a wide halo in the ship's side colour, and a smaller core
/// that keeps the native thrust ramp and heats towards white at full burn. Both follow the native size
/// and brightness curves, so the throttle still reads.</summary>
public static class EngineFactionGlow
{
    /// <summary>Halo and core half-extents, relative to the parity glow they replace.</summary>
    public const float HaloSize = 1.35f, CoreSize = 0.62f;

    /// <summary>How opaque the halo's centre is at full brightness. The halo is alpha-blended, not
    /// added: an added colour washes out to white in front of a bright nebula.</summary>
    public const float HaloOpacity = 0.8f;

    /// <summary>How far the core moves from native's yellow-white to pure white at full burn.</summary>
    public const float CoreWhite = 0.7f;

    private const float MinLuminance = 0.35f;

    /// <summary>The side colour made bright enough to glow: scaled until its strongest channel is 1, then
    /// lifted towards white if it is still dark (pure blue, the native purple). The hue is kept.</summary>
    public static Vector3 HaloTint(Vector3 side)
    {
        float peak = MathF.Max(side.X, MathF.Max(side.Y, side.Z));
        if (!(peak > 0.02f)) return new Vector3(0.6f);      // black or missing: neutral
        var tint = Vector3.Clamp(side / peak, Vector3.Zero, Vector3.One);
        float luminance = 0.2126f * tint.X + 0.7152f * tint.Y + 0.0722f * tint.Z;
        return luminance >= MinLuminance ? tint
            : Vector3.Lerp(tint, Vector3.One, (MinLuminance - luminance) / (1f - luminance));
    }

    /// <summary>The halo layer for a parity glow at thrust <paramref name="value"/>.</summary>
    public static EngineHaloView Halo(in EngineGlowView glow, float value, Vector3 side)
    {
        float dim = 1f - Math.Clamp(value, 0f, 1f);
        float brightness = 1f - dim * dim * dim;            // native's brightness curve, thinggeo.cpp:453-457
        return new EngineHaloView(glow.Position, glow.HalfExtent * HaloSize, HaloTint(side), HaloOpacity * brightness);
    }

    /// <summary>The hot core layer for a parity glow at thrust <paramref name="value"/>.</summary>
    public static EngineGlowView Core(in EngineGlowView glow, float value)
        => glow with
        {
            HalfExtent = glow.HalfExtent * CoreSize,
            Rgb = Vector3.Lerp(glow.Rgb, Vector3.One, CoreWhite * MathF.Pow(Math.Clamp(value, 0f, 1f), 8f)),
        };
}

/// <summary>One soft halo: world position, half-extent, colour and centre opacity. <paramref name="TowardEye"/>
/// draws it that much nearer the camera on the same line of sight, so the hull around the nozzle does not cut
/// a straight edge through it.</summary>
public readonly record struct EngineHaloView(Allegiance.Core.Collision.Vector3 Position, float HalfExtent, Vector3 Rgb, float Opacity,
    float TowardEye = 0f);
