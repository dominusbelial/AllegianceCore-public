using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>IB1 — stones, dust and sparks off a hit asteroid (<c>visuals.rockHits.look</c>).</summary>
public class IB1RockHitTests
{
    [Fact]
    public void Only_the_best_look_has_it_and_the_original_never()
    {
        Assert.Contains("rockHits.look=a", WholeLooks.BestVisuals);
        Assert.Contains("rockHits.look=classic", WholeLooks.OriginalVisuals);
        Assert.Equal(0, VisualFlags.Find(VisualFlags.RockHitsLookKey)!.DefaultChoiceIndex);
    }

    [Fact]
    public void Many_hits_stay_within_the_pool_and_throw_less_each()
    {
        var hits = new RockHits();
        for (int i = 0; i < 300; i++) hits.Add(Vector3.Zero, Vector3.Up, 1f, "bgrnd03");
        Assert.Equal(RockHits.Most, hits.Count);
        Assert.Equal(0.3f, hits[RockHits.Most - 1].Share, 3);
        hits.Update(RockHits.Seconds + 0.01f);
        Assert.Equal(0, hits.Count);
        hits.Add(Vector3.Zero, default, 1f, "bgrnd03");
        Assert.Equal(1f, hits[0].Share);
        Assert.Equal(1f, hits[0].Normal.Length(), 3);
    }

    [Fact]
    public void A_stronger_round_throws_more_up_to_a_missile()
    {
        Assert.InRange(RockHits.Force(HullHitShape.Strength(4f)), 0.8f, 1.1f);
        Assert.Equal(RockHits.MissileForce, RockHits.Force(HullHitShape.Strength(125f)), 2);
        Assert.True(RockHits.Force(0.4f) < RockHits.Force(0.7f));
    }

    [Fact]
    public void Stones_are_closed_bodies_with_faces_turned_outward()
    {
        foreach (var (bodies, corners) in new[] { (RockHitShape.Stone, RockHitShape.StoneCorners), (RockHitShape.Grit, RockHitShape.GritCorners) })
            foreach (var body in bodies)
            {
                Assert.Equal(corners, body.At.Length);
                Assert.All(body.At, p => Assert.InRange(p.Length(), 0.05f, 1.35f));
                for (int i = 0; i < corners; i += 3)
                    Assert.True(Vector3.Dot(body.Normal[i], body.At[i] + body.At[i + 1] + body.At[i + 2]) >= 0f);
                // Closed: the faces, each with its size, add up to nothing.
                var sum = Vector3.Zero;
                for (int i = 0; i < corners; i += 3)
                {
                    var cross = Vector3.Cross(body.At[i + 1] - body.At[i], body.At[i + 2] - body.At[i]);
                    sum += body.Normal[i] * cross.Length();
                }
                Assert.InRange(sum.Length(), 0f, 0.05f);
            }
    }

    [Fact]
    public void A_skin_loses_its_extremes_and_keeps_its_hue()
    {
        var skin = Enumerable.Range(0, 64).Select(i => i == 0 ? new Rgba32(255, 255, 255, 255) : i == 1 ? new Rgba32(0, 0, 0, 255) : new Rgba32(90, 60, 45, 255)).ToArray();
        var mean = RockHitShape.Soften(skin);
        Assert.InRange(skin[0].R, 80, 200);
        Assert.InRange(mean.X / mean.Z, 1.6f, 2.2f);
        var fresh = RockHitShape.Fresh(mean);
        Assert.True(fresh.X > fresh.Y && fresh.Y > fresh.Z);
        Assert.InRange(fresh.X, 0.45f, 0.55f);
    }
}
