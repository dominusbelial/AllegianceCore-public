using System.Collections.Generic;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class RS1ResonatorLookTests
{
    [Fact]
    public void Classic_is_the_default_and_a_can_be_chosen()
    {
        var options = new VisualOptions();
        Assert.Equal(ResonatorLook.Classic, ResonatorGlow.Of(options));
        options.SetChoice(VisualFlags.ResonatorLookKey, 1);
        Assert.Equal(ResonatorLook.Charged, ResonatorGlow.Of(options));
    }

    [Fact]
    public void The_track_follows_the_missile_fades_and_ends()
    {
        var glow = new ResonatorGlow();
        var lights = new List<ParticleBillboard>();
        double now = 0;
        for (int i = 0; i <= 120; i++, now += 1 / 60d) glow.Fly(7, new Vector3(i * 3, 0, 0), Vector3.UnitX, now);
        glow.Gather(lights, Vector3.Zero, now);
        Assert.InRange(lights.Count, 400, 4 * 700 + 3);                          // head and track
        Assert.All(lights, l => Assert.InRange(l.CentreEye.X, -30, 390));
        glow.Gather(lights, Vector3.Zero, now + 1);
        Assert.True(lights.Count > 0 && lights.Max(l => l.Half) < 34);          // the head went with the missile
        glow.Gather(lights, Vector3.Zero, now + 5);
        Assert.Empty(lights);
    }

    [Fact]
    public void An_id_used_again_draws_no_line_across_the_sector()
    {
        var glow = new ResonatorGlow();
        var lights = new List<ParticleBillboard>();
        glow.Fly(7, Vector3.Zero, Vector3.UnitX, 0);
        glow.Fly(7, new Vector3(5000, 0, 0), Vector3.UnitX, .1);
        glow.Gather(lights, Vector3.Zero, .1);
        Assert.Equal(3, lights.Count);                                           // the head only
    }
}
