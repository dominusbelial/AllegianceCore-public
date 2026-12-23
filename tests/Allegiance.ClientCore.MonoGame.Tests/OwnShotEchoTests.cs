using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.MonoGame.Flight;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// Pure-logic tests for the P462 <see cref="OwnShotEcho"/>: the client's own-shot
/// visual tracer, drawn without a round trip on native's weapon clock (P1162: first
/// shot one DtimeBurst after the press, then every DtimeBurst; the comparison with
/// the server's own <c>Weapon</c> is in <see cref="OwnShotClockParityTests"/>),
/// per-round physics (real projectile speed/lifespan, inherited velocity when not
/// absolute, bounded dispersion), the energy/ammo gate, and the server-echo
/// de-dup rule. No graphics device, no MonoGame types on the surface.
///
/// <para>Time vocabulary: cadence uses the seconds clock (<c>ctx.NowSeconds</c>);
/// the de-dup echo window and the per-round timestamp use the millisecond clock
/// (<c>ctx.NowLocalMs</c>). Tests advance both consistently.</para>
/// </summary>
public class OwnShotEchoTests
{
    private static readonly OwnShotFireState AllFire = new(ShipControlState.AllWeapons);

    private static OwnShotContext Ctx(
        double nowSec, long nowMs,
        float energyFrac = 1f, float ammoFrac = 1f,
        Vector3? vel = null) => new(
        new Vector3(0f, 0f, 0f),
        Orientation.Identity,          // forward (0,0,-1), up (0,1,0), right (1,0,0)
        vel ?? new Vector3(0f, 0f, 0f),
        energyFrac, ammoFrac, nowSec, nowMs);

    private static OwnShotWeapon W(
        int mount = 0, short typeId = 100, float dtimeBurst = 0.2f,
        float energyPerShot = 1f, short ammoPerShot = 0, float dispersion = 0f,
        float speed = 1000f, float lifespan = 2f, bool absoluteF = false,
        float minEnergyFrac = 0f, short singleShot = 1, short burst = 41) => new(
        mount, typeId, dtimeBurst, energyPerShot, ammoPerShot, dispersion,
        speed, lifespan, absoluteF, minEnergyFrac, singleShot, burst);

    private const double Frame = 1.0 / 64;   // exact in binary, so shot times are too

    /// <summary>Fly 64 fps frames over [from, to); returns the times of the shots.</summary>
    private static List<double> Fly(OwnShotEcho e, OwnShotWeapon[] w, double from, double to,
        Func<double, bool> trigger, float energy = 1f, float ammo = 1f)
    {
        var shots = new List<double>();
        for (double t = from; t < to; t += Frame)
            foreach (var _ in e.Update(w, trigger(t) ? AllFire : default, Ctx(t, (long)(t * 1000), energy, ammo)))
                shots.Add(t);
        return shots;
    }

    /// <summary>An echo whose trigger went down one burst ago: the next update at
    /// <paramref name="nowSec"/> fires.</summary>
    private static OwnShotEcho Due(OwnShotWeapon[] w, double nowSec = 0, long nowMs = 0)
    {
        var e = new OwnShotEcho();
        float burst = w.Max(x => x.DtimeBurst);
        Assert.Empty(e.Update(w, AllFire, Ctx(nowSec - burst, nowMs - (long)(burst * 1000))));
        return e;
    }

    // ── weapon clock (P1162) ──────────────────────────────────────────────

    [Fact]
    public void FirstShot_WaitsOneBurst_ThenCadence()
    {
        // weaponIGC.h:111 — Activate sets m_nextFire one dtimeBurst away.
        var w = new[] { W(dtimeBurst: 0.5f) };
        Assert.Equal([1.5, 2.0, 2.5], Fly(new OwnShotEcho(), w, 1.0, 2.9, _ => true));
    }

    [Fact]
    public void Tap_FiresExactlyOneShot_WhenItsBurstIsUp()
    {
        // weaponIGC.cpp:157,245,326-327 — the trigger is read when the shot is due.
        var w = new[] { W(dtimeBurst: 0.5f) };
        Assert.Equal([1.5], Fly(new OwnShotEcho(), w, 1.0, 5.0, t => t < 1.1).Select(t => Math.Round(t, 1)));
    }

    [Fact]
    public void PressAfterAPause_WaitsOneBurstAgain_AndReplaysNothing()
    {
        var w = new[] { W(dtimeBurst: 0.125f) };
        var shots = Fly(new OwnShotEcho(), w, 0, 11, t => t is < 1 or >= 10);
        // The weapon armed before the pause owes one shot, then disarms.
        Assert.DoesNotContain(shots, t => t is > 1.125 and < 10);
        var after = shots.Where(t => t >= 10).ToArray();
        Assert.Equal(after.Distinct(), after);
        Assert.InRange(after[0], 10.125 - Frame, 10.125);
    }

