using System.Collections.Generic;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>Lists of a large battle stay inside their panels, and the thick ring of a destroyed base.</summary>
public sealed class LongListTests
{
    [Theory]
    [InlineData(-5, 122, 14, 0)]
    [InlineData(500, 122, 14, 108)]
    [InlineData(7, 122, 14, 7)]
    [InlineData(3, 10, 14, 0)]
    public void The_window_never_leaves_the_list(int first, int total, int visible, int expected) =>
        Assert.Equal(expected, ListWindow.Clamp(first, total, visible));

    [Theory]
    [InlineData(61, 25, 4)]
    [InlineData(200, 25, 4)]
    [InlineData(400, 18, 3)]
    [InlineData(5, 25, 4)]
    [InlineData(1, 1, 1)]
    public void Columns_hold_every_shown_entry_and_the_line_about_the_rest(int total, int fits, int max)
    {
        var (columns, perColumn, shown) = ListWindow.Columns(total, fits, max);
        Assert.InRange(columns, 1, max);
        Assert.InRange(perColumn, 1, fits);
        Assert.True(shown == total ? columns * perColumn >= total : columns * perColumn == shown + 1);
        Assert.Equal(total <= fits * max, shown == total);
    }

    private static List<TeamPaneLayout.Line> Team(int pilots, int cursor)
    {
        var lines = new List<TeamPaneLayout.Line> { new(TeamPaneLayout.LineKind.Title, "TEAM PANE"), new(TeamPaneLayout.LineKind.Hint, "SORT") };
        lines.Add(new(TeamPaneLayout.LineKind.SideHeader, "SIDE"));
        for (int i = 0; i < pilots; i++) lines.Add(new(TeamPaneLayout.LineKind.Pilot, (i == cursor ? ">   " : "    ") + "P" + i, i == cursor));
        lines.Add(new(TeamPaneLayout.LineKind.Blank, "")); lines.Add(new(TeamPaneLayout.LineKind.Money, "MY MONEY"));
        lines.Add(new(TeamPaneLayout.LineKind.Hint, "Ctrl + T TOGGLE"));
        return lines;
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(121)]
    public void The_team_pane_keeps_its_keys_and_its_cursor_in_sight(int cursor)
    {
        var all = Team(122, cursor);
        var shown = TeamPaneLayout.Window(all, 24);
        Assert.Equal(25, shown.Count);
        Assert.Equal("Ctrl + T TOGGLE", shown[^1].Text);
        Assert.Equal("TEAM PANE", shown[0].Text);
        if (cursor >= 0) Assert.Contains(shown, l => l.Text == ">   P" + cursor);
    }

    [Fact]
    public void A_team_that_fits_is_left_alone()
    {
        var all = Team(5, 2);
        Assert.Same(all, TeamPaneLayout.Window(all, 24));
    }

    [Fact]
    public void Only_bases_get_the_thick_ring_and_only_when_it_is_chosen()
    {
        ExplosionEntity Blast(int type) => new() { Type = type, ClusterId = 1, Position = new(0, 0, -900), ReceivedLocalMs = 0 };
        var view = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
        var blasts = new[] { Blast(ExplosionType.SmallShip), Blast(ExplosionType.SmallStation), Blast(ExplosionType.LargeStation) };
        List<ParticleBillboardBatcher.AxisQuad> rings = [], heavy = [];
        List<float> balls = [], heavyBalls = [];
        ShockRingRenderer.Collect(blasts, 1, 500, Vector3.Zero, view, rings, balls);
        Assert.Equal(3, rings.Count);
        ShockRingRenderer.Collect(blasts, 1, 500, Vector3.Zero, view, rings, balls, heavy, heavyBalls);
        Assert.Equal(3, rings.Count);
        Assert.Equal(2, heavy.Count);
        Assert.Equal(heavy.Count, heavyBalls.Count);
        ShockRingRenderer.Collect(blasts, 1, 1300, Vector3.Zero, view, rings, balls, heavy, heavyBalls);
        Assert.Equal(2, rings.Count);   // native's second is over for the ship
    }

    [Fact]
    public void The_thick_ring_grows_farther_than_natives_and_ends()
    {
        var preset = ExplosionPresets.For(ExplosionType.LargeStation);
        float last = -1f;
        for (float t = 0f; t < HeavyShockRing.Seconds; t += 0.05f)
        {
            var wave = HeavyShockRing.At(preset, t)!.Value;
            Assert.True(wave.Scale > last); last = wave.Scale;
        }
        Assert.InRange(last, preset.RadiusShockWave * 1.3f, preset.RadiusShockWave * HeavyShockRing.Reach);
        Assert.Null(HeavyShockRing.At(preset, HeavyShockRing.Seconds));
        Assert.Null(HeavyShockRing.At(ExplosionPresets.For(ExplosionType.Asteroid), 0.1f));
        Assert.Equal(HeavyShockRing.PictureRimAt, HeavyShockRing.PictureRadius(HeavyShockRing.RimAt), 4);
        Assert.Equal(0f, HeavyShockRing.Brightness(HeavyShockRing.Edge), 4);
    }
}
