using Allegiance.ClientCore.MonoGame.Rendering;
using SimVec = Allegiance.Core.Collision.Vector3;
using Trail = Allegiance.ClientCore.MonoGame.Rendering.ShipMotionTrailRibbons;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>TS1 (<c>trail.softEnd</c>) — a young motion trail ends in nothing, and a trail beside the camera is not a sheet of light.</summary>
public class TrailSoftEndTests
{
    private const float Phase = 1f / Trail.MaxSections;   // DTime of one whole section

    [Fact]
    public void A_young_trail_is_dark_at_its_end_where_natives_is_bright()
    {
        for (int sections = 1; sections < Trail.MaxSections; sections++)
        {
            Assert.Equal(0f, Trail.SoftBrightnessFor(0.4f * Phase, sections, sections));
            for (int k = 1; k <= sections; k++)
                Assert.True(Trail.SoftBrightnessFor(0.4f * Phase, k, sections) < Trail.SoftBrightnessFor(0.4f * Phase, k - 1, sections));
        }
        Assert.True(Trail.BrightnessFor(0.4f * Phase, 1) > 0.9f);
    }

    [Fact]
    public void A_full_trail_and_every_head_are_natives()
    {
        foreach (float d in new[] { 0f, 0.3f * Phase, Phase })
        {
            for (int k = 0; k <= Trail.MaxSections; k++)
                Assert.Equal(Trail.BrightnessFor(d, k), Trail.SoftBrightnessFor(d, k, Trail.MaxSections));
            for (int n = 1; n < Trail.MaxSections; n++) Assert.Equal(Trail.BrightnessFor(d, 0), Trail.SoftBrightnessFor(d, 0, n));
        }
    }

    /// <summary>When a section is added every anchor moves up one place; its light must not jump.</summary>
    [Fact]
    public void Nothing_jumps_when_a_section_is_added()
    {
        for (int n = 1; n < Trail.MaxSections; n++)
            for (int k = 1; k <= n; k++)
                Assert.Equal(Trail.SoftBrightnessFor(Phase, k, n), Trail.SoftBrightnessFor(0f, k + 1, n + 1), 4);
    }

    [Fact]
    public void A_trail_fades_near_the_camera_only()
    {
        Assert.Equal(0f, Trail.NearFade(10f, 5f));
        Assert.Equal(1f, Trail.NearFade(40f, 5f));
        Assert.InRange(Trail.NearFade(25f, 5f), 0.4f, 0.6f);
        // The usual chase view flies 90 above the own trail: a fighter's trail keeps all its light there.
        Assert.Equal(1f, Trail.NearFade(90f, 6f));
        Assert.Equal(1f, Trail.NearFade(0f, 0f));
    }

    [Fact]
    public void Only_a_section_that_passes_the_camera_is_cut_into_pieces()
    {
        Assert.Equal(1, Trail.NearPieces(new SimVec(0, 60, 500), new SimVec(0, 60, -500), 5f));
        Assert.Equal(1, Trail.NearPieces(new SimVec(0, 10, 500), new SimVec(0, 10, 300), 5f));
        Assert.Equal(16, Trail.NearPieces(new SimVec(0, 10, 60), new SimVec(0, 10, -60), 5f));
        Assert.Equal(Trail.MaxNearPieces, Trail.NearPieces(new SimVec(0, 0, 1e9f), new SimVec(0, 0, -1e9f), 5f));
        Assert.Equal(1, Trail.NearPieces(new SimVec(0, 1, 0), new SimVec(0, 1, 0), 5f));
    }
}
