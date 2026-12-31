using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>F2H — the player's hand on the director's camera, and a director that stays with what it films.</summary>
public sealed class F2HDirectorHandTests
{
    private const double Dt = 1.0 / 60;

    private static DirectorSnapshot Flying(Vector3 own, bool changed = false) =>
        new([], own, changed, false) { Pilot = new(Vector3.Backward, null, "") };

    private static Vector3 Eye(Director d, Vector3 own, int frames = 1, bool changed = false)
    {
        Vector3 eye = default;
        for (int i = 0; i < frames; i++) eye = d.Update(Dt, Flying(own, changed && i == 0), Vector3.Backward, 10f, 20f, 16f / 9).Eye;
        return eye;
    }

    [Fact]
    public void The_shot_the_player_made_stays_and_rides_along()
    {
        var d = new Director(5);
        Eye(d, default, 60);
        d.Turn(200, 0);
        Assert.True(d.Held);
        var set = Eye(d, default, 120);
        int shots = d.ShotChanges;
        var own = Vector3.Zero;
        for (int i = 0; i < 60 * 30; i++) { own += new Vector3(3, 0, 0); var eye = Eye(d, own); Assert.True((eye - own - set).Length() < 0.5f); }
        Assert.Equal(shots, d.ShotChanges);
    }

    [Fact]
    public void Taking_hold_does_not_jump_and_a_nudge_is_nothing()
    {
        var d = new Director(5);
        var before = Eye(d, default, 60);
        d.Turn(3, 3);
        Assert.False(d.Held);
        d.Turn(20, 0);
        Assert.True((Eye(d, default) - before).Length() < 5f);
    }

    [Fact]
    public void The_wheel_comes_nearer_but_not_into_the_ship()
    {
        var d = new Director(5);
        float far = Eye(d, default, 60).Length();
        d.Zoom(3);
        float near = Eye(d, default, 120).Length();
        Assert.True(near < far * 0.8f);
        d.Zoom(200);
        Assert.InRange(Eye(d, default, 240).Length(), 15f, 17f);
        d.Zoom(-1000);
        Assert.InRange(Eye(d, default, 600).Length(), 3000f, 4001f);
    }

    [Fact]
    public void It_holds_through_an_aleph_and_gives_the_camera_back()
    {
        var d = new Director(5);
        Eye(d, default, 60);
        d.Turn(200, 40);
        var set = Eye(d, default, 120);
        var there = new Vector3(90000, 0, 0);
        Assert.True((Eye(d, there, changed: true) - there - set).Length() < 1f);
        int shots = d.ShotChanges;
        d.LetGo();
        Assert.False(d.Held);
        Eye(d, there, 2);
        Assert.Equal(shots + 1, d.ShotChanges);
    }

    [Fact]
    public void The_director_stays_with_its_ship_when_others_come_and_go()
    {
        var d = new Director(3);
        DirectorSubject Ship(int id, float x) => new(new(x, 0, 0), SubjectCategory.Ship, 20f, $"s{id}") { Key = id };
        List<DirectorSubject> all = [Ship(1, 1000), Ship(2, 2000), Ship(3, 3000)];
        void Step(IReadOnlyList<DirectorSubject> s) => d.Update(Dt, new(s, default, false, false), Vector3.Backward, 10f, 20f, 16f / 9);
        Step(all);
        long filmed = all[d.SubjectIndex].Key;
        var turned = all.AsEnumerable().Reverse().Prepend(Ship(9, -500)).ToList();
        Step(turned);
        Assert.Equal(filmed, turned[d.SubjectIndex].Key);
        int shots = d.ShotChanges;
        Step([.. turned.Where(s => s.Key != filmed)]);
        Assert.Equal(shots + 1, d.ShotChanges);
    }

    private static (Vector3 Eye, Matrix View, Matrix Lens) Step(Director d, Vector3 own, Vector3? subject = null)
    {
        var snap = new DirectorSnapshot([], own, false, false) { Pilot = new(Vector3.Backward, subject, "") };
        var (view, lens, eye, _) = d.Update(Dt, snap, Vector3.Backward, 10f, 20f, 16f / 9);
        return (eye, view, lens);
    }

