using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// BB2 — the shock ring's quad, one rule for every effects tier (BB3 added the Volumetric one). It lies in the exploding
/// object's plane: native spans it with the object's forward and right (<c>effect/explosion.cpp:160-169</c>), with the
/// texture's top edge towards forward (<c>engine/context.cpp:219-234</c>). Seen edge-on it is a line, as in native.
/// </summary>
public static class ShockRing
{
    /// <summary>The ring at half size <paramref name="scale"/>, or null when its middle is not in front of the eye:
    /// native then drops the whole decal (<c>engine/context.cpp:2299-2301</c>).</summary>
    public static ParticleBillboardBatcher.AxisQuad? Quad(ExplosionEntity blast, in Vector3 centreEye, float scale,
        Color colour, in Matrix view)
    {
        if (Vector3.Dot(centreEye, CameraAxes.From(view).Forward) <= 0f) return null;
        return new(centreEye, PoseConverter.ToXna(blast.RingAxes.Right) * scale,
            PoseConverter.ToXna(blast.RingAxes.Forward) * -scale, colour);
    }

    /// <summary>The ring <paramref name="blast"/> shows at this moment of its wave, in its own colour.</summary>
    public static ParticleBillboardBatcher.AxisQuad? At(ExplosionEntity blast, ExplosionPreset preset, ShockwaveState wave,
        in Vector3 centreEye, in Matrix view) => Quad(blast, centreEye, wave.Scale, Tint(preset, wave.Bright), view);

    /// <summary>The category's colour, faded: native's <c>bright * m_color</c> (<c>effect/explosion.cpp:163</c>).</summary>
    public static Color Tint(ExplosionPreset preset, float bright) => new((int)(preset.ShockR * bright * 255f),
        (int)(preset.ShockG * bright * 255f), (int)(preset.ShockB * bright * 255f), 255);
}
