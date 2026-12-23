using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA028 — where the cockpit display stands and when it can be read. It stands on the console to the right of the target
/// pane's place and left of the minimap: at 1920x1080 that is the one part of the view ahead, near the console, that no
/// HUD element, no permanent hole and no mark on the lower edge of the view uses.
/// <para>Metres in the cabin of <see cref="CockpitInteriorMesh"/>. The face is upright and square to the ship's nose, so
/// looking ahead it is an exact rectangle on the screen.</para>
/// </summary>
public static class CockpitDisplayPanel
{
    /// <summary>The one image, in texels.</summary>
    public const int TargetWidth = 512, TargetHeight = 256;
    /// <summary>The part of the image that has the text. The place is nearly square, the image is not: text drawn over
    /// all of it would be squeezed to a third of its width.</summary>
    public const int UsedWidth = 216;
    /// <summary>Height of a digit or capital in the image.</summary>
    public const float GlyphTexels = 19f;
    /// <summary>Below this many pixels on the screen there is no text, only a plain panel.</summary>
    public const float SmallestGlyphPixels = 11f;

    private const float Left = 0.3301f, Right = 0.4491f, Top = -0.2312f, Bottom = -0.3726f, Face = -0.930f;
    private const float Rim = 0.0040f, Depth = 0.016f;

    public static Vector3 TopLeft => new(Left, Top, Face);
    public static Vector3 TopRight => new(Right, Top, Face);
    public static Vector3 BottomRight => new(Right, Bottom, Face);
    public static Vector3 BottomLeft => new(Left, Bottom, Face);

    /// <summary>The frame round the face, its dark back plate, and the foot on the console.</summary>
    internal static CockpitVertex[] BuildHousing()
    {
        var mesh = new List<CockpitVertex>();
        CockpitInteriorMesh.AddDisplayHousing(mesh, new(Left, Bottom, Face), new(Right, Top, Face), Rim, Depth);
        return mesh.ToArray();
    }

    /// <summary>The face's corners on the screen, in pixels: top left, top right, bottom right, bottom left. False when
    /// a corner is behind the eye or outside the view.</summary>
    public static bool TryProject(in Matrix ship, in Matrix view, in Matrix projection, int width, int height, Span<Vector2> corners)
    {
        var all = ship * view * projection;
        ReadOnlySpan<Vector3> face = [TopLeft, TopRight, BottomRight, BottomLeft];
        for (int i = 0; i < 4; i++)
        {
            var clip = Vector4.Transform(new Vector4(face[i], 1f), all);
            if (!(clip.W > 0.01f)) return false;
            corners[i] = new Vector2((clip.X / clip.W + 1f) * 0.5f * width, (1f - clip.Y / clip.W) * 0.5f * height);
            if (!(corners[i].X >= 0f && corners[i].Y >= 0f && corners[i].X <= width && corners[i].Y <= height)) return false;
        }
        return true;
    }

    /// <summary>Height of a digit on the screen, in pixels, at the shorter side of the face.</summary>
    public static float GlyphPixels(ReadOnlySpan<Vector2> corners) =>
        MathF.Min(Vector2.Distance(corners[0], corners[3]), Vector2.Distance(corners[1], corners[2])) * GlyphTexels / TargetHeight;

    /// <summary>Text can be read here: it is large enough, and none of the footprints from <paramref name="from"/> up
    /// to <paramref name="to"/> (the HUD's permanent places) cuts into it.</summary>
    public static bool Readable(ReadOnlySpan<Vector2> corners, CockpitFootprints footprints, int from, int to)
    {
        if (GlyphPixels(corners) < SmallestGlyphPixels) return false;
        for (int row = 0; row <= 4; row++)
            for (int column = 0; column <= 4; column++)
            {
                var at = Vector2.Lerp(Vector2.Lerp(corners[0], corners[1], column / 4f),
                    Vector2.Lerp(corners[3], corners[2], column / 4f), row / 4f);
                if (footprints.CoverageAt(at.X, at.Y, from, to) > 0.05f) return false;
            }
        return true;
    }
}
