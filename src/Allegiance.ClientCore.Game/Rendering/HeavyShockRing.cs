using System;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// The thick shock ring of a destroyed base (<c>visuals.stationRing.look</c> = a). It is native's own ring picture, colour and
/// plane. Native's bright rim is the outer tenth of the picture and grows to 1,000 units in one second
/// (<c>WinTrek/trekigc.cpp:145-162</c>); here the rim is stretched over the outer third,
/// with the original's sharp ring on its front and a soft edge outside it, and the whole goes farther and stays longer.
/// </summary>
public static class HeavyShockRing
{
    /// <summary>How long the ring lives, in seconds; native's is 1.</summary>
    public const float Seconds = 1.6f;
    /// <summary>How far it gets, as a multiple of native's radius.</summary>
    public const float Reach = 1.4f;
    /// <summary>Where the rim begins, as a share of the radius: on the screen, and in native's picture.</summary>
    public const float RimAt = 0.66f, PictureRimAt = 0.9f;
    /// <summary>The picture is not read beyond this: its outermost pixels are cut off in steps.</summary>
    public const float PictureEnd = 0.985f;
    /// <summary>Where the soft edge outside the front has faded out.</summary>
    public const float Edge = 1.05f;
    private const float BandBright = 0.72f, FrontWidth = 0.09f;

    private static readonly float[] Radii = [0f, 0.35f, RimAt, 0.74f, 0.80f, 0.86f, 0.91f, 0.95f, 0.98f, 1f, Edge];
    public const int Sectors = 96;
    public static int Quads => (Radii.Length - 1) * Sectors;

    public static bool For(int type) => type is ExplosionType.SmallStation or ExplosionType.LargeStation;

    /// <summary>The wave of <paramref name="preset"/> after <paramref name="elapsed"/> seconds; null once it is over.</summary>
    public static ShockwaveState? At(ExplosionPreset preset, float elapsed)
    {
        float t = Math.Max(0f, elapsed) / Seconds, bright = 1f - t * t;
        if (!preset.HasShockWave || bright <= 0f) return null;
        // As fast as native's at first, then slower: the last part of the way is not lost in the fade.
        return new ShockwaveState(bright, (1f - (1f - t) * (1f - t)) * Reach * preset.RadiusShockWave);
    }

    /// <summary>Which radius of the picture is seen at <paramref name="radius"/>, both 0 to 1.</summary>
    public static float PictureRadius(float radius)
    {
        if (radius <= RimAt) return radius / RimAt * PictureRimAt;
        float s = Math.Min(1f, (radius - RimAt) / (1f - RimAt));
        return PictureRimAt + MathF.Pow(s, 1.7f) * (PictureEnd - PictureRimAt);   // the glow gathers at the front
    }

    /// <summary>How bright the ring's colour is at <paramref name="radius"/>: a broad band, strongest at its front, soft outside.</summary>
    public static float Brightness(float radius) => radius >= 1f ? Math.Clamp((Edge - radius) / (Edge - 1f), 0f, 1f)
        : BandBright + (1f - BandBright) * Math.Clamp((radius - (1f - FrontWidth)) / FrontWidth, 0f, 1f);

    /// <summary>The ring as a disc of <see cref="Quads"/> cells. <paramref name="far"/>: one of the two shares of
    /// <see cref="ShockRingRenderer.Share"/>, or null for the whole ring.</summary>
    public static void Fill(in ParticleBillboardBatcher.AxisQuad ring, float fireball, Vector3 forward, bool? far,
        VertexPositionColorTexture[] verts, short[] indices)
    {
        int v = 0, at = 0;
        for (int band = 0; band + 1 < Radii.Length; band++)
            for (int sector = 0; sector < Sectors; sector++)
            {
                verts[v] = Corner(ring, Radii[band], sector, fireball, forward, far);
                verts[v + 1] = Corner(ring, Radii[band + 1], sector, fireball, forward, far);
                verts[v + 2] = Corner(ring, Radii[band + 1], sector + 1, fireball, forward, far);
                verts[v + 3] = Corner(ring, Radii[band], sector + 1, fireball, forward, far);
                indices[at] = (short)v; indices[at + 1] = (short)(v + 1); indices[at + 2] = (short)(v + 2);
                indices[at + 3] = (short)v; indices[at + 4] = (short)(v + 2); indices[at + 5] = (short)(v + 3);
                v += 4; at += 6;
            }
    }

    private static VertexPositionColorTexture Corner(in ParticleBillboardBatcher.AxisQuad ring, float radius, int sector,
        float fireball, Vector3 forward, bool? far)
    {
        var (sin, cos) = MathF.SinCos(MathHelper.TwoPi * sector / Sectors);
        var offset = ring.AxisA * (cos * radius) + ring.AxisB * (sin * radius);
        float picture = PictureRadius(radius) * 0.5f;
        float bright = Brightness(radius);
        var colour = new Color((byte)(ring.Col.R * bright), (byte)(ring.Col.G * bright), (byte)(ring.Col.B * bright), ring.Col.A);
        if (far is { } share) colour = ShockRingRenderer.Share(colour, Vector3.Dot(offset, forward), fireball, share);
        return new(ring.CentreEye + offset, colour, new Vector2(0.5f + cos * picture, 0.5f + sin * picture));
    }
}
