using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Flight;

/// <summary>
/// One mounted weapon on the local ship, resolved against the loaded static
/// core (P462). The P462 echo is pure visual — it never affects damage, energy,
/// or ammo (those all stay server-authoritative). This is the minimal set of
/// fields the local tracer needs to reproduce the server's real round: the
/// weapon's cadence and energy/ammo cost, and its projectile's real speed /
/// lifespan / absolute-ness / dispersion.
/// </summary>
/// <param name="MountId">The fixed mount/hardpoint id this weapon occupies.</param>
/// <param name="ProjectileTypeId">The projectile type this weapon fires
/// (<c>DataWeaponTypeIGC.projectileTypeID</c>).</param>
/// <param name="DtimeBurst">Seconds between shots in a burst
/// (<c>GetDtBurst()</c> = <c>DataWeaponTypeIGC.dtimeBurst</c>).</param>
/// <param name="EnergyPerShot">Energy the weapon consumes per shot
/// (<c>dataWeapon.energyPerShot</c>).</param>
/// <param name="CAmmoPerShot">Ammo the weapon consumes per shot; 0 for an
/// energy weapon that never touches the magazine.</param>
/// <param name="Dispersion">Maximum random angular scatter of a shot around the
/// forward heading (<c>dataWeapon.dispersion</c>).</param>
/// <param name="ProjectileSpeed">The fired projectile's real speed
/// (<c>DataProjectileTypeIGC.speed</c>).</param>
/// <param name="ProjectileLifespan">The fired projectile's real lifespan in
/// seconds (<c>DataProjectileTypeIGC.lifespan</c>).</param>
/// <param name="AbsoluteF">True when the projectile ignores the launcher's
/// velocity (<c>DataProjectileTypeIGC.bAbsoluteF</c>).</param>
/// <param name="MinEnergyFraction">The floor the ship's last-known energy
/// <em>fraction</em> must clear for this weapon to fire — i.e.
/// <c>EnergyPerShot / effectiveMaxEnergy</c>, translated to the 0..1 wire
/// fraction by the caller (which owns the hull + side-GA resolution). 0 when
/// the weapon consumes no energy or the ship's max energy is unknowable, so the
/// gate is skipped.</param>
public readonly record struct OwnShotWeapon(
    int MountId,
    short ProjectileTypeId,
    float DtimeBurst,
    float EnergyPerShot,
    short CAmmoPerShot,
    float Dispersion,
    float ProjectileSpeed,
    float ProjectileLifespan,
    bool AbsoluteF,
    float MinEnergyFraction,
    // P465 — the weapon part's sound ids, carried so each emitted round (and the
    // per-mount burst loop) can play the right per-weapon wave via WeaponSoundMap.
    short SingleShotSoundId,
    short BurstSoundId,
    // P465c — the mount's weapon-muzzle (hardpoint) offset in the ship's local
    // frame, from the hull's real .cvh (HullWeaponPositions.Compute), so the
    // local tracer leaves the same gun the server's real round leaves. Zero
    // when the hull's .cvh is unavailable client-side (historic ship-centre).
    Vector3 MuzzleOffset = default);

/// <summary>
/// The per-frame fire selection the local pilot is actually sending to the
/// server this frame — the <c>stateM</c> fire bits (<c>AllWeapons</c>, or
/// <c>OneWeapon | SelectedWeaponMask</c>) exactly as <c>Weapon.IsWeaponSelected</c>
/// (<c>Weapon.cs:397-401</c>) reads them. 0 when the autopilot is driving
/// (which sends no fire) or the trigger is up. Encodes both group vs single
/// mode and the selected mount, so no separate selection input is needed.
/// </summary>
public readonly record struct OwnShotFireState(int FireStateM);

