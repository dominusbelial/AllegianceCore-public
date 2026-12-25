using System;
using Allegiance.Core.Visual;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// CS1 — how large native draws a thing whose picture is a decal (a shot, a chaff, a flag) from the radius of the thing.
/// <c>ThingSite::SetRadius</c> (<c>WinTrek/trekigc.cpp:1707-1716</c>) gives a round decal the scale <c>radius / sqrt2</c>, and a
/// directional one a forward vector <c>radius</c> long. The decal's corners then lie at ± scale
/// (<c>engine/context.cpp:211-224</c>), so the whole picture fits in a circle of the thing's radius, however it spins.
/// Mines and ejected effects do not come this way: they call <c>DrawDecal</c> with a scale of their own.
/// </summary>
public static class NativeDecalSize
{
    /// <summary>Half the side of a round decal, for each unit of the thing's radius: 1 / sqrt2.</summary>
    public const float RoundHalfPerRadius = 0.70710678f;

    /// <summary>Half the side of a round decal, in world units.</summary>
    public static float RoundHalf(float radius) => radius * RoundHalfPerRadius;

    /// <summary>Half the width of a beam: the type's width is a share of the length of its forward vector, which is the radius
    /// (<c>engine/context.cpp:2322-2336</c>, <c>lengthRight = m_scale * lengthForward</c>; the scale is the width given to
    /// <c>LoadDecal</c>, <c>Igc/projectileIGC.cpp:55-69</c>). Half the length is the radius itself.</summary>
    /// <remarks>Native draws a beam of width 0 as nothing. The port keeps its thin line for one, so that no shot is invisible.</remarks>
    public static float BeamHalfWidth(in ProjectileVisual visual)
        => visual.Width > 0f && visual.Radius > 0f ? visual.Width * visual.Radius : visual.EffectiveWidth * 0.5f;
}
