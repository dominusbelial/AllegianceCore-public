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

    // The browser's existing radar roster contains ships. Supply the selected
    // static contact from the shared target/world values so Classic can use its
    // native targetedbmp marker even when the optional port box is disabled.
    private HudContact? ComputeSelectedNonShipContact(Matrix view, Matrix projection, Vector3 eye)
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            if (_autoTarget is not { } target || target.Kind == TargetKind.Ship || ObjectTypeFor(target.Kind) is not { } type
                || world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.Latest is not { } up
                || !ResolveTargetPosition(target, out var position)) return null;
            short sector = -1; short? side = null;
            HudContactKind? kind = target.Kind switch
            {
                TargetKind.Station => HudContactKind.Station, TargetKind.Asteroid => HudContactKind.Asteroid,
                TargetKind.Warp => HudContactKind.Warp, TargetKind.Probe => HudContactKind.Probe,
                TargetKind.Treasure => HudContactKind.Treasure, _ => null
            };
            if (kind is null) return null;
            switch (target.Kind)
            {
                case TargetKind.Station when world.Stations.TryGetValue(target.Id, out var station): sector = station.ClusterId; side = station.SideId; break;
                case TargetKind.Asteroid when world.Asteroids.TryGetValue(target.Id, out var rock): sector = rock.ClusterId; break;
                case TargetKind.Warp when world.Warps.TryGetValue(target.Id, out var warp): sector = warp.ClusterId; break;
                case TargetKind.Probe when world.Probes.TryGetValue(target.Id, out var probe): sector = probe.ClusterId; side = probe.SideId; break;
                case TargetKind.Treasure when world.Treasures.TryGetValue(target.Id, out var treasure): sector = treasure.ClusterId; break;
            }
            if (sector < 0 || sector != own.SectorId) return null;
            var point = PoseConverter.ToXna(position);
            var site = RadarProjection.Project(point, eye, view, projection, _targetHudViewport.Width, _targetHudViewport.Height,
                RadarBracketLayout.NativeBorderSide, _hudSettings.RoundRadar);
            float radius = TargetRadius(type, target.Id);
            var bracket = TargetContactGeometry(site, radius, point, eye, _targetHudViewport, projection);
            var ownPosition = _poses.TryGetValue(me, out var pose) ? pose.Position : up.Position;
            float range = (position - ownPosition).Length();
            var pane = ComputeTargetPane();
            HudColor? color = side is { } sideId && world.TryGetSideColor(sideId, out float r, out float g, out float b) ? new(r,g,b) : null;
            bool sameSide = side == own.SideId, allied = side is { } s && world.AreAllied(own.SideId, s);
            return new(kind.Value, new(site.Point.X, site.Point.Y), site.Placement == RadarBracketLayout.RadarPlacement.OnScreen,
                RadarBracketLayout.NativeContactOpacity, color, true, false, Name: pane?.Name ?? target.Name,
                Range: (int)(range + .5f), Hull: pane?.HullFraction, Shield: pane?.ShieldFraction,
                IsSameSide: sameSide, IsAllied: allied, IsEnemy: side is not null && !sameSide && !allied,
                ScreenRadius: bracket.ScreenRadius, DistanceToEdge: bracket.DistanceToEdge,
                ClipSeparation: TargetContactSurfaceSeparation(range, HullLength(own.HullId) * .5f, radius),
                CameraDistance: (point - eye).Length());
        }
    }

    private readonly List<HudContact> _selectedTargetContacts = new(1);
    private void DrawSelectedTargetRadar(RadarBracketRenderer renderer, HudModel model, Viewport viewport)
    {
        if (!model.FlightVisible) return;
        _selectedTargetContacts.Clear();
        for (int i = 0; i < model.Context.Contacts.Count; i++)
            if (model.Context.Contacts[i].Selected) _selectedTargetContacts.Add(model.Context.Contacts[i]);
        renderer.Draw(_selectedTargetContacts, viewport, model.Context.RadarPulse, false);
    }

    private string? _targetNoMatchTextNoun, _targetNoMatchText;
    private readonly List<ShipSideTagRenderer.ShipTag> _colourBlindShipTags = new();
    private void CollectShipSideTag(RadarBracketLayout.RadarSite site, Color? sideColor)
    {
        if (site.Placement == RadarBracketLayout.RadarPlacement.OnScreen && sideColor is { } color)
            _drawShipTags.Add(new(new(site.Point.X, site.Point.Y), color));
    }
    private void DrawHudShipTags(HudModel model, bool modern)
    {
        if (!model.FlightVisible || model.Context.Contacts.Count == 0) return;
        if (modern && _hudSettings.ColorBlindSafe)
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