/// <summary>
/// The world-derived inputs the echo needs each frame. Pure data — the caller
/// (Game1) resolves our pose, velocity, and the last server-reported energy /
/// ammo fractions from the wire, exactly as the brief scopes: no local energy/
/// ammo bookkeeping beyond the single gate.
/// </summary>
/// <param name="Position">The local ship's render pose position (the pose the
/// renderer draws the own hull from — the P447 prediction seam; see the class
/// remarks).</param>
/// <param name="Orientation">The local ship's render pose orientation (same
/// seam).</param>
/// <param name="Velocity">The local ship's server-reported velocity (inherited
/// into each round when the projectile is not <c>AbsoluteF</c>).</param>
/// <param name="EnergyFraction">Last server-reported energy fraction (0..1),
/// <c>ServerShipUpdate.EnergyFraction</c>.</param>
/// <param name="AmmoFraction">Last server-reported ammo fraction (0..1),
/// <c>ServerShipUpdate.AmmoFraction</c>.</param>
/// <param name="NowSeconds">Monotonic seconds on the client clock (arming and
/// cadence).</param>
/// <param name="NowLocalMs">The same instant as <c>Environment.TickCount64</c>,
/// used to stamp each round so the renderer's <c>PositionAt</c> and the de-dup
/// echo window share one clock.</param>
public readonly record struct OwnShotContext(
    Vector3 Position,
    Orientation Orientation,
    Vector3 Velocity,
    float EnergyFraction,
    float AmmoFraction,
    double NowSeconds,
    long NowLocalMs);

/// <summary>
/// A single locally-emitted visual round. Everything the renderer needs to draw
/// it (creation position, velocity, heading, lifespan, emit instant) plus
/// everything the de-dup rule needs to recognise it when the server's own
/// <c>PROJECTILE_INSTANCE(12)</c> echo arrives (type id, spawn position, emit
/// instant). The same record serves both concerns.
/// </summary>
public readonly record struct LocalRound(
    short ProjectileTypeId,
    Vector3 Position,
    Vector3 Velocity,
    Vector3 Forward,
    float Lifespan,
    long EmittedLocalMs,
    // P465 — the firing weapon's sound ids + mount, so the caller can play the
    // right per-weapon single-shot cue and drive that mount's burst loop.
    int MountId,
    short SingleShotSoundId,
    short BurstSoundId);

/// <summary>
/// P462 — the client's own-shot visual echo. Native Allegiance fires the local
/// ship's shots <em>on the client</em>: every native client runs
/// <c>CshipIGC::Update</c> → <c>weapon->Update</c>
/// (<c>src/Igc/shipIGC.cpp:312-344</c>), which creates its projectiles locally
/// in <c>CweaponIGC::FireWeapon</c> (<c>src/Igc/weaponIGC.cpp:142-348</c>), so a
/// shot is drawn without waiting for the server. This class does the same for
/// the port's client, whose rounds otherwise arrive only as server messages.
///
/// <para>It is <b>visual only</b>: the emitted rounds never deal damage, never
/// consume energy/ammo client-side, and are dropped from the world model (the
/// server echo is de-duplicated) so the server remains the sole hit/ammo
/// authority. The only gate is a stop-emit when the last server-reported energy
/// can't cover <c>EnergyPerShot</c>, or ammo is empty for an ammo weapon — no
/// local bookkeeping beyond that.</para>
///
/// <para><b>P447 compatibility seam.</b> The echo reads <see cref="OwnShotContext.Position"/>
/// and <see cref="OwnShotContext.Orientation"/> from the caller, who supplies
/// them from the <b>single render pose the renderer draws the own hull from</b>
/// (Game1's <c>_poses[me]</c>, a <see cref="PredictedPose"/>). Once P447 adds
/// own-ship prediction, that render pose becomes the predicted one and the echo
/// automatically follows it — no change here. This task deliberately does not
/// implement any prediction.</para>
/// </summary>
/// <remarks>
/// <para><b>When a shot appears (P1162).</b> Each fixed mount follows native's
/// weapon clock, the same one the server runs (<c>Weapon.Update</c>):
/// a press arms the weapon and its first shot is due one <c>DtimeBurst</c> later
/// (<c>weaponIGC.h:51-52,103-115</c>); the trigger is read again when that shot
/// is due, so a quick tap still fires exactly one round, and the weapon then
/// disarms (<c>weaponIGC.cpp:157,245,326-327</c>); a shot that could not be fired
/// on time is never made up for later (<c>weaponIGC.cpp:153-155</c>). The caller
/// must therefore call <see cref="Update"/> every flight frame, trigger up or
/// down.</para>
///
/// <para><b>Threading.</b> The emitted-round list is guarded by an internal lock:
/// <see cref="Update"/> (written on the main thread) and
/// <see cref="ShouldDropServerEcho"/>/<see cref="GetActiveRounds"/> (read on the
/// transport receive thread and the render thread respectively) all share it.</para>
/// </remarks>
public sealed class OwnShotEcho
{
    /// <summary>
    /// Ammo fraction at or below which an ammo weapon is treated as empty — the
    /// same epsilon <see cref="WeaponReloadTracker"/> uses for the "depleted"
    /// judgement (the wire fraction is a 0..240 byte, so 0.016 sits above
    /// quantisation noise while still meaning ~0).
    /// </summary>
    public const float EmptyFractionEpsilon = 0.016f;

