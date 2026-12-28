using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BR1 — SYSTEMS above the sector map in small windows. The picture side is
/// <c>tools/p1107-compact-hud-proof --systems</c>.</summary>
public sealed class BR1SystemsSlotTests
{
    [Theory]
    [InlineData(1280, 720, 5)]
    [InlineData(1366, 768, 5)]
    [InlineData(1600, 900, 7)]
    [InlineData(1280, 720, 1)]
    public void Small_window_has_a_place_between_the_corner_and_the_map(int width, int height, int rows)
    {
        var slot = HudRenderer.SystemsSlot(rows, width, height, 17f, ModernHudScale.Core(1f, 1f, height));
        var (x, y, w, h) = MinimapGeometry.CornerPanel(width, height);
        Assert.False(slot.IsEmpty);
        Assert.True(slot.Y >= 150 && slot.Right <= width - 4);
        Assert.False(slot.Intersects(new Rectangle((int)x, (int)y, (int)w, (int)h)));
    }

    [Theory]
    [InlineData(1920, 1080, 3)]   // large windows keep the list that finds its own place
    [InlineData(5120, 2160, 3)]
    [InlineData(1280, 720, 12)]   // too many rows for the place
    [InlineData(1280, 720, 0)]
    public void Otherwise_the_list_is_as_before(int width, int height, int rows)
        => Assert.True(HudRenderer.SystemsSlot(rows, width, height, 17f, 1f).IsEmpty);
}
