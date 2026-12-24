using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace Allegiance.Core.Sim;

/// <summary>A guided, accelerating missile. Native Igc/missileigc.cpp:354-419
/// gates steering/thrust on activation, then integrates movement; burnout is
/// handled on the next update after the previous clock reaches expiry.</summary>
public sealed class Missile : Model, IOrdnance, IMissileIgc
{
    private readonly Sector _sector;
    private readonly double _timeExpire;
    private readonly double _timeReady;
    private float _impactTime;
    private bool _terminated;
    // MSL-1 — the missile's attitude, as native keeps one per model
    // (missileigc.cpp:78-81 `Orientation o(dataMissile->forward)`; steered at
    // :366,389-391 via Orientation::TurnTo). Forward is derived from it, so it
    // is always the unit forward row of a renormalized basis.
    private readonly Orientation _orientation = new();

    /// <summary>Captured warp detonation time, in simulation seconds.</summary>
    public double? WarpBombTime { get; internal set; }

    /// <summary>Construct a missile in <paramref name="sector"/> at
    /// <paramref name="position"/> with <paramref name="velocity"/>, facing
    /// <paramref name="forward"/>, born at <paramref name="now"/>. Its clock is
    /// seeded to <paramref name="now"/> so the first sector tick is a genuine
    /// full chunk, not one oversized step equal to the mission age (same
    /// ship-clock fix <see cref="Projectile"/> documents). Expiry is
    /// <c>now + missileType.Lifespan</c>.</summary>
    public Missile(
        short id,
        Sector sector,
        DataMissileTypeIGC missileType,
        Vector3 position,
        Vector3 velocity,
        Vector3 forward,
        double now,
        Model? launcher = null,
        Model? target = null,
        float lockFraction = 1f, bool dud = false)
        : base(id, position)
    {
        _sector = sector ?? throw new ArgumentNullException(nameof(sector));
        MissileType = missileType;
        Velocity = velocity;
        _orientation.Set(forward);                      // missileigc.cpp:79 Orientation o(dataMissile->forward)
        Launcher = launcher;
        LaunchPosition = position;
        InsideStationTick = _sector.UpdateCount;
        Target = target;
        LockFraction = lockFraction;
        IsDud = dud;
        _timeExpire = now + missileType.Lifespan;
        // P549 — native missileigc.cpp:104: `m_timeActivate = now +
        // dataMissileType->readyTime`. The missile only begins homing and
        // thrusting once the sim clock passes this activation instant
        // (missileigc.cpp:363); before it, it coasts inert at its launch
        // velocity (the position step below still runs — native
        // TmodelIGC::Update always advances position).
        //
        // B-11 RULING (Domingo 2026-12-13): KEEP this single delay R — do not
        // change the behaviour. The native SERVER counts readiness twice:
        //   * it creates the missile at fire+R —
        //     `CreateObject(pfmFireMissile->timeFired + dm.pmissiletype->
        //     GetReadyTime(), OT_missile, ...)` (FedSrv.CPP:5499), and
        //     CmissionIGC::CreateObject hands that `now` to the object's
        //     Initialize (missionigc.cpp:3369);
        //   * the missile constructor then adds R AGAIN —
        //     `m_timeExpire = now + lifespan` and
        //     `m_timeActivate = now + dataMissileType->readyTime`
        //     (missileigc.cpp:95-104) — and Update re-arms from there
        //     (missileigc.cpp:354-369).
        // The native CLIENT, which owns the launch pose it reports, creates the
        // missile at the FIRE time (appmsg.cpp:1584-1595) and so gets exactly one
        // R (missileigc.cpp:104). The native server's extra R is classified as a
        // native bug; this port matches the native client. Recorded in
        // docs/parity/sim-rules-matrix.csv SIM-0075 and
        // docs/parity/p867-onappmessage.csv SIM-0594 ("documented deviation,
        // ruling 2026-12-13").
        _timeReady = now + missileType.ReadyTime;
        if (target is not null && missileType.Acceleration > 0)
            _impactTime = missileType.ReadyTime + MathF.Sqrt(2 / missileType.Acceleration *
                (target.Position - position + missileType.ReadyTime * (target.CollisionVelocity - velocity)).Length());
        InitClock(now);
    }

    /// <summary>The decoded missile type from the static core — the source of
    /// lifespan, launch speed, activation delay, acceleration and turn rate.</summary>
    public DataMissileTypeIGC MissileType { get; }

