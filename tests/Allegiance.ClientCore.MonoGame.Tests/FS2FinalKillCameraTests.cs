using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>FS2 — the camera of a ship's end: shooter, missile, victim, and far enough away for the whole fireball.</summary>
public sealed class FS2FinalKillCameraTests
{
    private const float Fire = 35f;
    private static readonly Vector3 Speed = new(90f, 0f, 20f);
    private static Vector3 Prey(double t) => new Vector3(100f, 50f, -300f) + Speed * (float)t;

    private static IEnumerable<(double Time, FinalShotCamera.Part Part, (Vector3 Eye, Vector3 LookAt) View)> Film(FinalKillCamera camera, float radius, bool shooter, bool missile)
    {
        for (double t = -FinalShotCamera.Before; t < FinalShotCamera.After; t += 1 / 60.0)
        {
            Vector3 from = new(100f, 50f, 900f);
            Vector3? round = missile && t is > -4 and < -1 ? from + (Prey(t) - from) * (float)((t + 4) / 4) : null;
            var view = camera.Step(t, 1 / 60f, new(Prey(t), radius, shooter ? from : null, 20f, round));
            yield return (t, camera.Now, (view.Eye, view.LookAt));
        }
    }

    [Fact]
    public void It_goes_from_the_shooter_to_the_missile_to_the_ship_that_is_hit()
    {
        var parts = new List<FinalShotCamera.Part>();
        foreach (var (_, part, view) in Film(new(Fire), 12f, shooter: true, missile: true))
        {
            Assert.True(float.IsFinite(view.Eye.X + view.LookAt.Y) && Vector3.Distance(view.Eye, view.LookAt) > 1f);
            if (parts.Count == 0 || parts[^1] != part) parts.Add(part);
        }
        Assert.Equal([FinalShotCamera.Part.Ship, FinalShotCamera.Part.Missile, FinalShotCamera.Part.Base], parts);
    }

    [Fact]
    public void Without_a_shooter_the_victim_is_filmed_from_the_start()
        => Assert.All(Film(new(Fire), 12f, shooter: false, missile: false), f => Assert.Equal(FinalShotCamera.Part.Base, f.Part));

    /// <summary>The explosion must be seen, not only the moment before: in the middle, and whole.</summary>
    [Theory]
    [InlineData(5f, 35f)]     // a pod
    [InlineData(40f, 35f)]    // a bomber
    [InlineData(90f, 165f)]   // a capital ship
    public void The_fireball_is_in_the_middle_and_fits_in_the_picture(float radius, float fire)
    {
        double half = Math.Tan(MathHelper.ToRadians(ExternalCameras.DefaultFovDegrees) / 2);
        foreach (var (time, _, view) in Film(new(fire), radius, shooter: true, missile: true).Where(f => f.Time > 0.6))
        {
            Assert.Equal(0f, Vector3.Distance(view.LookAt, Prey(time)), 2);
            double share = fire * 1.6 / (Vector3.Distance(view.Eye, view.LookAt) * half);   // the clouds drift apart to about this
            Assert.InRange(share, 0.1, 0.95);
        }
    }

    [Fact]
    public void The_last_picture_does_not_jump()
    {
        Vector3? last = null;
        foreach (var (time, _, view) in Film(new(Fire), 12f, shooter: true, missile: true).Where(f => f.Time > FinalShotCamera.BaseFrom + 0.05))
        {
            var seen = view.Eye - Prey(time);
            if (last is { } was) Assert.True(Vector3.Distance(seen, was) < 12f, $"{time:0.00}: {Vector3.Distance(seen, was)}");
            last = seen;
        }
    }
}
