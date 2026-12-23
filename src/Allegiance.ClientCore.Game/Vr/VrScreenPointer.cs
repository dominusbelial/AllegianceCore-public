using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>
/// P1115 — how the aim pose's ray hits the screen the game is showing, for the
/// menu pointer. The screen is a quad in seat space (the presenter's recentred
/// local space), given by its four corners in the order
/// <see cref="VrHudGeometry.PanelCorners"/> and
/// <c>Allegiance.ClientCore.Vr.VirtualScreen.Corners</c> use: top-left,
/// top-right, bottom-left, bottom-right.
///
/// <para>The ray starts at the aim pose's position and runs along its −Z (an
/// OpenXR pose looks down −Z). It hits the quad where the ray crosses the quad's
/// plane, and only counts when that crossing lies inside the quad: the hit is
/// expressed in the quad's own frame (u across from the left edge, v down from
/// the top edge, both 0..1), which maps straight onto the image the quad shows.
/// A ray that starts behind the plane, runs parallel to it, or crosses the plane
/// outside the quad misses; the pointer is then off-screen and no click is
/// delivered, so a controller pointed away never presses a menu by accident.</para>
/// </summary>
public static class VrScreenPointer
{
    /// <summary>The ray's hit on the quad, as texture-style coordinates: u from
    /// the left edge to the right, v from the top edge down (0..1).</summary>
    public static bool TryHit(Vector3 origin, Vector3 direction, Vector3 topLeft, Vector3 topRight,
        Vector3 bottomLeft, Vector3 bottomRight, out Vector2 uv)
    {
        uv = default;
        var across = topRight - topLeft;
        var down = bottomLeft - topLeft;
        var normal = Vector3.Cross(across, down);
        float area = normal.LengthSquared();
        if (!(area > 1e-12f)) return false; // a degenerate quad has no pixels
        float facing = Vector3.Dot(direction, normal);
        if (MathF.Abs(facing) < 1e-9f) return false; // parallel: never crosses
        float t = Vector3.Dot(topLeft - origin, normal) / facing;
        if (!(t > 0f)) return false; // the quad is behind the ray
        var hit = origin + direction * t;
        var offset = hit - topLeft;
        float u = Vector3.Dot(offset, across) / across.LengthSquared();
        float v = Vector3.Dot(offset, down) / down.LengthSquared();
        if (u < 0f || u > 1f || v < 0f || v > 1f) return false;
        uv = new Vector2(u, v);
        return true;
    }

    /// <summary>The pixel of the screen's image the hit lands on (clamped to the image, so
    /// an exact edge never indexes past it).</summary>
    public static (int X, int Y) Pixel(Vector2 uv, int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "The screen has no area.");
        int x = (int)MathF.Floor(uv.X * width);
        int y = (int)MathF.Floor(uv.Y * height);
        return (Math.Clamp(x, 0, width - 1), Math.Clamp(y, 0, height - 1));
    }

    /// <summary>A point of a window this size on a stereo frame's HUD image
    /// (<see cref="VrHudZones.ImageWidth"/> by <see cref="VrHudZones.ImageHeight"/>),
    /// the window stretched over the whole image. A window of the image's own size
    /// maps every point to itself; a point outside the window stays outside.</summary>
    public static Vector2 OnHudImage(Vector2 at, int windowWidth, int windowHeight)
    {
        if (windowWidth <= 0 || windowHeight <= 0) return at;   // a minimised window has no pixels to map
        return new Vector2(at.X * VrHudZones.ImageWidth / windowWidth, at.Y * VrHudZones.ImageHeight / windowHeight);
    }

    /// <summary>The corners of the quad a whole screen is shown on in a stereo
    /// frame: the modal panel <see cref="VrHudZones.ModalPanel"/> (2 m ahead,
    /// 2.2 m wide, facing the head), which is where docked screens and menus are
    /// drawn while the HUD is zoned.</summary>
    public static (Vector3 TopLeft, Vector3 TopRight, Vector3 BottomLeft, Vector3 BottomRight) ModalCorners(
        int pixelWidth, int pixelHeight) =>
        VrHudGeometry.PanelCorners(VrHudZones.ModalPanel, pixelWidth, pixelHeight);

    /// <summary>The corners of the flat virtual screen quad the presenter shows a
    /// flat frame on: 2 m ahead, 2.4 m wide (<c>VirtualScreen</c>), centred on the
    /// seat's forward axis, facing the head.</summary>
    public static (Vector3 TopLeft, Vector3 TopRight, Vector3 BottomLeft, Vector3 BottomRight) FlatCorners(
        int pixelWidth, int pixelHeight)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0) throw new ArgumentOutOfRangeException(nameof(pixelWidth), "The screen has no area.");
        float halfWidth = FlatWidthMetres / 2f;
        float halfHeight = halfWidth * pixelHeight / pixelWidth;
        var centre = new Vector3(0f, 0f, -FlatDistanceMetres);
        return (centre + new Vector3(-halfWidth, halfHeight, 0f), centre + new Vector3(halfWidth, halfHeight, 0f),
            centre + new Vector3(-halfWidth, -halfHeight, 0f), centre + new Vector3(halfWidth, -halfHeight, 0f));
    }

    /// <summary>The flat quad's geometry, mirroring
    /// <c>Allegiance.ClientCore.Vr.VirtualScreen</c> (which the presenter builds
    /// the quad with); a test pins the two together.</summary>
    public const float FlatDistanceMetres = 2.0f;
    public const float FlatWidthMetres = 2.4f;
}
