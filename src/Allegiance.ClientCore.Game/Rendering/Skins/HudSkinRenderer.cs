using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Skins;

/// <summary>Adapter over the unchanged Classic/Modern drawing implementations.
/// Preserves their original pass order, including Classic's external passes.
/// Owns the renderer's private resources, but borrows all Game1 services/art.</summary>
public sealed class HudSkinRenderer : IHudSkinRenderer
{
    private readonly HudRenderer _drawing;
    private readonly ModernHudRenderer? _modern;
    private readonly HudSkinResources _resources;
    private readonly Action<RadarIconTextures?>? _classicRadarIcons;
    private readonly HudSkinInk? _ink;
    private readonly bool _borrowed;
    private bool _disposed;

    public HudSkinRenderer(HudRenderer drawing, HudSkinResources resources,
        Action<RadarIconTextures?>? classicRadarIcons = null)
    {
        _drawing = drawing;
        _modern = drawing as ModernHudRenderer;
        _resources = resources;
        _classicRadarIcons = classicRadarIcons;
    }

    /// <summary>MA-048 — a player's skin: <paramref name="builtIn"/>'s own drawing with other colours. It loads
    /// nothing, and the built-in adapter still owns the renderer they share.</summary>
    public HudSkinRenderer(HudSkinRenderer builtIn, HudSkinInk ink)
        : this(builtIn._drawing, builtIn._resources, builtIn._classicRadarIcons)
    {
        _ink = ink;
        _borrowed = true;
    }

    /// <summary>The built-in renderer that draws: <c>classic</c> or <c>modern</c>, also for a player's skin.</summary>
    public string Id => _modern is null ? HudSkinIds.Classic : HudSkinIds.Modern;
    // Classic has no element instrumentation yet; preserve that distinction.
    public IReadOnlySet<string>? Coverage => _modern?.DrawnElements;

    public void Draw(HudModel model, in HudDrawFrame frame)
    {
        _drawing.SkinInk = _ink;
        if (_modern is null) _resources.Radar(model);
        _resources.ShipTags(model, _modern is not null);
        ApplyTargetPresentation(_drawing, frame.TargetModelPreview, frame.SelectionBracket, frame.ColorBlindSafe);
        _drawing.Draw(model, frame.Viewport);
        if (_modern is null) _resources.PodDeath(model);
    }

    /// <summary>Live target-pane texture, selection-box option and (MA012)
    /// colour-blind-safe flag, shared with browser heads that call the same
    /// drawing implementation directly. The flag defaults to false so callers
    /// that never wire the option keep today's colours.</summary>
    public static void ApplyTargetPresentation(HudRenderer drawing, Texture2D? preview, bool selectionBracket, bool colorBlindSafe = false)
    {
        drawing.TargetModelPreview = preview;
        drawing.SelectionBracket = selectionBracket;
        drawing.ColorBlindSafe = colorBlindSafe;
    }

    public void DrawCommand(HudModel model) => _resources.Command(model, _modern is null);

    public void DrawConsole(HudModel model)
    {
        if (_modern is not null) return; // Modern composes these in its HUD pass.
        _resources.Chat(model);
        _resources.Cargo(model);
        _resources.FlightParts(model);
    }

    public void SetRadarIcons(RadarIconTextures? icons)
    {
        if (_modern is not null) _modern.SetRadarIcons(icons);
        else _classicRadarIcons?.Invoke(icons);
    }

    public Rectangle DrawOverlayText(string text, Vector2 position, Color color)
        => _drawing.DrawOverlayText(text, position, color);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_borrowed) _modern?.Dispose();
    }
}
