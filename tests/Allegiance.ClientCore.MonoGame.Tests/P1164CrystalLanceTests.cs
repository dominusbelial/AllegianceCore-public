using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>P1164 — the Crystal Lance beam: anchored at the firing ship, one shot per press, a dart when the
/// trigger is let go, and a drain with a flash when the round ends.</summary>
public class P1164CrystalLanceTests
{
    private const float Speed = 625f, Dt = 1f / 60f;
    private static readonly Vector3 Red = new(1f, 0.04f, 0f), Forward = new(0f, 0f, -1f);

    private Vector3 _shipAt;
    private Matrix _shipRotation = Matrix.Identity;

    private bool Ship(short id, out Vector3 position, out Matrix rotation)
    {
        (position, rotation) = (_shipAt, _shipRotation);
        return id == 7;
    }

    /// <summary>Report the round as it is <paramref name="age"/> seconds after leaving <paramref name="muzzle"/>.</summary>
    private static void Fly(CrystalLanceBeams beams, Vector3 muzzle, float age, bool own = true, long received = 0, short launcher = 7)
        => Assert.True(beams.Capture(new LanceRoundKey(new SimVec(muzzle.X, muzzle.Y, muzzle.Z), 1010, received, launcher),
            muzzle + Forward * Speed * age, Forward * Speed, age, Red, own));

