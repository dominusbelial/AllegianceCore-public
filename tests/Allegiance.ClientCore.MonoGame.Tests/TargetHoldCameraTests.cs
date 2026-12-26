using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>The outside view that holds the target (F11).</summary>
public class TargetHoldCameraTests
{
    private const float Radius = 20f, Frame = 1f / 60f;

    /// <summary>Where a point is on a 16:9 screen, -1..1 both ways; behind the camera gives null.</summary>
    private static Vector2? OnScreen(ExternalView view, Vector3 point)
    {
        var at = Vector4.Transform(new Vector4(point - view.Eye, 1f), view.View() * Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50f), 16f / 9f, 10f, 10000f));
        return at.W <= 0f ? null : new Vector2(at.X / at.W, at.Y / at.W);
    }

    private static void BothSeen(ExternalView view, Vector3 ship, Vector3 target)
    {
        var s = OnScreen(view, ship); var t = OnScreen(view, target);
        Assert.True(s is { } a && MathF.Abs(a.X) < 0.9f && MathF.Abs(a.Y) < 0.9f, $"ship at {s}");
        Assert.True(t is { } b && MathF.Abs(b.X) < 0.9f && MathF.Abs(b.Y) < 0.9f, $"target at {t}");
    }

    [Theory]
    [InlineData(0, 0, -3000)] [InlineData(0, 0, 3000)] [InlineData(800, 0, 0)] [InlineData(0, 900, 0)] [InlineData(0, -900, 1)] [InlineData(60, 50, -40)] [InlineData(-6000, 300, 6000)]
    public void Ship_and_target_are_both_in_the_picture_and_the_ship_does_not_cover_it(float x, float y, float z)
    {
        var target = new Vector3(x, y, z);
        var view = new TargetHoldCamera().Hold(Vector3.Zero, Vector3.Up, target, Radius, Frame);
        BothSeen(view, Vector3.Zero, target);
        var line = Vector3.Normalize(target - view.Eye);
        float along = Vector3.Dot(-view.Eye, line);
        Assert.True((view.Eye + line * along).Length() > Radius, "the ship covers the target");
    }

    [Fact]
    public void An_enemy_that_circles_the_ship_stays_in_the_picture_and_the_view_never_jumps()
    {
        var camera = new TargetHoldCamera();
        ExternalView? last = null;
        for (int i = 0; i < 1200; i++)
        {
            // Over both poles of the world, once round in 5 s, while the ship rolls.
            float t = i * Frame, a = t * MathF.Tau / 5f;
            var ship = new Vector3(100f * t, 0f, 0f);
            var target = ship + new Vector3(MathF.Sin(a) * 0.3f, MathF.Sin(a), MathF.Cos(a)) * 500f;
            var view = camera.Hold(ship, new Vector3(0f, MathF.Cos(t), MathF.Sin(t)), target, Radius, Frame);
            BothSeen(view, ship, target);
            if (last is { } before)
            {
                Assert.True(Vector3.Dot(Vector3.Normalize(view.LookAt - view.Eye), Vector3.Normalize(before.LookAt - before.Eye)) > 0.995f, $"the view jumps at {t:0.00}");
                Assert.True(Vector3.Dot(view.Up, before.Up) > 0.99f, $"the view rolls over at {t:0.00}");
            }
            last = view;
        }
    }

    [Fact]
    public void The_picture_comes_level_with_the_ship()
    {
        var camera = new TargetHoldCamera();
        var target = new Vector3(0f, 0f, -1000f);
        camera.Hold(Vector3.Zero, Vector3.Up, target, Radius, Frame);
        ExternalView view = default;
        for (int i = 0; i < 300; i++) view = camera.Hold(Vector3.Zero, Vector3.Down, target, Radius, Frame);
        Assert.True(view.Up.Y < -0.95f, $"up is {view.Up}");
        BothSeen(view, Vector3.Zero, target);
    }

    [Fact]
    public void Asking_again_in_the_same_picture_changes_nothing_and_a_target_inside_the_hull_is_no_error()
    {
        var camera = new TargetHoldCamera();
        var first = camera.Hold(Vector3.Zero, Vector3.Up, new Vector3(0f, 0f, -500f), Radius, Frame);
        Assert.Equal(first.Eye, camera.Hold(Vector3.Zero, Vector3.Up, new Vector3(500f, 0f, 0f), Radius, 0f).Eye);
        var inside = camera.Hold(Vector3.Zero, Vector3.Up, Vector3.Zero, Radius, Frame);
        Assert.True(float.IsFinite(inside.Eye.X + inside.LookAt.X + inside.Up.X));
        Assert.True(Vector3.Dot(Vector3.Normalize(inside.LookAt - inside.Eye), Vector3.Normalize(first.LookAt - first.Eye)) > 0.95f);
    }
}