    /// <summary>The linear velocity of this missile — constant for a straight-line
    /// (no-target, or zero-acceleration) missile, but accelerated along the
    /// current <see cref="Forward"/> each homing tick when it has a target and
    /// <see cref="MissileType"/>.<see cref="DataMissileTypeIGC.Acceleration"/>
    /// &gt; 0 (P179). Inherited at construction from the firing ship +
    /// <c>InitialSpeed</c>.</summary>
    public Vector3 Velocity { get; private set; }

    /// <summary>The unit heading this missile flies along — the forward row
    /// of its native-style orientation (MSL-1), which a homing missile turns
    /// each tick toward its lead point via <see cref="Orientation.TurnTo(Vector3, float)"/>
    /// (seeded at construction from the launch facing, missileigc.cpp:79).</summary>
    public Vector3 Forward => _orientation.GetForward();

    /// <summary>The model this missile is hunting (<c>m_target</c>,
    /// <c>missileigc.cpp:381</c>). Settable privately because homing can clear
    /// it to <c>null</c> when the target leaves the missile's cluster/sector
    /// (<c>missileigc.cpp:371-375</c>), and — since P182 — <c>internal</c>
    /// because <see cref="Ship.DeployChaff"/> reassigns it onto a freshly-deployed
    /// <see cref="Chaff"/> decoy on a successful spoof (<c>pmissile-&gt;SetTarget(c)</c>,
    /// <c>FedSrv.CPP:5705</c>); the one place in the sim that retargets a missile
    /// besides the missile's own homing logic. <c>null</c> ⇒ the missile flies the
    /// straight-line unaccelerated course it did before P179 (no homing, no
    /// turning, no thrust).</summary>
    public Model? Target
    {
        get => _target;
        // B-12 — native CmissileIGC::SetTarget (missileigc.h:161-171) resets the
        // lock quality to 1.0f on every retarget (`m_lock = 1.0f;` under the
        // "Assume m_tImpact does not change" note): the chaff spoof path goes
        // through it (FedSrv.CPP:5705 -> pmissile->SetTarget(c)), so a spoofed
        // missile re-acquires its new target at full lock. The missile's own
        // lost-target clear in Update is NOT SetTarget natively (a raw
        // `m_target = NULL`, missileigc.cpp:371-375), so it bypasses this setter
        // and leaves the lock untouched — see OnUpdate.
        internal set
        {
            _target = value;
            LockFraction = 1f;
        }
    }
    private Model? _target;


    /// <summary>P181 — the lock quality (<c>m_lock</c>) this missile was fired
    /// with, defaulting to <c>1f</c> (Stage 1's exact prior behavior:
    /// <c>m_lock ≡ 1.0</c>). Scales the target velocity fed into the homing
    /// lead solve each tick (<c>missileigc.cpp:386</c>,
    /// <c>deltaV = target.Velocity·lockFraction − myVelocity</c>), so a missile
    /// fired at reduced lock-quality homes less decisively — the consumer of a
    /// <see cref="Ship.UpdateMissileLock"/>-built lock value (P181). Supplied
    /// directly by the caller (e.g. <see cref="Ship.FireMissile"/>'s
    /// <c>lockFraction</c> argument); stored for inspection.</summary>
    public float LockFraction { get; private set; }

    /// <summary>Native m_bDisarmed: early server fire (FedSrv.CPP:5434;
    /// missileigc.cpp:128,428). Duds ignore contact collisions (including warps); native expiry still explodes.</summary>
    public bool IsDud { get; }

    /// <summary>The absolute time (mission-seconds) at which this missile expires
    /// and removes itself.</summary>
    public double TimeExpire => _timeExpire;

    /// <summary>The sector this missile lives in — the sector that owns it and that
    /// it removes itself from on expiry.</summary>
    public Sector OwnerSector => _sector;

    /// <summary>Native missileigc.h:134-145 damageable health fraction.</summary>
    public float Fraction { get; private set; } = 1;
    public bool Dead => Fraction <= 0;

