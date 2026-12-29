using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Allegiance.Core.Sim;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One lit half sphere: the middle of its base, two half-axes of the base, the way from the base to its tip, how far its wall
/// goes on into the engine, and its colours in the middle and towards the edge.</summary>
/// <param name="Core">How much of it is hot: 0 is a small spot that faces the eye, 1 nearly all of it.</param>
/// <param name="Rim">The light it throws on the engine around it.</param>
public readonly record struct EngineBulbView(SimVec Base, SimVec AxisA, SimVec AxisB, SimVec Out, float Skirt, Vector3 Centre, Vector3 Edge, float Opacity,
    float Core = 1f, EngineRimLight Rim = default);

/// <summary>The side's colour on the hull around an opening, on the plane of its rim. It filters what is there: bright paint, which
/// light that is only added would leave white, takes the colour, and dark metal and space stay dark. Strongest up to <see cref="Full"/> times the half-axes and gone at <see cref="Reach"/> times.</summary>
public readonly record struct EngineRimLight(SimVec Middle, SimVec AxisA, SimVec AxisB, Vector3 Rgb, float Opacity)
{
    public const float Full = 1.45f, Reach = 2.1f;
}

/// <summary>EG1 — a lit half sphere that comes out of every engine (<see cref="EngineSockets"/>), with native's star on it and a halo in
/// the side's colour around it: <c>visuals.engine.halfSphere</c>. A port addition: native draws the star alone
/// (<c>effect/thinggeo.cpp:1419-1443</c>). It takes the glow level that every engine look takes (<see cref="EngineGlowRamp"/>), so it
/// follows native's throttle rule or, with <c>visuals.engine.glowFromThrust</c>, the thrust keys. The owner chose it from three versions
/// on 2026-12-28.</summary>
public static class EngineBulb
{
    /// <summary>The part of the opening that the base fills.</summary>
    public const float Fill = 0.90f;

    /// <summary>The star's strength against the one without a half sphere.</summary>
    public const float StarLight = 0.75f;

    /// <summary>The colour with <c>visuals.engine.factionTint</c> off.</summary>
    public static readonly Vector3 Blue = new(0.30f, 0.55f, 1f);

    /// <summary>How bright the middle of the half sphere is at a level. Never dull, because it is light: less power is a smaller hot
    /// spot in a deeper colour of the side (<see cref="Heat"/>, <see cref="Core"/>). Only the booster gets to the top.</summary>
    public static float Light(float level, bool booster) => booster ? 1f : 0.66f + 0.26f * Math.Clamp(level, 0f, 1f);

    /// <summary>From the side's own colour at low power to nearly white.</summary>
    public static float Heat(float level, bool booster) => booster ? 1f : 0.12f + 0.68f * Math.Clamp(level, 0f, 1f);

    /// <summary>The part of the half sphere that is hot.</summary>
    public static float Core(float level, bool booster) => booster ? 1f : 0.08f + 0.72f * Math.Clamp(level, 0f, 1f);

    /// <summary>The side's colour without what is pale in it, at full strength: how light looks where it is weak. The less power, the
    /// deeper: gold becomes amber.</summary>
    public static Vector3 Deep(Vector3 tint, float level)
    {
        float power = 3.2f - 1.4f * Math.Clamp(level, 0f, 1f);
        return new(MathF.Pow(tint.X, power), MathF.Pow(tint.Y, power), MathF.Pow(tint.Z, power));
    }

    /// <summary>It comes out of a dark engine without a step.</summary>
    public static float Lit(float level) => EffectLooks.Smooth(0f, 0.10f, level);

    /// <summary>The length over the full half sphere's.</summary>
    public static float Length(float level, bool booster) => booster ? 1.12f : 0.62f + 0.38f * Math.Clamp(level, 0f, 1f);

    private static readonly Vector3 Hot = new(1f, 0.97f, 0.90f);

    /// <summary>All engines of one ship. Nothing at level 0.</summary>
    public static void Append(List<EngineBulbView> bulbs, List<EngineGlowView> stars, List<EngineHaloView> halos,
        SimVec position, Orientation orientation, float level, bool booster, IReadOnlyList<EngineSocket> sockets, float scale, Vector3? side)
    {
        if (!(level > 0f)) return;
        level = MathF.Min(level, 1f);
        var tint = side is { } own ? EngineFactionGlow.HaloTint(own) : Blue;
        float light = Light(level, booster), lit = Lit(level), wide = Fill * (0.86f + 0.14f * level);
        var centre = Vector3.Lerp(tint, Hot, Heat(level, booster)) * light;
        var deep = Deep(tint, level);
        var edge = Vector3.Lerp(deep, tint, 0.5f * level) * (booster ? 1f : 0.62f + 0.30f * level);
        var shine = deep * (booster ? 1f : 0.70f + 0.25f * level);
        float hot = Core(level, booster), spill = lit * (booster ? 0.95f : 0.80f + 0.12f * level);
        var glow = NativeScene.GlowView(default, level, scale);
        var core = EngineFactionGlow.Core(glow, booster ? 1f : level * 0.97f);
        // The star keeps a part of native's red to yellow; all of it would paint a blue engine orange.
        var ray = Vector3.Lerp(Vector3.Lerp(tint, Hot, Heat(level, booster)), core.Rgb, 0.25f);
        var aft = orientation.GetBackward();
        for (int i = 0; i < sockets.Count; i++)
        {
            var socket = sockets[i];
            float radius = socket.Radius * scale, half = Fill * socket.Radius * scale;
            var seat = position + NativeFrameAnchors.WorldOffset(socket.Centre, scale, orientation);
            var at = seat;
            // On a slanted rim the half sphere stands half upright, so that it also comes out where the rim is farthest back.
            float slant = MathF.Sqrt(socket.AxisA.Z * socket.AxisA.Z + socket.AxisB.Z * socket.AxisB.Z) * wide * scale;
            at += aft * (0.55f * slant + 0.08f * half);
            SimVec Axis(SimVec axis) => NativeFrameAnchors.WorldOffset(new SimVec(axis.X, axis.Y, 0.5f * axis.Z) * wide, scale, orientation);
            var outwards = aft * (half * Length(level, booster));
            bulbs.Add(new(at, Axis(socket.AxisA), Axis(socket.AxisB), outwards, MathF.Max(socket.Hollow * scale, 0.5f * half) + 1.2f * slant, centre, edge, lit, hot,
                new(seat + aft * (0.08f * radius), NativeFrameAnchors.WorldOffset(socket.AxisA, scale, orientation), NativeFrameAnchors.WorldOffset(socket.AxisB, scale, orientation), shine, spill)));

            var middle = at + outwards * 0.55f;
            // Never so large that the engines of one ship run together.
            float room = socket.Spacing * scale;
            float halo = MathF.Min(MathF.Max(glow.HalfExtent * EngineFactionGlow.HaloSize, 2.4f * radius * (0.6f + 0.4f * level)), 1.1f * room);
            halos.Add(new(at + outwards * 0.2f, halo, tint, lit * (booster ? 0.85f : 0.30f + 0.40f * level), TowardEye: 0.6f * radius));
            float star = MathF.Min(MathF.Max(core.HalfExtent, 2.6f * radius * (0.55f + 0.45f * level)), 1.2f * room) * (booster ? 1.12f : 1f);
            stars.Add(new(middle, star, ray * (StarLight * lit * (booster ? 1f : 0.28f + 0.42f * level)), TowardEye: 1.1f * half));
        }
    }
}