    private static void Near(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) < 0.01f, $"expected {expected}, got {actual}");

    [Fact]
    public void Beam_runs_from_the_moving_turning_ship_to_the_round()
    {
        var beams = new CrystalLanceBeams();
        var muzzle = new Vector3(2f, 0f, -3f);
        Fly(beams, muzzle, 0.1f);
        beams.Advance(Dt, Ship);
        Near(muzzle, Assert.Single(beams.Beams).Tail);
        Near(muzzle + Forward * 62.5f, beams.Beams[0].Head);
        Near(muzzle, Assert.Single(beams.Glints).Position);

        _shipAt = new Vector3(10f, 5f, 0f);
        _shipRotation = Matrix.CreateRotationY(MathHelper.PiOver2);
        Fly(beams, muzzle, 0.4f);
        beams.Advance(Dt, Ship);
        Near(_shipAt + Vector3.Transform(muzzle, _shipRotation), Assert.Single(beams.Beams).Tail);
        Near(muzzle + Forward * 250f, beams.Beams[0].Head);   // the round itself never bends
    }

    /// <summary>P1189 — a Cure Lance's beam is the same beam; only its light is cold.</summary>
    [Fact]
    public void A_blue_beam_differs_only_in_colour()
    {
        var blue = new Vector3(0.08f, 0.4f, 1f);
        CrystalLanceBeams Shoot(Vector3 color)
        {
            var beams = new CrystalLanceBeams();
            for (float age = 0.1f; age < 0.3f; age += Dt)
            {
                beams.Capture(new LanceRoundKey(default, 1011, 0, 7), Forward * Speed * age, Forward * Speed, age, color, true);
                beams.Advance(Dt, Ship);
            }
            return beams;
        }
        var (red, cold) = (Shoot(Red), Shoot(blue));
        Assert.Equal(red.Beams.Select(b => b with { Color = blue }), cold.Beams);
        Assert.Equal(red.Glints.Select(g => g with { Color = default }), cold.Glints.Select(g => g with { Color = default }));
        Assert.Equal(Red + new Vector3(0f, 0.3f, 0.12f), red.Glints[0].Color);
        Assert.True(cold.Glints[0].Color.Z > cold.Glints[0].Color.X);
        Assert.True(CrystalLanceBeams.IsBlue(blue) && !CrystalLanceBeams.IsBlue(Red));
    }

    // The server keeps one ship update per tick, so a single one is not enough to carry a press or its release.
    [Fact]
    public void Ship_updates_repeat_only_around_a_Lance_press()
    {
        var beams = new CrystalLanceBeams();
        beams.GateTrigger(true, 1.0);
        Assert.False(beams.WantsUpdate(1.0));            // no Lance reached yet
        beams.Armed(0, null, 0.5f, 1.0);
        int pressed = 0, released = 0;
        for (int ms = 1000; ms < 3000; ms += 10)
        {
            bool fire = beams.GateTrigger(true, ms / 1000.0);
            if (beams.WantsUpdate(ms / 1000.0)) _ = fire ? pressed++ : released++;
        }
        Assert.InRange(pressed, 3, 4);
        Assert.InRange(released, 3, 4);
    }

    [Fact]
    public void A_slow_frame_makes_the_press_last_until_two_updates_carried_it()
    {
        var beams = new CrystalLanceBeams();
        beams.GateTrigger(true, 1.0);
        beams.Armed(0, null, 0.5f, 1.0);
        Assert.True(beams.WantsUpdate(1.0));
        Assert.True(beams.GateTrigger(false, 1.28));     // one update so far
        Assert.True(beams.WantsUpdate(1.28));
        Assert.False(beams.GateTrigger(false, 1.30));
        Assert.True(beams.WantsUpdate(1.34));            // the release

        beams.GateTrigger(true, 2.0);
        beams.Armed(0, null, 0.5f, 2.0);
        Assert.True(beams.GateTrigger(true, 2.34));
        Assert.False(beams.GateTrigger(true, 2.36));     // never so long that a second volley follows
    }

    [Fact]
    public void A_quick_click_is_still_sent_long_enough_to_arm()
    {
        var beams = new CrystalLanceBeams();
        beams.GateTrigger(true, 5.0);
        beams.Armed(0, null, 0.5f, 5.0);
        beams.WantsUpdate(5.0);
        Assert.True(beams.GateTrigger(false, 5.05));
        beams.WantsUpdate(5.06);
        Assert.True(beams.GateTrigger(false, 5.16));
        Assert.False(beams.GateTrigger(false, 5.21));
        Assert.True(beams.GateTrigger(true, 5.3));
    }

    [Fact]
    public void A_press_that_reaches_a_Lance_is_let_go_before_the_shot_and_the_next_press_starts_again()
    {
        var beams = new CrystalLanceBeams();
        Assert.True(beams.GateTrigger(true, 10.0));
        beams.Armed(0, null, 0.5f, 10.0);
        beams.WantsUpdate(10.0);
        Assert.True(beams.GateTrigger(true, 10.16));
        beams.WantsUpdate(10.16);
        beams.Armed(0, null, 0.5f, 10.16);               // reported every frame; the first one counts
        Assert.False(beams.GateTrigger(true, 10.21));
        beams.Reset();                                   // a warp is not a new press
        Assert.False(beams.GateTrigger(true, 30.0));

        Assert.False(beams.GateTrigger(false, 30.1));
        Assert.True(beams.GateTrigger(true, 30.2));
    }

    [Fact]
    public void Other_guns_keep_firing_while_the_key_is_held()
    {
        var beams = new CrystalLanceBeams();
        for (double t = 0; t < 10; t += 0.25) Assert.True(beams.GateTrigger(true, t));
    }

    [Fact]
    public void A_shot_that_leaves_after_a_quick_click_keeps_its_full_beam()
    {
        var beams = new CrystalLanceBeams();
        beams.GateTrigger(true, 0);
        beams.GateTrigger(false, 0.1);
        Fly(beams, Vector3.Zero, 0.4f);
        beams.GateTrigger(false, 0.6);
        beams.Advance(Dt, Ship);
        var beam = Assert.Single(beams.Beams);
        Assert.Equal(250f, Vector3.Distance(beam.Tail, beam.Head), 0.1f);
    }

    [Fact]
    public void A_ship_standing_still_gets_a_second_beam_from_the_same_point()
    {
        var beams = new CrystalLanceBeams();
        Fly(beams, Vector3.Zero, 0.6f, received: 100);
        Fly(beams, Vector3.Zero, 0f, received: 700);
        beams.Advance(Dt, Ship);
        Assert.Single(beams.Beams, b => Vector3.Distance(b.Head, Forward * 375f) < 0.01f);
        Assert.Equal(2, beams.Glints.Count);
    }

    [Fact]
    public void Letting_go_turns_our_beam_into_a_dart_and_leaves_others_alone()
    {
        var beams = new CrystalLanceBeams();
        for (int i = 0; i <= 30; i++)
        {
            beams.GateTrigger(i < 15, i * Dt);
            Fly(beams, Vector3.Zero, i * Dt, own: true);
            Fly(beams, Vector3.Zero, i * Dt, own: false, received: 1);
            beams.Advance(Dt, Ship);
        }
        var lengths = beams.Beams.Select(b => Vector3.Distance(b.Tail, b.Head)).Order().ToArray();
        Assert.Equal(2, lengths.Length);
        Assert.InRange(lengths[0], CrystalLanceBeams.DartLength - 0.1f, CrystalLanceBeams.DartLength + Speed * Dt);
        Assert.Equal(312.5f, lengths[1], 0.1f);
        Assert.Single(beams.Glints);                // the freed beam no longer lights its muzzle
    }

    [Fact]
    public void An_ended_round_drains_into_its_last_point_with_one_flash()
    {
        var beams = new CrystalLanceBeams();
        Fly(beams, Vector3.Zero, 0.8f);             // 500 units
        beams.Advance(Dt, Ship);
        beams.Advance(Dt, Ship);
        var beam = Assert.Single(beams.Beams);
        Near(Forward * 500f, beam.Head);
        Assert.Equal(500f - CrystalLanceBeams.DrainSpeed * Dt, Vector3.Distance(beam.Tail, beam.Head), 0.1f);
        Near(Forward * 500f, Assert.Single(beams.Glints).Position);

        for (int i = 0; i < 20; i++) beams.Advance(Dt, Ship);
        Assert.Empty(beams.Beams);
        Assert.Empty(beams.Glints);
    }

    [Fact]
    public void A_new_view_drops_every_beam_and_flash()
    {
        var pools = new FlightEffectPools();
        pools.BeginView(1, 1);
        Fly(pools.CrystalLance, Vector3.Zero, 0.1f);
        pools.CrystalLance.Advance(Dt, Ship);
        pools.BeginView(2, 5);
        pools.CrystalLance.Advance(Dt, Ship);
        Assert.Empty(pools.CrystalLance.Beams);
        Assert.Empty(pools.CrystalLance.Glints);
    }

    [Fact]
    public void Our_beams_start_at_the_guns_although_the_ship_has_flown_on()
    {
        var beams = new CrystalLanceBeams();
        Vector3 left = new(-2.4f, 0f, -6f), right = new(2.4f, 0f, -6f);
        beams.GateTrigger(true, 0);
        beams.Armed(0, right, 0.5f, 0);
        beams.Armed(2, left, 0.5f, 0);
        _shipAt = Forward * 9f + new Vector3(3f, 0f, 0f);       // moved ahead and sideways since the server fired
        Fly(beams, left, 0f);
        Fly(beams, right, 0f);
        beams.Advance(Dt, Ship);
        var tails = beams.Beams.Select(b => b.Tail - _shipAt).OrderBy(v => v.X).ToArray();
        Near(left, tails[0]);
        Near(right, tails[1]);
    }

    // The cockpit cabin makes room for other ships' beams, never for our own.
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void A_beam_says_whose_it_is(bool own)
    {
        var beams = new CrystalLanceBeams();
        Fly(beams, Vector3.Zero, 0.1f, own);
        beams.Advance(Dt, Ship);
        Assert.Equal(own, Assert.Single(beams.Beams).Own);
    }
}
