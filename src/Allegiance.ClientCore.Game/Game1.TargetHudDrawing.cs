using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    // Native radarimage.cpp:307-319,626-636: selected-contact geometry uses
    // the rendered camera and surface separation, just like the desktop radar.
    private static RadarScreenRadius.ContactBracket TargetContactGeometry(RadarBracketLayout.RadarSite site,
        float radius, Vector3 position, Vector3 eye, Viewport viewport, Matrix projection)
        => RadarScreenRadius.ForContact(site.Placement == RadarBracketLayout.RadarPlacement.OnScreen,
            radius, (position - eye).Length(), viewport.Width, viewport.Height, projection.M22, site.Point.X, site.Point.Y);
    private static float TargetContactSurfaceSeparation(float distance, float ownRadius, float radius)
        => MathF.Max(0f, distance - ownRadius - radius);

    private string? _targetNoMatchTextNoun, _targetNoMatchText;
    private readonly List<ShipSideTagRenderer.ShipTag> _colourBlindShipTags = new();
    private void CollectShipSideTag(RadarBracketLayout.RadarSite site, Color? sideColor, float fade)
    {
        if (site.Placement == RadarBracketLayout.RadarPlacement.OnScreen && sideColor is { } color)
            _drawShipTags.Add(new(new(site.Point.X, site.Point.Y), color, fade));
    }
    private void DrawHudShipTags(HudModel model, bool modern)
    {
        if (!model.FlightVisible || model.Context.Contacts.Count == 0) return;
        // MA012 — BOTH skins honour the colour-blind-safe flag: the side-tag
        // chevrons map through the same HudPalette safe palette Modern always
        // used (the `modern` gate kept Classic on native side colours).
        if (_hudSettings.ColorBlindSafe)
        {
            _colourBlindShipTags.Clear();
            foreach (var tag in _drawShipTags) _colourBlindShipTags.Add(tag with { Colour = HudPalette.Side(tag.Colour) });
            _shipTagRenderer.Draw(_colourBlindShipTags);
        }
        else _shipTagRenderer.Draw(_drawShipTags);
    }
    /// <summary>
    /// P436 — the on-screen counterpart to P415's console-only "no &lt;noun&gt; in
    /// sector" line: when a U/Z filtered-target key finds no matching candidate
    /// in the sector, show a brief centred HUD line (existing HUD-small font,
    /// fading out over the final moments of the display window) so the pilot
    /// SEES the failed lookup while flying instead of only reading it in the
    /// console. Matches the port's existing HUD-text convention — a short
    /// <c>SpriteBatch.DrawString</c> line in <c>_hudSmall</c>; deliberately no
    /// new toast/notification system.
    /// </summary>
    private void DrawTargetNoMatchFeedback()
    {
        if (_targetNoMatchNoun is not { } noun || TargetFeedbackSuppressed) return;
        double remaining = _targetNoMatchUntil - _nowSeconds;
        if (remaining <= 0d)
        {
            _targetNoMatchNoun = null;
            return;
        }
        if (_targetNoMatchTextNoun != noun)
        {
            _targetNoMatchTextNoun = noun;
            _targetNoMatchText = $"NO {noun.ToUpperInvariant()} IN SECTOR";
        }
        string text = _targetNoMatchText!;
        var vp = GraphicsDevice.Viewport;
        var sz = _hudSmall.MeasureString(text);
        var pos = new Vector2((vp.Width - sz.X) / 2f, vp.Height * 0.40f);
        // Fade out over the final 0.6 s of the display window (the line stays
        // fully visible for the bulk of it, then dissolves rather than popping).
        float fade = (float)Math.Clamp(remaining / 0.6, 0.0, 1.0);
        var colour = new Color(1f, 1f, 1f) * fade;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            DrawTargetFeedbackText(text, pos, colour);
        }
        finally
        {
            _spriteBatch.End();
        }
    }
}
