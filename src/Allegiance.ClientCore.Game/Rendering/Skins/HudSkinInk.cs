using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering.Skins;

/// <summary>MA-048 — what a player's skin changes in the Classic or Modern renderer: the five colours of its
/// <see cref="HudSkinPalette"/>, parsed once. A built-in skin has none (null), so its colours stay the ones in
/// code. Colours that carry a meaning of their own (sides, gauges, gold, amber, cloak, the damage wash) are not
/// here: a skin cannot change them.</summary>
public sealed class HudSkinInk
{
    private HudSkinInk(HudSkinPalette? palette)
    {
        if (palette is null) return;
        Primary = Parse(palette.Primary);
        Dim = Parse(palette.Dim);
        Hot = Parse(palette.Hot);
        Plate = Parse(palette.Plate);
        Keyline = Parse(palette.Keyline);
    }

    public Color? Primary { get; }
    public Color? Dim { get; }
    public Color? Hot { get; }
    public Color? Plate { get; }
    public Color? Keyline { get; }

    /// <summary>The ink of a player's skin, or null for a built-in one.</summary>
    public static HudSkinInk? For(HudSkinDefinition definition) =>
        definition.Base is null ? null : new(definition.Palette);

    private static Color? Parse(string hex) =>
        HudSkinColor.TryParseHex(hex, out var c) ? new Color(c.R, c.G, c.B) : null;
}