    /// <summary>Native missileigc.h:79-132: friendly immunity, matrix and
    /// experience scaling, capped repairs, and first-crossing destruction.</summary>
    public DamageResult ReceiveDamage(byte type, float amount, double now,
        Vector3 position1, Vector3 position2, Model? launcher)
    {
        var mission = _sector.Mission ?? (Launcher as Ship)?.Mission;
        if (BlastDamage.Suppressed(mission, BlastDamage.SideOf(Launcher), launcher, amount))
            return DamageResult.NoDamage;
        int row = type & BlastDamage.Mask, defense = MissileType.DefenseType;
        if (mission is not null && row < DataConstantsIGC.DmgidMax && defense < DataConstantsIGC.DefidMax)
            amount *= MathF.Max(0, mission.Core.Constants.DamageConstants[row][defense]);
        if (launcher is Ship source) amount *= source.ExperienceMultiplier;
        float maxHP = MissileType.HitPoints;
        if (amount < 0)
        {
            if (maxHP > 0) Fraction = MathF.Min(1, Fraction - amount / maxHP);
        }
        else if (amount != 0)
        {
            float previous = Fraction;
            Fraction = maxHP > 0 ? MathF.Max(0, Fraction - amount / maxHP) : 0;
            if (Dead && previous > 0)
            {
                _sector.Terminate(this);        // P754b: real Terminate (modelIGC.cpp:55-61)
                EndReason = "shot down";
                mission?.Site.MissileDestroyedEvent(this);
                // FedSrv.CPP:12524-12529: killed missiles also explode, except
                // the zero-position resonator sentinel. Remove first so the
                // queued secondary explosion cannot kill this missile again.
                if (position1 != Vector3.Zero && MissileType.BlastPower != 0)
                    _sector.ResolveExplosion(new Explosion(MissileType.DamageType,
                        MissileType.BlastPower * GaFactor(GlobalAttributeSet.DamageMissiles),
                        MissileType.BlastRadius, now, position1, Launcher, new(HitKind.Missile, MissileType.LauncherName, MissileType.DamageType, now, MissileType.ExpendableTypeId)), now);
                return DamageResult.Killed;
            }
        }
        return DamageResult.HullDamage;
    }

    /// <inheritdoc/>
    float IOrdnance.Radius => MissileType.Radius;
    /// <inheritdoc/>
    byte IOrdnance.DamageType => MissileType.DamageType;
    /// <inheritdoc/>
    float IOrdnance.Power => MissileType.Power;
    /// <inheritdoc/>
    float IOrdnance.BlastPower => MissileType.BlastPower;
    /// <inheritdoc/>
    float IOrdnance.BlastRadius => MissileType.BlastRadius;

    /// <summary>Why the missile ended, for the server's destroy log: every end that
    /// is not an expiry, a shoot-down or a bad state is an impact (the collision
    /// paths in <see cref="Model.Sector"/>).</summary>
    public string EndReason { get; private set; } = "hit";

    /// <summary>Size of the blast a client draws when this missile explodes. Native
    /// Explode (missileigc.cpp:516-531) queues a blast-power missile's explosion at
    /// its blast radius, which the cluster then shows at that size
    /// (clusterIGC.cpp:406-407); only a missile with no blast power uses its own
    /// model radius.</summary>
    public float ExplosionScale => ExplosionScaleFor(MissileType.BlastPower, MissileType.BlastRadius, MissileType.Radius);

    /// <inheritdoc cref="ExplosionScale"/>
    public static float ExplosionScaleFor(float blastPower, float blastRadius, float radius) =>
        blastPower != 0f ? blastRadius : radius;

    /// <summary>The model that launched this missile (<c>m_launcher</c>), mirroring
    /// <see cref="Projectile.Launcher"/>. Here it doubles as the route to the host
    /// seam: a <see cref="Ship"/> launcher exposes the authoritative
    /// <see cref="Mission.Site"/> (via <see cref="Ship.Mission"/>), which the
    /// expiry path uses to raise the destruction event. Optional (a directly
    /// constructed missile has no launcher and raises nothing).</summary>
    public Model? Launcher { get; }

    /// <inheritdoc/>
    public Vector3 LaunchPosition { get; }

    /// <inheritdoc/>
    public long InsideStationTick { get; set; }

    /// <inheritdoc/>
    public override Vector3 CollisionVelocity => Velocity;