    /// <summary>
    /// The bounded echo window: how long after a local round is emitted its
    /// server <c>PROJECTILE_INSTANCE</c> echo is still recognised as "our own
    /// shot" and dropped. Both sides wait the same burst after the press, so the
    /// echo trails the local round by the wait for the next <c>SHIP_UPDATE</c>
    /// (up to 150 ms, <c>ShipUpdateCadence</c>), one server tick (50 ms @ 20 ups)
    /// and one network round trip. 600 ms leaves room for a 400 ms round trip.
    /// Only rounds the server attributes to our own ship are ever tested
    /// (<c>ClientWorld.Apply(ProjectileInstance)</c>), so the window cannot hide
    /// another ship's shot.
    /// </summary>
    public const long EchoWindowMs = 600;

    /// <summary>
    /// How far ahead of the local clock the server may fire a shot we are about to
    /// draw. The server arms from its previous tick (<c>Weapon.Activate</c>), so on
    /// a very short connection its round can arrive up to a tick (50 ms) plus a
    /// frame before ours is due. Such a round is drawn once, now.
    /// </summary>
    public const double EarlyEchoSeconds = 0.1;

    /// <summary>A longer gap between two <see cref="Update"/> calls means the ship
    /// was not flying (docked, dead, another ship) or the frame stalled so long that
    /// the server's rounds were already drawn; every weapon starts disarmed.</summary>
    public const double MaxUpdateGapSeconds = 0.5;

    /// <summary>
    /// Distance (world units) from our server-reported position within which an
    /// incoming projectile's spawn point is treated as "our own muzzle". Mirrors
    /// <c>ProjectileAmbientSoundCurve.FireOriginRadius</c> (the existing
    /// local-vs-other heuristic, since <c>PROJECTILE_INSTANCE</c> carries no
    /// launcher id). Kept as a private copy so this pure class has no dependency
    /// on the Audio namespace; the value is intentionally identical.
    /// </summary>
    public const float FireOriginRadius = 150f;

    /// <summary>Native's burst cap (<c>weaponIGC.cpp:245,312</c>: a burst never
    /// exceeds 10 shots per weapon per update).</summary>
    public const int MaxBurstShots = 10;

    /// <summary>
    /// Tiny tolerance on the cadence gate (seconds). <c>DtimeBurst</c> is a core
    /// float promoted to the double cadence clock; a shot advancing by
    /// <c>(double)0.2f</c> lands a hair (~3e-9 s) after the exact double 0.2, so
    /// a strict <c>now &gt;= nextFire</c> would let the next shot slip one frame.
    /// 1 µs absorbs the float→double promotion error with zero perceptual effect
    /// (cadences are ≫ 1 ms) and keeps the burst arithmetic exact.
    /// </summary>
    public const double CadenceEpsilon = 1e-6;

    private readonly object _lock = new();
    private readonly Dictionary<int, ArmedMount> _armed = new();
    private readonly List<LocalRound> _recent = new();
    private double _lastUpdateSeconds = double.NegativeInfinity;   // native GetLastUpdate()
    private long _lastUpdateMs;

    /// <summary>A weapon with native <c>m_fActive</c> set: its next shot
    /// (<c>m_nextFire</c>), and whether the server has already fired that shot.</summary>
    private readonly record struct ArmedMount(short ProjectileTypeId, double NextFire, bool ServerFired);

    /// <summary>True while any weapon still has a shot coming, including the one a
    /// released trigger leaves behind.</summary>
    public bool AnyArmed { get { lock (_lock) return _armed.Count > 0; } }

    /// <summary>Whether this mount's weapon is armed (native <c>fActive()</c>).</summary>
    public bool IsArmed(int mount) { lock (_lock) return _armed.ContainsKey(mount); }

    /// <summary>Disarm every weapon (native <c>Deactivate</c> on unmount,
    /// <c>weaponIGC.cpp:110</c>): the ship or its loadout is gone. Rounds already in
    /// flight stay.</summary>
    public void Disarm() { lock (_lock) _armed.Clear(); }

    /// <summary>Forget the rounds in flight (another sector) but keep the weapons' clocks.</summary>
    public void ClearRounds() { lock (_lock) _recent.Clear(); }

