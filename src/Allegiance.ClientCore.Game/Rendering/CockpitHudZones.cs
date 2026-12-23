using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA027 — the parts of the view that belong to the HUD in every cockpit frame, whether or not something is
/// drawn there now: a hole that comes and goes with each chat line would be worse than one that stays.
/// Classic and Modern share these places; what a skin adds comes from its text layout.
/// </summary>
public static class CockpitHudZones
{
    public static void Protect(CockpitFootprints into, int width, int height)
    {
        float middle = width / 2f;
        float scale = Math.Clamp(height / 680f, 1.15f, 2.1f);
        // The centre: reticle, gauges, own status, mouse stick, order arrows and close warnings.
        into.AddCircle(new Vector2(middle, height / 2f), MathF.Min(210f * scale, height * 0.46f));
        // Chat with its filter tag and compose box, votes, tips and warnings.
        into.AddBox(new Rectangle(ChatPaneLayout.Left(width) - 8, 0, ChatPaneLayout.Width + 16, 156));
        // The target pane and the notices over it.
        into.AddBox(TargetPaneLayout.ReserveRect(width, height, null), 12f);
        // The minimap.
        var (x, y, w, h) = MinimapGeometry.CornerPanel(width, height);
        into.AddBox(new Rectangle((int)x, (int)y, (int)MathF.Ceiling(w), (int)MathF.Ceiling(h)));
        // Current location and turret lines; orders; the camera's name.
        into.AddBox(new Rectangle(width - 200, 24, 200, 60));
        into.AddBox(new Rectangle(0, 24, 200, 50));
        into.AddBox(new Rectangle(0, height - 34, 160, 34));
    }
}
