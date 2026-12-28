using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// HM2 — the two stacked-line places HM1 named and left: the ordinary tips at
/// the bottom of the screen (fixed 11 px step with the port's taller font) and
/// the vote line, which HM1's shifted critical block can reach in small
/// windows. Native hangs its three bottom tip slots at 14 / 25 / 34 px above
/// the bottom edge (Artwork/dialog.mdl:5347-5349) because native
/// medBoldVerdana / medVerdana / smVerdana are ~14 / ~12 / ~9 px tall; the
/// port steps by the real drawn line height and keeps the native newest-line
/// bottom anchor and three-slot limit (<see cref="HudConsoleFormat.OrdinaryTipLineTops"/>).
/// The vote line keeps its native anchor (85 + 12·NumChatLines, dialog.mdl:5174)
/// until the critical block reaches it, then moves below the block
/// (<see cref="HudConsoleFormat.VoteLineTop"/>).
/// </summary>
public sealed class HM2TipStackTests
{
    /// <summary>The same drawn-line-height brackets as HM1: Modern draws the
    /// 14 pt mono HUD bake (LineSpacing ≈ 21-22), Classic the native-classic
    /// bake (LineSpacing 14); the brackets span both plus a range of HUD
    /// sizes, so the rule holds for the baked values whatever they bake to.</summary>
    private static readonly float[] LineHeightBrackets = [14f, 17f, 21f, 23f];

    public static TheoryData<int, int, string, int> Matrix()
    {
        var data = new TheoryData<int, int, string, int>();
        foreach (var (width, height) in new[] { (960, 540), (1920, 1080), (3840, 2160) })
        foreach (var style in new[] { "Classic", "Modern" })
        foreach (var lines in new[] { 1, 4, 8 })
            data.Add(width, height, style, lines);
        return data;
    }

    private static float ScaleFor(string style, int height)
        => style == "Modern" ? ModernHudScale.Core(1f, 1f, height) : 1f;

