using System.Numerics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// The readability budget of everything behind the hulls (shared rule 5). SU1 and SK2 must meet these with every
/// switch on. <c>tools/sk1-sky-proof measure</c> checks them for every sector of every map.
/// </summary>
public static class SkyLimits
{
    /// <summary>Luminance of the sunlit part of a hull under a white sun, measured in the client
    /// (<c>sk1-sky-proof hulls</c>): the brightest quarter of a fighter, scout, bomber or miner starts at 0.13 to 0.28.</summary>
    public const float LitHull = 0.13f;

    /// <summary>Where the shoulder of this sector's clouds ends, in linear luminance. It follows from <see cref="MinHullContrast"/>: a dim or
    /// coloured sun leaves the hulls darker, so the clouds behind them must be darker too. Native ambient is 0.25
    /// (Igc/clusterIGC.h:331-334).</summary>
    internal static float ShoulderFor(SectorLook look)
        // The square law reads dark values about a quarter brighter than the screen shows them, and even a dense cloud only gets
        // two thirds of the way up the shoulder.
        => Math.Max(MostBehind(look), 0.012f) * 1.25f * 1.17f;

    /// <summary>The brightest luminance behind a sunlit hull of this sector that still leaves <see cref="MinHullContrast"/>.</summary>
    internal static float MostBehind(SectorLook look)
    {
        var sun = new Vector3(MathF.Sqrt(look.SunColour.X), MathF.Sqrt(look.SunColour.Y), MathF.Sqrt(look.SunColour.Z));
        var lit = Vector3.Min(sun * 0.75f + new Vector3(0.25f), Vector3.One);
        return (LitHull * SkyMath.Luminance(lit * lit) + 0.05f) / MinHullContrast - 0.05f;
    }

    /// <summary>Display value no colour channel of a cloud can pass.</summary>
    internal const float ChannelPeak = 0.6f;

    // What a finished sky has to meet, stars and sun left out. Luminance is relative (sRGB decoded, white = 1).
    /// <summary>The brightest ten-thousandth of the sky.</summary>
    public const float MaxLuminance = 0.13f;
    /// <summary>From here on a sky counts as bright, and only this share of it may be.</summary>
    public const float BrightLuminance = 0.06f;
    public const float MaxBrightPercent = 3f;
    /// <summary>How far red may lead the next channel, as displayed (0..1). Red markers and explosions lead by more than twice that.</summary>
    public const float MaxRedLead = 0.30f;
    /// <summary>Contrast between the sunlit part of a hull and the brightest ten-degree patch of cloud. The
    /// few degrees around a star inside a cloud are left out: they have <see cref="MaxLuminance"/>, and a hull in front of one shows as
    /// a dark shape with a bright edge.</summary>
    public const float MinHullContrast = 1.35f;
    /// <summary>Distance in OKLab between any HUD marker or text colour and any colour of the sky.</summary>
    public const float MinMarkerDistance = 0.15f;
    /// <summary>Mean colour difference of two linked sectors, as a share of their light, over the whole sky. It was 0.30 until SK4: the
    /// even veil lights the parts that were black in both. The clouds alone differ as much as before.</summary>
    public const float MinNeighbourDifference = 0.10f;
}