    /// <summary>Clear all per-mount cadence and emitted-round state (e.g. on a
    /// hull/loadout change or a reconnect).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _armed.Clear();
            _recent.Clear();
            _lastUpdateSeconds = double.NegativeInfinity;
        }
    }

    /// <summary>
    /// Advance the echo one frame and emit any local rounds that are due. Call it
    /// every flight frame, trigger up or down. Returns the rounds emitted this
    /// frame (the caller plays one fire one-shot per round — exactly one sound per
    /// shot — and never needs to remember them beyond the internal recent list).
    /// </summary>
    /// <param name="weapons">The local ship's mounted weapon parts resolved
    /// against the loaded core (see <see cref="OwnShotWeapon"/>).</param>
    /// <param name="fire">This frame's actual fire selection (the sent
    /// <c>stateM</c> fire bits; 0 when autopilot driving / trigger up).</param>
    /// <param name="ctx">This frame's pose, velocity, energy/ammo fractions and
    /// clocks.</param>
    public List<LocalRound> Update(IReadOnlyList<OwnShotWeapon> weapons, in OwnShotFireState fire, in OwnShotContext ctx)
    {
        lock (_lock)
        {
            Prune(ctx.NowLocalMs);

            bool allWeapons = (fire.FireStateM & ShipControlState.AllWeapons) != 0;
            bool oneWeapon = (fire.FireStateM & ShipControlState.OneWeapon) != 0;
            // The selected-mount comparison replicates Weapon.IsWeaponSelected
            // (Weapon.cs:397-401): the OneWeapon mode selects exactly the fixed
            // mount whose id equals the 2-bit selection encoded in stateM.
            int selectedMount = (fire.FireStateM & ShipControlState.SelectedWeaponMask)
                                >> ShipControlState.SelectedWeaponShift;

            // Native's lastUpdate is the previous frame.
            double now = ctx.NowSeconds, previous = _lastUpdateSeconds;
            _lastUpdateSeconds = now;
            _lastUpdateMs = ctx.NowLocalMs;
            if (now - previous > MaxUpdateGapSeconds)
            {
                previous = now;
                _armed.Clear();
            }

            var emitted = new List<LocalRound>();
            // A gun that left its mount is disarmed (SetMountID, weaponIGC.cpp:110).
            foreach (var (mount, armed) in _armed)
            {
                bool mounted = false;
                foreach (var w in weapons)
                    mounted |= w.MountId == mount && w.ProjectileTypeId == armed.ProjectileTypeId;
                if (!mounted) _armed.Remove(mount);
            }

            foreach (var w in weapons)
            {
                bool selected = allWeapons || (oneWeapon && w.MountId == selectedMount);
                if (!_armed.TryGetValue(w.MountId, out var gun))
                {
                    if (!selected) continue;
                    gun = new ArmedMount(w.ProjectileTypeId, previous + w.DtimeBurst, false);   // Activate, weaponIGC.h:111
                }

                double nextFire = gun.NextFire;
                if (now < nextFire - CadenceEpsilon)
                {
                    _armed[w.MountId] = gun;
                    continue;
                }
                nextFire = Math.Max(nextFire, previous);   // never fire retroactively (weaponIGC.cpp:153-155)

                // Out of energy or ammo: a held trigger waits armed (weaponIGC.cpp:160,170).
                // The server having fired this very shot overrules our older reading.
                bool canFire = gun.ServerFired
                    || ((w.MinEnergyFraction <= 0f || ctx.EnergyFraction >= w.MinEnergyFraction)
                        && (w.CAmmoPerShot == 0 || ctx.AmmoFraction > EmptyFractionEpsilon));
                if (canFire)
                {
                    int n = selected ? MaxBurstShots : 1;   // one last shot once released (weaponIGC.cpp:245)
                    do
                    {
                        var round = BuildRound(w, ctx);
                        emitted.Add(round);
                        _recent.Add(round);
                        nextFire += w.DtimeBurst;
                    }
                    while (--n > 0 && now >= nextFire - CadenceEpsilon);
                }

                if (selected) _armed[w.MountId] = new ArmedMount(w.ProjectileTypeId, nextFire, false);
                else _armed.Remove(w.MountId);              // Deactivate (weaponIGC.cpp:326-327)
            }
            return emitted;
        }
    }

    /// <summary>
    /// The P462 de-dup predicate: drop an incoming server
    /// <c>PROJECTILE_INSTANCE</c> as "our own echo" when it matches a locally
    /// emitted round — same projectile type, spawned within
    /// <see cref="FireOriginRadius"/> of our server-reported position, and
    /// arrived within <see cref="EchoWindowMs"/>. Foreign rounds (different
    /// type, outside the radius, or outside the window) are kept; a round that
    /// doesn't match (we gated on energy/ammo but the server had enough, or the
    /// window passed) is <em>not</em> dropped, so the server copy renders — the
    /// documented fallback for a local/server disagreement. The exception is a
    /// shot of ours that is due within <see cref="EarlyEchoSeconds"/>: the server
    /// was a tick ahead, so our copy is brought forward to the next frame and the
    /// server's is dropped. Invoked on the transport receive thread under the
    /// world gate.
    /// </summary>
    /// <param name="projectileTypeId">The incoming round's projectile type.</param>
    /// <param name="serverSpawnPos">The incoming round's spawn (muzzle) position.</param>
    /// <param name="serverPos">Our ship's server-reported position.</param>
    /// <param name="nowLocalMs"><c>Environment.TickCount64</c> at receipt.</param>
    public bool ShouldDropServerEcho(short projectileTypeId, Vector3 serverSpawnPos, Vector3 serverPos, long nowLocalMs)
    {
        lock (_lock)
        {
            Prune(nowLocalMs);
            if ((serverSpawnPos - serverPos).LengthSquared() > FireOriginRadius * FireOriginRadius) return false;
            foreach (var r in _recent)
                if (r.ProjectileTypeId == projectileTypeId && nowLocalMs - r.EmittedLocalMs <= EchoWindowMs)
                    return true;

            double now = _lastUpdateSeconds + (nowLocalMs - _lastUpdateMs) / 1000.0;
            foreach (var (mount, gun) in _armed)
            {
                if (gun.ProjectileTypeId != projectileTypeId || gun.ServerFired || gun.NextFire - now > EarlyEchoSeconds) continue;
                _armed[mount] = gun with { NextFire = Math.Min(gun.NextFire, now), ServerFired = true };
                return true;
            }
            return false;
        }
    }

    /// <summary>Snapshot of the currently-live local rounds (pruned by lifespan),
    /// for the renderer to draw through the projectile bolt path.</summary>
    public IReadOnlyList<LocalRound> GetActiveRounds(long nowLocalMs)
    {
        lock (_lock)
        {
            Prune(nowLocalMs);
            return _recent.ToArray();
        }
    }

    /// <summary>Build one round's physics: disperse the forward heading, apply
    /// the real projectile speed, inherit the launcher's velocity when the
    /// projectile is not absolute — the exact sequence of
    /// <c>weaponIGC.cpp:255-269</c> / <c>Weapon.cs:282-295</c>.</summary>
    private static LocalRound BuildRound(in OwnShotWeapon w, in OwnShotContext ctx)
    {
        Vector3 forward = ctx.Orientation.GetForward();
        if (w.Dispersion != 0f)
        {
            float r = NextRandom(0f, w.Dispersion);
            float a = NextRandom(0f, 2f * MathF.PI);
            forward += (r * MathF.Cos(a)) * ctx.Orientation.GetRight()
                     + (r * MathF.Sin(a)) * ctx.Orientation.GetUp();
            forward = forward.Normalize();
        }

        Vector3 velocity = w.ProjectileSpeed * forward;
        if (!w.AbsoluteF)
            velocity += ctx.Velocity;

        return new LocalRound(
            w.ProjectileTypeId,
            ctx.Position + w.MuzzleOffset * ctx.Orientation,   // P465c: hardpoint muzzle, not ship centre
            velocity,
            forward,
            w.ProjectileLifespan,
            ctx.NowLocalMs,
            w.MountId,
            w.SingleShotSoundId,
            w.BurstSoundId);
    }

    /// <summary>A uniform draw in [min, max) — the C++ <c>random(min,max)</c> used
    /// for dispersion (mirrors <c>Weapon.NextRandom</c>).</summary>
    private static float NextRandom(float min, float max) =>
        min + (float)(Random.Shared.NextDouble() * (max - min));

    /// <summary>Drop rounds no longer needed: past their visual lifespan OR past
    /// the echo window (whichever is longer), so a short-lived tracer still
    /// matches its echo within the window.</summary>
    private void Prune(long nowLocalMs) =>
        _recent.RemoveAll(r => nowLocalMs - r.EmittedLocalMs > RetainMs(r.Lifespan));

    private static long RetainMs(float lifespanSec) =>
        (long)Math.Ceiling(Math.Max(lifespanSec * 1000.0, EchoWindowMs));
}
