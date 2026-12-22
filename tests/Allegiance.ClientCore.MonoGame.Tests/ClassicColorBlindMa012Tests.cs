using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// MA012 — the Classic HUD honours <see cref="HudSettings.ColorBlindSafe"/>
/// through the SAME palette Modern uses (<see cref="HudPalette"/>):
/// <list type="bullet">
/// <item><description>OFF: every Classic colour function returns exactly
/// today's colours for all sides — the radar contact keeps its real side
/// colour (<c>pside-&gt;GetColor()</c>, native radarimage.cpp:682-685) and the
/// selection bracket keeps the P376 friend/foe/neutral
/// <see cref="TargetSelectionStyle"/> pick — so Classic stays pixel-identical
/// with the option off.</description></item>
/// <item><description>ON: a real side maps through <see cref="HudPalette.Side"/>
/// (the safe hue the radar/ship tags/Modern bracket always used) and a
/// side-less target through <see cref="HudPalette.Relationship"/>
/// (friend/foe/neutral), matching Modern exactly.</description></item>
/// </list>
/// The safe-palette literals below are pinned so a palette edit cannot silently
/// change Classic's look or drift Classic away from Modern.
/// </summary>
public sealed class ClassicColorBlindMa012Tests
{
    // The six native side hues (HudPalette.NativeSides, byte-exact) and the
    // safe hue each maps to (HudPalette.SafeSides) — the palette Modern's
    // radar, target pane and bracket have always used.
    private static readonly (Color Native, Color Safe)[] Palette =
    [
        (new Color(0, 120, 255), new Color(86, 180, 233)),
        (new Color(255, 0, 0), new Color(230, 159, 0)),
        (new Color(0, 255, 0), new Color(0, 158, 115)),
        (new Color(255, 255, 0), new Color(240, 228, 66)),
        (new Color(255, 0, 255), new Color(204, 121, 167)),
        (new Color(0, 255, 255), new Color(0, 114, 178)),
    ];

    // The renderer's own HudColor → Color conversion for a side colour
    // (RadarBracketRenderer.SideColour / HudRenderer.DrawTargetSelectionBracket).
    private static Color Today(HudColor side) => new(side.R, side.G, side.B, side.A);

    private static HudColor AsHud(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    [Fact]
    public void RadarSideColour_Off_isExactlyTheRealSideColour_forEverySide()
    {
        // Today's look: the contact's REAL side colour, alpha kept (P372).
        foreach (var (native, _) in Palette)
        {
            var side = AsHud(native);
            Color? offNullable = RadarBracketRenderer.SideColour(side, colorBlindSafe: false);
            Assert.NotNull(offNullable);
            Color off = offNullable.Value;
            Assert.Equal(Today(side), off);
            // The six sides stay six genuinely different colours (not a
            // friendly/everyone-else boolean) with the option off.
            foreach (var (otherNative, _) in Palette)
            {
                if (otherNative == native) continue;
                Assert.NotEqual(off, RadarBracketRenderer.SideColour(AsHud(otherNative), false)!.Value);
            }
        }
        // No side colour → no side colour out (the type palette takes over).
        Assert.Null(RadarBracketRenderer.SideColour(null, colorBlindSafe: false));
    }

    [Fact]
    public void RadarSideColour_On_matchesTheModernSafePalette_forEverySide()
    {
        foreach (var (native, safe) in Palette)
        {
            var side = AsHud(native);
            Color? onNullable = RadarBracketRenderer.SideColour(side, colorBlindSafe: true);
            Assert.NotNull(onNullable);
            Color on = onNullable.Value;
            // The same function Modern's radar passes has always used...
            Assert.Equal(HudPalette.Side(native), on);
            // ...and that function is the pinned safe palette, side by side.
            Assert.Equal(safe, on);
            Assert.Equal(safe, HudPalette.Side(native));
        }
    }

    [Fact]
    public void SelectionBracket_Off_isExactlyThePreMa012Pick_forEverySideAndRelationship()
    {
        foreach (var (native, _) in Palette)
        {
            var side = AsHud(native);
            Color today = Today(side);
            foreach (bool? enemy in new bool?[] { true, false, null })
                Assert.Equal(today, HudPalette.SelectionBracket(false, side, enemy, today));
        }
        // Side-less target (station/asteroid/warp): the P376 friend/foe/neutral
        // tone the caller passes is returned untouched, engaged or not.
        foreach (bool engaged in new[] { true, false })
            foreach (bool? enemy in new bool?[] { true, false, null })
            {
                Color today = TargetSelectionStyle.ColorFor(engaged, enemy);
                Assert.Equal(today, HudPalette.SelectionBracket(false, null, enemy, today));
            }
    }

    [Fact]
    public void SelectionBracket_On_usesTheModernSafePalette_andFriendFoeNeutralRelationship()
    {
        // A real side → the same safe hue as the radar/ship tags (all sides).
        foreach (var (native, safe) in Palette)
        {
            var side = AsHud(native);
            foreach (bool? enemy in new bool?[] { true, false, null })
            {
                Color on = HudPalette.SelectionBracket(true, side, enemy, Color.Purple);
                Assert.Equal(HudPalette.Side(native), on);
                Assert.Equal(safe, on);
            }
        }
        // A side-less target → friend/foe/neutral, exactly Modern's safe
        // relationship palette (the literals Modern draws with).
        Assert.Equal(new Color(255, 179, 71), HudPalette.SelectionBracket(true, null, true, Color.Purple));
        Assert.Equal(new Color(86, 180, 233), HudPalette.SelectionBracket(true, null, false, Color.Purple));
        Assert.Equal(new Color(224, 231, 235), HudPalette.SelectionBracket(true, null, null, Color.Purple));
        Assert.Equal(HudPalette.Relationship(true), HudPalette.SelectionBracket(true, null, true, Color.Purple));
        Assert.Equal(HudPalette.Relationship(false), HudPalette.SelectionBracket(true, null, false, Color.Purple));
        Assert.Equal(HudPalette.Relationship(null), HudPalette.SelectionBracket(true, null, null, Color.Purple));
    }

    [Fact]
    public void SkinAdapter_appliesTheColourBlindSafeFlagPerFrame_andDefaultsOff()
    {
        // The per-frame wiring (Game1 → HudDrawFrame → ApplyTargetPresentation):
        // the flag reaches the Classic renderer, and a caller that never wires
        // the option (the browser head's three-arg call, HudDrawFrame's default)
        // keeps today's colours.
        var renderer = (HudRenderer)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(HudRenderer));
        Assert.False(renderer.ColorBlindSafe);
        HudSkinRenderer.ApplyTargetPresentation(renderer, null, selectionBracket: false, colorBlindSafe: true);
        Assert.True(renderer.ColorBlindSafe);
        HudSkinRenderer.ApplyTargetPresentation(renderer, null, selectionBracket: false);
        Assert.False(renderer.ColorBlindSafe);
        Assert.False(new HudDrawFrame(new Viewport(0, 0, 1280, 720), null, false).ColorBlindSafe);
    }
}
