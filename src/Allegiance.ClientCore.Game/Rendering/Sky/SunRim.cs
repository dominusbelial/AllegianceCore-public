using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SU1 — the bright edge on a hull that stands against the sun, for the HD lighting (PBR) path. The shader
/// (<c>Shaders/NativePbrSun.fx</c>) needs only directions, so the same angle gives the same edge at every distance and on every
/// level of detail.
/// </summary>
/// <param name="Toward">Unit vector toward the sun.</param>
/// <param name="Colour">Displayed colour of the edge where it is strongest.</param>
public readonly record struct SunRim(Vector3 Toward, Vector3 Colour)
{
    /// <summary>Cosines between which the edge fades: gone 45 degrees from the sun, full within 15.</summary>
    public const float GoneCosine = 0.707f, FullCosine = 0.966f;

    public static SunRim For(SectorLook look, float share)
    {
        var glow = SunProfile.CoreColour(look.Sun.Glow) * (SunLimits.MaxRim * share);
        return new(new(look.SunDirection.X, look.SunDirection.Y, look.SunDirection.Z), new(glow.X, glow.Y, glow.Z));
    }

    /// <summary>Does any part of a ball at <paramref name="at"/> (from the viewer) get an edge? A see-through hull never does: it is
    /// cloaked or fading, and an edge would draw its outline.</summary>
    public bool Touches(Vector3 at, float radius, float opacity)
    {
        if (opacity < 1f) return false;
        float distance = at.Length();
        if (distance <= radius) return true;
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(at, Toward) / distance, -1f, 1f)) - MathF.Asin(radius / distance);
        return angle < MathF.Acos(GoneCosine);
    }

    /// <summary>The shader's formula, for tests: <paramref name="normal"/> and <paramref name="view"/> (toward the viewer) are unit vectors.</summary>
    public Vector3 At(Vector3 normal, Vector3 view)
    {
        float edge = 1f - Math.Clamp(Vector3.Dot(normal, view), 0f, 1f);
        float lit = Math.Clamp(1f + 2f * Vector3.Dot(normal, Toward), 0f, 1f);
        float near = Math.Clamp((-Vector3.Dot(view, Toward) - GoneCosine) / (FullCosine - GoneCosine), 0f, 1f);
        return Colour * (edge * edge * lit * near * near * (3f - 2f * near));
    }
}
