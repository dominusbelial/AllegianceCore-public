using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class FS1FinalShotTests
{
    private static readonly Vector3 Base = new(100f, 50f, -300f);
    private static FinalShotCamera.Scene Scene(Vector3? ship, Vector3? missile) => new(Base, 120f, ship, 30f, missile);

    [Fact]
    public void The_camera_goes_from_the_ship_to_its_missile_to_the_base_and_never_back()
    {
        var camera = new FinalShotCamera();
        Vector3 ship = new(100f, 50f, 1500f);
        var parts = new List<FinalShotCamera.Part>();
        for (double t = -FinalShotCamera.Before; t < FinalShotCamera.After; t += 1 / 60.0)
        {
            Vector3? missile = t is > -5 and < -2.5 ? ship + (Base - ship) * (float)((t + 5) / 5) : null;
            var view = camera.Step(t, 1 / 60f, Scene(t < 1 ? ship : null, missile));
            Assert.True(float.IsFinite(view.Eye.X + view.LookAt.X + view.Up.X));
            Assert.True(Vector3.Distance(view.Eye, view.LookAt) > 1f);
            if (parts.Count == 0 || parts[^1] != camera.Now) parts.Add(camera.Now);
        }
        Assert.Equal([FinalShotCamera.Part.Ship, FinalShotCamera.Part.Missile, FinalShotCamera.Part.Base], parts);
    }

    [Fact]
    public void Without_a_ship_or_a_missile_the_base_is_filmed()
    {
        var camera = new FinalShotCamera();
        var view = camera.Step(-7, 0.02f, Scene(null, null));
        Assert.Equal(FinalShotCamera.Part.Base, camera.Now);
        Assert.Equal(Base, view.LookAt);
        Assert.InRange(Vector3.Distance(view.Eye, Base), 240f, 1500f);
    }

    [Fact]
    public void The_view_of_the_base_does_not_jump()
    {
        var camera = new FinalShotCamera();
        Vector3? last = null;
        for (double t = FinalShotCamera.BaseFrom; t < FinalShotCamera.After; t += 1 / 60.0)
        {
            var eye = camera.Step(t, 1 / 60f, Scene(t < 0 ? new(0, 0, 900) : null, null)).Eye;
            if (last is { } was) Assert.True(Vector3.Distance(eye, was) < 5f);
            last = eye;
        }
    }

    [Fact]
    public void Slow_motion_lies_around_the_fall_only()
    {
        Assert.Equal(1, FinalShotCamera.Rate(-3));
        Assert.True(FinalShotCamera.Rate(0) < 0.5);
        Assert.Equal(1, FinalShotCamera.Rate(4));
    }

    [Fact]
    public void Every_visible_point_of_a_near_ball_lies_in_its_square()
    {
        const float Edge = 0.9f;
        var random = new Random(7);
        int checkedPoints = 0;
        for (int n = 0; n < 400; n++)
        {
            float r = 20f + 200f * random.NextSingle(), depth = -r + 4f * r * random.NextSingle(), side = (random.NextSingle() - 0.5f) * 5f * r;
            var (from, to) = VolumetricGeometry.BallSlopes(side, depth, r, -Edge, Edge);
            Assert.InRange(from, -Edge, Edge); Assert.InRange(to, -Edge, Edge);
            for (int i = 0; i < 360; i++)
            {
                float x = side + r * MathF.Cos(i), z = depth + r * MathF.Sin(i);
                if (z < 1f || MathF.Abs(x / z) > Edge) continue;
                Assert.InRange(x / z, from - 0.001f, to + 0.001f);
                checkedPoints++;
            }
        }
        Assert.True(checkedPoints > 10_000);
    }

    [Fact]
    public void A_dying_base_is_not_replaced_by_small_puffs_near_the_camera()
    {
        VolumetricSubUnit Unit(float z, float radius) => new(new(0f, 0f, z), radius, 1f, 0f, 4f, 0f, new(1f, 1f, 1f), 1.5f);
        var units = Enumerable.Range(0, 500).Select(i => Unit(300f + i, 1f)).Concat(Enumerable.Range(0, 12).Select(i => Unit(1500f + i, 350f))).ToList();
        units.Add(Unit(0f, 1f));   // the eye is inside this one
        var kept = VolumeBudget.TrimLargest(units, new(0f, 0f, 0f));
        Assert.Equal(VolumeBudget.MaxVolumes, kept.Count);
        Assert.Equal(12, kept.Count(k => k.Unit.PeakRadius == 350f));
        Assert.Contains(kept, k => k.DistSq == 0f);
    }

    [Fact]
    public void A_far_ball_keeps_its_old_square()
    {
        var (from, to) = VolumetricGeometry.BallSlopes(0f, 10_000f, 50f, -1f, 1f);
        Assert.Equal(-0.005f, from, 5); Assert.Equal(0.005f, to, 5);
    }

    [Theory]
    [InlineData(Keys.Escape), InlineData(Keys.Space), InlineData(Keys.Enter), InlineData(Keys.W)]
    public void Any_new_key_skips_it_once_the_key_is_up_again(Keys key)
    {
        var skip = new FinalShotSkip(new KeyboardState(), false);
        Assert.False(skip.Step(new(), false, true, 0.02));
        Assert.False(skip.Step(new(key), false, true, 0.02));
        Assert.False(skip.Step(new(key), false, true, 0.02));   // still down: the result screen must not see it
        Assert.True(skip.Step(new(), false, true, 0.02));
    }

    [Fact]
    public void A_click_skips_it_and_a_key_that_stays_down_is_not_waited_for()
    {
        var click = new FinalShotSkip(new KeyboardState(), false);
        Assert.False(click.Step(new(), true, true, 0.02));
        Assert.True(click.Step(new(), false, true, 0.02));
        var held = new FinalShotSkip(new KeyboardState(), false);
        Assert.False(held.Step(new(Keys.Space), false, true, 0.02));
        Assert.True(held.Step(new(Keys.Space), false, true, 0.5));
    }

    [Fact]
    public void What_was_down_before_and_the_keys_for_pictures_do_not_skip_it()
    {
        var skip = new FinalShotSkip(new KeyboardState(Keys.W), true);
        Assert.False(skip.Step(new(Keys.W), true, true, 0.02));
        Assert.False(skip.Step(new(Keys.F12, Keys.LeftAlt, Keys.PrintScreen), false, true, 0.02));
        Assert.False(skip.Step(new(), false, true, 1));
        Assert.False(skip.Step(new(Keys.Space), false, false, 0.02));   // typed into another window
        Assert.False(skip.Step(new(), false, true, 0.02));
    }

    [Fact]
    public void A_new_player_sees_the_final_shot() => Assert.True(new VisualOptions().IsOn(VisualFlags.FinalShotKey));

    [Theory]
    [InlineData("Raptor_bot", "Your last base was destroyed by Raptor_bot")]
    [InlineData("", "Your last base was destroyed")]
    [InlineData(null, "Your last base was destroyed")]
    public void The_loss_of_the_last_base_is_said_with_the_pilot_who_did_it(string? pilot, string text) => Assert.Equal(text, Game1.LastBaseText(pilot));
}
