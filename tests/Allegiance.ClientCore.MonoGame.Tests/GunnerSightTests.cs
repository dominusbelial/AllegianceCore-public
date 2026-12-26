using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

public class GunnerSightTests
{
    [Fact]
    public void Each_press_goes_to_the_next_mount_and_then_back_to_the_pilot()
    {
        (short, short)[] crew = [(70, 3), (90, 2)];
        Assert.Equal((short)90, GunnerSight.Next(crew, -1));
        Assert.Equal((short)70, GunnerSight.Next(crew, 90));
        Assert.Null(GunnerSight.Next(crew, 70));
        Assert.Null(GunnerSight.Next([], -1));
    }

    [Fact]
    public void The_sight_follows_a_firing_turret_softly_and_rests_on_the_nose_when_it_is_silent()
    {
        var sight = new GunnerSight();
        Matrix ship = Matrix.Identity, left = Matrix.CreateRotationY(MathHelper.PiOver2), back = Matrix.CreateRotationY(MathHelper.Pi * 0.9f);
        Assert.True(Angle(sight.Follow(5, null, false, ship, 0.02f), ship) < 0.01f);   // it has not fired yet

        var first = sight.Follow(5, left, true, ship, 0.02f);
        Assert.InRange(Angle(first, ship), 0.05f, 0.6f);   // no jump
        for (int i = 0; i < 40; i++) first = sight.Follow(5, left, true, ship, 0.02f);
        Assert.True(Angle(first, left) < 0.05f);

        for (int i = 0; i < 500; i++) first = sight.Follow(5, left, true, ship, 0.02f);   // a steady aim is still an aim
        Assert.True(Angle(first, left) < 0.05f);

        // The gunner stops: the sight waits a moment, then turns to the nose.
        Matrix now = first;
        for (int i = 0; i < 100; i++) now = sight.Follow(5, left, false, ship, 0.02f);
        Assert.True(Angle(now, left) < 0.05f);
        for (int i = 0; i < 400; i++) now = sight.Follow(5, left, false, ship, 0.02f);
        Assert.True(Angle(now, ship) < 0.05f);

        now = sight.Follow(5, back, true, ship, 0.02f);
        for (int i = 0; i < 60; i++) now = sight.Follow(5, back, true, ship, 0.02f);
        Assert.True(Angle(now, back) < 0.05f);
        Assert.True(Angle(sight.Follow(6, null, false, ship, 0.02f), ship) < 0.01f);   // another gunner: at once
    }

    private static float Angle(Matrix a, Matrix b) => MathF.Acos(Math.Clamp(Vector3.Dot(a.Forward, b.Forward), -1f, 1f));
}