    /// <summary>Where it is in the picture: 0,0 is the middle, 1 the edge.</summary>
    private static Vector2 Seen((Vector3 Eye, Matrix View, Matrix Lens) shot, Vector3 at)
    {
        var p = Vector4.Transform(new Vector4(at - shot.Eye, 1f), shot.View * shot.Lens);
        Assert.True(p.W > 0f, "behind the camera");
        return new(p.X / p.W, p.Y / p.W);
    }

    [Theory]
    [InlineData(1, 0, 0)] [InlineData(0, 1, 0)] [InlineData(0, 0, 1)] [InlineData(0, 0, -1)]
    public void The_keys_move_the_camera_and_the_ship_stays_in_the_middle(int around, int higher, int nearer)
    {
        var d = new Director(5);
        var before = Eye(d, default, 60);
        Vector3 own = default;
        for (int i = 0; i < 60; i++) { d.Fly(around, higher, nearer); Step(d, own += new Vector3(2, 0, 0)); }
        (Vector3 Eye, Matrix View, Matrix Lens) shot = default;
        for (int i = 0; i < 240; i++) { d.Fly(0, 0, 0); shot = Step(d, own += new Vector3(2, 0, 0)); }
        var now = shot.Eye - own;
        Assert.True(Seen(shot, own).Length() < 0.02f);
        if (nearer != 0) Assert.Equal(nearer, Math.Sign(before.Length() - now.Length()));
        else Assert.InRange(now.Length(), before.Length() * 0.9f, before.Length() * 1.1f);
        if (higher != 0) Assert.True(now.Y > before.Y + 5f);
        Assert.True((now - before).Length() > 10f);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Q_and_E_tilt_the_picture_and_nothing_else(int tilt)
    {
        var d = new Director(1);
        (Matrix View, Matrix Proj, Vector3 Eye, bool) Turn(float with)
        {
            d.Fly(0, 0, 0, with);
            return d.Update(1 / 60f, new([], default, false, false) { Pilot = new(Vector3.Backward, null, "") }, Vector3.Backward, 10f, 20f, 16f / 9);
        }
        static Vector3 Right(Matrix view) => new(view.M11, view.M21, view.M31);
        Turn(0); d.Fly(0, 0, 0, tilt);
        for (int i = 0; i < 180; i++) Turn(0);
        var before = Turn(0);
        for (int i = 0; i < 60; i++) Turn(tilt);
        for (int i = 0; i < 180; i++) Turn(0);
        var after = Turn(0);
        Assert.True(d.Held);
        Assert.InRange((after.Eye - before.Eye).Length(), 0f, 0.5f);
        float lean = MathHelper.ToDegrees(MathF.Asin(Right(after.View).Y));
        Assert.InRange(-tilt * lean, 25f, 65f);                       // the right side of the camera goes down with E
        Assert.InRange((Turn(0).View.Up - after.View.Up).Length(), 0f, 0.01f);   // and stays
        d.LetGo();
        for (int i = 0; i < 240; i++) after = Turn(0);
        Assert.InRange(MathF.Abs(Right(after.View).Y), 0f, 0.05f);
    }

    [Fact]
    public void Resting_keys_leave_the_camera_to_the_director()
    {
        var d = new Director(5);
        for (int i = 0; i < 600; i++) { d.Fly(0, 0, 0); Step(d, default); }
        Assert.False(d.Held);
    }

    [Fact]
    public void Staying_in_its_place_it_turns_after_the_ship_and_joins_it_when_that_is_gone()
    {
        var d = new Director(5);
        Eye(d, default, 60);
        d.NextShot(); Eye(d, default, 60); d.NextShot();
        Assert.Equal(HandShot.Stay, d.Shot);
        var stands = Step(d, default).Eye;
        Vector3 own = default;
        for (int i = 0; i < 300; i++)
        {
            var shot = Step(d, own += new Vector3(3, 0, 0));
            Assert.True((shot.Eye - stands).Length() < 0.5f);
        }
        for (int i = 0; i < 2400; i++) Step(d, own += new Vector3(3, 0, 0));
        Assert.Equal(HandShot.Ride, d.Shot);
        Assert.True((Step(d, own).Eye - own).Length() < 200f);
    }

    [Fact]
    public void Both_the_ship_and_its_target_are_in_the_picture()
    {
        var d = new Director(5);
        Eye(d, default, 60);
        for (int i = 0; i < 3; i++) { d.NextShot(); Eye(d, default); }
        Assert.Equal(HandShot.Both, d.Shot);
        foreach (var there in new Vector3[] { new(800, 0, 0), new(0, 300, -900), new(-500, -400, 200) })
        {
            (Vector3 Eye, Matrix View, Matrix Lens) shot = default;
            for (int i = 0; i < 300; i++) shot = Step(d, default, there);
            foreach (var at in new[] { Vector3.Zero, there })
            {
                var seen = Seen(shot, at);
                Assert.InRange(seen.X, -0.95f, 0.95f);
                Assert.InRange(seen.Y, -0.95f, 0.95f);
            }
        }
    }

    [Fact]
    public void The_fourth_shot_circles_and_then_it_rides_again()
    {
        var d = new Director(5);
        Eye(d, default, 60);
        for (int i = 0; i < 4; i++) { d.NextShot(); Eye(d, default); }
        Assert.Equal(HandShot.Circle, d.Shot);
        Assert.True((Eye(d, default, 300) - Eye(d, default, 300)).Length() > 10f);
        d.NextShot();
        Assert.Equal(HandShot.Ride, d.Shot);
    }

    [Fact]
    public void The_lens_shows_the_ship_larger_without_moving_and_goes_back_with_the_camera()
    {
        var d = new Director(5);
        Eye(d, default, 60);
        d.NextShot();
        Eye(d, default, 120);
        var (eye, _, wide) = Step(d, default);
        d.TurnLens(8);
        Eye(d, default, 120);
        var (after, _, close) = Step(d, default);
        Assert.True((after - eye).Length() < 0.5f);
        Assert.True(close.M22 > wide.M22 * 2.5f);
        d.LetGo();
        Assert.Equal(wide.M22, Step(d, default).Lens.M22, 3);
    }

    [Fact]
    public void A_button_that_turned_the_camera_does_not_fire_when_the_view_ends_under_it()
    {
        static MouseState Mouse(bool left, bool right = false) => new(5, 6, 7, left ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
            right ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released);
        Game1.FilmButtons kept = default;
        Game1.WithoutFilmButtons(Mouse(true), films: true, ref kept);
        for (int frame = 0; frame < 3; frame++)
        {
            var seen = Game1.WithoutFilmButtons(Mouse(true, right: frame > 0), films: false, ref kept);
            Assert.Equal(ButtonState.Released, seen.LeftButton);
            Assert.Equal(frame > 0 ? ButtonState.Pressed : ButtonState.Released, seen.RightButton);   // a new press counts
            Assert.Equal((5, 6, 7), (seen.X, seen.Y, seen.ScrollWheelValue));
        }
        Assert.Equal(ButtonState.Released, Game1.WithoutFilmButtons(Mouse(false), films: false, ref kept).LeftButton);
        Assert.Equal(ButtonState.Pressed, Game1.WithoutFilmButtons(Mouse(true), films: false, ref kept).LeftButton);   // let go once: the trigger again
    }

    [Fact]
    public void The_line_is_never_longer_than_the_one_its_place_was_made_for()
    {
        int room = Game1.AiPilotLine("Alt + P").Length;
        Assert.True(Game1.FilmHint.Length <= room);
        Assert.True(Game1.FilmHintDrag.Length <= room);
        foreach (var shot in Enum.GetValues<HandShot>()) Assert.True(Game1.FilmLine(shot).Length <= room, Game1.FilmLine(shot));
    }

    [Fact]
    public void Every_camera_key_is_one_that_flies_the_ship()
    {
        foreach (var film in Game1.FilmActions) Assert.Contains(film.Action, MonoGame.Flight.AiPilotTakeover.FlightActions);
    }
}