    /// <summary>HM3 — with a target pane up the lines end above it and start below the own-ship readouts; the newest line always shows,
    /// and a pane that is still below the native place changes nothing.</summary>
    [Theory]
    [InlineData(3, 640f, 560f, 3)]
    [InlineData(3, 640f, 590f, 2)]
    [InlineData(3, 640f, 630f, 1)]
    [InlineData(1, 640f, 560f, 1)]
    [InlineData(3, 715f, 560f, 3)]
    public void Ordinary_tip_lines_stay_clear_of_the_target_pane(int tips, float paneTop, float ownBottom, int shown)
    {
        const float line = 21f, height = 720f;
        var tops = HudConsoleFormat.OrdinaryTipLineTopsAbovePane(tips, line, 1f, height, paneTop, ownBottom);
        Assert.Equal(shown, tops.Count);
        Assert.True(tops[0] + line <= paneTop);
        Assert.True(tops[0] + line <= height - HudConsoleFormat.OrdinaryTipAnchorFromBottom);
        for (int i = 1; i < tops.Count; i++) Assert.Equal(line, tops[i - 1] - tops[i], 3);
        if (shown > 1) Assert.True(tops[^1] >= ownBottom);
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Ordinary_tip_lines_never_overlap_and_keep_the_native_bottom_anchor(
        int width, int height, string style, int lines)
    {
        float scale = ScaleFor(style, height);
        foreach (float bracket in LineHeightBrackets)
        {
            float lineHeight = bracket * scale;
            var tops = HudConsoleFormat.OrdinaryTipLineTops(lines, lineHeight, scale, height);

            // The native three-slot limit holds (dialog.mdl:5347-5349); more
            // tips never reach the renderer as more lines.
            Assert.Equal(Math.Min(lines, HudConsoleFormat.OrdinaryTipSlots), tops.Count);

            // No two lines overlap: consecutive tops differ by at least the
            // drawn line height, so the boxes [top, top + lineHeight) are
            // disjoint. tops[0] is the newest and sits lowest.
            for (int i = 1; i < tops.Count; i++)
                Assert.True(tops[i - 1] - tops[i] >= lineHeight - 0.001f,
                    $"lines {i - 1}/{i} overlap at {width}x{height} {style} {lines} tips (bracket {bracket})");

            // The newest line keeps the native bottom anchor: its box bottom
            // is exactly OrdinaryTipAnchorFromBottom·scale above the viewport
            // bottom (TipTextImage SideBottom Point(-300, 14), dialog.mdl:5349).
            Assert.Equal(height - HudConsoleFormat.OrdinaryTipAnchorFromBottom * scale,
                tops[0] + lineHeight, 3);

            // The block stays on screen and never crosses the screen centre,
            // where the crosshair and the gauge cluster live (below the block
            // is the viewport bottom edge — the anchor keeps the clearance).
            Assert.True(tops[^1] >= height / 2f,
                $"block runs into the centre cluster at {width}x{height} {style} {lines} tips (bracket {bracket})");
            Assert.True(tops[^1] >= 0f);
        }
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Vote_line_is_free_when_the_critical_block_is_up(
        int width, int height, string style, int criticalLines)
    {
        float scale = ScaleFor(style, height);
        foreach (float bracket in LineHeightBrackets)
        {
            float lineHeight = bracket * scale;
            // The chat pane is configured at the native default 7 lines, the
            // same setting both the block and the vote anchor derive from.
            var tops = HudConsoleFormat.CriticalTipLineTops(
                ChatPaneLayout.DefaultLines, criticalLines, lineHeight, scale, ChatPaneLayout.BottomFromTop);
            float voteTop = HudConsoleFormat.VoteLineTop(
                ChatPaneLayout.DefaultLines, criticalLines, lineHeight, scale);
            float blockBottom = tops[0] + lineHeight;

            // The vote line sits at the native anchor when the block leaves
            // room for it plus the gap, otherwise just below the block — and
            // it never overlaps the block.
            float native = HudConsoleFormat.VoteTop(ChatPaneLayout.DefaultLines) * scale;
            float expected = MathF.Max(native, blockBottom + HudConsoleFormat.VoteClearsCriticalBlockGap * scale);
            Assert.Equal(expected, voteTop, 3);
            Assert.True(voteTop >= blockBottom - 0.001f,
                $"vote overlaps the block at {width}x{height} {style} {criticalLines} criticals (bracket {bracket})");

            // … and the vote line stays readable above the screen centre,
            // where the crosshair and the gauge cluster live.
            Assert.True(voteTop + lineHeight <= height / 2f,
                $"vote reaches the centre cluster at {width}x{height} {style} {criticalLines} criticals (bracket {bracket})");
        }
    }

    [Fact]
    public void A_vote_with_no_critical_block_keeps_its_native_anchor()
    {
        Assert.Equal(HudConsoleFormat.VoteTop(7), HudConsoleFormat.VoteLineTop(7, 0, 22f, 1f));
        Assert.Equal(HudConsoleFormat.VoteTop(7) * 1.5f, HudConsoleFormat.VoteLineTop(7, 0, 22f, 1.5f), 3);
        // A zero-line-height block (no tips) also keeps the native anchor.
        Assert.Equal(HudConsoleFormat.VoteTop(7), HudConsoleFormat.VoteLineTop(7, 4, 0f, 1f));
    }

    [Fact]
    public void The_old_fixed_11px_step_overpainted_the_line_above()
    {
        // The pre-HM2 bottom layout (HudRenderer.cs / ModernHudRenderer.cs:
        // fromBottom = 14 + slot·11): with the port font's taller line the
        // drawn boxes [top, top + lineHeight) intersect for every adjacent
        // pair — the defect this repair removes. The native slots were 14 /
        // 25 / 34 (steps 11 then 9) for fonts of ~14 / ~12 / ~9 px; the port
        // draws one tall font at a fixed step, so every step is too small.
        const float h = 1080f;
        foreach (float lineHeight in LineHeightBrackets)
        {
            for (int slot = 1; slot < HudConsoleFormat.OrdinaryTipSlots; slot++)
            {
                float newerTop = h - (14f + (slot - 1) * 11f) - lineHeight;
                float olderTop = h - (14f + slot * 11f) - lineHeight;
                Assert.True(newerTop - olderTop < lineHeight);   // 11 < every bracket → overlap
                Assert.True(newerTop - olderTop >= 11f);         // the old step itself
            }
        }
    }

    [Fact]
    public void The_old_fixed_vote_anchor_sits_inside_the_shifted_critical_block()
    {
        // The pre-HM2 vote placement in a small window: Modern at 960x540
        // (scale 0.75), the real ~21 px bake, four critical lines and the
        // default 7-line chat pane. HM1 shifts the block down to clear the
        // chat pane; its bottom then reaches past the native vote anchor
        // (85 + 12·7)·0.75 — the defect the vote-move removes.
        float scale = ModernHudScale.Core(1f, 1f, 540);
        float lineHeight = 21f * scale;
        var tops = HudConsoleFormat.CriticalTipLineTops(
            ChatPaneLayout.DefaultLines, 4, lineHeight, scale, ChatPaneLayout.BottomFromTop);
        float blockBottom = tops[0] + lineHeight;
        float nativeVote = HudConsoleFormat.VoteTop(ChatPaneLayout.DefaultLines) * scale;
        Assert.True(nativeVote < blockBottom);
        // … and the repaired vote line is free of the block.
        float voteTop = HudConsoleFormat.VoteLineTop(ChatPaneLayout.DefaultLines, 4, lineHeight, scale);
        Assert.True(voteTop >= blockBottom);
    }
}