    [Fact]
    public void QuickRepress_CannotBeatTheCadence()
    {
        var w = new[] { W(dtimeBurst: 0.5f) };
        // Press, let go and press again inside one burst: still the first press's clock.
        Assert.Equal([0.5, 1.0], Fly(new OwnShotEcho(), w, 0, 1.2, t => t is < 0.1 or > 0.2));
    }

    [Fact]
    public void OneShotOwed_IsDroppedWhenTheGunOrTheShipIsGone()
    {
        var w = new[] { W(dtimeBurst: 0.25f) };
        var unmounted = Due(w);
        Assert.Empty(unmounted.Update([], default, Ctx(0, 0)));
        Assert.False(unmounted.AnyArmed);
        Assert.Empty(unmounted.Update(w, default, Ctx(0.1, 100)));

        // Docked for a while: Update did not run.
        var docked = Due(w);
        Assert.Empty(docked.Update(w, AllFire, Ctx(30, 30000)));
    }

    [Fact]
    public void SectorChange_ClearsRounds_ButAHeldTriggerKeepsItsClock()
    {
        var w = new[] { W(dtimeBurst: 0.5f) };
        var e = new OwnShotEcho();
        Assert.Equal([0.5], Fly(e, w, 0, 0.75, _ => true));
        e.ClearRounds();
        Assert.Empty(e.GetActiveRounds(750));
        Assert.Equal([1.0], Fly(e, w, 0.75, 1.25, _ => true));
    }

    // ── energy / ammo gate ────────────────────────────────────────────────

    [Fact]
    public void NoRounds_WhenEnergyCannotCoverShot()
    {
        // EnergyPerShot 5, effective max energy 10 → needs fraction >= 0.5.
        var w = new[] { W(energyPerShot: 5f, minEnergyFrac: 0.5f) };
        var e = Due(w);

        Assert.Empty(e.Update(w, AllFire, Ctx(0.0, 0, energyFrac: 0.25f)));
        // Still armed: fires as soon as it recovers to 0.6, once.
        Assert.Single(e.Update(w, AllFire, Ctx(0.01, 10, energyFrac: 0.6f)));
    }

    [Fact]
    public void NoRounds_WhenAmmoPoolEmpty()
    {
        var w = new[] { W(ammoPerShot: 1, minEnergyFrac: 0f) };   // ammo weapon, no energy cost
        var e = Due(w);

        Assert.Empty(e.Update(w, AllFire, Ctx(0.0, 0, ammoFrac: 0f)));
        Assert.Single(e.Update(w, AllFire, Ctx(0.02, 20, ammoFrac: 0.5f)));
    }

    // ── dispersion ────────────────────────────────────────────────────────

    [Fact]
    public void Dispersion_StaysWithinBounds()
    {
        var e = new OwnShotEcho();
        const float dispersion = 0.3f;                 // radians
        var w = new[] { W(dtimeBurst: 0.008f, dispersion: dispersion, speed: 100f) };
        var fwd = new Vector3(0f, 0f, -1f);            // identity forward

        double t = 0.0;
        long ms = 0;
        float maxAngularDeviation = 0f;
        int emitted = 0;
        for (int i = 0; i < 400; i++)
        {
            t += 0.009;                                 // step > DtimeBurst → fires most frames
            ms += 9;
            foreach (var r in e.Update(w, AllFire, Ctx(t, ms)))
            {
                emitted++;
                float dot = r.Forward.X * fwd.X + r.Forward.Y * fwd.Y + r.Forward.Z * fwd.Z;
                float angle = MathF.Acos(Math.Clamp(dot, -1f, 1f));
                maxAngularDeviation = MathF.Max(maxAngularDeviation, angle);
            }
        }

        Assert.True(emitted >= 300, $"expected a healthy burst sample, got {emitted}");
        // Every shot stays inside the dispersion cone (tiny margin for fp).
        Assert.True(maxAngularDeviation <= dispersion * 1.05f,
            $"max deviation {maxAngularDeviation} exceeded dispersion {dispersion}");
        // And the scatter is real (not a dead-on beam).
        Assert.True(maxAngularDeviation > dispersion * 0.5f,
            $"dispersion produced no real scatter (max {maxAngularDeviation})");
    }

    // ── inherited velocity ────────────────────────────────────────────────

    [Fact]
    public void InheritsLauncherVelocity_WhenNotAbsolute()
    {
        var shipVel = new Vector3(0f, 0f, -5f);   // drifting forward

        // Absolute projectile: only speed * forward.
        var wAbs = new[] { W(speed: 100f, absoluteF: true) };
        var abs = Due(wAbs);
        var rAbs = abs.Update(wAbs, AllFire, Ctx(0.0, 0, vel: shipVel)).Single();
        Assert.Equal(new Vector3(0f, 0f, -100f), rAbs.Velocity);

        // Relative projectile: speed * forward + ship velocity.
        var wRel = new[] { W(speed: 100f, absoluteF: false) };
        var rel = Due(wRel);
        var rRel = rel.Update(wRel, AllFire, Ctx(0.0, 0, vel: shipVel)).Single();
        Assert.Equal(new Vector3(0f, 0f, -105f), rRel.Velocity);
    }

