using System.Collections.Generic;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class RS1HeavyWeaponsLookTests
{
    [Fact]
    public void Classic_is_the_default_and_a_can_be_chosen()
    {
        var options = new VisualOptions();
        Assert.Equal(HeavyWeaponsLook.Classic, HeavyWeaponsGlow.Of(options));
        options.SetChoice(VisualFlags.HeavyWeaponsLookKey, 1);
        Assert.Equal(HeavyWeaponsLook.Glowing, HeavyWeaponsGlow.Of(options));
    }

    [Fact]
    public void The_track_follows_the_missile_fades_and_ends()
    {
        var glow = new HeavyWeaponsGlow();
        var lights = new List<ParticleBillboard>();
        double now = 0;
        for (int i = 0; i <= 120; i++, now += 1 / 60d) glow.Fly(7, new Vector3(i * 3, 0, 0), now);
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
        var glow = new HeavyWeaponsGlow();
        var lights = new List<ParticleBillboard>();
        glow.Fly(7, Vector3.Zero, 0);
        glow.Fly(7, new Vector3(5000, 0, 0), .1);
        glow.Gather(lights, Vector3.Zero, .1);
        Assert.Equal(3, lights.Count);                                           // the head only
    }

    [Fact]
    public void Heavy_missiles_cost_little_and_a_bomb_glows_until_it_is_gone()
    {
        var glow = new HeavyWeaponsGlow();
        var lights = new List<ParticleBillboard>();
        double now = 0;
        for (int i = 0; i <= 120; i++, now += 1 / 60d) glow.Fly(8, new Vector3(i * 3, 0, 0), now, heavy: true);
        glow.Gather(lights, Vector3.Zero, now);
        Assert.InRange(lights.Count, 20, 150);                                   // forty of them fly at once
        glow.Clear();
        glow.Bomb(3, Vector3.One, 10);
        glow.Gather(lights, Vector3.Zero, 10);
        Assert.Equal(3, lights.Count);
        glow.Gather(lights, Vector3.Zero, 10.5);
        Assert.Empty(lights);
    }
}
