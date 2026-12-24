using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// HM1 — the four red critical-tip lines at the top of the screen (the
/// 2026-12-24 discovery-message overlap). Native stacks its four critical slots
/// 14 px apart (Artwork/dialog.mdl:2075-2077) because native medBoldVerdana is
/// 14 px tall; the port's HUD font (Content/HUD.spritefont, DejaVu Sans Mono
/// baked at 14 px) has a taller baked line, and the fixed 14 px step overpainted
/// each line above at every window size and HUD scale. The renderers now stack
/// by the real drawn line height and keep the block between the chat pane above
/// (which ends <see cref="ChatPaneLayout.BottomFromTop"/> px below the top,
/// dialog.mdl:5394) and the crosshair below (the screen centre).
/// </summary>
public sealed class HM1CriticalTipTests
{
    /// <summary>The drawn-line-height brackets. Modern draws the 14 pt mono HUD
    /// bake (em 18.67 px, LineSpacing ≈ 21-22); Classic draws the native
    /// medBoldVerdana bake (em 12 px, LineSpacing 14). The real values are read
    /// from the GPU-baked fonts the renderers load (the capture harness prints
    /// them); these brackets span both bakes and a range of user HUD sizes, so
    /// the rule is proven for the baked values whatever they bake to.</summary>
    private static readonly float[] LineHeightBrackets = [14f, 17f, 21f, 23f];

    /// <summary>The crosshair sits at the viewport centre; the largest native
    /// reticle ring is 34 px (HudRenderer.DrawCrosshair, turret view), so the
    /// block must end above centre − 34 with margin to spare.</summary>
    private const float CrosshairMargin = 40f;

    public static TheoryData<int, int, string, int> Matrix()
    {
        var data = new TheoryData<int, int, string, int>();
        foreach (var (width, height) in new[] { (960, 540), (1920, 1080), (3840, 2128) })
        foreach (var style in new[] { "Classic", "Modern" })
        foreach (var messages in new[] { 1, 4, 8 })
            data.Add(width, height, style, messages);
        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Critical_tip_lines_never_overlap_and_stay_between_the_chat_pane_and_the_crosshair(
        int width, int height, string style, int messages)
    {
        // Classic draws at TextScale 1 (HudRenderer.TextScale); Modern uses the
        // one density-derived scale at the reference desktop (Size 1, density 1).
        float scale = style == "Modern" ? ModernHudScale.Core(1f, 1f, height) : 1f;
        foreach (float bracket in LineHeightBrackets)
        {
            float lineHeight = bracket * scale;
            // The chat pane is configured at the native default 7 lines.
            var tops = HudConsoleFormat.CriticalTipLineTops(
                ChatPaneLayout.DefaultLines, messages, lineHeight, scale, ChatPaneLayout.BottomFromTop);

            // Native keeps four critical slots (console.cpp:590-593, 726-729);
            // more messages never reach the renderer as more lines.
            Assert.Equal(Math.Min(messages, HudConsoleFormat.CriticalTipSlots), tops.Count);

            // No two lines overlap: consecutive tops differ by at least the drawn
            // line height, so the boxes [top, top + lineHeight) are disjoint.
            for (int i = 1; i < tops.Count; i++)
                Assert.True(tops[i - 1] - tops[i] >= lineHeight - 0.001f,
                    $"lines {i - 1}/{i} overlap at {width}x{height} {style} {messages} msgs (bracket {bracket})");

            // The block clears the chat pane above it: the oldest line's top is
            // never above the pane's bottom edge (126 px, both skins).
            Assert.True(tops[^1] >= ChatPaneLayout.BottomFromTop - 0.001f,
                $"block runs into the chat pane at {width}x{height} {style} {messages} msgs (bracket {bracket})");

            // … and the newest line's bottom never reaches the crosshair below.
            Assert.True(tops[0] + lineHeight <= height / 2f - CrosshairMargin,
                $"block runs into the crosshair at {width}x{height} {style} {messages} msgs (bracket {bracket})");
        }
    }

    [Fact]
    public void A_single_tip_keeps_its_native_anchor_when_the_block_fits()
    {
        // chatLines 7 → anchor 50 + 12·7 = 134 px, below the 126 px pane bottom:
        // one line needs no shift and sits exactly on the native anchor.
        var tops = HudConsoleFormat.CriticalTipLineTops(7, 1, 17f, 1f, ChatPaneLayout.BottomFromTop);
        Assert.Single(tops);
        Assert.Equal(HudConsoleFormat.CriticalTipTopBase + HudConsoleFormat.ChatLineYStep * 7, tops[0], 3);
    }

    [Fact]
    public void The_old_fixed_14px_step_overpainted_the_line_above()
    {
        // The pre-HM1 layout (HudConsoleFormat.CriticalTipTop, the native
        // dialog.mdl:2075-2077 step): with the port font's taller line the boxes
        // [top, top + lineHeight) intersect for every adjacent pair — the defect
        // this repair removes. The function itself stays (parity pins), the
        // renderers no longer use it for the stack.
        const float lineHeight = 17f;
        for (int slot = 1; slot < HudConsoleFormat.CriticalTipSlots; slot++)
        {
            float newer = HudConsoleFormat.CriticalTipTop(7, slot - 1);
            float older = HudConsoleFormat.CriticalTipTop(7, slot);
            Assert.True(newer - older < lineHeight);
            Assert.True(newer - older >= HudConsoleFormat.CriticalTipSpacing);
        }
    }
}