    // ── server-echo de-dup rule ───────────────────────────────────────────

    [Fact]
    public void Dedup_OwnEcho_IsDropped()
    {
        var w = new[] { W(typeId: 7) };
        var e = Due(w, 0.0, 1000);
        Assert.Single(e.Update(w, AllFire, Ctx(0.0, 1000)));
        // Echo arrives 100 ms later, same type, spawned at our position → drop.
        Assert.True(e.ShouldDropServerEcho(7, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f), 1100));
    }

    [Fact]
    public void Dedup_ForeignRound_IsKept()
    {
        var w = new[] { W(typeId: 7) };
        var e = Due(w, 0.0, 1000);
        Assert.Single(e.Update(w, AllFire, Ctx(0.0, 1000)));

        // Different type → not our echo → keep.
        Assert.False(e.ShouldDropServerEcho(8, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f), 1100));
        // Same type but spawned >150 units from our position → not our muzzle → keep.
        Assert.False(e.ShouldDropServerEcho(7, new Vector3(0f, 0f, 300f), new Vector3(0f, 0f, 0f), 1100));
    }

    [Fact]
    public void Dedup_RoundOutsideEchoWindow_IsKept()
    {
        var w = new[] { W(typeId: 7) };
        var e = Due(w, 0.0, 1000);
        Assert.Single(e.Update(w, AllFire, Ctx(0.0, 1000)));
        e.Disarm();   // no further shot of ours is coming
        long last = 1000 + OwnShotEcho.EchoWindowMs;
        Assert.True(e.ShouldDropServerEcho(7, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f), last));
        Assert.False(e.ShouldDropServerEcho(7, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f), last + 1));
    }

    [Fact]
    public void Dedup_ServerATickAhead_IsDrawnOnce_AtOnce()
    {
        // On a short connection the server's round can arrive just before ours is due.
        var at = new Vector3(0f, 0f, 0f);
        var w = new[] { W(mount: 0, typeId: 7, dtimeBurst: 0.5f), W(mount: 1, typeId: 7, dtimeBurst: 0.5f) };
        var e = new OwnShotEcho();
        Fly(e, w, 1.0, 1.47, _ => true);
        Assert.True(e.ShouldDropServerEcho(7, at, at, 1470));    // one per gun
        Assert.True(e.ShouldDropServerEcho(7, at, at, 1470));
        Assert.False(e.ShouldDropServerEcho(7, at, at, 1470));   // a third shot is not ours to draw
        // Both on the next frame, even with an older "no energy" reading; then the cadence from there.
        Assert.Equal(2, e.Update(w, AllFire, Ctx(1.48, 1480, energyFrac: 0f)).Count);
        Assert.Empty(e.Update(w, AllFire, Ctx(1.6, 1600)));
        Assert.Empty(e.Update(w, AllFire, Ctx(1.9, 1900)));
        Assert.Equal(2, e.Update(w, AllFire, Ctx(1.98, 1980)).Count);

        // A round long before our shot is due is some other disagreement: keep the server's.
        var early = new OwnShotEcho();
        Fly(early, w, 1.0, 1.2, _ => true);
        Assert.False(early.ShouldDropServerEcho(7, at, at, 1200));
    }

    [Fact]
    public void Dedup_UnmatchedRound_FallsBackToServerCopy()
    {
        var e = new OwnShotEcho();
        // No local round was emitted (e.g. energy/ammo gate blocked, or the
        // window lapsed) → the server echo is NOT dropped and renders as-is.
        Assert.False(e.ShouldDropServerEcho(7, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f), 0));
    }

    /// <summary>P465c — the local tracer leaves the mount's hardpoint frame
    /// (ship position + muzzle offset × orientation), not the ship centre, so
    /// the client's own-shot echo matches where the server's real round spawns.</summary>
    [Fact]
    public void LocalRound_SpawnsAtMuzzleOffset_NotShipCentre()
    {
        var w = new OwnShotWeapon(
            MountId: 0, ProjectileTypeId: 100, DtimeBurst: 0.2f, EnergyPerShot: 1f,
            CAmmoPerShot: 0, Dispersion: 0f, ProjectileSpeed: 1000f, ProjectileLifespan: 2f,
            AbsoluteF: false, MinEnergyFraction: 0f, SingleShotSoundId: 1, BurstSoundId: 41,
            MuzzleOffset: new Vector3(10f, 0f, 0f));
        var e = Due([w]);
        var rounds = e.Update(new[] { w }, AllFire, Ctx(0.0, 0));
        var r = Assert.Single(rounds);
        // Ctx position (0,0,0), identity orientation → spawn at offset (10,0,0).
        Assert.Equal(new Vector3(10f, 0f, 0f), r.Position);
        // And the muzzle shift does not disturb the de-dup (matches by type +
        // proximity radius + window, not exact position).
        Assert.True(e.ShouldDropServerEcho(100, new Vector3(10f, 0f, 0f), new Vector3(0f, 0f, 0f), 100));
    }
}
