using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>UL2 — <c>visuals.explosions.base</c>: the small blasts before and after the big one of a base.</summary>
public sealed class BaseEndBlastsTests
{
    private const float Radius = 200f;
    private static readonly SimVec Place = new(1000, 50, -300);
    private static readonly Vector3 Centre = new(1000, 50, -300);

    private static BaseEndBlasts.Base Standing(float hull, short id = 5, SimVec? at = null, bool shape = true) => new(id, at ?? Place, Radius, hull, shape,
        pick => BaseEndBlasts.SpotOn(null, Matrix.Identity, 1f, Centre, Radius, pick));
    private static ExplosionEntity Big(long now, int type = ExplosionType.LargeStation) => new() { Type = type, Position = Place, ClusterId = 1, ReceivedLocalMs = now };

    /// <summary>Ten seconds at 60 frames a second, with the hull at each moment.</summary>
    private static BaseEndBlasts Watch(Func<long, float> hull, long until = 10_000)
    {
        var end = new BaseEndBlasts();
        for (long now = 0; now < until; now += 16) end.Observe(Standing(hull(now)), 1, now);
        return end;
    }

    [Fact]
    public void A_base_breaks_up_only_while_it_is_nearly_gone_and_being_hit()
    {
        Assert.Empty(Watch(now => 1f - 0.7f * now / 10_000f).Blasts);   // down to 30 %
        Assert.Empty(Watch(_ => 0.1f).Blasts);                          // nearly gone, but nobody shoots at it
        var hit = Watch(now => 0.24f - 0.2f * now / 10_000f).Blasts;
        Assert.InRange(hit.Count, 10, 46);
        Assert.All(hit, blast => Assert.Equal(ExplosionType.SmallShip, blast.Type));
        var left = Watch(now => now < 2000 ? 0.2f - 0.00001f * now : 0.15f).Blasts;
        Assert.NotEmpty(left);
        Assert.All(left, blast => Assert.InRange(blast.ReceivedLocalMs, 0, 2000 + BaseEndBlasts.QuietMs + 16));
    }

    [Fact]
    public void Every_small_blast_is_heard_once_when_it_begins()
    {
        var end = new BaseEndBlasts(); end.Observe(Standing(0.9f), 1, 0);
        var big = Big(100);
        var heard = new List<(ExplosionEntity Blast, long At)>();
        for (long now = 100; now < 8000; now += 16) { end.Follow([big], now); foreach (var blast in end.Begun(now)) heard.Add((blast, now)); }
        Assert.Equal(BaseEndBlasts.LargeCount, heard.Count);
        Assert.Equal(heard.Count, heard.Select(h => h.Blast).Distinct().Count());
        Assert.All(heard, h => Assert.InRange(h.At - h.Blast.ReceivedLocalMs, 0, 16));
    }

    [Fact]
    public void Switched_on_in_the_middle_the_blasts_of_before_stay_silent()
    {
        var end = new BaseEndBlasts(); end.Observe(Standing(0.9f), 1, 0);
        end.Follow([Big(100)], 100);
        Assert.InRange(end.Begun(6000).Count(), 0, 2);
    }

    [Theory]
    [InlineData(ExplosionType.LargeStation, BaseEndBlasts.LargeCount)]
    [InlineData(ExplosionType.SmallStation, BaseEndBlasts.SmallCount)]
    public void The_wreck_burns_on_and_is_over_with_the_big_blast(int type, int count)
    {
        var end = new BaseEndBlasts(); end.Observe(Standing(0.9f), 1, 0);
        var big = Big(100, type);
        for (int i = 0; i < 3; i++) end.Follow([big], 100 + i);          // one blast brings them once
        Assert.Equal(count, end.Blasts.Count);
        double over = big.ReceivedLocalMs + 1000 * ExplosionPresets.For(type).TotalDurationSeconds;
        Assert.All(end.Blasts, blast =>
        {
            Assert.InRange(blast.ReceivedLocalMs + 1000 * ExplosionPresets.For(blast.Type).TotalDurationSeconds, big.ReceivedLocalMs, over + 1);
            Assert.InRange((new Vector3(blast.Position.X, blast.Position.Y, blast.Position.Z) - Centre).Length(), 0f, 2.5f * Radius);
        });
        end.Follow([], (long)over + 20);
        Assert.Empty(end.Blasts);
    }

    [Fact]
    public void Nothing_burns_on_a_base_before_its_shape_is_known()
    {
        var end = new BaseEndBlasts();
        for (long now = 0; now < 2000; now += 16) end.Observe(Standing(0.2f - 0.00001f * now, shape: false), 1, now);
        Assert.Empty(end.Blasts);
        end.Observe(Standing(0.1f), 1, 2000);
        Assert.Single(end.Blasts);
    }

    [Fact]
    public void Other_blasts_and_other_places_bring_none()
    {
        var end = new BaseEndBlasts(); end.Observe(Standing(0.9f), 1, 0);
        end.Follow([Big(10, ExplosionType.BigShip), new() { Type = ExplosionType.LargeStation, Position = new(0, 0, 0), ClusterId = 1, ReceivedLocalMs = 10 }], 10);
        Assert.Empty(end.Blasts);
    }

    [Fact]
    public void They_are_for_looks_only()
    {
        var end = Watch(now => 0.2f - 0.00001f * now, 3000); end.Follow([Big(3000)], 3000);
        Assert.All(end.Blasts, blast => Assert.True(blast.LooksOnly));
        Assert.False(new ExplosionEntity().LooksOnly);
    }

    [Fact]
    public void The_same_end_looks_the_same_for_everybody()
    {
        static (SimVec, long)[] End()
        {
            var end = new BaseEndBlasts(); end.Observe(Standing(0.9f), 1, 0); end.Follow([Big(100)], 100);
            return [.. end.Blasts.Select(blast => (blast.Position, blast.ReceivedLocalMs))];
        }
        Assert.Equal(End(), End());
    }

    [Fact]
    public void Without_a_model_the_place_is_well_inside_the_base()
    {
        for (uint pick = 0; pick < 200; pick++)
        {
            var (at, way) = BaseEndBlasts.SpotOn(null, Matrix.Identity, 1f, Centre, Radius, pick);
            Assert.InRange((at - Centre).Length(), 0f, Radius);
            Assert.InRange(way.Length(), 0.999f, 1.001f);
        }
    }
}