    /// <summary>Native Igc/missileigc.cpp:354-419.</summary>
    protected override void OnUpdate(double now, double dt)
    {
        if (_terminated) return;
        if (LastUpdate >= _timeExpire)
        {
            _terminated = true;
            _sector.Terminate(this);            // P754b: real Terminate (modelIGC.cpp:55-61)
            if (MissileType.BlastPower != 0)
                _sector.ResolveExplosion(new Explosion(MissileType.DamageType,
                    MissileType.BlastPower * GaFactor(GlobalAttributeSet.DamageMissiles),
                    MissileType.BlastRadius, now, Position, Launcher, new(HitKind.Missile, MissileType.LauncherName, MissileType.DamageType, now, MissileType.ExpendableTypeId)), now);
            EndReason = "expired";
            (_sector.Mission ?? (Launcher as Ship)?.Mission)?.Site.MissileDestroyedEvent(this);
            return;
        }

        if (now > _timeReady)
        {
            // B-11 RULING (Domingo 2026-12-13): one activation delay R is kept —
            // see the constructor's ruling note (`_timeReady = now + ReadyTime`).
            // Native's server arms a second R because it creates the missile at
            // fire+R (FedSrv.CPP:5499, missionigc.cpp:3369) and the constructor
            // adds R again (missileigc.cpp:95-104,354-369); the native client
            // creates at the fire time (appmsg.cpp:1584-1595). Classified: native
            // server bug; this port follows the client.
            // Only the part of this tick after activation contributes thrust
            // and turning (missileigc.cpp:371). Preserve the literal native
            // teleport at :399-405: its deltaV uses BACKWARD, so subtracting
            // deltaV adds forward displacement for the inactive prefix.
            float activeDt = (float)(now - Math.Max(_timeReady, LastUpdate));
            if (Target is { } t && (!EquipmentTarget.IsPresent(t, _sector)
                || t is Ship ship && !ReferenceEquals(ship.Sector, _sector))) _target = null;   // raw m_target = NULL (missileigc.cpp:371-375): not SetTarget, lock untouched
            if (Target is { } target && MissileType.Acceleration > 0)
            {
                var dp = target.Position - Position;
                var dv = target.CollisionVelocity * LockFraction - Velocity;
                _impactTime = MissileIntercept.Solve(dp, dv, MissileType.Acceleration, _impactTime);
                var direction = dp + _impactTime * dv;
                // MSL-1 — native o.TurnTo(dP + tImpact*dV, turnRate*dt*GA)
                // (missileigc.cpp:389). The previous port slerp exploded
                // when the lead point was ~directly behind (sin(angle)->0) and
                // never renormalized; TurnTo yaws by maxTurn there
                // (orientation.cpp:258-265) and always renormalizes (:303).
                if (direction.LengthSquared() > 0)
                    _orientation.TurnTo(direction,
                        MissileType.TurnRate * activeDt * GaFactor(GlobalAttributeSet.TurnRateMissile));
            }
            var deltaV = Forward * (MissileType.Acceleration * activeDt);
            Velocity += deltaV;
            if (_timeReady > LastUpdate)
                Position += deltaV * (float)(_timeReady - LastUpdate);
            _impactTime -= activeDt;
        }
        if (!_sector.DefersMovement) Position += Velocity * (float)dt;

        // MSL-1 — NON-NATIVE defensive guard. Native has no such check; a
        // non-finite kinematic state can only come from a numeric fault
        // (the batch-16 482 s stall started from one), and every later
        // consumer (intercept solve, collision broadphase, wire) would
        // amplify it. Expire the missile now — the same removal path as a
        // lifespan expiry, but without a blast at a meaningless position.
        if (!IsFinite(Velocity) || !IsFinite(Position) || !float.IsFinite(_impactTime))
        {
            _terminated = true;
            _sector.Terminate(this);
            EndReason = "invalid state";
            (_sector.Mission ?? (Launcher as Ship)?.Mission)?.Site.MissileDestroyedEvent(this);
        }
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>
    /// P467 — the missile's side-global-attribute factor for <paramref name="index"/>:
    /// the port of native's per-update <c>GetSide()-&gt;GetGlobalAttributeSet()
    /// .GetAttribute(..)</c> (<c>missileigc.cpp:389</c> turn, <c>:523</c> blast).
    /// A missile's side is its launcher's side; a launcher-less / non-Ship
    /// launcher reads identity (1.0).
    /// </summary>
    private float GaFactor(int index) => (Launcher as Ship)?.GlobalAttributeFactor(index) ?? 1f;
}
