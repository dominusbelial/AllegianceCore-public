using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AS2 — which mesh a rock is drawn with.</summary>
public enum RockDetail : byte
{
    /// <summary>The native mesh and texture.</summary>
    Classic,
    /// <summary>The remodel's light mesh.</summary>
    Distance,
    /// <summary>The remodel's full mesh.</summary>
    Close,
}

/// <summary>AS2 — picks a rock's mesh from its size on the screen. Every limit is a pair: a rock must grow past
/// the higher one to gain detail and shrink below the lower one to lose it, so it cannot flicker between two.</summary>
public static class RockDetailRule
{
    /// <summary>Diameters on the screen, in pixels.</summary>
    public const float CloseFrom = 320f, CloseUntil = 256f, DistanceFrom = 32f, DistanceUntil = 24f;

    public static RockDetail Next(RockDetail current, float pixels)
    {
        if (pixels >= (current == RockDetail.Close ? CloseUntil : CloseFrom)) return RockDetail.Close;
        return pixels >= (current == RockDetail.Classic ? DistanceFrom : DistanceUntil) ? RockDetail.Distance : RockDetail.Classic;
    }

    /// <summary>The diameter of a sphere on the screen. It uses the true distance, so turning the view does not
    /// change it.</summary>
    /// <param name="projectionScale">The projection's M22.</param>
    public static float Pixels(float radius, float distance, float projectionScale, int viewportHeight)
        => distance <= radius ? float.MaxValue : radius * Math.Abs(projectionScale) * viewportHeight / distance;

    /// <summary>Whether any of a sphere can be on the screen, for a symmetric perspective view. A rock that is not
    /// gets the native mesh: the scene does not cull rocks, and the remodel would cost its triangles there too.</summary>
    /// <param name="center">Relative to the eye, in view space (ahead is -Z).</param>
    public static bool InView(Vector3 center, float radius, in Matrix projection)
    {
        float ahead = -center.Z, sx = Math.Abs(projection.M11), sy = Math.Abs(projection.M22);
        return ahead > -radius && Math.Abs(center.X) * sx - ahead <= radius * MathF.Sqrt(1 + sx * sx)
            && Math.Abs(center.Y) * sy - ahead <= radius * MathF.Sqrt(1 + sy * sy);
    }
}
