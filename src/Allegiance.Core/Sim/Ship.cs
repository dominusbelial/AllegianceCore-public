using System.Globalization;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.Core.Sim;

/// <summary>P760 — native <c>CFSShip::WarpState</c>
/// (<c>fsship.h:204-207</c>).</summary>
public enum WarpState
{
    NoUpdate,
    Waiting,
    Ready,
}

/// <summary>
/// A standalone ship — the flight-model slice. Holds the kinematic state the
/// C++ <c>CshipIGC</c> exposes (position, velocity, orientation, controls,
/// turn rates, state bits) and implements <see cref="ExecuteMove"/>, the port
/// of <c>CshipIGC::ExecuteShipMove(Time, Time, Vector*, Orientation*)</c>
/// (<c>src/Igc/shipIGC.cpp:2852-3054</c>). Deliberately <b>not</b> wired into
/// <c>Sector</c>/<c>Mission</c> — integration is a separate slice.
/// </summary>
/// <remarks>
/// What is and is not modelled (faithfulness notes — every deviation is a
/// simplification that this slice deliberately does not attempt, documented
/// here so the port is honest):
/// <list type="bullet">
/// <item><b>Ripcord freezing.</b> The C++ guards both the turn-rate ramp and the
/// engine-thrust block with <c>if (!m_pmodelRipcord)</c> (<c>shipIGC.cpp:2885,
/// 2962</c>), and this ship reproduces that exactly: while a ripcord countdown
/// is active (<see cref="RipcordModel"/> non-null, armed by the P111-P113
/// ripcord arc), the manoeuvre ramp and the engine-thrust block are both
/// suppressed, so the ship's turn rates freeze and it drifts ballistically —
/// its velocity changes by drag only, with the engine vector staying zero, for
/// the full countdown. Drag is still computed (and subtracted) regardless and
/// the orientation integrates from the frozen turn rates, exactly as the C++
/// does while ripcording.</item>
/// <item><b>Afterburner thrust boost (P412).</b> The C++ folds a mounted
/// afterburner's thrust into <c>thrustRatio</c> and drag
/// (<c>shipIGC.cpp:2939-2959</c>). A mounted <c>ET_Afterburner</c> part now
/// contributes a real <c>thrustRatio = abThrust / thrust</c> (raised target
/// cruise speed) and, while its power ramp is non-zero, a backward drag term;
/// the fuel burn lives in <see cref="Ship.UpdateAfterburner"/> (the per-tick
/// part dispatch, <c>afterburnerIGC.cpp:60-63,103-164</c>). The
/// <c>afterburnerButtonIGC</c> bit is honoured as the activation gate.</item>
/// <item><b>No <c>engineVector</c> field.</b> It is computed as a local and
/// immediately folded into velocity, matching the observable behaviour.</item>
/// </list>
/// </remarks>
public sealed partial class Ship : Model, IShipIgc
{
    /// <summary>
    /// P424 — the real-player queued-order auto-reject timeout, the port of
    /// native's <c>c_dtRejectQueuedCommand = 15.0f</c> (<c>WinTrek.cpp:84</c>):
    /// a queued order that is neither accepted nor rejected auto-rejects itself
    /// after this many sim-seconds of inaction (checked server-side against
    /// <see cref="QueuedAt"/>, the port of native's armed
    /// <c>m_timeRejectQueuedCommand</c>, WinTrek.cpp:10721/7686-7687).</summary>
    public const double QueuedCommandAutoRejectSeconds = 15.0;

    private DataHullTypeIGC _hull;
    private readonly float[] _turnRates = new float[3];
    private Orientation _orientation;

    // Fractional hull integrity — the C++ m_fraction (shipIGC.cpp:1247). 1.0
    // = full hull, 0.0 = dead. Damage subtracts leakage/maxHP from it; death
    // occurs when it reaches ≤ 0.
    private float _fraction = 1.0f;

    // P549 — this ship's DamageTrack (common.cpp:2570-2665), the tally that
    // decides kill credit (the launcher that dealt the most total damage). Lazily
    // created on the first positive-damage hit from a same-mission launcher, and
    // decayed (slot-retired) each tick from OnUpdate.
    private DamageTrack? _damageTrack;

    /// <summary>P752 — read access to this ship's damage track (null until the
    /// first positive-damage hit). The server's game-over assist credit walks
    /// <see cref="DamageTrack.DealersAfterTop"/> exactly as native's
    /// <c>FedSrvSiteBase::KillShipEvent</c> does (<c>FedSrv.CPP:11637-11670</code>).</summary>
    public DamageTrack? DamageTrack => _damageTrack;

    /// <summary>
    /// B-03 — <c>CshipIGC::ResetDamageTrack()</c> (<c>shipIGC.h:1990-1995</c>:
    /// <c>if (m_damageTrack) m_damageTrack-&gt;Reset();</c>). Native resets the
    /// tally on every dock (<c>SetStation</c>, <c>shipIGC.h:453</c>), on every
    /// hull swap (<c>SetBaseHullType</c>, <c>shipIGC.cpp:1357</c>) and on
    /// <c>Reset(false)</c> (<c>shipIGC.h:499</c>), so a life cannot inherit the
    /// previous life's damage history. The port realizes the reset by dropping
    /// the track object — the next positive hit lazily creates a fresh one
    /// (<see cref="ReceiveDamage"/>), which is observationally identical to
    /// native's <c>DamageTrack::Reset()</c> (empty bucket list, same phase).
    /// </summary>
    private void ResetDamageTrack() => _damageTrack = null;

    // Shield integrity fraction — the C++ CshieldIGC::m_fraction
    // (shieldIGC.h:160). 1.0 = fully charged, 0.0 = fully depleted, and ≤ 0.1
    // (the "down" threshold c_fcidDownedShield, missionigc.cpp:2690,2745) means
    // the shield absorbs nothing. Defaults to 0 (a ship with no shield mounted
    // has no shield capacity, matching the honest pre-shield 0% wire value).
    private float _shieldFraction = 0.0f;

    // P278 — Kill Bonus: a live per-ship kill-streak counter that scales this
    // ship's OUTGOING weapon damage AND repair output. This is the port of
    // native CshipIGC::m_experience (shipIGC.h:2610) + GetExperienceMultiplier()
    // (shipIGC.h:1812-1817). It is deliberately a DISTINCT mechanic from
    // PlayerScore.CombatRating (the P215 Elo-style session rating) — this is a
    // combat-damage modifier, that is a persistent-feel stat. Scope is PER-SHIP
    // exactly as native (the field lives on the ship object, not the score).
    //
    // SEED DIVERGENCE (documented): native's ctor calls SetExperience(1.0f)
    // (shipIGC.cpp:52), which would give a brand-new ship an immediate 10%
    // damage tier (multiplier 1.10). This port deliberately seeds the counter
    // at 0 — the kill count — matching the wiki's stated "starting at 10 AFTER
    // your first kill" and the task's "1 kill → 10 ... reset to 0" semantics,
    // and preserving the port's established exact-damage test baseline (a 1.0
    // seed would give every fresh weapon shot 1.1× and break ~24 existing
    // tests). The FORMULA (1 + 0.5·c/(c+4)), the +1-per-kill increment, and the
    // reset-on-real-death are ported faithfully from native.
    private float _experience = 0.0f;

    /// <summary>
    /// P278 — the raw live kill-streak counter (native <c>m_experience</c>,
    /// <c>shipIGC.h:2610</c>). Starts at <c>0</c> for a fresh ship (the wiki's
    /// "first kill → 10"; see the SEED DIVERGENCE note above), +1 per eligible
    /// cross-side non-allied kill (<see cref="AddKillBonus"/>, native
    /// <c>AddExperience</c> <c>shipIGC.h:1829</c>), reset to <c>0</c> when this
    /// ship is genuinely killed (<see cref="ResetKillBonus"/>, native
    /// <c>SetExperience(0.0f)</c> on a real death, <c>FedSrv.CPP:11783-11787</c>).
    /// Distinct from <see cref="PlayerScore"/>.<c>CombatRating</c>.
    /// </summary>
    public float KillBonus => _experience;

    /// <summary>
    /// P278/P773 — the KB percentage for this streak: <c>50·c/(c+4)</c> capped
    /// at 50 (the wiki's "KB = 50 × kills/(kills+4)", derived from native's
    /// <c>GetExperienceMultiplier</c>). Starts at 0 for a fresh ship and
    /// reaches 10 at the first kill (<c>c=1</c>), asymptotically approaching —
    /// never exceeding — 50.
    /// </summary>
    public float KillBonusPercent => KillBonusPercentFor(_experience);

    /// <summary>
    /// P773 — the single <c>50·e/(e+4)</c> readout formula, shared by the
    /// server-side <see cref="KillBonusPercent"/>, the client's own-ship HUD
    /// readout (<c>ClientWorld.KillBonusPercent</c>) and the target pane's
    /// experience row. Native: <c>GetExperienceMultiplier</c> is
    /// <c>1 + 0.5·m_experience/(m_experience + 4)</c>
    /// (<c>Igc/shipIGC.h:1812-1818</c>) and the console shows
    /// <c>100·(GetExperienceMultiplier()−1)</c> every frame
    /// (<c>WinTrek/console.cpp:824-828</c>) — algebraically
    /// <c>50·e/(e+4)</c>. Allocation-free (called every frame).</summary>
    public static float KillBonusPercentFor(float experience) =>
        Math.Clamp(50.0f * experience / (experience + 4.0f), 0f, 50f);

    /// <summary>
    /// P278 — native <c>GetExperienceMultiplier</c> (<c>shipIGC.h:1812-1817</c>):
    /// <c>1 + 0.5·c/(c+4)</c>, asymptotically capping at <c>1.5</c> (= +50%, the
    /// KB cap). Equivalent to <c>1 + KillBonusPercent/100</c>. This is the
    /// factor <see cref="ReceiveDamage"/> applies to the launcher's outgoing
    /// damage/repair amount (native <c>shipIGC.cpp:1238-1242</c>,
    /// <c>stationIGC.cpp:142-145</c>).
    /// </summary>
    public float ExperienceMultiplier => 1.0f + 0.5f * _experience / (_experience + 4.0f);

    /// <summary>P278 — native <c>AddExperience</c> (<c>shipIGC.h:1829</c>):
    /// <c>m_experience += 1.0f</c>. The server calls this on an eligible kill
    /// credit (native <c>FedSrv.CPP:11824</c>).</summary>
    public void AddKillBonus() => _experience += 1.0f;

    /// <summary>P278 — native <c>SetExperience(0.0f)</c> on a real death
    /// (<c>FedSrv.CPP:11783-11787</c>): resets this ship's kill streak to 0
    /// when it is genuinely killed (e.g. the pilot's eject pod is destroyed —
    /// the AFS reset trigger). An ejection does NOT reset it.</summary>
    public void ResetKillBonus() => _experience = 0.0f;

    // P299 — the launcher's nanite-gun repair credit (native CshipIGC::m_repair,
    // shipIGC.h:1882-1884 "Xynth: amount of nanning performed by ship as a
    // fraction of hull repaired"). Units: fraction of a hull repaired. Awarded
    // in ReceiveDamage's amount<0 repair branch (shipIGC.cpp:1264) when a ship
    // repairs a friendly (same-side) hull, and DOUBLED when the target's base
    // hull type carries c_habmThreatToStation ("double points for nanning a
    // bomber/htt", shipIGC.cpp:1262-1263). This is the "repair credit" the P299
    // 2x bonus applies to; it is NOT the hull-restoration amount itself (that
    // is never doubled — native heals a bomber at the same rate it heals a
    // fighter; only the launcher's credited points double).
    private float _repair = 0.0f;

    /// <summary>
    /// P299 — this ship's cumulative nanite <b>repair credit</b>: the port of
    /// native <c>CshipIGC::m_repair</c> (<c>shipIGC.h:1882</c>), the "amount of
    /// nanning performed by this ship as a fraction of hull repaired". Zero for
    /// a ship that has never repaired anyone. Distinct from the hull-restore
    /// amount in <see cref="ReceiveDamage"/>'s repair branch: this is the
    /// launcher-side statistic that <see cref="AddRepair"/> accumulates and that
    /// <see cref="DataHullTypeIGC.HabmThreatToStation"/> doubles.
    /// </summary>
    public float Repair => _repair;

    /// <summary>P299 — native <c>AddRepair(float)</c> (<c>shipIGC.h:1882-1884</c>):
    /// <c>m_repair += repair</c>. Called by <see cref="ReceiveDamage"/>'s
    /// <c>amount &lt; 0</c> branch to credit the launcher for nanite-repairing a
    /// friendly hull (<c>shipIGC.cpp:1264</c>).</summary>
    public void AddRepair(float repair) => _repair += repair;

    /// <summary>Construct with a hull and initial kinematic state. Turn rates start at 0 (like the C++ constructor, <c>shipIGC.cpp:120-121</c>).</summary>
    public Ship(short shipId, DataHullTypeIGC hull, Vector3 position, Vector3 velocity, Orientation orientation)
        : base(shipId, position)
    {
        _hull = hull;
        Velocity = velocity;
        _orientation = orientation ?? throw new ArgumentNullException(nameof(orientation));
        Controls = ControlData.Neutral;
        StateM = 0;
        Energy = EffectiveMaxEnergy();   // pool starts full (the C++ recharges from this)
        Ammo = hull.MaxAmmo;       // magazine starts full
        _fuel = hull.MaxFuel;      // P412 — fuel pool starts full (shipIGC.cpp:120-ish)
    }

    /// <summary>The hull's <c>Mass</c> — the "wet" mass the movement math uses.</summary>
    public float Mass => _hull.Mass;

    /// <summary>The hull's <c>DataHullTypeIGC</c> — the raw static-core record this ship is built on. (Named <c>HullType</c>, not <c>Hull</c>, to avoid clashing with <see cref="Model.Hull"/>, the collision hull.)</summary>
    public DataHullTypeIGC HullType => _hull;

    /// <summary>P872 / SIM-0258..0270 — the ship's native name (<c>m_data.name</c>,
    /// <c>Igc/shipIGC.h:52</c> <c>GetName</c>; set via <c>SetName</c>,
    /// <c>Igc/shipIGC.cpp:101</c>). Players carry their character/callsign name
    /// (native names the ship from the logon name, FedSrv.CPP:968); drones get
    /// <c>&lt;drone type name&gt;&lt;ship id&gt;</c> (FedSrv.CPP:2253-2262 builds
    /// <c>pszName + _itoa(objectID)</c> in <c>CreateStockDrone</c>). This is what
    /// native <c>GetModelName(ImodelIGC*)</c> (<c>Igc/common.cpp:1096-1107</c>)
    /// returns for a ship and what the drone chatter captions substitute —
    /// NOT the numeric object id the earlier port text used.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>P872 / SIM-0258..0270 — native <c>GetModelName(ImodelIGC*)</c>
    /// (<c>Igc/common.cpp:1096-1107</c>) for a ship argument: the stored name when
    /// non-empty, otherwise the model-type fallback. Ships always have a name
    /// in native (callsign or drone-type name + id, FedSrv.CPP:2253-2262), so
    /// the fallback here is defensive only.</summary>
    internal static string ModelName(Ship? ship) =>
        !string.IsNullOrEmpty(ship?.Name) ? ship.Name
        : ship is not null ? ship.HullType.Name
        : "NULL";

    /// <summary>P872 / SIM-0261 — the native <c>c_cidDefend</c> acquire guard's
    /// weapon predicate: <c>m_mountedWeapons[0] &amp;&amp; m_mountedWeapons[0]->
    /// GetProjectileType()->GetPower() &gt; 0.0</c> (<c>Igc/shipIGC.cpp:2683</c>) —
    /// a mounted weapon in mount 0 whose projectile actually damages.</summary>
    internal bool HasDamagingPrimaryWeapon =>
        Weapons.Any(w => w.MountId == 0 && w.ProjectileType.Power > 0f);

    // ── P279 — the drifting Lifepod's oxygen countdown ──────────────────────
    // Native constant ids/values: c_fcidLifepodEndurance = 31 (igc.h:96),
    // c_fLifepodEndurance = 300.0f (missionigc.cpp:2724), baked into
    // m_constants.floatConstants[31] (missionigc.cpp:2775). The port reads the
    // LOADED core's FloatConstants[31] (like P215 reads indices 28/29) rather
    // than hardcoding the wiki number — this is the single authoritative value.
    private const int LifepodEnduranceConstantIndex = 31;
    private const double DefaultLifepodEnduranceSeconds = 300.0;

    /// <summary>P279 — the sim-time deadline at which this ship (if it is a
    /// drifting Lifepod) runs out of oxygen and self-destructs. The direct port
    /// of native <c>CshipIGC::m_timeToDie</c> (<c>shipIGC.h:2607</c>), set on
    /// hull-swap to a lifepod (<c>shipIGC.cpp:1407-1408</c>:
    /// <c>m_timeToDie = GetLastUpdate() + LifepodEndurance</c>) and checked in
    /// <c>Update</c> (<c>shipIGC.cpp:361-363</c>). Null when the ship is not
    /// (currently) a lifepod hull, or while the pod is berthed at a station.
    /// <para>P996 — <b>the clock only exists while the pod is adrift in space.</b>
    /// Native arms it in <c>SetBaseHullType</c> (<c>shipIGC.cpp:1408</c>) and
    /// only ever reads it from <c>Update</c> (<c>:361-363</c>) and
    /// <c>GetEndurance</c> (<c>shipIGC.h:2473-2491</c>), and a docked ship is not
    /// in a cluster at all: <c>SetStation</c>'s <c>s-&gt;AddShip(this)</c> "also
    /// sets the ship's cluster to NULL" (<c>shipIGC.h:441-459</c>: <c>s-&gt;AddShip(this)</c> at <c>:457</c>, with
    /// <c>assert (GetCluster() == NULL)</c> at <c>:459</c>), so no Update ever
    /// reaches a berthed pod and <c>GetEndurance</c>'s <c>GetCluster()</c> gate
    /// reports "full". The port mirrors that with <see cref="StationId"/>: the
    /// clock is CLEARED on every dock and re-armed (a fresh
    /// <c>now + endurance</c>) only when a pod actually launches back into
    /// space — so a deadline left over from a previous life can never kill a
    /// ship. Consumed in <see cref="OnUpdate"/>; armed/cleared in
    /// <see cref="ChangeHull"/>, <see cref="StationId"/> and
    /// <see cref="OnUpdate"/>'s fire-once guard.</para></summary>
    public double? LifepodTimeToDie { get; private set; }

    /// <summary>P996 — native <c>GetMyMission()-&gt;GetFloatConstant(c_fcidLifepodEndurance)</c>
    /// (<c>shipIGC.cpp:1408</c>): the pod's oxygen endurance, read from the loaded
    /// core's <c>FloatConstants[31]</c> (300 s for PCore001, <c>missionigc.cpp:2724/2775</c>)
    /// unless the P279 <see cref="LifepodEnduranceOverrideSeconds"/> test seam
    /// compresses it. Single source for every arm/read site.</summary>
    private double LifepodEnduranceSeconds =>
        LifepodEnduranceOverrideSeconds
        ?? (Mission?.Core.Constants.FloatConstants is { } fc
            && fc.Length > LifepodEnduranceConstantIndex
            ? fc[LifepodEnduranceConstantIndex]
            : DefaultLifepodEnduranceSeconds);

    /// <summary>P996 — arm a FRESH oxygen deadline, the native
    /// <c>m_timeToDie = GetLastUpdate() + LifepodEndurance</c>
    /// (<c>shipIGC.cpp:1408</c>). Only called when the ship is (or is about to
    /// be) a drifting pod in space, never while berthed.</summary>
    private void ArmLifepodDeadline() =>
        LifepodTimeToDie = (Mission?.LastUpdate ?? 0.0) + LifepodEnduranceSeconds;

    /// <summary>P996 — no pod clock: the ship is berthed (native: not in a
    /// cluster, so <c>Update</c> never runs — <c>shipIGC.h:441-459</c>) or is no
    /// longer a lifepod hull.</summary>
    private void ClearLifepodDeadline() => LifepodTimeToDie = null;

    /// <summary>P279 — test seam: overrides the oxygen-endurance seconds used
    /// when the hull becomes a Lifepod (default: the loaded core's baked
    /// <c>FloatConstants[31]</c> = 300 s for PCore001). Lets a live/unit test
    /// compress the countdown to prove the expiry→destroy→respawn mechanism
    /// without waiting the real five minutes. Mirrors how the port reads other
    /// core constants (indices 28/29, PlayerScore.cs:57/63).</summary>
    public double? LifepodEnduranceOverrideSeconds { get; set; }

    /// <summary>
    /// P377 — the real remaining-oxygen fraction of a drifting Lifepod: the
    /// direct port of native <c>IshipIGC::GetEndurance()</c>
    /// (<c>shipIGC.h:2473-2491</c>). For a lifepod hull that is still in space
    /// (adrift — the same <c>StationId is null</c> gate that stops the
    /// <see cref="OnUpdate"/> oxygen burn) it is
    /// <c>(deadline − now) / endurance</c> clamped to <c>[0,1]</c>; anything
    /// else returns <c>1.0f</c> (\"full\"/not-applicable), exactly like native.
    /// Endurance is read the same way <see cref="ChangeHull"/> arms the
    /// deadline (the loaded core's <c>FloatConstants[31]</c>, default 300 s)
    /// unless the P279 test seam overrides it. The own-ship update fills its
    /// otherwise-idle FUEL fraction slot with this value while adrift, since a
    /// coasting pod has no real fuel to report.
    /// </summary>
    public float LifepodEnduranceFraction(double now)
    {
        if (HullType.HasCapability(DataHullTypeIGC.HabmLifepod) &&
            StationId is null &&
            LifepodTimeToDie is { } deadline)
        {
            double e = (deadline - now) / LifepodEnduranceSeconds;
            return Math.Clamp((float)e, 0f, 1f);
        }
        return 1.0f;
    }

    /// <summary>The FUEL slot of a ship update: what is left in the tank, as native sends it (<c>SetFuel(GetMaxFuel(), m_fuel)</c>,
    /// shipIGC.h:1122,1145; igc.h:2381), 0 for a hull without a tank. A pod has no fuel: its owner reads the oxygen here, everyone else 1.</summary>
    internal float FuelSlotFraction(bool carryEndurance)
        => HullType.HasCapability(DataHullTypeIGC.HabmLifepod) ? (carryEndurance ? LifepodEnduranceFraction(Mission?.LastUpdate ?? 0.0) : 1f)
            : HullType.MaxFuel > 0f ? Math.Clamp(Fuel / HullType.MaxFuel, 0f, 1f) : 0f;

    /// <summary>
    /// Replace the ship's base hull — the port of
    /// <c>CshipIGC::SetBaseHullType</c> (<c>shipIGC.cpp:1352</c>) used by the
    /// death-respawn slice (P105) to turn a dead player's ship into their
    /// side's Lifepod hull (<c>FedSrv.CPP:12052</c> <c>pship-&gt;SetBaseHullType(pht)</c>).
    /// This hull-only primitive preserves hull fraction; lifecycle and purchase
    /// callers supply native's <c>m_fraction = 1.0f</c> reset
    /// (<c>shipIGC.cpp:1435</c>). Zeroes <c>StateM</c> like native
    /// <c>SetStateM(0)</c> (<c>shipIGC.cpp:1356</c>). Writing
    /// <see cref="_hull"/> in place flows <see cref="HullType"/>, <see cref="Mass"/>
    /// and the downstream damage / status readers automatically.
    /// <para>P1138 — the rest of native's <c>SetBaseHullType</c> lifecycle reset:
    /// <c>ResetDamageTrack()</c> (<c>shipIGC.cpp:1357</c>) and
    /// <c>SetRipcordModel(NULL)</c> (<c>:1403</c>), <c>m_nextLaunchSlot = 0</c>
    /// (<c>:1432</c>), the fresh hit-test body (<c>Load(...)</c>, <c>:1411-1417</c>,
    /// mirrored by clearing <see cref="Model.Hull"/>) and the per-part
    /// <c>CcloakIGC::Deactivate</c> (<c>cloakigc.cpp:151-159</c>) all fire here —
    /// see each block's own citation.</para>
    /// </summary>
    public void ChangeHull(DataHullTypeIGC hull)
    {
        _hull = hull;
        PartDamage = null;   // MA-045
        RefundableHullValue = 0;
        PendingTreasureOffer = null;
        StateM = 0;   // SetStateM(0), shipIGC.cpp:1356

        // B-03 — ResetDamageTrack() (shipIGC.cpp:1357, right after SetStateM(0)):
        // the swap starts a NEW life, so the pod must not inherit the fighter's
        // damage tally (which would credit the pod's later kill to whoever hit
        // the fighter hardest, shipIGC.cpp:1319-1331).
        ResetDamageTrack();

        // A-03 — SetRipcordModel(NULL) (shipIGC.cpp:1403, right after
        // m_myHullType.SetHullType at :1401): a hull swap always kills an active
        // ripcord. Without it a fighter that dies/is refitted mid-countdown
        // keeps the old anchor and the fresh hull (a pod, or the newly bought
        // ship reusing this object) is teleported by it when the countdown ends
        // (server UseRipcord, shipIGC.cpp:285-289).
        SetRipcordModel(null);

        // A-09 — m_nextLaunchSlot = 0 (shipIGC.cpp:1432): the round-robin launch
        // slot counter is part of the ship's runtime state that a hull change
        // resets; a carrier relaunched on a new hull starts its bay cycle over.
        NextLaunchSlot = 0;

        // B-01 — native re-loads the ship's hit-test body for the new hull on
        // every swap (Load(0, m_myHullType.GetModelName(), ...), shipIGC.cpp:
        // 1411-1417), so the next collision pass must stop using the body cached
        // for the old hull. This port caches the resolved .cvh on
        // <see cref="Model.Hull"/> once (Sector.EnsureShipHull fills only a null),
        // and this Ship object is REUSED on a BUY_LOADOUT hull swap
        // (Server.ShipCommands.cs ApplyLoadout → ChangeHull, FedSrv.CPP:6189 →
        // SetBaseHullType), so the stale cache made every later hull collide with
        // the first hull's geometry. Clear the hook here; the next combat pass
        // re-resolves the new model name.
        Hull = null;

        // A-08 — native's hull swap operates on a ship with NO parts left
        // (assert (m_parts.n() == 0), shipIGC.cpp:1369): the purchase/death path
        // terminates each part first (DeletePart → part->SetMountID(c_mountNA),
        // shipIGC.cpp:1483), and a cloak part's SetMountID change runs
        // CcloakIGC::Deactivate (cloakigc.cpp:151-159) — restoring full
        // visibility. The port's ChangeHull is a hull-only primitive that leaves
        // the loadout list to its callers, so the cloak emitter has to be
        // deactivated here explicitly to keep the same observable state.
        DeactivateCloak();

        // P279/P996 — the drifting Lifepod's oxygen countdown. Native arms
        // m_timeToDie = GetLastUpdate() + LifepodEndurance on a hull-swap to a
        // lifepod (shipIGC.cpp:1408) and the clock is only ever consulted while
        // the ship is in a cluster (Update, :361-363; GetEndurance,
        // shipIGC.h:2473-2491). A berthed ship is not in a cluster —
        // SetStation's AddShip "also sets the ship's cluster to NULL"
        // (shipIGC.h:441-459) — so P996 arms ONLY for a ship that is already in
        // space. The death-respawn hull-swap (FedSrv.CPP:12052) runs before
        // SetStation (:12064), exactly as here: the swap arms, and the dock
        // clears it. A non-lifepod hull has no clock at all.
        if (hull.HasCapability(DataHullTypeIGC.HabmLifepod) && StationId is null)
            ArmLifepodDeadline();
        else
            ClearLifepodDeadline();

        // P173: raise the host seam so the server can broadcast a real
        // FM_S_LOADOUT_CHANGE(96) — the whole current loadout (native raises
        // c_lcHullChange, shipIGC.cpp:1455; NULL part, matching native).
        RaiseLoadoutChange(null, LoadoutChange.HullChange);
    }

    /// <summary>The ship's energy pool. Seeded to <c>Hull.MaxEnergy</c> at construction.</summary>
    public float Energy { get; set; }

    private short _ammo;
    /// <summary>The ship's projectile ammo, clamped to the hull's maximum
    /// (native Igc/shipIGC.h:597-601).</summary>
    public short Ammo
    {
        get => _ammo;
        set => _ammo = (short)Math.Clamp((int)value, 0, Math.Max(0, (int)_hull.MaxAmmo));
    }

    /// <summary>Paid hull value eligible for trade-in. Free spawn/respawn hulls
    /// start at zero; a server purchase records the paid hull price.</summary>
    public int RefundableHullValue { get; set; }

    /// <summary>Mark the initial, unpaid hardware before the peer is seated.</summary>
    public void MarkSpawnLoadoutFree()
    {
        RefundableHullValue = 0;
        static MountedPart Free(MountedPart part) => new()
        {
            PartId = part.PartId, Type = part.Type, Amount = part.Amount,
            MountId = part.MountId, FractionMounted = part.FractionMounted,
            MountedFraction = part.MountedFraction, TimeLoaded = part.TimeLoaded,
            FunctionalWeapon = part.FunctionalWeapon, FreeSpawn = true,
        };
        for (int i = 0; i < _parts.Count; i++) _parts[i] = Free(_parts[i]);
        for (int i = 0; i < _cargo.Length; i++)
            if (_cargo[i] is { } part) _cargo[i] = Free(part);
    }

    private int _loadoutUpdateDepth;
    private bool _loadoutUpdateDirty;
    private bool _strategyInventoryDirty;
    private int _strategyInventoryDepth;

    /// <summary>Native queues one final loadout per purchase/swap
    /// (FedSrv/fsship.cpp:694-735). Nested batches publish only at the outer end.</summary>
    public IDisposable BeginLoadoutUpdate()
    {
        _loadoutUpdateDepth++;
        return new LoadoutUpdate(this);
    }

    private sealed class LoadoutUpdate(Ship ship) : IDisposable
    {
        private Ship? _ship = ship;
        public void Dispose()
        {
            if (_ship is not { } owner) return;
            _ship = null;
            if (--owner._loadoutUpdateDepth == 0 && owner._loadoutUpdateDirty)
            {
                owner._loadoutUpdateDirty = false;
                owner.Mission?.Site.LoadoutChangeEvent(owner, null!, LoadoutChange.Mounted);
            }
            if (owner._loadoutUpdateDepth == 0 && owner._strategyInventoryDirty)
            {
                owner._strategyInventoryDirty = false;
                owner.ObserveStrategyInventory();
            }
        }
    }

    private void RaiseLoadoutChange(IPartIgc? part, LoadoutChange change)
    {
        if (_loadoutUpdateDepth > 0) _loadoutUpdateDirty = true;
        else Mission?.Site.LoadoutChangeEvent(this, part!, change);
    }

    /// <summary>Native quantity ceilings: packigc.h:102-123 and
    /// launchertypeigc.h:130-145 (hull capacity / expendable size, minimum 1).</summary>
    public static short ClampPartAmount(DataHullTypeIGC hull, StaticCore? core, DataPartTypeIGC type, int amount)
    {
        int max;
        if (type.Type is DataPartTypeIGC.Pack pack)
            max = pack.PackType == cPackAmmo ? hull.MaxAmmo : (int)Math.Min(short.MaxValue, hull.MaxFuel);
        else if (IsLauncherType(type.Type))
        {
            int capacity = type.EquipmentType switch
            {
                EquipmentType.Magazine => hull.CapacityMagazine,
                EquipmentType.Dispenser => hull.CapacityDispenser,
                _ => hull.CapacityChaffLauncher,
            };
            int size = type.Type switch
            {
                DataPartTypeIGC.MissileLauncher m when core is not null && core.MissileTypes.TryGetValue(m.ExpendableTypeId, out var t) => t.LauncherExpendableSize,
                DataPartTypeIGC.MineLauncher m when core is not null && core.MineTypes.TryGetValue(m.ExpendableTypeId, out var t) => t.LauncherExpendableSize,
                DataPartTypeIGC.ProbeLauncher m when core is not null && core.ProbeTypes.TryGetValue(m.ExpendableTypeId, out var t) => t.LauncherExpendableSize,
                DataPartTypeIGC.ChaffLauncher m when core is not null && core.ChaffTypes.TryGetValue(m.ExpendableTypeId, out var t) => t.LauncherExpendableSize,
                _ => 1,
            };
            max = Math.Max(1, capacity / Math.Max(1, size));
        }
        else max = short.MaxValue;   // weapons & other single-item equipment: no per-unit
                                     // capacity — native clamps only pack/launcher quantities
                                     // (packigc.h:102-123, launchertypeigc.h:130-145); only the
                                     // non-negative bound below applies.
        return (short)Math.Clamp(amount, 0, Math.Clamp(max, 0, short.MaxValue));
    }

    /// <summary>
    /// P412 — the ship's fuel pool (afterburner propellant), the live port of
    /// native <c>CshipIGC::m_fuel</c> (<c>shipIGC.h:623-651</c>): a real float
    /// clamped to <c>Hull.MaxFuel</c> by <see cref="SetFuel"/>. Seeded to
    /// <c>Hull.MaxFuel</c> at construction (mirroring how <see cref="Ammo"/>/
    /// <see cref="Energy"/> start full). Written exclusively through
    /// <see cref="SetFuel"/> so the clamp and the depleted-notification
    /// debounce always apply; read directly here and by the afterburner sim.
    /// Backed by <c>_fuel</c> (never a separate auto-property storage).
    /// </summary>
    public float Fuel => _fuel;

    /// <summary>
    /// P412 — the port of native <c>CshipIGC::SetFuel(float)</c>
    /// (<c>shipIGC.h:627-651</c>): clamp to <c>Hull.MaxFuel</c>, assign, and on
    /// the &gt;0 → 0 transition arm the half-mount-rate reload debounce then
    /// attempt an <c>ET_Afterburner</c> auto-reload (drain a spare fuel pack
    /// from cargo into <see cref="Fuel"/>), exactly as <see cref="Ammo"/>'s
    /// zero-transition drives <see cref="TryAutoReloadAmmo"/>. Every fuel
    /// mutation — the afterburner's per-tick burn (<c>afterburnerIGC.cpp:153,157</c>),
    /// the fuel-pack RELOAD drain (<c>FedSrv.CPP:6587</c>), station top-up
    /// (<c>stationIGC.cpp:474</c>), treasure refill (<c>shipIGC.h:1342</c>) and
    /// child-ship inheritance (<c>shipIGC.cpp:3538</c>) — funnels through here.
    /// </summary>
    public void SetFuel(float newVal)
    {
        float maxFuel = _hull.MaxFuel;
        if (newVal > maxFuel) newVal = maxFuel;

        float oldFuel = _fuel;
        _fuel = newVal;

        // Zero-transition block (shipIGC.h:636-650): arm the debounce then try
        // to reload from a fuel pack. Mirrors the Ammo pattern (TryAutoReloadAmmo
        // checks the debounce itself), so SetFuel just fires it on the >0→0 edge.
        // P764 — the ask routes through the IIgcSite seam exactly like native
        // (shipIGC.h:643: pigc->Reload(this, NULL, ET_Afterburner)); see
        // SiteReload. SIM-0233.
        if (newVal == 0.0f && oldFuel > 0.0f)
            SiteReload(EquipmentType.Afterburner, LastUpdate);
    }

    /// <summary>
    /// P412 — apply a <c>c_tcPowerup</c> treasure's <see cref="PowerupCode"/>
    /// bitmap, the port of the <c>c_tcPowerup</c> case of native
    /// <c>CshipIGC::HitTreasure</c> (<c>shipIGC.h:1326-1346</c>). Each set flag
    /// tops its pool to max: hull and mounted shield to 1.0, energy to
    /// <c>MaxEnergy</c>, fuel via <see cref="SetFuel(float.MaxValue)"/> (clamped
    /// to the real <c>MaxFuel</c>), and ammo to <c>MaxAmmo</c> (native's
    /// <c>SetAmmo(0x7fff)</c> clamps to max). Invoked by the server's powerup-
    /// treasure pickup (<c>Server.PerformTreasurePickup</c>).
    /// </summary>
    public void ApplyPowerup(int bits)
    {
        if ((bits & (int)PowerupCode.Hull) != 0)
            SetFraction(1.0f);
        if ((bits & (int)PowerupCode.Shield) != 0)
        {
            if (_parts.Any(p => p.EquipmentType == EquipmentType.Shield))
                _shieldFraction = 1.0f;
        }
        if ((bits & (int)PowerupCode.Energy) != 0)
            Energy = EffectiveMaxEnergy();
        if ((bits & (int)PowerupCode.Fuel) != 0)
            SetFuel(float.MaxValue);
        if ((bits & (int)PowerupCode.Ammo) != 0)
            Ammo = _hull.MaxAmmo;
    }

    /// <summary>P412 — the reload-cooldown deadline (<c>m_timeReloadFuel</c>,
    /// <c>shipIGC.h:2609</c>) armed by <see cref="SetFuel"/>'s zero-transition
    /// and consumed by <see cref="TryAutoReloadFuel"/> — the exact structural
    /// sibling of <see cref="Ship._timeReloadAmmo"/>.</summary>
    private double _timeReloadFuel;

    /// <summary>P412 — the backing field of <see cref="Fuel"/>.</summary>
    private float _fuel;

    /// <summary>
    /// P269 — the ship's cloaking <b>visible fraction</b>: 1.0 = fully visible,
    /// falling toward <c>1 − MaxCloaking</c> as the mounted cloak engages. The
    /// direct port of the C++ <c>CshipIGC::GetCloaking()</c> value
    /// (<c>shipIGC.h:269</c>), which the cloak writes each tick as
    /// <c>SetCloaking(1 − m_cloaking)</c> (<c>cloakigc.cpp:121</c>) and which
    /// <c>GetSignature()</c> multiplies the base signature by
    /// (<c>shipIGC.h:268-270</c>) — the mechanism by which a cloaked ship shrinks
    /// its detection radius (<c>InScannerRange</c>, <c>shipIGC.h:353</c>). Starts
    /// at 1.0 (visible), matching the C++ constructor <c>m_cloaking(1.0f)</c>
    /// (<c>shipIGC.cpp:36</c>).
    /// </summary>
    public float Cloaking { get; private set; } = 1.0f;

    /// <summary>
    /// P269 — true while the mounted cloak's emitter is engaged (the C++
    /// <c>CcloakIGC::m_fActive</c>, <c>cloakigc.h:161</c>): the cloak has begun
    /// drawing energy and reducing the ship's signature. Distinct from "fully
    /// invisible" — <see cref="Cloaking"/> ramps smoothly toward its floor
    /// (<c>cloakigc.cpp:85-122</c>), so a freshly-engaged cloak is still partly
    /// visible. Read by tests and by <see cref="UpdateCloak"/>; detection uses
    /// <see cref="Cloaking"/> via <see cref="EffectiveSignature"/>.
    /// </summary>
    public bool IsCloaked => _cloakEmitterActive;

    // ── P269 cloak-part runtime (the C++ CcloakIGC member state) ────────────
    // Native keeps this on a per-mounted CcloakIGC object (cloakigc.h:157-161);
    // this port realises at most the singular ET_Cloak@0 slot, so the two
    // CcloakIGC members fold onto the ship, sourced from the mounted part each
    // tick (UpdateCloak). _cloakEmitterActive = CcloakIGC::m_fActive (the
    // emitter is on); _cloakLevel = CcloakIGC::m_cloaking (0 → MaxCloaking), the
    // ramp state the ship's Cloaking = 1 − _cloakLevel is derived from.
    private bool _cloakEmitterActive;
    private float _cloakLevel;

    /// <summary>P892c — an explicit signature override (<c>SetSignatureAction</c>,
    /// setsignatureaction.cpp:49-53 → <c>ImodelIGC::SetSignature</c>, modelIGC.h:283-290). When set,
    /// <see cref="EffectiveSignature"/> returns it verbatim (native writes <c>m_signature</c> and ship
    /// <c>GetSignature()</c> = <c>m_signature · m_cloaking</c>, shipIGC.h:268-270), replacing the
    /// computed base sum. This gives the training mission a settable visibility override — Mission 4
    /// raises the four enemy miners' signatures to 1.0e6 (mission4.cs) so they dominate the
    /// scan-visibility math (<c>Sector.ResolveCrossSideVisibility</c>).</summary>
    private float? _signatureOverride;

    /// <summary>Set the ship's signature override (native <c>ImodelIGC::SetSignature</c>,
    /// modelIGC.h:283-286 — a raw writable signature slot).</summary>
    public void SetSignature(float signature) => _signatureOverride = signature;


    /// <summary>
    /// P269 — the ship's effective detection signature, the port of
    /// <c>CshipIGC::GetSignature()</c> = <c>baseSignature · GetCloaking()</c>
    /// (<c>shipIGC.h:268-270</c>). The base is the hull signature plus every
    /// active part's contribution, all scaled by <see cref="Cloaking"/>. Fed to
    /// <see cref="Model.Sector.ResolveCrossSideVisibility"/> so the per-object
    /// detection sweep (<c>VisibilityMath.DetectionRadius = scannerRadius +
    /// targetRadius + scannerRange · targetSignature</c>) uses a reduced
    /// signature for a cloaked ship — exactly the native <c>m = scannerRange ·
    /// target.GetSignature()</c> (shipIGC.h:353) that makes a fully-cloaked ship
    /// effectively undetectable within ordinary detection range.
    /// </summary>
    // Native active-part additions: weaponIGC.h:109,122; afterburnerIGC.h:78,89;
    // shieldIGC.h:72,76; magazineigc.h:74,78; dispenserigc.h:74,79.
    public float EffectiveSignature
    {
        get
        {
            if (_signatureOverride is { } ov) return ov * Cloaking;
            // P817: native travel's personal-scanner check also reads this each
            // tick. Preserve the signature sums without allocating LINQ iterators.
            double weapons = 0, parts = 0; // Enumerable.Sum(float) used double accumulators.
            for (int i = 0; i < _weapons.Count; i++)
            {
                var weapon = _weapons[i];
                if (!weapon.Active) continue;
                MountedPart? mounted = null;
                for (int j = 0; j < _parts.Count; j++)
                    if (_parts[j].FunctionalWeapon == weapon) { mounted = _parts[j]; break; }
                if (mounted is not null) weapons += mounted.Type.Signature;
                else if (Mission is { } mission)
                    // StaticCore's private constructor stores a Dictionary here.
                    foreach (var part in ((Dictionary<short, DataPartTypeIGC>)mission.Core.PartTypes).Values)
                        if (part.Type == weapon.Type) { weapons += part.Signature; break; }
            }
            for (int i = 0; i < _parts.Count; i++)
            {
                var part = _parts[i];
                if (part.MountId == 0 && part.EquipmentType is EquipmentType.Shield or EquipmentType.Magazine or EquipmentType.Dispenser or EquipmentType.ChaffLauncher)
                    parts += part.Type.Signature;
            }
            return (HullType.Signature + (float)weapons + (float)parts
                + (_afterburnerActive && _mountedAfterburner is { } ab ? ab.Type.Signature : 0f)
                + (_cloakEmitterActive && _mountedCloak is { } ck ? ck.Type.Signature : 0f)) * Cloaking;
        }
    }

    /// <summary>
    /// Fractional hull integrity (<c>m_fraction</c>): 1.0 = full hull, 0.0 =
    /// dead. Damage reduces it by <c>leakage · dtmArmor / maxHP</c>
    /// (<c>shipIGC.cpp:1298</c>); death is the moment it reaches &lt;= 0. Read
    /// by <see cref="ServerShipUpdate"/> so the wire hull fraction reflects
    /// real damage taken.
    /// </summary>
    public float Fraction => _fraction;

    /// <summary>Native igc.h:635-637; the current environmental warnings.</summary>
    public ShipWarningMask WarningMask { get; private set; }

    /// <summary>The mounted shield's charge fraction (0..1); 0 when no shield is
    /// mounted. Port of the C++ <c>CshieldIGC::GetFraction()</c>
    /// (<c>shieldIGC.h:122-125</c>). Written by <see cref="ReceiveDamage"/>
    /// (absorption) and read by <see cref="Wire.ServerShipUpdate.FromModel"/>
    /// so the wire byte 41 reflects real shield state.</summary>
    public float ShieldFraction => _shieldFraction;

    /// <summary>Whether a shield part is currently mounted. Native's target
    /// fraction block only writes <c>bpTargetShield</c> when
    /// <c>GetMountedPart(ET_Shield, 0)</c> is non-null (FedSrv.CPP:4093-4096);
    /// a shieldless ship leaves the byte at 255.</summary>
    public bool HasMountedShield => MountedShieldType() is not null;

    /// <summary>Absolute hull hit points = <c>Fraction · effective max hit points</c>
    /// (GA-scaled: the native <c>IshipIGC::GetHitPoints() = m_fraction ·
    /// m_myHullType.GetHitPoints()</c> with <c>GetHitPoints()</c> applying
    /// <c>c_gaMaxArmorShip</c>, shipIGC.h:335-338 / shipIGC.cpp:4569-4573).</summary>
    public float HitPoints => _fraction * EffectiveMaxHitPoints();

    /// <summary>True once the hull is dead (<c>m_fraction &lt;= 0</c>).</summary>
    public bool Dead => _fraction <= 0.0f;

    // Native <c>m_timePreviouslySpotted</c> (<c>shipIGC.h:2669</c>), seeded to 0
    // at creation (<c>shipIGC.cpp:200</c>). Read/written only through
    // <see cref="RecentlySpotted"/>/<see cref="MarkPreviouslySpotted"/>.
    private double _timePreviouslySpotted;

    /// <summary>Native <c>c_dtPreviouslySpotted</c>-style window in
    /// <c>IshipIGC::RecentlySpotted</c> (<c>shipIGC.h:1892-1895</c>):
    /// <c>GetMyLastUpdate() &lt; m_timePreviouslySpotted + 50.0f</c>.</summary>
    private const double PreviouslySpottedWindow = 50.0;

    /// <summary>
    /// Stamp this ship as just spotted — the port of
    /// <c>CshipIGC::MarkPreviouslySpotted</c> (<c>shipIGC.h:1887-1890</c>,
    /// <c>m_timePreviouslySpotted = GetMyLastUpdate()</c>). Native's
    /// <c>ThingSiteImpl::UpdateSideVisibility</c> calls this the first time
    /// <b>any</b> enemy side spots a high-value hull, "no matter by whom"
    /// (<c>FedSrv.CPP:10979-10981</c>), so the same miner/builder/capital can be
    /// credited to a player's <c>AddTargetSpot</c> at most once per window across
    /// <em>every</em> spotting side. The model clock is the port's
    /// <c>GetMyLastUpdate()</c> equivalent (<see cref="Model.LastUpdate"/>).
    /// </summary>
    public void MarkPreviouslySpotted() => _timePreviouslySpotted = LastUpdate;

    /// <summary>
    /// Whether this ship was spotted within the last 50 s — the port of
    /// <c>CshipIGC::RecentlySpotted</c> (<c>shipIGC.h:1892-1895</c>).
    /// </summary>
    public bool RecentlySpotted() => LastUpdate < _timePreviouslySpotted + PreviouslySpottedWindow;

    /// <summary>
    /// Set the fractional hull integrity — the port of
    /// <c>CshipIGC::SetFraction(float)</c> (<c>shipIGC.h:311-318</c>): a direct
    /// write of <c>m_fraction</c> (the native also mirrors into
    /// <c>m_fractionLastOrder</c> and calls <c>RemoveDamage</c>, neither of which
    /// this port models — fraction is the sole hull-integrity state here, exactly
    /// how <see cref="RepairAndRefuel"/> and the respawn slice already mutate
    /// <c>_fraction</c>). Used by the eject seam to restore a surviving eject pod
    /// to a non-dead state (see <c>Server.EjectSurvivor</c>); also the natural
    /// unit-test seam for <see cref="Dead"/>.
    /// </summary>
    public void SetFraction(float value)
    {
        _fraction = value;
        if (value >= 1f) PartDamage = null;   // MA-045: what fills the hull fixes the parts
        if (Dead) PendingTreasureOffer = null; // H-30: clear the pending treasure offer on death
        if (value > _fractionLastOrder) _fractionLastOrder = value; // shipIGC.h:316-317
    }

    /// <summary>P494 — set the mounted shield's charge fraction (native
    /// <c>pshield-&gt;SetFraction(1.0f)</c>, FedSrv.CPP:12952-12954). The public
    /// write counterpart of the read-only <see cref="ShieldFraction"/> getter,
    /// used by the dock auto-restock's pool refill.</summary>
    public void SetShieldFraction(float value) => _shieldFraction = value;

    /// <summary>The sector this ship was placed into, set by <c>Mission.PlaceShip</c> — the analogue of the C++ <c>GetCluster()</c>, which the weapon reads to place a projectile (<c>weaponIGC.cpp:177</c>). <c>null</c> before placement. The warp-transit slice reassigns this (<c>cfsship.cpp::SetCluster</c> route) so a ship that crosses an aleph genuinely changes sector.</summary>
    private Sector? _sector;
    public Sector? Sector
    {
        get => _sector;
        set
        {
            if (ReferenceEquals(_sector, value)) return;
            // A-03 — native <c>SetCluster</c> clears any active ripcord before
            // touching the cluster list (<c>SetRipcordModel(NULL)</c> inside
            // <c>if (cluster || pclusterOld)</c>, <c>Igc/shipIGC.h:200-210</c>,
            // plus the <c>droneRipMaskIGC</c> indicator reset, ":213"). This
            // property is the port's <c>GetCluster()</c>/<c>SetCluster()</c>, so a
            // warp transit (ServerHost's aleph move, cfsship.cpp:134), a dock,
            // a rescue move or a respawn drops a ripcord that was mid-countdown —
            // otherwise the arriving ship stays armed and the next tick teleports
            // it back through the old anchor.
            SetRipcordModel(null);
            _sector = value;
            ArriveTrainingSector(value);
        }
    }

    /// <summary>
    /// P762b — native <c>CmodelIGC::GetRadius()</c> for a ship: the hit-test
    /// radius, set at construction to <c>0.5f * hull length</c>
    /// (<c>Igc/shipIGC.cpp:1419</c>) and read by the drilling-debris offset
    /// (<c>shipIGC.cpp:888-890</c>). This port builds every ship collider with
    /// that same radius (<see cref="CreateCollider"/> callers use
    /// <c>0.5f * HullType.Length</c>), so this property names it once instead
    /// of repeating the expression at native call sites.
    /// </summary>
    public float Radius => 0.5f * HullType.Length;

    /// <summary>
    /// Sim-time of the ship's most recent warp transit. Players use the native
    /// accepted-update handshake (FedSrv/fsship.cpp:1173-1190). The sector's
    /// cooldown window (<see cref="Sector.WarpCooldownSeconds"/>) applies to
    /// players only — native NPCs remain Ready with no cooldown
    /// (fsship.cpp:74-82), so P857 exempts them from the window
    /// (Sector.ResolveAlephShip).
    /// </summary>
    public double LastWarpTime { get; set; } = double.NegativeInfinity;

    /// <summary>OS2 — the last bounce off a station or rock the simulation resolved: its contact time and the normal,
    /// which points away from the wall.</summary>
    internal (double Time, Vector3 Normal) LastStaticBounce { get; set; } = (double.NegativeInfinity, Vector3.Zero);

    /// <summary>How much later than the contact a pose may be stamped and still count as older: one report interval
    /// (<c>c_dsecUpdateClient</c>, <c>Inc/Messages.h:226</c>). The client's clock may be a server tick off.</summary>
    internal const double BounceReportSlack = 0.15;

    /// <summary>OS2 — does a pose reported for <paramref name="time"/> describe the ship before its last bounce? It must be
    /// that old and still fly at the wall. The sender's own machine bounces too, so its next pose shows it; taking this
    /// one would put the ship into the wall a second time, with a second bounce, noise and damage.</summary>
    internal bool PredatesBounce(double time, Vector3 velocity) =>
        time < LastStaticBounce.Time + BounceReportSlack && velocity * LastStaticBounce.Normal < 0f;

    /// <summary>P760 — native <c>CFSShip::WarpState</c>
    /// (<c>fsship.h:188-209</c>; <c>fsship.cpp:1185-1191</c>). Player ships only:
    /// <c>NoUpdate</c> immediately after a warp transit, <c>Waiting</c> after the
    /// first accepted ship update (armed until <c>TimeNextWarp</c>), and
    /// <c>Ready</c> once a later update arrives after that time. NPCs never leave
    /// <c>Ready</c> (<c>fsship.cpp:79-82</c>).</summary>
    public WarpState PlayerWarpState { get; set; } = WarpState.Ready;

    /// <summary>P760 — the sim-time at which a player's <c>WarpState.Waiting</c>
    /// re-arms to <c>Ready</c> (<c>fsship.cpp:1188</c>: <c>g.timeNow + 2.0f</c>).
    /// </summary>
    public double TimeNextWarp { get; set; } = double.NegativeInfinity;

    /// <summary>P760 — a ship may enter an aleph only when it is warp-ready.
    /// Players use the update handshake; NPCs are always ready (P857: with no
    /// <see cref="LastWarpTime"/> cooldown — see Sector.ResolveAlephShip).</summary>
    public bool WarpReady => IsNpc || PlayerWarpState == WarpState.Ready;

    /// <summary>
    /// P591b — the warp this ship most recently arrived <b>through</b> (the
    /// destination-side partner warp it emerged at), or <c>-1</c> once it has
    /// cleared that aleph's transit volume. The player-only warp re-entry guard
    /// (<c>Model.Sector.ResolveAlephShip</c>) refuses to re-transit this
    /// warp while a PLAYER is still inside its transit volume, completing the
    /// native "don't re-enter the arrival aleph" behaviour (the emergent
    /// outward velocity + <c>m_warpState</c> cooldown, <c>fsship.cpp:71-137,
    /// 1185-1191</c>) that the flat 2&nbsp;s <see cref="LastWarpTime"/>
    /// cooldown alone cannot guarantee for a slow/heavy player that turns back
    /// toward the aleph it just came through. Native NPCs are not latched
    /// (P857); the guard is a non-native, opt-in safety net, OFF by default
    /// (<c>Sector.WarpReEntryGuardEnabled</c>). Set by the host transit on the
    /// sim thread and cleared by the guard once the ship leaves the volume.
    /// </summary>
    public int LastArrivalWarpId { get; set; } = -1;

    /// <summary>
    /// P591c — how many times the (non-native) warp re-entry guard has actually
    /// blocked a re-crossing of this ship's arrival aleph. Incremented by
    /// <c>Sector.ResolveAlephCollisions</c> each time it refuses to re-transit
    /// the arrival warp. After the P591c routing fix this must stay ≈0 over a
    /// showcase (a healthy native-like drone never tries to re-enter the aleph
    /// it just came through); a non-zero count is the diagnostic signal that
    /// the routing regressed and the safety net is doing real work.
    /// </summary>
    public int NumWarpReEntryBlocks { get; set; }

    /// <summary>
    /// P591c — the warp this ship's autopilot is CURRENTLY routing toward as its
    /// next hop, or <c>-1</c> when there is none (same-cluster/final goal, or no
    /// path). Set every tick by <see cref="CrossClusterWarpGoal"/> when it
    /// resolves a warp goal; reset to <c>-1</c> at the top of
    /// <see cref="ApplyNpcAutopilot"/>. Lets the (non-native) re-entry guard
    /// distinguish an UNINTENTIONAL drift back through the arrival aleph (goal is
    /// a DIFFERENT warp → hold it) from an INTENTIONAL re-crossing (goal IS the
    /// arrival aleph → let it through, matching native where a ship that chooses
    /// to go back through the aleph it just came through may do so after the ~2 s
    /// re-arm). Without this, the guard would trap any ship whose genuine route
    /// leads back through its arrival aleph (e.g. a combat bot pursuing an enemy
    /// back across the border it entered by).
    /// </summary>
    public int IntendedNextWarpId { get; set; } = -1;

    /// <summary>
    /// Sim-time of the ship's most recent undock, or <c>NegativeInfinity</c>
    /// if it has never launched. Mirrors <see cref="LastWarpTime"/>'s own
    /// debounce shape for the analogous problem on the dock side: without
    /// this, <see cref="Model.Sector.ResolveDockCollisions"/> re-latches a
    /// freshly-undocked ship the moment it drifts back inside
    /// <see cref="Model.Sector.DockRadius"/> — confirmed live (P74/P75):
    /// a ship reorienting toward a distant autopilot target can wander
    /// within that radius for a real, non-trivial stretch of sim-time
    /// before it settles onto a committed heading, regardless of how it was
    /// launched. Checked against
    /// <see cref="Model.Sector.LaunchCooldownSeconds"/>. Owned and written
    /// by the undock handler on the sim thread.
    /// </summary>
    public double LastLaunchTime { get; set; } = double.NegativeInfinity;

    /// <summary>
    /// P381 — the sim-time the ship last became docked, the port of native's
    /// per-ship "docked since" clock that <c>IshipIGC::OkToLaunch</c>'s ~10&nbsp;s
    /// minimum reads (<c>shipIGC.h:1914-1915</c>: <c>now &gt;
    /// GetMyLastUpdate() + 10.0f</c>; <c>MyLastUpdate</c> is not updated while
    /// docked, so it pins the dock transition). Stamped with the server's
    /// sim-time at every site that latches <see cref="StationId"/> to a
    /// non-null value (normal dock, board, rescue, teleport, lifepod respawn —
    /// see P381_NPC_AUTOLAUNCH.md), and read by the per-tick
    /// <c>RunNpcAutoLaunch</c> pass (Server.Docking.cs) to decide when a docked
    /// drone has sat long enough to undock on its own. <b>Default
    /// <c>double.NegativeInfinity</c></b> (matching <see cref="LastLaunchTime"/>'s
    /// own default) so a ship that starts undocked reads as having been docked
    /// "forever ago" and never spuriously triggers the timer — the pass only
    /// considers ships whose <see cref="StationId"/> is actually non-null.
    /// Owned and written on the sim thread, alongside the dock latches.
    /// </summary>
    public double LastDockTime { get; set; } = double.NegativeInfinity;

    /// <summary>
    /// P574 — per-ship mine-pop explosion throttle stamp, the port of native
    /// <c>CshipIGC::m_timeLastMineExplosion</c> (<c>shipIGC.h:2021-2023</c>,
    /// initialized to 0). Each tick <see cref=\"Sector.ResolveMineDetonations\"/>
    /// plays at most one <c>c_etMine</c> explosion per ship, gated by
    /// <c>m_maxMineTime &gt; m_timeLastMineExplosion + 0.5f</c> — so a ship
    /// ploughing through a field pops once per 0.5 s even when several mines bite
    /// it in the same tick. Written on the sim thread alongside the other mine
    /// bookkeeping.
    /// </summary>
    public double TimeLastMineExplosion;

    /// <summary>Not native state. A sector damage pass sets the
    /// source of the hit it is about to apply; <see cref="ReceiveDamage"/> takes and
    /// clears it, and stamps <see cref="KillingHit"/> when the hit is lethal. Telemetry, except that
    /// zombie games read its gun part id (<see cref="IIgcSite.HullDamagedEvent"/>).</summary>
    public HitSource PendingHit;

    /// <summary>Telemetry only: the source of the hit that killed or ejected this
    /// ship, read by the server's kill log inside KillShipEvent. Compare its
    /// <see cref="HitSource.Time"/> with the event time before trusting it.</summary>
    public HitSource KillingHit { get; private set; }

    /// <summary>
    /// P117 — the carrier's round-robin launch-slot counter, the port of
    /// <c>CshipIGC::m_nextLaunchSlot</c> (<c>shipIGC.h:2168-2172</c>). Each
    /// <see cref="GetLaunchSlot"/> advances it modulo the carrier's real launch
    /// slot count, so consecutive landings distribute across the bay's
    /// <c>launchN</c> frames instead of always reusing slot 0.
    /// </summary>
    public int NextLaunchSlot { get; set; }

    /// <summary>
    /// P117 — the port of <c>CshipIGC::GetLaunchSlot()</c>
    /// (<c>shipIGC.h:2168-2172</c>): advance the carrier's round-robin counter
    /// mod the bay's launch-slot count and return it. Caller must supply a
    /// positive <paramref name="launchSlotCount"/> (guarded by the two branch
    /// structure of the native relaunch, <c>FedSrv.CPP:12970-13000</c>); a
    /// zero count falls back to <c>0</c> rather than dividing by zero.
    /// </summary>
    public short GetLaunchSlot(int launchSlotCount)
    {
        NextLaunchSlot = launchSlotCount > 0 ? (NextLaunchSlot + 1) % launchSlotCount : 0;
        return (short)NextLaunchSlot;
    }

    private List<(Weapon Weapon, short Mount)>? _turretWeaponScratch;
    private bool _turretWeaponScratchInUse;

    private void UpdateMountedWeapons(double now, double dt)
    {
        int selected = (int)(StateM & ShipControlState.SelectedWeaponMask);
        for (int i = _hull.MaxFixedWeapons; i > 0; i--)
        {
            int mount = (i + selected) % _hull.MaxFixedWeapons;
            // First match, including duplicate MountIds, exactly as FirstOrDefault.
            for (int j = 0; j < _weapons.Count; j++)
                if (_weapons[j].MountId == mount) { _weapons[j].Update(now); break; }
        }
        if (_weapons.Count == 0) return;
        bool ownsScratch = !_turretWeaponScratchInUse;
        var turrets = ownsScratch ? _turretWeaponScratch ??= [] : new List<(Weapon Weapon, short Mount)>();
        if (ownsScratch) _turretWeaponScratchInUse = true;
        try
        {
            // OrderBy buffers the selected weapon objects/keys before it calls
            // Update. Preserve that snapshot even if a firing callback changes
            // the loadout. Stable insertion keeps equal mounts in list order.
            for (int i = 0; i < _weapons.Count; i++)
            {
                var weapon = _weapons[i];
                if (weapon.MountId < _hull.MaxFixedWeapons) continue;
                int at = turrets.Count;
                turrets.Add((weapon, weapon.MountId));
                while (at > 0 && turrets[at - 1].Mount > weapon.MountId)
                {
                    turrets[at] = turrets[at - 1];
                    at--;
                }
                turrets[at] = (weapon, weapon.MountId);
            }
            for (int i = 0; i < turrets.Count; i++)
            {
                var weapon = turrets[i].Weapon;
                if (weapon.MountId >= _hull.MaxFixedWeapons && weapon.Gunner is { } gunner)
                {
                    // Keep native value-copy semantics, including old basis
                    // references retained by callbacks. Pooling this mutable
                    // Orientation would mutate a previously published value.
                    Orientation o = gunner.Orientation.Copy();
                    gunner.ExecuteTurretMove(now - dt, now, o);
                    gunner.SetOrientation(o);
                }
                weapon.Update(now);
            }
        }
        finally
        {
            turrets.Clear();
            if (ownsScratch) _turretWeaponScratchInUse = false;
        }
    }

    /// <summary>The weapons mounted on this ship, in mount order. Driven by
    /// <see cref="OnUpdate"/> so they fire only within the authoritative tick.
    /// Realised from the ship's <see cref="Mission"/> core at mount time. This is
    /// the functional subset of <see cref="Parts"/> (every realized weapon is also
    /// in <see cref="Parts"/>, carrying its <see cref="MountedPart.FunctionalWeapon"/>).</summary>
    public IReadOnlyList<Weapon> Weapons => _weapons;

    private readonly List<Weapon> _weapons = [];

    /// <summary>
    /// Every part mounted on this ship, in mount order — the generalized
    /// loadout (see <see cref="MountPart"/>). Superset of <see cref="Weapons"/>:
    /// <c>Weapon</c> subtypes that realized a projectile appear here (their
    /// <see cref="MountedPart.FunctionalWeapon"/> non-null) <em>and</em> in
    /// <see cref="Weapons"/>; the other subtypes
    /// (shield/cloak/afterburner/pack) appear here only, as inert bookkeeping
    /// with a null <see cref="MountedPart.FunctionalWeapon"/> (representable +
    /// round-trippable, not yet functional — Phase 2). This is what the server
    /// echoes back in a <c>BUY_LOADOUT_ACK</c> tail.</summary>
    public IReadOnlyList<MountedPart> Parts => _parts;

    /// <summary>P760 — a ship is "using an area-effect weapon" when any mounted
    /// weapon fires a projectile whose <c>BlastRadius</c> is positive
    /// (<c>shipIGC.h:788</c>; <c>FedSrv.CPP:13709</c>). Used by
    /// <see cref="IIgcSite.CommandChangedEvent"/> to decide whether
    /// <c>c_cmdCurrent</c> order changes are forwarded to the sector-flying
    /// group.</summary>
    public bool IsUsingAreaOfEffectWeapon
    {
        get
        {
            foreach (var part in _parts)
            {
                if (part.FunctionalWeapon is not { } fw) continue;
                if (fw.ProjectileType is { } pt && pt.BlastRadius > 0f) return true;
            }
            return false;
        }
    }

    private readonly List<MountedPart> _parts = [];

    /// <summary>
    /// P317 — a monotonic revision counter for the ship's equipped loadout
    /// (<see cref="Parts"/>). Bumped on every mutation that can change the
    /// wire-visible snapshot fields a <c>PartData</c> carries
    /// (PartId/Amount/MountId, or list membership); deliberately NOT bumped on
    /// <c>FractionMounted</c>-only rewrites, which the snapshot does not
    /// include (so the server's loadout-re-export gate, which compares that
    /// snapshot, must not fire for them). Lets
    /// <c>Server.BroadcastShipStates</c> replace its per-(recipient,subject)
    /// per-tick <c>SnapshotParts</c> allocation-and-compare (the O(peers²)
    /// wall) with a cheap integer equality check against what it last told
    /// each recipient — the snapshot is only ever recomputed when the loadout
    /// actually changes.</summary>
    public long LoadoutVersion => _loadoutVersion;
    private long _loadoutVersion;

    private void BumpLoadout()
    {
        _loadoutVersion++;
        ObserveStrategyInventory();
    }
    private void ObserveStrategyInventory()
    {
        if (Mission?.Site.StrategyInventoryEnabled != true) return;
        if (_loadoutUpdateDepth > 0 || _strategyInventoryDepth > 0) _strategyInventoryDirty = true;
        else Mission.Site.StrategyInventoryEvent(this);
    }

    // Observation batching has no effect on the native loadout/wire batch.
    private readonly struct StrategyInventoryUpdate : IDisposable
    {
        private readonly Ship? _owner;
        internal StrategyInventoryUpdate(Ship owner)
        {
            _owner = owner.Mission?.Site.StrategyInventoryEnabled == true ? owner : null;
            if (_owner is not null) _owner._strategyInventoryDepth++;
        }
        public void Dispose()
        {
            if (_owner is null) return;
            if (--_owner._strategyInventoryDepth == 0 && _owner._loadoutUpdateDepth == 0 && _owner._strategyInventoryDirty)
            {
                _owner._strategyInventoryDirty = false;
                _owner.ObserveStrategyInventory();
            }
        }
    }

    /// <summary>
    /// P192 — the ship's cargo hold: a fixed-capacity array of spare parts,
    /// separate from the equipped-mount list <see cref="_parts"/>. The port of
    /// native <c>IpartIGC* m_mountedCargos[c_maxCargo]</c>
    /// (<c>Igc/shipIGC.h:2567</c>), addressed by <b>negative</b> <c>Mount</c>
    /// values <c>-1..-c_maxCargo</c>. Capacity is <see cref="CargoCapacity"/> =
    /// <c>c_maxCargo</c> = 5 (<c>Igc/igc.h:845</c>; "fuel, ammo, missile,
    /// chaff, dispenser" — one cargo slot per reloadable category,
    /// <c>FedSrv.CPP:6523</c>). A cargo-held part's <see cref="MountedPart.MountId"/>
    /// is a placeholder 0 (the slot is implicit in the array position) — this
    /// port's <c>MountId</c> is unsigned and cannot represent native's negative
    /// cargo mount, so the translation to/from native's negative wire convention
    /// happens only at the <c>SWAP_PART</c>/<c>RELOAD</c> codec boundary
    /// (<see cref="TrySwapPartWithCargo"/> / <see cref="TryApplyReloadEntry"/>).
    /// </summary>
    public const int CargoCapacity = 5;   // c_maxCargo (Igc/igc.h:845)

    private readonly MountedPart?[] _cargo = new MountedPart?[CargoCapacity];

    /// <summary>The cargo hold slots (index 0..<see cref="CargoCapacity"/>-1),
    /// each a spare part or <c>null</c> when empty. Read-only — cargo is
    /// mutated only through <see cref="TrySwapPartWithCargo"/> and the RELOAD
    /// entry application (<see cref="TryApplyReloadEntry"/>), matching the
    /// native surface (no direct cargo writes on the wire).</summary>
    public IReadOnlyList<MountedPart?> CargoHold => _cargo;

    /// <summary>Map a native wire mount (negative in
    /// <c>[-c_maxCargo, -1]</c> = <c>[-5, -1]</c>) to the zero-based cargo slot
    /// index (<c>0..CargoCapacity-1</c>), matching native's
    /// <c>&amp;m_mountedCargos[mountID + c_maxCargo]</c>
    /// (<c>Igc/shipIGC.cpp:1524</c>): <c>-1</c> → 0 … <c>-5</c> → 4.</summary>
    public static int CargoSlotForMount(int mount) => -mount - 1;


    public Vector3 Velocity { get; set; }

    /// <summary>The ship's current attitude. Mutated in place by
    /// <see cref="ExecuteMove"/> / <see cref="ExecuteTurretMove"/> (the C++
    /// <c>Orientation</c> is a class with in-place mutators, so the reference
    /// returned here can be rotated directly); <b>replaced</b> wholesale by
    /// <see cref="SetOrientation"/> (the C++ <c>SetOrientation</c>, which the
    /// turret snapshot catch-up uses to install a freshly-integrated
    /// orientation).</summary>
    public Orientation Orientation => _orientation;

    /// <summary><c>SetOrientation(Orientation)</c> — replace the ship's whole
    /// attitude with a new orientation object. Used by the turret-gunner
    /// snapshot catch-up (<c>shipIGC.cpp:3341,3386</c>
    /// <c>SetOrientation(orientation)</c>) after <see cref="ExecuteTurretMove"/>
    /// integrated a decoded orientation forward to the present. Mirrors the
    /// C++ setter that swaps the orientation rather than mutating in place.</summary>
    public void SetOrientation(Orientation o) => _orientation = o ?? throw new ArgumentNullException(nameof(o));

    public ControlData Controls { get; set; }

    /// <inheritdoc/>
    public override Vector3 CollisionVelocity => Velocity;

    /// <inheritdoc/>
    public override Orientation CollisionOrientation => Orientation;

    /// <summary>State bitmask; the buttons live in <see cref="ShipControlState"/>.</summary>
    public int StateM { get; set; }

    /// <summary>
    /// The mission this ship was placed into, set by
    /// <c>Mission.PlaceShip</c> — the analogue of the C++ <c>GetMyMission()</c>
    /// (<c>shipIGC.cpp</c>). <c>null</c> before placement; the combat slice
    /// (weapons/projectiles/receive-damage) reads it to reach the mission's
    /// static core and host site.
    /// </summary>
    private Mission? _mission;
    public Mission? Mission
    {
        get => _mission;
        set
        {
            if (ReferenceEquals(_mission, value)) return;
            ClearTrainingCommands();
            _mission = value;
        }
    }

    /// <summary>
    /// The side this ship belongs to, if any — the analogue of the C++
    /// <c>GetSide()</c> affiliation that the friendly-fire gate reads
    /// (<c>shipIGC.cpp:1222-1228</c>). Type matches <see cref="SideSpec.Id"/>.
    /// <c>null</c> before a side is assigned: a ship built outside the live
    /// spawn path (e.g. the flight/bot slices or a unit test) has no side and
    /// therefore fights every other ship. The live server assigns one at spawn
    /// (<see cref="Allegiance.Server.Server.SpawnDefaultShip"/>).
    /// </summary>
    public short? SideId { get; set; }

    /// <summary>
    /// P446 — resolve this ship's owning <see cref="Model.Side"/>'s global
    /// attribute set, or identity when the ship is sideless
    /// (<see cref="SideId"/> is <c>null</c>) or its mission cannot resolve the
    /// side. This is the port of native <c>m_pship-&gt;GetSide()-&gt;GetGlobalAttributeSet()</c>
    /// (<c>shipIGC.cpp:4528-4546</c>); a native ship always has a side, but
    /// this port's sim permits sideless ships, so identity (all 1.0) is the
    /// honest neutral. <b>Cheap:</b> an indexed loop over
    /// <see cref="Mission.Sides"/> with no LINQ/delegate allocation, so it is
    /// safe to call from the per-tick flight path. The side id is looked up by
    /// identity against the mission's sides (side ids are not unique across
    /// world missions, so the lookup is scoped to <see cref="Mission"/>).
    /// </summary>
    private GlobalAttributeSet SideGlobalAttributes()
    {
        if (SideId is not { } sideId || Mission is not { } mission)
            return GlobalAttributeSet.Identity;
        for (int i = 0; i < mission.Sides.Count; i++)
            if (mission.Sides[i].Id == sideId)
                return mission.Sides[i].GlobalAttributes;
        return GlobalAttributeSet.Identity;
    }

    /// <summary>
    /// P467 — the single cheap side-GA read shared by every weapon-output
    /// consumer (projectile/missile damage, ammo speed, energy lifespan, missile
    /// turn): returns the factor <c>side.GlobalAttributes[index]</c> of this
    /// ship's owning side, or <c>1.0</c> (identity) when sideless or unresolvable.
    /// This is the port of <c>GetSide()-&gt;GetGlobalAttributeSet().GetAttribute(i)</c>
    /// (<c>projectileIGC.cpp:132,186</c>; <c>missileigc.cpp:389,474,523</c>;
    /// <c>weaponIGC.cpp:220</c>; <c>weaponIGC.h:169</c>; <c>common.cpp:141</c>),
    /// reusing P446's private <see cref=\"SideGlobalAttributes\"/> so both halves
    /// share one resolution path. The weapon/output half calls it on the
    /// LAUNCHER's ship — native reads the ordnance's own <c>GetSide()</c>, which
    /// is the launcher's side.
    /// </summary>
    public float GlobalAttributeFactor(int index) => SideGlobalAttributes().Get(index);

    /// <summary>
    /// P446 — effective max speed = raw hull speed × the side's
    /// <c>c_gaMaxSpeed</c> factor (the port of
    /// <c>MyHullType::GetMaxSpeed</c>, <c>shipIGC.cpp:4529-4531</c>;
    /// <c>GetAttribute(c_gaMaxSpeed)</c> = <c>igc.h:585</c>).
    /// </summary>
    public float EffectiveMaxSpeed() => _hull.Speed * SideGlobalAttributes().Get(GlobalAttributeSet.MaxSpeed);

    /// <summary>
    /// P446 — effective engine thrust = raw hull thrust × the side's
    /// <c>c_gaThrust</c> factor (the port of <c>MyHullType::GetThrust</c>,
    /// <c>shipIGC.cpp:4540-4542</c>; <c>c_gaThrust</c> = <c>igc.h:586</c>).
    /// </summary>
    public float EffectiveThrust() => _hull.Thrust * SideGlobalAttributes().Get(GlobalAttributeSet.Thrust);

    /// <summary>
    /// P446 — effective max turn rate about <paramref name="axis"/> = raw hull
    /// rate × the side's <c>c_gaTurnRate</c> factor (the port of
    /// <c>MyHullType::GetMaxTurnRate</c>, <c>shipIGC.cpp:4533-4537</c>;
    /// <c>c_gaTurnRate</c> = <c>igc.h:588</c>).
    /// </summary>
    public float EffectiveMaxTurnRate(int axis) => _hull.MaxTurnRates[axis] * SideGlobalAttributes().Get(GlobalAttributeSet.TurnRate);

    /// <summary>
    /// P446 — effective turn torque about <paramref name="axis"/> = raw hull
    /// torque × the side's <c>c_gaTurnTorque</c> factor (the port of
    /// <c>MyHullType::GetTurnTorque</c>, <c>shipIGC.cpp:4538-4539</c>;
    /// <c>c_gaTurnTorque</c> = <c>igc.h:589</c>).
    /// </summary>
    public float EffectiveTurnTorque(int axis) => _hull.TurnTorques[axis] * SideGlobalAttributes().Get(GlobalAttributeSet.TurnTorque);

    /// <summary>
    /// P476 — effective scanner range = raw hull scanner range × the side's
    /// <c>c_gaScanRange</c> factor — the port of
    /// <c>MyHullType::GetScannerRange</c> (<c>shipIGC.cpp:4558-4561</c>;
    /// <c>c_gaScanRange</c> = <c>igc.h:601</c>). This is the scan range the
    /// ship contributes to the sector's cross-side visibility sweep
    /// (<c>Sector.ResolveCrossSideVisibility</c>), where it drives the
    /// detection radius — exactly the native ship's <c>InScannerRange</c>
    /// margin (<c>shipIGC.h:352</c>: <c>m_myHullType.GetScannerRange() ·
    /// targetSignature</c>), so a sensors-boosted side sees farther.
    /// </summary>
    public float EffectiveScannerRange() => _hull.ScannerRange * SideGlobalAttributes().Get(GlobalAttributeSet.ScanRange);

    /// <summary>
    /// P467b — effective ship max-energy ceiling = raw hull max energy × the
    /// side's <c>c_gaMaxEnergy</c> factor — the port of
    /// <c>MyHullType::GetMaxEnergy</c> (<c>shipIGC.cpp:4561-4564</c>;
    /// <c>c_gaMaxEnergy</c> = <c>igc.h:600</c>). This is the ceiling P461's
    /// recharge clamps to (<c>shipIGC.cpp:299-302</c>: <c>GetMaxEnergy()</c>),
    /// and the value energy fills seed to at construction, powerup
    /// (<c>shipIGC.h:1339</c>), dock-repair (<c>stationIGC.cpp:487-488</c>) and
    /// the hull-swap / carrier-relaunch refits. Fractions stay the stored
    /// state (native stores energy absolute but rescales the ceiling on a GA
    /// change without touching the fraction — see the P467B report).
    /// </summary>
    public float EffectiveMaxEnergy() => _hull.MaxEnergy * SideGlobalAttributes().Get(GlobalAttributeSet.MaxEnergy);

    /// <summary>
    /// P467b — effective ship hull hit-point maximum = raw hull hit points ×
    /// the side's <c>c_gaMaxArmorShip</c> factor — the port of
    /// <c>MyHullType::GetHitPoints</c> (<c>shipIGC.cpp:4569-4573</c>;
    /// <c>c_gaMaxArmorShip</c> = <c>igc.h:593</c>). The hull-fraction damage
    /// denominator (the <c>GetHitPoints()</c> at the <c>maxHP</c> read,
    /// <c>shipIGC.cpp:1232</c>) and <see cref="HitPoints"/>'s absolute-value
    /// term. Stored hull state stays a fraction, so a GA change rescales the
    /// absolute maximum without changing the fraction — exactly native.
    /// </summary>
    public float EffectiveMaxHitPoints() => _hull.HitPoints * SideGlobalAttributes().Get(GlobalAttributeSet.MaxArmorShip);

    /// <summary>
    /// P467b — effective max shield strength of <paramref name="shieldType"/>
    /// = the part's raw max strength × the side's <c>c_gaMaxShieldShip</c>
    /// factor — the port of the shield's <c>GetMaxStrength</c>
    /// (<c>shieldIGC.h:112-117</c>; <c>c_gaMaxShieldShip</c> = <c>igc.h:594</c>).
    /// Feeds the damage-absorption divisor (<c>shipIGC.cpp:1287</c>) and the
    /// shield-regen fraction gain (<c>shieldIGC.cpp:88</c>). Shield charge is
    /// stored as a fraction, so the GA rescales capacity without touching it.
    /// </summary>
    public float EffectiveMaxShieldStrength(DataPartTypeIGC.Shield shieldType)
        => shieldType.MaxStrength * SideGlobalAttributes().Get(GlobalAttributeSet.MaxShieldShip);

    /// <summary>
    /// P467b — effective shield regeneration rate of <paramref name="shieldType"/>
    /// = the part's raw regen rate × the side's <c>c_gaShieldRegenerationShip</c>
    /// factor — the port of the shield's <c>GetRegeneration</c>
    /// (<c>shieldIGC.h:106-111</c>; <c>c_gaShieldRegenerationShip</c> =
    /// <c>igc.h:595</c>). Drives the per-tick regen fraction gain in
    /// <see cref="UpdateShield"/> (<c>shieldIGC.cpp:88</c>).
    /// </summary>
    public float EffectiveShieldRegen(DataPartTypeIGC.Shield shieldType)
        => shieldType.RateRegen * SideGlobalAttributes().Get(GlobalAttributeSet.ShieldRegenerationShip);

    /// <summary>
    /// P477/P528 — effective He3-mining rate = the owning side's
    /// <c>c_gaMiningRate</c> factor (<c>igc.h:611</c>), the native
    /// <c>dT · ga.GetAttribute(c_gaMiningRate)</c> term (<c>shipIGC.cpp:2212</c>;
    /// same formula client-side at <c>WinTrek/WinTrek.cpp:7981</c>). GA
    /// baseline is 1.0 (the port's own <c>GlobalAttributeSet.cs:29-30</c> cites
    /// <c>igc.h:923-927</c>), so with a neutral side a miner mines ≈ 1 ore/s ×
    /// tech. P528 removes the <c>×100</c> test-convenience base the port once
    /// applied via <see cref="Model.Sector.MiningRate"/> (now retired) — the
    /// port's earlier "100× too fast" imbalance. The
    /// <see cref="MiningRateOverridePerSecond"/> test-only seam (when set)
    /// replaces the GA term so a unit test can compress a native-scale fill
    /// into a handful of ticks. Drives the ore accrued per tick in
    /// <see cref="Model.Sector.ResolveMining"/> (<c>shipIGC.cpp:2212</c>). An
    /// identity / sideless side reads exactly 1.0 ore/s.
    /// </summary>
    public float EffectiveMiningRate() =>
        (MiningRateOverridePerSecond ?? 1.0f) * SideGlobalAttributes().Get(GlobalAttributeSet.MiningRate);

    /// <summary>
    /// P477/P528 — effective He3-cargo capacity = the loaded core's
    /// <c>FloatConstants[c_fcidCapacityHe3 = 7]</c> (fallback to the native
    /// default <c>c_fCapacityHe3 = 90</c>) × the owning side's
    /// <c>c_gaMiningCapacity</c> factor (<c>igc.h:613</c>) — the port of
    /// <c>IshipIGC::GetOreCapacity</c> (<c>shipIGC.h:330-334</c>;
    /// <c>shipIGC.cpp:2213</c>: <c>c_fcidCapacityHe3 · GA[c_gaMiningCapacity]</c>,
    /// also <c>:2165</c> and <c>common.cpp:537</c>). P528 replaces the flat
    /// <c>150.0</c> stand-in with the loaded core's constant. This is the
    /// capacity the mining gate (<c>shipIGC.cpp:2213</c>), the capacity clamp /
    /// coming-home-empty decision (<c>shipIGC.cpp:2166</c>, <c>shipIGC.h:2249</c>)
    /// and the wire ore-fraction (<c>SetOre(GetOreCapacity(), m_fOre)</c>,
    /// <c>shipIGC.h:1128,1148</c>) all use.
    /// </summary>
    public float EffectiveMineCapacity()
    {
        float baseCapacity = MineCapacityOverrideUnits ?? LoadedHe3Capacity();
        return baseCapacity * SideGlobalAttributes().Get(GlobalAttributeSet.MiningCapacity);
    }

    /// <summary>
    /// P477/P528 — effective credits-per-unit-of-ore the server pays at a
    /// friendly dock = the loaded core's <c>FloatConstants[c_fcidValueHe3 = 8]</c>
    /// (fallback to the native default <c>c_fValueHe3 = 80</c>) × the owning
    /// side's <c>c_gaMiningYield</c> factor — the port of the
    /// <c>PaydayEvent</c> He3 sale (<c>shipIGC.cpp:1985-1988</c>,
    /// <c>shipIGC.h:447-451</c>: <c>m_fOre · value · GA[c_gaMiningYield]</c>;
    /// <c>c_gaMiningYield</c> = <c>igc.h:612</c>). P528 replaces the flat
    /// <c>5</c> stand-in with the loaded core's constant. This is what makes a
    /// mining-yield development pay off economically.
    /// </summary>
    public float EffectiveOreCreditPerUnit() =>
        LoadedHe3Value() * SideGlobalAttributes().Get(GlobalAttributeSet.MiningYield);

    // ── P528 — He3 economy read from the loaded core ────────────────────────
    // Native constant ids/values: c_fcidCapacityHe3 = 7 (igc.h:66),
    // c_fcidValueHe3 = 8 (igc.h:67), with defaults c_fCapacityHe3 = 90.0f
    // (missionigc.cpp:2692, set at :2747) and c_fValueHe3 = 80.0f
    // (missionigc.cpp:2693, set at :2748). The port reads the LOADED core's
    // FloatConstants[7]/[8] (like P279 reads 31 and P215 reads 28/29) rather
    // than hardcoding the wiki number — this is the single authoritative value.
    // The defaults below are used only when no core is loaded.
    private const int CapacityHe3ConstantIndex = 7;
    private const int ValueHe3ConstantIndex = 8;
    private const float DefaultHe3Capacity = 90.0f;
    private const float DefaultHe3Value = 80.0f;

    private float LoadedHe3Capacity() =>
        Mission?.Core.Constants.FloatConstants is { } fc && fc.Length > CapacityHe3ConstantIndex
            ? fc[CapacityHe3ConstantIndex]
            : DefaultHe3Capacity;

    private float LoadedHe3Value() =>
        Mission?.Core.Constants.FloatConstants is { } fc && fc.Length > ValueHe3ConstantIndex
            ? fc[ValueHe3ConstantIndex]
            : DefaultHe3Value;

    /// <summary>
    /// P528 — TEST-ONLY seam: overrides the per-second mining rate BASE used by
    /// <see cref="EffectiveMiningRate"/> (the <c>dT · GA[c_gaMiningRate]</c>
    /// term's <c>dT</c> coefficient — the native base is the 1.0 GA baseline).
    /// When set it is substituted BEFORE the side's <c>c_gaMiningRate</c>
    /// factor is applied, so GA scaling is still exercised. Null (the default)
    /// is native behaviour; no production path sets it, so no production
    /// behaviour depends on it. It exists purely so unit tests can fill a
    /// native-scale hold (≈90 ore at ≈1 ore/s ≈ 90 s) in a handful of ticks.
    /// Mirrors the P279 <see cref="LifepodEnduranceOverrideSeconds"/> seam.
    /// </summary>
    public float? MiningRateOverridePerSecond { get; set; }

    /// <summary>
    /// P528 — TEST-ONLY seam: overrides the base capacity constant used by
    /// <see cref="EffectiveMineCapacity"/> (replacing the loaded core's
    /// <c>FloatConstants[7]</c> / native default 90). Substituted BEFORE the
    /// side's <c>c_gaMiningCapacity</c> factor, so GA scaling is still
    /// exercised. Null (the default) is native behaviour; no production path
    /// sets it, so no production behaviour depends on it. Keeps a unit test's
    /// asserted capacity deterministic regardless of which core the corpus
    /// happens to load. See <see cref="MiningRateOverridePerSecond"/>.
    /// </summary>
    public float? MineCapacityOverrideUnits { get; set; }

    /// <summary>
    /// The id of the station this ship is docked at, or <c>null</c> while flying
    /// free — the analogue of the C++ <c>IstationIGC* GetStation()</c> pointer
    /// (<c>shipIGC.h</c>) that <c>FedSrvSiteBase::DockWithStationEvent</c> sets
    /// (<c>FedSrv.CPP:13107-13110</c> → <c>CFSShip::ShipStatusDocked</c>,
    /// <c>fsship.cpp:377</c> sets <c>StationID</c>) and that the undock handler
    /// clears (<c>FedSrv.CPP:7040-7041</c> gates on <c>GetStation() != NULL</c>,
    /// <c>7050-7052</c> <c>SetStation(NULL)</c> for <c>stationID == NA</c>).
    /// <c>null</c> when not docked, i.e. docked ⇔ a value is present.
    /// <list type="bullet">
    /// <item><b>Why a nullable <c>short?</c>, not a <see cref="StateM"/> bit</b>:
    /// <see cref="StateM"/> is the C++ <c>ShipControlStateIGC</c> button bitmask
    /// (<c>igc.h:803-835</c>), sent verbatim as the control word on the wire
    /// (<c>ServerShipUpdate.FromModel</c>, <c>ServerShipUpdate.cs:106</c>) and
    /// consumed by the movement/weapon slices. Its value <c>2</c> already means
    /// <c>SelectedWeaponTwo</c> (<c>ShipControlState.cs:34</c>, inside
    /// <c>SelectedWeaponMask == 3</c>), so folding a "docked" bit into
    /// <c>StateM</c> would both collide with weapon selection and leak a control
    /// flag onto the wire as if it were a button. The wire <em>ShipState</em>
    /// enum that actually carries <c>c_ssDocked=2</c> is a separate 6-bit field
    /// in <c>ShipStatusMessage</c> (<c>ShipStatus.cs:40,62</c>) with no
    /// <c>StateM</c> home — this property is where it is derived from. This
    /// follows <see cref="SideId"/>'s nullable-short convention for "an id that
    /// may or may not be set"; the wire value <c>StateDocked == 2</c> is reused
    /// as the emitted <see cref="ShipStatusMessage.State"/> when docked (task's
    /// "reuse, don't invent" instruction honoured via the derived wire state,
    /// not via a colliding <see cref="StateM"/> bit).</item>
    /// <item><b>Latched until undock:</b> the dock state transition (setting /
    /// clearing this property) is exactly what this task scopes; a docked ship
    /// is not given docking-bay physics (it keeps flying on <see cref="OnUpdate"/>),
    /// but the sector pass skips already-docked ships so the state holds until
    /// an <c>FM_C_DOCKED</c>(48) with <c>stationID == NA</c> clears it.</item>
    /// </list>
    /// Owned and written by the host's dock seam (<see cref="IIgcSite.DockWithStationEvent"/>)
    /// and the server's <c>FM_C_DOCKED</c> undock handler, on the sim thread.
    /// </summary>
    private short? _stationId;
    public short? StationId
    {
        get => _stationId;
        set
        {
            bool dockChanged = _stationId != value;   // native SetStation's `if (pstationOld != s)` guard
            _stationId = value;
            // P996 — the lifepod oxygen clock lives only in space. Docking is
            // native SetStation, which ends with `s->AddShip(this)` — "This also
            // sets the ship's cluster to NULL" (shipIGC.h:457; assert at :459) — so no Update (shipIGC.cpp:361-363) can ever burn a
            // berthed pod, and GetEndurance reports full (shipIGC.h:2473-2491).
            // CLEAR the deadline here instead of merely gating the burn: a
            // deadline left over from the life that put the pod here used to
            // survive the dock and kill the ship on its first launch of the same
            // hull (P996). Launching back out re-arms a FRESH one below, so a
            // pod that really does return to space gets its full endurance.
            // Native's SetStation only acts on a real transition (shipIGC.h:423-425
            // `if (pstationOld != s)`), so a repeated assignment is a no-op here too
            // — the clock can never be re-armed by a redundant `StationId = null`.
            if (dockChanged)
            {
                if (value is not null)
                {
                    ClearLifepodDeadline();
                    // A-03 — docking runs native SetStation's `s->AddShip(this)`
                    // (shipIGC.h:457), which is `pship->SetCluster(NULL)`
                    // (stationIGC.cpp:282-285) and therefore clears any active
                    // ripcord through SetCluster → SetRipcordModel(NULL)
                    // (shipIGC.h:207-210). The port keeps docked ships in
                    // _models, so without this clear a ship that docks
                    // mid-countdown would keep ticking its ripcord while
                    // berthed (Sector.ResolveRipcordCountdowns) and teleport out
                    // on launch.
                    SetRipcordModel(null);
                    // B-03 — native SetStation resets the damage track for a
                    // non-boarded ship (`if (m_pshipParent == NULL)` →
                    // ResetDamageTrack(), shipIGC.h:453): a berth ends the
                    // sortie's damage history, so the next life cannot credit a
                    // kill to a previous attacker.
                    if (ParentShip is null) ResetDamageTrack();
                }
                else if (HullType.HasCapability(DataHullTypeIGC.HabmLifepod))
                    ArmLifepodDeadline();
            }
            // Native SetStation completes the NPC's goto to this station
            // (Igc/shipIGC.h:459-478). The experimental typed-target order must
            // clear at docking, since an Enter waypoint does not finish in space.
            if (value is { } station && IsNpc && Mission?.NativeGotoPlanEnabled == true &&
                GotoWaypoint is { } go && (go.TargetStationId == station || go.TargetType == IgcObjectType.Station && go.TargetId == station))
            {
                GotoWaypoint = null;
                _nativeWaypoints.Reset();
                if (AcceptedTarget?.StationId == station && AcceptedCommandId == OrderChange.CidGoto)
                { AcceptedTarget = null; AcceptedCommandId = OrderChange.CidNone; }
            }
        }
    }

    /// <summary>
    /// The ship this one is boarded on (riding as a turret gunner or
    /// observer), or <c>null</c> while flying free — the analogue of the C++
    /// <c>m_pshipParent</c> (<c>shipIGC.h:2561</c>) exposed as <c>GetParentShip()</c>
    /// (<c>shipIGC.h:1397-1400</c>). Written by the server's boarding/leaving
    /// handler (P108) together with <see cref="ChildShips"/>/<see cref="TurretId"/>
    /// so the parent↔child invariants hold: a boarded ship is a member of
    /// <c>ParentShip.ChildShips</c>, and vice-versa. This is occupancy state
    /// only — the turret <b>aim/fire</b> binding (the C++ <c>SetTurretID</c> →
    /// <c>pw->SetGunner(this)</c> steps at <c>shipIGC.h:1405-1437</c>) is a
    /// separate, later task (P109) and deliberately does not live here.
    /// </summary>
    public Ship? ParentShip { get; set; }

    /// <summary>
    /// The turret-slot (hardpoint) index this ship occupies on
    /// <see cref="ParentShip"/>, or <c>null</c> (= NA) when aboard as an
    /// <b>observer</b>. Port of the C++ <c>m_turretID</c> (<c>shipIGC.h:2561</c>),
    /// read by <c>GetTurretID()</c> (<c>shipIGC.h:1401-1404</c>) and asserted in
    /// <c>[MaxFixedWeapons, MaxWeapons)</c> by the gunner movement code
    /// (<c>shipIGC.cpp:1653-1654</c>). When non-null this ship is a turret
    /// gunner, not an observer. Set together with <see cref="ParentShip"/> by the
    /// server handler; the search that picks the slot reproduces the C++
    /// turret-slot walk (<c>FedSrv.CPP:2347-2402</c>).
    /// </summary>
    public short? TurretId { get; set; }

    /// <summary>
    /// P146 — the wing-group-membership tag on this ship (<c>SET_WINGID</c>),
    /// port of the C++ <c>m_wingID</c> (<c>shipIGC.h:2637</c>, exposed as
    /// <c>GetWingID()</c>/<c>SetWingID()</c>, <c>shipIGC.h:1517-1522</c>) read
    /// and written by the <c>FM_CS_SET_WINGID</c> handler. <c>WingID</c> is a
    /// <c>short</c> (a <c>typedef ObjectID</c> alias, <c>igc.h:477,504</c>) with
    /// the bound <c>c_widMax = 10</c> (<c>igc.h:505</c>); the UI-facing wing
    /// names are <c>"command".."echo"</c> (<c>common.cpp:23-35</c>). Following
    /// this port's precedent for small per-ship tags hung directly on
    /// <see cref="Ship"/> (alongside <see cref="SideId"/>/<see cref="StationId"/>/
    /// <see cref="TurretId"/>). <b>Default = 0</b>: native constructs the ship
    /// with <c>m_wingID(NA)</c> = −1 (<c>shipIGC.cpp:47</c>) and places a joined
    /// ship at wing 0 <c>"command"</c> (<c>fsmission.cpp:634</c>,
    /// <c>SetWingID(0)</c>); a plain <c>0</c> default is this port's applied
    /// choice (the wire only carries <c>[0, WidMax)</c>), stated explicitly
    /// rather than inferred from the native handler. Only meaningful for
    /// simulation as a per-ship tag — the wire relay is driven entirely by the
    /// server handler.
    /// </summary>
    public short WingId { get; set; } = 0;

    /// <summary>
    /// P148 — whether this ship is an NPC/drone rather than a real connected
    /// player's ship. The port's explicit marker for native's per-ship
    /// <c>pilotType</c> field (<c>GetPilotType()</c>, <c>shipIGC.h</c>) — the
    /// <c>ORDER_CHANGE</c> stay-docked gate is native's
    /// <c>GetPilotType() &lt; c_ptPlayer</c> (<c>FedSrv.CPP:7285</c>), i.e. only
    /// a drone, never a real player's own ship, gets the special docked
    /// handling. Chosen over the structurally-equivalent "has no owning
    /// <c>_peerShips</c> entry" test (reasoning in ORDER_CHANGE_P148.md): an
    /// explicit flag is faithful to native's own <c>pilotType</c> member,
    /// immune to incidental wiring (a peer could theoretically be registered
    /// differently, or an NPC later gain a peer surrogate), and reads
    /// unambiguously at the single call site. <b>Default <c>false</c></b> (a
    /// real player ship). Set <c>true</c> only by
    /// <c>Server.SpawnNpcShip</c> (<c>init</c>-only so it cannot be flipped
    /// after the spawn site).
    /// </summary>
    public bool IsNpc { get; init; } = false;

    /// <summary>
    /// P160 — this port's pilot-type concept, mirroring native's
    /// <c>PilotType</c> enum byte-for-byte (<c>src/Wopr/Wopr/Constants/
    /// PilotType.cs</c>, the pre-existing enum in the native tree's own C#
    /// interop layer): Miner=0, Wingman=2, Layer=5, Builder=6, Carrier=9,
    /// Player=10, CheatPlayer=11. Stored as a raw <c>byte</c> — the same type
    /// as <c>PlayerInfo.PilotType</c> (<c>Wire/PlayerInfo.cs:139</c>, const
    /// <c>PilotTypePlayer=10</c> at <c>:126</c>) and as
    /// <c>DataDroneTypeIGC.PilotType</c> (<c>Data/DataDroneTypeIGC.cs:33</c>,
    /// decoded from the real core file at byte offset 376, <c>:68</c> — the
    /// already-parsed source of truth the NPC spawn site derives this from)
    /// rather than a C# enum, matching this port's existing
    /// primitive-with-named-constants convention (<c>PlayerInfo</c>). Native's
    /// raw enum also carries values outside the seven canonical ones (e.g. 1 =
    /// rescue/recon present in PCore001), so the field legally holds any byte;
    /// only the seven canonical values are named here.
    /// </summary>
    public const byte PilotTypeMiner = 0;
    public const byte PilotTypeWingman = 2;
    public const byte PilotTypeLayer = 5;
    public const byte PilotTypeBuilder = 6;
    public const byte PilotTypeCarrier = 9;
    public const byte PilotTypePlayer = 10;
    public const byte PilotTypeCheatPlayer = 11;

    /// <summary>
    /// P160 — the ship's pilot type. For a real player ship this stays at the
    /// default <see cref="PilotTypePlayer"/>(10), the correct implicit type of
    /// a real pilot — the same value <c>PlayerInfo.PilotType</c> carries
    /// (<c>Wire/PlayerInfo.cs:126,139</c>). Real player ships are never spawned
    /// through <c>Server.SpawnNpcShip</c> (confirmed: <see cref="IsNpc"/> is
    /// always explicitly <c>true</c> there), so no separate sentinel is needed
    /// — Player is the correct default. <c>Server.SpawnNpcShip</c> overwrites
    /// it (via <c>init</c>) with the spawned drone-type's real pilot type.
    /// <b>Default <c>Player</c>(10)</b>; <c>init</c>-only so it cannot be
    /// flipped after the spawn site (same rationale as <see cref="IsNpc"/>).
    /// </summary>
    public byte PilotType { get; init; } = PilotTypePlayer;

    /// <summary>P703 retained loaded-core drone identity for read-only commander telemetry.
    /// Native CFSDrone retains its drone type (FedSrv.CPP:2220-2236).</summary>
    public short DroneTypeId { get; init; } = -1;

    /// <summary>
    /// P148 — the commanded "stay docked" latch. Port of native's
    /// <c>m_stayDocked</c> (<c>shipIGC.h</c>) written by
    /// <c>SetStayDocked(true)</c> when a docked drone is told
    /// <c>c_cidDoNothing</c> (<c>FedSrv.CPP:7292</c>). Only ever set on an
    /// <see cref="IsNpc"/> ship by the <c>ORDER_CHANGE</c> stay-docked handler.
    /// <b>Default <c>false</c></b>; for a real player ship this flag is
    /// meaningless (and never touched — the <see cref="IsNpc"/> gate guarantees
    /// it), so the P148 peer-own-ship test asserts it stays <c>false</c>.
    /// </summary>
    public bool StayDocked { get; set; }

    /// <summary>
    /// The ship's native autopilot latch (<c>IshipIGC::GetAutopilot</c> /
    /// <c>SetAutopilot</c>, <c>shipIGC.h</c>). A trainer sets it through
    /// <c>SetAutopilotAction</c> (<c>training/setautopilotaction.cpp:41-43</c>);
    /// the navigation pass then keeps steering a player ship that is under a
    /// station plan even though its controls are otherwise wire-owned
    /// (see <see cref="ApplyNpcAutopilot"/>). NPC autopilot is implicit in
    /// their goal slots and does not read this flag.
    /// </summary>
    private bool _autopilot;
    public bool Autopilot
    {
        get => _autopilot;
        set
        {
            _autopilot = value;
            // Igc/shipIGC.cpp:3974-3981. This is a plan-slot replacement,
            // including repeated calls with the same autopilot value.
            if (Mission?.IsTraining == true)
                SetCommand(OrderChange.CmdPlan, value ? CommandTarget : null, value ? CurrentCommandId : OrderChange.CidNone);
        }
    }

    /// <summary>
    /// P751 — the server-side throttle stamp for ship under-attack / friendly-
    /// fire chat warnings (<c>FedSrvSiteBase::DamageShipEvent</c>,
    /// FedSrv.CPP:12089-12178). Native never reports more than once every
    /// 10 seconds per ship; the stamp is updated only after a passing report.
    /// </summary>
    public double LastDamageReport { get; set; } = double.NegativeInfinity;

    /// <summary>
    /// P145 — a pending part-treasure offer awaiting the client's
    /// <c>FM_C_TREASURE_ACK</c>(163) decision, or <c>null</c> when none is
    /// buffered. The port of the native <c>CFSPlayer</c> treasure-buffer
    /// (<c>SetTreasureData(oid, amount)</c> / <c>GetTreasureObjectID()</c> /
    /// <c>GetTreasureAmount()</c>, set in <c>HitTreasureEvent</c>
    /// <c>FedSrv.CPP:13608</c>, cleared at the end of the TREASURE_ACK handler
    /// <c>FedSrv.CPP:6148</c>). Following this port's precedent for per-player
    /// transient state hung directly on <see cref="Ship"/> (alongside
    /// <see cref="SideId"/>/<see cref="StationId"/>/<see cref="TurretId"/>/
    /// <see cref="ParentShip"/>): <c>null</c> is the native <c>NA</c> sentinel.
    /// <list type="bullet">
    /// <item><b><c>PartTypeId</c></b> is the offered part <em>type</em> id
    /// (native's <c>oid</c> = the treasure's part-type id, <c>FedSrv.CPP:13608</c>;
    /// for a part treasure that is <c>Treasure.Data.TreasureId</c>).</item>
    /// <item><b><c>Amount</c></b> is the offered quantity (native's buffered
    /// <c>amount</c>, <c>FedSrv.CPP:13608</c>).</item>
    /// <item><b>One offer at a time.</b> <c>HitTreasureEvent</c> only buffers +
    /// offers when the buffer is empty (<c>pfsPlayer-&gt;GetTreasureObjectID() ==
    /// NA</c>, <c>FedSrv.CPP:13604-13607</c>); a second touch while one is pending
    /// is silently dropped (though the touched treasure is still destroyed).
    /// Written on the sim thread by the host's pickup drain and cleared by the
    /// server's TREASURE_ACK handler.</item>
    /// </list>
    /// </summary>
    public (short PartTypeId, short Amount)? PendingTreasureOffer { get; set; }

    /// <summary>
    /// P201 — the side whose flag this ship is carrying, or <c>null</c> while
    /// not carrying one — the port of the native per-ship <c>m_sidFlag</c>
    /// (<c>shipIGC.h</c>, read by <c>GetFlag()</c> and written by the
    /// <c>c_tcFlag</c> case of <c>IshipIGC::HitTreasure</c>,
    /// <c>shipIGC.h:1339-1353</c>: <c>m_sidFlag = objectID</c> where
    /// <c>objectID</c> is the ORIGINAL side whose flag this is). A ship can
    /// carry at most one flag at a time (<c>m_sidFlag</c> starts <c>NA</c>).
    /// <c>null</c> is this port's <c>NA</c> sentinel, matching the
    /// <see cref="SideId"/>/<see cref="StationId"/> nullable-short convention
    /// for \"an id that may or may not be set\". Set on a qualifying flag
    /// treasure pickup (the port's <c>HitTreasureEvent</c> flag leg,
    /// <c>Sector.ResolveTreasurePickups</c> → <c>Server.PerformTreasurePickup</c>)
    /// and cleared when the carrier secures the flag by docking at its own
    /// side's station (the native <c>pship-&gt;SetFlag(NA)</c>,
    /// <c>FedSrv.CPP:13149</c>, in <c>Server.OnShipDocked</c>).</summary>
    public short? Flag { get; set; }

    /// <summary>
    /// P111 — an active ripcord destination: the anchored model object a
    /// request selected, and the sector that object physically occupies. This
    /// is the port's stand-in for the C++ <c>m_pmodelRipcord</c> pointer
    /// (<c>shipIGC.h:2590</c>) — the two attributes the wire/state machine
    /// actually read off it are its object type/id (for the
    /// <c>RIPCORD_ACTIVATE</c> fields, <c>FedSrv.CPP:13362-13363</c>) and its
    /// owning cluster (for the re-target <c>GetCluster()</c> comparison,
    /// <c>FedSrv.CPP:13341-13342</c>), so the pointer is collapsed to those
    /// three scalars. A <c>null</c> <see cref="RipcordModel"/> means no active
    /// ripcord (<c>fRipcordActive() == false</c>, <c>shipIGC.h:1525-1528</c>).
    /// Anchors are a friendly <c>c_sabmRipcord</c> station or a friendly
    /// ripcord-target ship — see <c>RequestRipcord</c>'s
    /// <c>FindRipcordModel</c> in <c>Server.cs</c> for the qualification rules.
    /// </summary>
    public readonly record struct RipcordTarget(short Ot, short Oid, short ClusterId);

    private RipcordTarget? _ripcordModel;
    private float _dtRipcordCountdown;

    /// <summary><c>GetRipcordModel()</c> (<c>shipIGC.h:1832-1835</c>) — the
    /// active ripcord target, or <c>null</c> when idle.</summary>
    public RipcordTarget? RipcordModel => _ripcordModel;

    /// <summary><c>fRipcordActive()</c> (<c>shipIGC.h:1525-1528</c>) — true
    /// while a countdown is (nominally) running.</summary>
    public bool IsRipcordActive => _ripcordModel is not null;

    /// <summary><c>SetRipcordModel()</c> (<c>shipIGC.h:1836-1849</c>). The
    /// native also turns off cloak and adjusts ripcord debt on ship-anchor
    /// swaps. Clearing the model also clears the drone indicator used by
    /// cancellation and cluster changes (shipIGC.cpp:4177,4189; shipIGC.h:213).</summary>
    public void SetRipcordModel(RipcordTarget? model)
    {
        _ripcordModel = model;
        if (model is null) StateM &= ~ShipControlState.DroneRip;
    }

    /// <summary><c>GetRipcordTimeLeft()</c> (<c>shipIGC.h:1530-1535</c>) — the
    /// remaining countdown, seeded by <see cref="ResetRipcordTimeLeft"/>.</summary>
    public float RipcordTimeLeft => _dtRipcordCountdown;

    /// <summary><c>ResetRipcordTimeLeft()</c> (<c>shipIGC.h:1536-1540</c>) —
    /// restarts the countdown at the effective ripcord speed (the duration of a
    /// full ripcord, <c>constants[RipcordTime]=10</c> s folded into the hull's
    /// <c>RipcordSpeed</c> field, then divided by the side's
    /// <c>c_gaRipcordTime</c> — <see cref="RipcordSpeed"/>). A re-target
    /// re-seeds it exactly like this.</summary>
    public void ResetRipcordTimeLeft() => _dtRipcordCountdown = RipcordSpeed;

    /// <summary>
    /// P112/P113 — advance the ripcord countdown by one sim chunk (<c>dt</c>).
    /// This is the per-tick countdown arm of the native ship update block
    /// (<c>shipIGC.cpp:277-294</c>): while the anchor stays legal the timer
    /// ticks down by the chunk length. Reaching zero is detected by the caller
    /// (<c>Sector.ResolveRipcordCountdowns</c>), which hands the ripper to the
    /// host's <c>UseRipcord</c> (the teleport, P113) instead of leaving it
    /// active; this method only clamps the scalar at zero (the native's "no
    /// teleport landed" no-op shape) for the one tick the hand-off is in
    /// flight.
    /// </summary>
    public void AdvanceRipcordCountdown(float dt)
    {
        _dtRipcordCountdown -= dt;
        if (_dtRipcordCountdown <= 0.0f)
            _dtRipcordCountdown = 0.0f;
    }

    /// <summary><c>GetRipcordSpeed()</c> (<c>shipIGC.h:103</c> /
    /// <c>shipIGC.cpp:4664-4666</c>) — the hull's ripcord-speed field
    /// (the countdown length reset by <see cref="ResetRipcordTimeLeft"/>),
    /// <em>divided by</em> the side's <c>c_gaRipcordTime</c> factor
    /// (<c>GetSide()-&gt;GetGlobalAttributeSet().GetAttribute(c_gaRipcordTime)</c>,
    /// <c>shipIGC.cpp:4665</c>) — the single GA-effective accessor every
    /// ripcord consumer routes through: the countdown seed, the
    /// <see cref="IsSafeToRipcord"/> spin-up horizon, <c>Probe.CanRipcord</c>'s
    /// expiry margin (<c>Sector.ResolveRipcordCountdowns</c>) and the server's
    /// <c>FindRipcordModel</c> anchor pick. A higher <c>c_gaRipcordTime</c> is a
    /// FASTER ripcord (shorter countdown); identity (1.0) reproduces the raw
    /// hull value.</summary>
    public float RipcordSpeed =>
        _hull.RipcordSpeed / SideGlobalAttributes().Get(GlobalAttributeSet.RipcordTime);

    /// <summary>
    /// Port of <c>CshipIGC::InGarage(IshipIGC* pship, float tCollision)</c>
    /// (<c>src/Igc/shipIGC.cpp:4382-4443</c>) — the geometric "is this ship in
    /// my landing bay" test the <c>RELAUNCH_SHIP</c> collision dispatch runs on
    /// a carrier (<c>shipIGC.cpp:1038-1044</c>, gated by the carrier /
    /// land-on-carrier capability bits). This ship is the carrier; <paramref
    /// name="lander"/> is the ship attempting to land.
    /// </summary>
    /// <remarks>
    /// Faithful port of the native control flow and arithmetic: for each
    /// land-slot, for each of its land-planes, the plane's local direction and
    /// position are transformed by the carrier's orientation, then the lander's
    /// extreme point in that direction is tested against the half-space
    /// <c>(pMin - point) · direction &lt; 0</c>. A slot "passes" (returns true)
    /// only if <b>no</b> plane is crossed, i.e. the lander sits inside the
    /// intersection of the bay's bounding half-spaces — the native
    /// <c>bInside</c> falls out only when <c>j == -1</c>.
    /// <para>
    /// The plane geometry comes from the carrier's own collision model: see
    /// <see cref="HullLandingBay.Reconstruct"/>, which pulls the
    /// <c>garageNA</c> frames out of this ship's <see cref="Model.Hull"/>
    /// (<c>.cvh</c>) — the same source native <c>HullTypeIGC::Initialize</c>
    /// uses (<c>hullTypeIGC.cpp:178-212</c>). If the carrier has no collision
    /// hull attached (native <c>HitTest::Load</c> failed), there is no
    /// geometry and the predicate is <c>false</c>.
    /// </para>
    /// <para>
    /// <b>Explicit, sourced simplification:</b> the native test drives the
    /// lander's real oriented hit-test extremes, <c>pht-&gt;GetMinExtreme(...)</c>
    /// (<c>shipIGC.cpp:4421</c>). This port's extreme primitive for a ship is
    /// the <c>0.5 × HullType.Length</c> sphere established by P113's ripcord
    /// teleport margin (and <c>ServerHost</c>'s spawn offsets) — so the lander's
    /// extreme point is taken as its swept sphere centre minus
    /// <c>direction × 0.5·Length</c>, exactly the sphere branch of
    /// <see cref="Collider.GetMinExtreme"/> (<c>Collider.cs:193</c>). The port
    /// <i>does</i> already possess real oriented extremes
    /// (<see cref="Collider.GetMinExtreme(int, Vector3, Orientation, Vector3)"/>),
    /// so upgrading this to full hitbox geometry later is a drop-in; the sphere
    /// keeps the foundation slice testable against bare kinematic ships.
    /// </para>
    /// </remarks>
    public bool InGarage(Ship lander, float tCollision)
    {
        if (Hull is null) return false;                          // no model → no bay (native HitTest::Load failed)
        return InGarage(lander, tCollision, HullLandingBay.Reconstruct(Hull, HullType.Length));
    }

    /// <summary>
    /// P116 — overload for the per-tick carrier-landing pass
    /// (<see cref="Model.Sector.ResolveCarrierLandings"/>): consumes a bay
    /// reconstructed <em>once</em> per carrier hull model-name
    /// (<see cref="Collision.HullLandingBayCache"/>) instead of rebuilding it
    /// from the <c>.cvh</c> on every call. Semantically identical to the primary
    /// overload (both share the same geometric body below); a bay with no land
    /// slots is <c>false</c> — the native <c>landSlots-1 &lt; 0</c> no-bay case.
    /// </summary>
    public bool InGarage(Ship lander, float tCollision, HullLandingBayGeometry bay)
    {
        if (bay.LandSlots.Count == 0) return false;              // native: landSlots-1 < 0 → bInside stays false

        var dp = (lander.Position - Position)
               + (lander.Velocity - Velocity) * tCollision;     // shipIGC.cpp:4407-4408
        var landerRadius = 0.5f * lander.HullType.Length;        // documented sphere simplification
        var orientationStation = Orientation;                    // GetOrientation(), shipIGC.cpp:4404

        for (var i = bay.LandSlots.Count - 1; i >= 0; i--)       // shipIGC.cpp:4386,4410 (slot loop, descending)
        {
            var slot = bay.LandSlots[i];
            var j = slot.Planes.Count - 1;
            do                                                   // shipIGC.cpp:4413 (plane loop, descending)
            {
                var plane = slot.Planes[j];
                var direction = plane.Direction * orientationStation;  // shipIGC.cpp:4415
                var point = plane.Position * orientationStation;       // shipIGC.cpp:4416
                var pMin = dp - direction * landerRadius;              // sphere GetMinExtreme, shipIGC.cpp:4421
                if ((pMin - point) * direction < 0.0f)                 // shipIGC.cpp:4422
                    break;
            } while (j-- > 0);

            if (j == -1)                                     // all planes passed → bInside=true (shipIGC.cpp:4432-4436)
                return true;
        }

        return false;
    }

    private Model? _commandTarget;

    /// <summary>
    /// The ship's current command target (<c>m_commandTargets[c_cmdCurrent]</c>,
    /// <c>shipIGC.h:2624</c>) exposed as a nullable model — the subset of the
    /// C++ command-target array this arc needs. The native blast-power weapon
    /// aim block reads the <b>gunner's</b> command target when a gunner is
    /// assigned, else the carrier ship's (<c>weaponIGC.cpp:228-231</c>); that
    /// is exactly what <see cref="Weapon.FireWeapon"/> selects here. Settable
    /// (<c>SetCommandTarget</c>, <c>shipIGC.cpp:2106</c>) so a test or future
    /// control path can give a turret gunner a real target to fire at.
    /// <c>null</c> means "no current target" (native returns NULL for an
    /// unset slot) — the common case, under which the leading path is inert.
    /// </summary>
    public Model? CommandTarget
    {
        get => _commandTarget;
        set
        {
            if (_updatingPlanWrite) return;
            // Native shipIGC.h:743-746 clears magazine lock on target change.
            bool changed = !SameCommandTarget(_commandTarget, value);
            if (changed)
                MissileLock = 0f;
            if (value is not null && changed)
                Mission?.Skills?.Record(SideId, ShowcaseSkill.Targeting);
            ReplaceCommandTarget(ref _commandTarget, value, OrderChange.CmdCurrent);
        }
    }

    /// <summary>P760b — the command id paired with the <see cref="CommandTarget"/>
    /// slot, the port of native <c>m_commandIDs[c_cmdCurrent]</c>
    /// (<c>shipIGC.h:2624-2631</c>). Written only by <see cref="SetCommand"/>;
    /// read by the site's <c>LoadoutChangeEvent</c> AoE re-send
    /// (<c>FedSrv.CPP:13540-13541</c>, <c>GetCommandID(c_cmdCurrent)</c>).</summary>
    public short CurrentCommandId { get; private set; } = OrderChange.CidNone;

    /// <summary>P760b/SIM-0221 — the port of native
    /// <c>CshipIGC::SetCommand</c> (<c>shipIGC.h:721-790</c>) for the two slots
    /// this port keeps on the server: <c>c_cmdCurrent</c> (<see cref="CommandTarget"/>
    /// + <see cref="CurrentCommandId"/>) and <c>c_cmdAccepted</c>
    /// (<see cref="AcceptedShipTarget"/> + <see cref="AcceptedShipCommandId"/>).
    /// The site's <c>CommandChangedEvent</c> fires ONLY when the cid or the
    /// target actually changed (<c>shipIGC.h:784-786</c>:
    /// <c>cidOld != cid || pmodelOld != target</c>) — a re-issued identical
    /// order is silent, so every player target pick after HUD-8 does not
    /// broadcast. Native fires from every SetCommand caller (player orders and
    /// NPC AI alike); this port's NPC AI writes the underlying slots directly
    /// and stays silent — a stated residual, recorded in the matrix.</summary>
    /// <summary>Native compares target pointers (<c>shipIGC.h:784-786</c>). The
    /// port's <see cref="EquipmentTarget.Resolve"/> wraps stations, asteroids and
    /// warps in a fresh object on every lookup, so re-picking the same model
    /// compares by object type + id instead of by reference.</summary>
    private static bool SameCommandTarget(Model? a, Model? b) =>
        ReferenceEquals(a, b)
        || (a is not null && b is not null && a.Id == b.Id && EquipmentTarget.TypeOf(a) == EquipmentTarget.TypeOf(b));

    public void SetCommand(short command, Model? target, short cid)
    {
        if (command == OrderChange.CmdCurrent)
        {
            var oldTarget = _commandTarget;
            var oldCid = CurrentCommandId;
            CommandTarget = target;
            CurrentCommandId = cid;
            if (oldCid != cid || !SameCommandTarget(oldTarget, target))
                Mission?.Site.CommandChangedEvent(command, this, target, cid);
        }
        else if (command == OrderChange.CmdAccepted)
        {
            var oldTarget = AcceptedShipTarget;
            var oldCid = AcceptedShipCommandId;
            AcceptedShipTarget = target;
            AcceptedShipCommandId = cid;
            if (Mission?.IsTraining == true)
            {
                _acceptedTarget = null;
                AcceptedCommandId = cid;
            }
            // P761c — keep the wire triple native's SetCommand receives. A Model
            // target's type comes from EquipmentTarget.TypeOf (a Ship, a Probe or
            // an EquipmentTarget wrapping a station/asteroid/warp); null clears
            // it, exactly like OT_invalid + NA.
            AcceptedShipWireType = EquipmentTarget.TypeOf(target);
            AcceptedShipWireId = target?.Id ?? -1;
            // Native accepted autopilot commands cascade to current and plan
            // (Igc/shipIGC.h:766-773: `if (m_bAutopilot && (m_pilotType < c_ptPlayer))`).
            // P1141 — this is NOT training-only: a multiplayer drone order accepted by
            // the server cascade-writes current+plan exactly like a local IGC drone
            // (FedSrv.CPP:3281-3283). A real player's ship (IsNpc false) never cascades,
            // as native's pilotType >= c_ptPlayer gate requires.
            // P1153 — native's OTHER half (the m_bAutopilot condition) matters only where
            // this port actually maintains the flag: the training host sets it through
            // SetAutopilotAction (TrainingHost.SetAutopilot → Ship.Autopilot, and every
            // training drone is created with Autopilot = true). Outside training the port
            // keeps P1141's convention — NPC autopilot is implicit in their goal slots and
            // Ship.Autopilot stays false (Ship.cs:1679-1683) — so gating on it there would
            // freeze every server NPC ordered by the commander/BotManager (P817 miner
            // decision cycle, NpcWingmanLeadLiveTests). P1141 had dropped BOTH halves, so a
            // PAUSED training drone (SetAutopilot(false)) still cascaded: three buoy
            // consumers where native keeps one, the retained P918 "exactly one hold"
            // assertion.
            if ((Mission?.IsTraining != true || Autopilot) && IsNpc && PilotType < PilotTypePlayer)
            {
                SetCommand(OrderChange.CmdCurrent, target, cid);
                SetCommand(OrderChange.CmdPlan, target, cid);
            }
            if (oldCid != cid || !SameCommandTarget(oldTarget, target))
                Mission?.Site.CommandChangedEvent(command, this, target, cid);
        }
        else if (Mission?.IsTraining == true && command == OrderChange.CmdQueued)
        {
            QueuedShipTarget = target;
            _queuedTarget = null;
            QueuedCommandId = cid;
            QueuedShipWireType = EquipmentTarget.TypeOf(target);
            QueuedShipWireId = target?.Id ?? -1;
        }
        else if (command == OrderChange.CmdPlan)
        {
            // P1141 — native has no training gate here: writing the plan slot
            // translates it into execution goals for every pilot
            // (Igc/shipIGC.h:750-763 → ResetWaypoint, shipIGC.cpp:3984-4151).
            // A multiplayer drone order must drop the execution goal it
            // replaced (D-02: an old GotoWaypoint must not survive a new
            // mine/defend order).
            PlanCommandTarget = target;
            _planTarget = target is EquipmentTarget { Body: Station station } ? station.Data : null;
            _planCommandId = cid;
            ResetExecutionPlan(target, cid);
            // Native resets the order/retreat latches on EVERY plan write,
            // even an identical target/cid (Igc/shipIGC.h:749-763).
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P219 — the per-ship staleness counter that drives the heavy/light
    /// ship-update budget (<c>BroadcastShipsUpdate</c>). This is the port of
    /// native's <c>CFSShip::m_deviation</c> (<c>fsship.h:65-66,231</c>), read
    /// by <c>CmpShipDeviation</c> (<c>FedSrv.CPP:3614-3621</c>) to sort the
    /// ship-update candidates most-stale-first and mutated every
    /// <c>AddUpdate</c> pass (<c>FedSrv.CPP:3937-3950</c>): a ship that is
    /// served a full update this tick has its deviation <b>reset to 0</b>;
    /// a ship that is skipped has it <b>incremented</b> (native
    /// <c>+random(0,0.25)+0.70/+1.00</c>; this port uses a deterministic fixed
    /// <c>+1.00</c> — see the P219 writeup). Despite the header comment's talk
    /// of "actual position vs interpolated position", the real native field is
    /// a pure staleness counter — a fair round-robin queue, not a physics
    /// metric — and is ported as such.
    /// <para><b>Shared, not per-viewer:</b> like native, this lives on the
    /// ship object itself and is mutated by whoever's per-player assembly loop
    /// touches it that tick — peer A serving this ship resets the same value
    /// peer B later reads that same tick. This cross-viewer coupling is a real
    /// simplification native has, and is replicated faithfully.</para>
    /// Starts at <c>0.0f</c> (a fresh ship has never waited).</summary>
    public float Deviation { get; set; }

    /// <summary>
    /// P150 — the <c>c_cmdAccepted</c> command slot's target
    /// (<c>m_commandTargets[c_cmdAccepted]</c>, <c>shipIGC.h:2631</c>), as the
    /// <c>ORDER_CHANGE</c> "return to base" branch stores it
    /// (<c>SetCommand(pfmOC-&gt;command, pmodel, pfmOC-&gt;commandID)</c>,
    /// <c>FedSrv.CPP:7330</c> with the real client sending <c>c_cmdAccepted</c>,
    /// <c>WinTrek.cpp:3778, 8907</c>). Typed <see cref="DataStationIGC"/> (not
    /// <see cref="Model"/> like <see cref="CommandTarget"/>) because in this
    /// port stations are <c>DataStationIGC</c> record structs held in
    /// <c>Sector.Stations</c> — not <see cref="Model"/>s — and the slot's only
    /// producer in this branch is <see cref="FindNearestFriendlyStation"/>.
    /// <c>null</c> = slot unset (native's <c>NULL</c> target).
    /// </summary>
    private DataStationIGC? _acceptedTarget;
    public DataStationIGC? AcceptedTarget
    {
        get => _acceptedTarget;
        set
        {
            if (Mission?.IsTraining == true) AcceptedShipTarget = null;
            _acceptedTarget = value;
        }
    }

    /// <summary>The command id paired with <see cref="AcceptedTarget"/>
    /// (<c>m_commandIDs[c_cmdAccepted]</c>). Defaults to <see cref="OrderChange.CidNone"/>
    /// (<c>c_cidNone = -1</c>) — an unset slot carries no command id.</summary>
    public short AcceptedCommandId { get; set; } = OrderChange.CidNone;

    /// <summary>
    /// P154 — the <b>real-player</b> <c>c_cmdAccepted</c> command slot's target
    /// (<c>m_commandTargets[c_cmdAccepted]</c>, <c>shipIGC.h:2631</c>), as the
    /// generic non-NPC fallback stores it (<c>SetCommand(pfmOC-&gt;command,
    /// pmodel, pfmOC-&gt;commandID)</c>, <c>FedSrv.CPP:7335-7339</c>). The real
    /// client's <c>SetAccepted</c> menu-order action always passes the <b>same
    /// model as <see cref="SetTarget"/></b> (<c>WinTrek.cpp:10681-10682</c> —
    /// a <c>CommandTarget</c>-style model, a ship in the common case), so this
    /// slot is typed <see cref="Model"/> (mirroring <see cref="CommandTarget"/>'s
    /// shape), <b>distinct</b> from the NPC-specific
    /// <see cref="AcceptedTarget"/>/<see cref="AcceptedCommandId"/>
    /// (<c>DataStationIGC</c>?-, P150): the two producers of the same native
    /// array index are semantically unrelated (an NPC's return-to-base station
    /// vs a real player's menu-accepted order target), so this port models them
    /// as separate typed properties rather than forcing one awkwardly-typed
    /// shared slot. <c>null</c> = slot unset (native's <c>NULL</c> target).
    /// Autopilot consequences of accepting an order are dead code in native
    /// (WinTrek.cpp:8884-8895) and out of scope — only the state storage is
    /// modeled here.
    /// </summary>
    public Model? AcceptedShipTarget
    {
        get => _acceptedShipTarget;
        set => ReplaceCommandTarget(ref _acceptedShipTarget, value, OrderChange.CmdAccepted);
    }

    /// <summary>The command id paired with <see cref="AcceptedShipTarget"/>
    /// (<c>m_commandIDs[c_cmdAccepted]</c> for the real-player case, written by
    /// the P154 generic fallback from <c>pfmOC-&gt;commandID</c>,
    /// <c>FedSrv.CPP:7338</c>). Defaults to <see cref="OrderChange.CidNone"/>
    /// (<c>c_cidNone = -1</c>) — an unset slot carries no command id.</summary>
    public short AcceptedShipCommandId { get; set; } = OrderChange.CidNone;

    /// <summary>P761c — the accepted slot's ORIGINAL wire object type/ID, kept
    /// beside <see cref="AcceptedShipTarget"/> because some accepted targets
    /// (a station, asteroid or warp) are not <see cref="Model"/> objects in this
    /// port. Native relays <code>pfmOC->objectType/objectID</code> from the
    /// order it received (FedSrv/FedSrv.CPP:13699-13732); the queued-order
    /// promotion carries this triple forward so a station order still relays
    /// <code>(goTo, OT_station, id)</code> instead of losing the target
    /// (WinTrek/teampane.cpp:1660-1676). OT_invalid (-1) + NA = no target.</summary>
    public IgcObjectType AcceptedShipWireType { get; set; } = (IgcObjectType)(-1);

    /// <summary>The accepted slot's wire object ID (see
    /// <see cref="AcceptedShipWireType"/>). -1 (NA) = no target.</summary>
    public short AcceptedShipWireId { get; set; } = -1;

    /// <summary>
    /// P150 — the <c>c_cmdQueued</c> command slot's target
    /// (<c>m_commandTargets[c_cmdQueued]</c>, <c>shipIGC.h:2631</c>). The
    /// "return to base" branch unconditionally clears this slot
    /// (<c>SetCommand(c_cmdQueued, NULL, c_cidNone)</c>, <c>FedSrv.CPP:7322</c>)
    /// to forget any previously remembered sector; it is stored faithfully even
    /// though nothing in this task's scope reads it back — a future
    /// <c>PickDefaultOrder</c> task will. Same <see cref="DataStationIGC"/>
    /// typing rationale as <see cref="AcceptedTarget"/>.
    /// </summary>
    private DataStationIGC? _queuedTarget;
    public DataStationIGC? QueuedTarget
    {
        get => _queuedTarget;
        set
        {
            if (Mission?.IsTraining == true) QueuedShipTarget = null;
            _queuedTarget = value;
        }
    }

    /// <summary>The command id paired with <see cref="QueuedTarget"/>
    /// (<c>m_commandIDs[c_cmdQueued]</c>). Defaults to <see cref="OrderChange.CidNone"/>.</summary>
    public short QueuedCommandId { get; set; } = OrderChange.CidNone;

    /// <summary>
    /// P424 — the real-player queued command's <em>target</em>, the mirror of
    /// <see cref="AcceptedShipTarget"/> for the <c>c_cmdQueued</c> slot. Native
    /// stores the received order's target on the client's ship copy
    /// (<c>SetQueuedCommand(pshipSender, cid, pmodelTarget)</c> →
    /// <c>SetCommand(c_cmdQueued, pmodelTarget, cid)</c>,
    /// <c>WinTrek.cpp:10713-10727</c>) and, on accept, moves BOTH the id and the
    /// target into the accepted slot (<c>SetTarget(pmodel, cid);
    /// SetAccepted(pmodel, cid)</c>, <c>WinTrek.cpp:10668-10681</c>). This is the
    /// Model-typed companion to the DataStationIGC-typed <see cref="QueuedTarget"/>
    /// (which serves the NPC return-to-base flow); the two coexist because they
    /// hold different target kinds for different consumers. Defaults to null
    /// (an order need not carry a target — promotion then sets
    /// <see cref="AcceptedShipCommandId"/> with a null accepted target).</summary>
    public Model? QueuedShipTarget
    {
        get => _queuedShipTarget;
        set => ReplaceCommandTarget(ref _queuedShipTarget, value, OrderChange.CmdQueued);
    }

    /// <summary>P761c — the queued order's ORIGINAL wire target type/ID
    /// (<code>pfmOC->objectType/objectID</code>), stored beside
    /// <see cref="QueuedShipTarget"/> so a non-Model target (station/asteroid/
    /// warp) survives the queued → accepted promotion (WinTrek.cpp:10668-10681,
    /// FedSrv.CPP:13699-13732). OT_invalid (-1) + NA = no target.</summary>
    public IgcObjectType QueuedShipWireType { get; set; } = (IgcObjectType)(-1);

    /// <summary>The queued slot's wire object ID (see
    /// <see cref="QueuedShipWireType"/>). -1 (NA) = no target.</summary>
    public short QueuedShipWireId { get; set; } = -1;

    /// <summary>
    /// P424 — the sim-time (<c>Mission.LastUpdate</c>) at which
    /// <see cref="QueuedCommandId"/> was last set for a real player. This is the
    /// real-player <b>auto-reject timer</b> anchor: the port of native's
    /// <c>m_timeRejectQueuedCommand = trekClient.m_now + c_dtRejectQueuedCommand</c>
    /// (armed in <c>SetQueuedCommand</c>, <c>WinTrek.cpp:10721</c>) that makes a
    /// queued order auto-reject after <c>c_dtRejectQueuedCommand = 15.0f</c> s of
    /// inaction (<c>WinTrek.cpp:84,7686-7687</c>). Armed when the order is queued
    /// (by the P424 test/demo helper — the only real-player queued-command writer)
    /// and naturally disarmed when accept/reject/auto-reject clears the slot
    /// (clearing <see cref="QueuedCommandId"/> back to <see cref="OrderChange.CidNone"/>
    /// makes the pending check fail). 0 means "no pending timer". Runs server-side
    /// because this port's queued-command slot lives server-side (see the P424
    /// decision in P424_ACCEPT_REJECT_QUEUED_ORDERS.md).</summary>
    public double QueuedAt { get; set; }

    /// <summary>
    /// P151 — the <c>c_cmdPlan</c> command slot's target
    /// (<c>m_commandTargets[c_cmdPlan]</c>, <c>shipIGC.h:2631</c>), the third
    /// and final slot of the native 4-slot array. This port's server-side
    /// autonomous take-cover branch writes it
    /// (<c>SetCommand(c_cmdPlan, pstationToHide, c_cidGoto)</c>,
    /// <c>shipIGC.h:2240</c>) so a damaged NPC records its flee-to-safety
    /// intent; the simplified legality check that decides whether the ship
    /// "has a valid plan" is <c>PlanTarget is not null</c> (this port's
    /// command vocabulary is only <c>Goto</c>/<c>DoNothing</c>/<c>None</c> —
    /// native's full pilot-type-branching <c>LegalCommand</c> at
    /// <c>shipIGC.h:1559-1597</c> is overkill here; see NPC_TAKE_COVER_P151.md).
    /// Same <see cref="DataStationIGC"/> typing rationale as
    /// <see cref="AcceptedTarget"/>.</summary>
    private DataStationIGC? _planTarget;
    public DataStationIGC? PlanTarget
    {
        get => _planTarget;
        set
        {
            if (Mission?.IsTraining == true) PlanCommandTarget = null;
            if (EqualityComparer<DataStationIGC?>.Default.Equals(_planTarget, value)) return;
            _planTarget = value;
            if (value is not null && !_changingRetreatPlan) ForgetAcceptedWingmanAttack();
            DronePlanChanged();
        }
    }

    /// <summary>The command id paired with <see cref="PlanTarget"/>
    /// (<c>m_commandIDs[c_cmdPlan]</c>). Defaults to <see cref="OrderChange.CidNone"/>
    /// (<c>c_cidNone = -1</c>) — an unset slot carries no command id.</summary>
    private short _planCommandId = OrderChange.CidNone;
    public short PlanCommandId
    {
        get => _planCommandId;
        set
        {
            if (EqualityComparer<short>.Default.Equals(_planCommandId, value)) return;
            _planCommandId = value;
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P403 — the player-issued "goto" order, the port's realization of native's
    /// waypoint navigation for a <c>DataBuoyIGC</c> target. Native
    /// <c>CshipIGC::ResetWaypoint</c> (<c>shipIGC.cpp:3984-4120</c>) has <b>no
    /// <c>case OT_buoy</c></b> — a buoy target falls through to the plain
    /// <c>default: o = Waypoint::c_oGoto</c> (<c>:4053,4160</c>), i.e. the simplest
    /// "fly toward it and clear on arrival" objective with no special dock/enter
    /// behavior. This is that <c>c_oGoto</c> objective distilled to a target
    /// sector plus an arrival semantics, and it is fed through the SAME
    /// navigation resolver as every other goal (<see cref="ApplyNpcAutopilot"/> →
    /// <see cref="SteerToward"/> → <see cref="CrossClusterWarpGoal"/>), so there is
    /// no second "am I navigating" mechanism.</para>
    /// <para><b>Arrival semantics.</b> A <see cref="GotoKind.Cluster"/> order (the
    /// starmap cross-sector case, mirroring native's <c>c_buoyCluster</c> — "go to
    /// this OTHER sector", deleted as soon as the ship is in the cluster,
    /// <c>FedSrv.CPP:3302</c>) clears the moment the ship's sector equals the target
    /// sector; the <see cref="GotoKind.Waypoint"/> kind (native <c>c_buoyWaypoint</c>,
    /// a point inside the ship's current sector — scoped out of the v1 trigger) would
    /// clear on reaching the position within <see cref="AutopilotArrivalRadius"/>.
    /// Cross-cluster travel reuses the existing warp-pathing/ripcord machinery.</para>
    /// <para><b>Mutual exclusion (native single <c>c_cmdPlan</c>).</b> Issuing a goto
    /// clears the station <see cref="PlanTarget"/> and every other NPC goal slot; the
    /// NPC default-order/take-cover decision gates are widened to treat an active
    /// <see cref="GotoWaypoint"/> as "not idle", so an NPC under a goto does not
    /// wander off to mine/sell/build while commanded. <c>null</c> = no active goto.</para>
    /// </summary>
    private GotoOrder? _gotoWaypoint;
    private Buoy? _gotoBuoy;
    private Mission? _gotoBuoyMission;
    private short _gotoBuoyId;
    internal Ship? GotoBuoyPrevious, GotoBuoyNext;
    public GotoOrder? GotoWaypoint
    {
        get => _gotoWaypoint;
        set
        {
            if (Mission is { IsTraining: true } training)
            {
                var target = value is { TargetType: { } type, TargetId: { } id } ? training.GetModel(type, id) : null;
                PlanCommandTarget = target as Model;
            }
            if (EqualityComparer<GotoOrder?>.Default.Equals(_gotoWaypoint, value)) return;
            // Native command target ownership: shipIGC.h:736,782;
            // last buoy consumer retires the mission registry entry (buoyigc.h:76-88).
            ReleaseGotoBuoy();
            _gotoWaypoint = value;
            if (value is { TargetStationId: null, TargetType: null or IgcObjectType.Buoy } && Mission is { } mission
                && !(mission.IsTraining && value.Value.TargetType == IgcObjectType.Buoy && value.Value.TargetId is { } buoyId && mission.GetBuoy(buoyId) is not null))
            {
                _gotoBuoyId = mission.GenerateNewBuoyID();
                _gotoBuoyMission = mission;
                mission.RegisterGotoBuoy(this);
            }
            DronePlanChanged();
        }
    }

    internal void ReleaseGotoBuoy()
    {
        _gotoBuoyMission?.UnregisterGotoBuoy(this, _gotoBuoy);
        _gotoBuoy = null;
        _gotoBuoyMission = null;
    }

    internal Buoy MaterializeGotoBuoy()
    {
        var waypoint = _gotoWaypoint!.Value;
        var p = waypoint.Position;
        return _gotoBuoy ??= new Buoy(new DataBuoyIGC([p.X, p.Y, p.Z], waypoint.ClusterId,
            (byte)waypoint.Kind, _gotoBuoyId, false));
    }

    /// <summary>
    /// P156 — the asteroid this <see cref="IsNpc"/> ship is currently heading
    /// to mine, the second purpose-specific Plan-slot analog alongside the
    /// station-typed <see cref="PlanTarget"/> (P151). Native expresses "an NPC
    /// is either heading to mine or heading to sell, never both" as the single
    /// <c>c_cmdPlan</c> pointer (one <c>GotoPlan</c> target at a time,
    /// <c>shipIGC.cpp:1955</c> <c>SetAutoPilot()</c> toward the mine target);
    /// this port splits that one semantic slot into two typed fields exactly as
    /// P154 split <see cref="AcceptedShipTarget"/> from the NPC
    /// <see cref="AcceptedTarget"/> — a new purpose-specific slot rather than
    /// retyping an existing one. The two are kept mutually exclusive by the
    /// decision cycle (setting one clears the other, matching native's single
    /// pointer), and <see cref="ApplyNpcAutopilot"/> steers toward whichever is
    /// set (station wins defensively if both ever held). <c>null</c> = no
    /// current mining objective. P652 makes this the NPC accrual target too;
    /// player mining retains the port's geometric arrival trigger. Both
    /// participate in <see cref="Model.Sector.ResolveMining"/> arbitration.
    /// </summary>
    private Asteroid? _miningAsteroidTarget;
    public Asteroid? MiningAsteroidTarget
    {
        get => _miningAsteroidTarget;
        set
        {
            if (EqualityComparer<Asteroid?>.Default.Equals(_miningAsteroidTarget, value)) return;
            _miningAsteroidTarget = value;
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P254 — the specific <see cref="Asteroid"/> this ship is <em>currently</em>
    /// working, written each tick by <see cref="Model.Sector.ResolveMining"/> to
    /// the rock it actually accrued from and reset to <c>null</c> on any tick
    /// where no rock qualifies. Deliberately distinct from
    /// <see cref="MiningAsteroidTarget"/> (P156), which is the NPC's <em>plan</em>
    /// to travel to a rock: this field records the rock being drilled <em>right
    /// now</em> (near-zero velocity + in proximity, the exact geometric gate the
    /// mining pass enforces), the state the ship-asteroid collision resolver
    /// (P254) consults so an actively-mining ship is not bounced off the very rock
    /// it is drilling — the port of the native drilling-builder exclusion
    /// (<c>shipIGC.cpp:872-884</c>). A ship colliding with a <em>different</em>
    /// rock than the one it is mining still bounces normally. <c>null</c> = not
    /// currently mining any rock this tick.</summary>
    public Asteroid? MiningAsteroid { get; set; }

    /// <summary>
    /// P161 — the idle <see cref="PilotTypeLayer"/> NPC's chosen low-contention
    /// asteroid, the port of the native <c>PickDefaultOrder</c> <c>c_ptLayer</c>
    /// case's <c>SetCommand(c_cmdAccepted, pmodel, c_cidGoto)</c>
    /// (<c>Igc/shipIGC.h:2430</c>). A dedicated asteroid slot following the
    /// <see cref="MiningAsteroidTarget"/> (P156) precedent — its own purpose-
    /// specific slot, <em>not</em> a reuse of the miner's — so a Layer's
    /// decision cycle and a Miner's never share state: each pilot type keeps
    /// its own target slot and the two cycles never interfere. Populated by
    /// <see cref="DecideLayerDefaultOrder"/> when the ship is idle and undocked;
    /// never cleared — a Layer keeps traveling to (and then parked at) its
    /// chosen rock, matching native's bounded default-order behavior (it does
    /// not deploy anything there; see NPC_LAYER_DEFAULT_ORDER_P161.md).
    /// <see cref="ApplyNpcAutopilot"/> steers toward it exactly like a
    /// <see cref="MiningAsteroidTarget"/>. <c>null</c> = no current layer
    /// objective.</summary>
    private Asteroid? _layerAsteroidTarget;
    public Asteroid? LayerAsteroidTarget
    {
        get => _layerAsteroidTarget;
        set
        {
            if (EqualityComparer<Asteroid?>.Default.Equals(_layerAsteroidTarget, value)) return;
            _layerAsteroidTarget = value;
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P459 — the <see cref="PilotTypeLayer"/> drone's <b>laid expendable</b>,
    /// recorded when a layer drone-type bucket completes. The port of the base
    /// data native <c>CreateStockDrone</c> assigns a layer drone
    /// (<c>pdronetype-&gt;GetLaidExpendable()</c>, <c>FedSrv.CPP:11523-11525</c>)
    /// — the mine/probe expendable type the layer would deploy, decoded in
    /// <c>DataDroneTypeIGC.EtidLaid</c> (<c>Data/DataDroneTypeIGC.cs:36</c>).
    /// This port has no dedicated laid-expendable object to hang it on, so the
    /// id is recorded here on the ship; whether it is a mine type governs the
    /// completion team chat ("New minefield …" vs "New tower …",
    /// <c>FedSrv.CPP:11538-11544</c>). <b>Deployment is P161's known gap</b> —
    /// a layer parks at its chosen asteroid and does not lay anything.
    /// <c>-1</c> = the drone type lays nothing (a non-layer, or a layer with no
    /// expendable in PCore001).</summary>
    public short LayerLaidExpendableTypeId { get; set; } = -1;

    /// <summary>
    /// P162 — the <see cref="PilotTypeWingman"/> NPC's current enemy to attack,
    /// the port of the native Wingman default order's
    /// <c>SetCommand(c_cmdAccepted, pmodel, c_cidAttack)</c>
    /// (<c>Igc/shipIGC.h:2447</c>, the <c>c_ptWingman</c> case of
    /// <c>PickDefaultOrder</c>). A dedicated <c>Ship?</c> slot following the
    /// per-purpose-slot precedent of <see cref="MiningAsteroidTarget"/>
    /// (P156)/<see cref="LayerAsteroidTarget"/> (P161) — a Wingman's combat
    /// cycle never shares state with the Miner's or Layer's. Populated by
    /// <see cref="DecideWingmanDefaultOrder"/> when the ship is idle and
    /// undocked and an enemy is in its current sector; <see cref="OnUpdate"/>'s
    /// combat leg (<see cref="UpdateWingmanCombat"/>) steers toward the
    /// target's position. P708 adds native sight-loss memory and accepted-order
    /// pursuit through a destination warp mouth in Ship.NpcUpdates.cs.
    /// <c>null</c> = no current combat objective.</summary>
    private Ship? _attackTarget;
    public Ship? AttackTarget
    {
        get => _attackTarget;
        set
        {
            if (_attackTarget == value) return;
            _attackTarget = value;
            if (value is not null) _attackStaticTarget = null;
            if (IsNpc && (PilotType == PilotTypeWingman || PilotType == PilotTypeCheatPlayer)) CommandTarget = value;
            if (value is not null) { RepairTarget = null; RepairStationTarget = null; }
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P166 — the ally ship (the "charge") this <see cref="PilotTypeWingman"/>
    /// NPC is assigned to protect, the port of the native <c>c_cidDefend</c>
    /// Accepted-slot assignment (<c>c_cmdAccepted == c_cidDefend</c>, target =
    /// the charge; <c>Igc/shipIGC.cpp:2373-2407</c>). A dedicated <c>Ship?</c>
    /// slot distinct from <see cref="AttackTarget"/> (P162): a defending
    /// Wingman still uses <see cref="AttackTarget"/> for whichever enemy it is
    /// currently engaging — <see cref="DefendTarget"/> names the ship it guards,
    /// <em>not</em> the threat. Populated directly (by a test, or a future wire
    /// handler — see NPC_WINGMAN_DEFEND_P166.md); never set by
    /// <see cref="DecideWingmanDefaultOrder"/> (a defending Wingman's target
    /// life is owned by <see cref="UpdateWingmanDefend"/>, which bypasses the
    /// plain idle nearest-enemy default order so it never abandons its post to
    /// chase a distant foe). While set, the per-tick
    /// <see cref="UpdateWingmanDefend"/> decides whether to keep the current
    /// <see cref="AttackTarget"/>, switch to a closer threat near the charge,
    /// or fall back to escorting; when <see cref="AttackTarget"/> is null the
    /// Wingman escorts — <see cref="ApplyNpcAutopilot"/> steers toward this
    /// slot's live position. <c>null</c> = not assigned to protect anyone.</summary>
    private Ship? _defendTarget;
    public Ship? DefendTarget
    {
        get => _defendTarget;
        set
        {
            if (_defendTarget == value) return;
            _defendTarget = value;
            if (value is not null)
            {
                ForgetAcceptedWingmanAttack();
                RepairTarget = null; RepairStationTarget = null;
            }
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P590 — the friendly <c>c_habmLifepod</c> pod this rescue-capable ship is
    /// diverting to pick up (the c_cidPickup order / proactive pickup task). A
    /// <c>null</c> = no active pickup task. Set by the server's pickup-order
    /// handler (<c>ApplyDroneCommand</c> CidPickup arm) and by the proactive
    /// per-tick assignment pass (<c>Server.ResolvePodPickupAssignments</c>);
    /// <see cref="ApplyNpcAutopilot"/> steers toward the pod's live position
    /// (same sector), and the goal clears itself when the pod is no longer a
    /// valid rescuee (rescued/docked/dead/gone) — at which point the ship
    /// resumes its normal default-order cycle ("returns to task"). The actual
    /// rescue is performed by the existing <c>Sector.ResolveRescueEvents</c>
    /// proximity pass the moment the diverter reaches contact (the port's
    /// stand-in for native <c>CshipIGC::HandleCollision</c> rescue,
    /// <c>shipIGC.cpp:1027-1035</c>). Only AI-driven (<c>IsNpc</c>) ships are
    /// server-autopiloted; a client-driven peer that receives the pickup order
    /// is marked here too, but its diversion is the controller's (documented
    /// in the P590 report).</summary>
    private Ship? _pickupTarget;
    public Ship? PickupTarget
    {
        get => _pickupTarget;
        set
        {
            if (_pickupTarget == value) return;
            _pickupTarget = value;
            DronePlanChanged();
        }
    }

    /// <summary>
    /// P591 — the target where this <see cref="PilotTypeLayer"/> drone has been
    /// <b>ordered to build/lay</b> (<c>c_cidBuild</c>, native
    /// <c>shipIGC.cpp:2810-2828</c> / <c>4050-4110</c>): a sector id + the world
    /// position to fly to and deploy its laid expendable. Set by the server's
    /// layer build-order arm (<c>Server.ArmLayerBuild</c>) when a commander/MCP
    /// orders the layer to build at a warp/buoy; the layer steers there
    /// (<see cref="ApplyNpcAutopilot"/>) and, on arrival, lays its expendable
    /// and is consumed (<see cref="TryPerformLayerLay"/> /
    /// <see cref="PerformLayerLay"/> — the port of native
    /// <c>LayExpendable</c>, <c>FedSrv.CPP:13769-13863</c>). A dedicated slot
    /// following the per-purpose-slot precedent of every other goal here, so a
    /// commanded Layer's build objective never contends with the idle default
    /// order (which would park it at a rock — the P161 gap this closes).
    /// <c>null</c> = no lay order (the Layer falls back to its idle default
    /// order). Cleared by <see cref="SetGoto"/> / <see cref="SetLayerBuild"/>
    /// for mutual exclusion.</summary>
    private LayerBuildGoal? _layerBuildOrder;
    public LayerBuildGoal? LayerBuildOrder
    {
        get => _layerBuildOrder;
        set
        {
            if (EqualityComparer<LayerBuildGoal?>.Default.Equals(_layerBuildOrder, value)) return;
            _layerBuildOrder = value;
            DronePlanChanged();
        }
    }

    /// <summary>P591 — the goal slot for a commanded Layer's build/lay target:
    /// the <see cref="ClusterId"/> the lay point lives in, the world-space
    /// <see cref="Position"/> to fly to and lay at (the port's stand-in for
    /// native's waypoint buoy the OT_warp/<c>OT_buoy</c> plan case creates,
    /// <c>shipIGC.cpp:4050-4110</c>), and the <see cref="ReachRadius"/> — how
    /// close the drone must get before it lays. ArmLayerBuild sizes ReachRadius
    /// to cover the warp's transit volume + the mine standoff, so a drone that
    /// emerges right at the aleph it is ordered to lay at lays IMMEDIATELY
    /// instead of warping through it (the measured live ping-pong fix).</summary>
    public sealed record LayerBuildGoal(short ClusterId, Vector3 Position, float ReachRadius = 300f);


    /// <summary>
    /// P165 — the station type this <see cref="PilotTypeBuilder"/> NPC is
    /// configured to construct. This port's honest stand-in for native's
    /// <c>m_pbaseData</c>/<c>SetBaseData</c> (<c>Igc/shipIGC.h:2050-2065</c>) —
    /// the station type a Builder is assigned to build at configuration time.
    /// Native derives it from the drone's build-ability bitmask
    /// (<c>m_abmOrders</c>, <c>((IstationTypeIGC*)pbase)-&gt;GetBuildAABM()</c>,
    /// <c>shipIGC.h:2053-2064</c>); this port has no drone-config table wired
    /// for that derivation, so the type is supplied <b>directly</b> (at spawn,
    /// or by the test), not discovered — the stated applied simplification
    /// (see NPC_BUILDER_DEFAULT_ORDER_P165.md). Read by
    /// <see cref="DecideBuilderDefaultOrder"/> instead of being discovered; a
    /// <c>null</c> value means the Builder has nothing to build and stands by
    /// (the no-target no-op precedent every other decision cycle uses).
    /// </summary>
    public DataStationTypeIGC? BuilderStationType { get; set; }

    /// <summary>
    /// P458 — the native "Don't auto-build" gate for a bucket-spawned
    /// constructor. Native <c>StationTypeCompleted</c> creates the construction
    /// drone with the station type as its base data, but then rewrites its
    /// default <c>c_cidBuild</c> to a Goto-to-that-rock + queued DoNothing so it
    /// does <b>not</b> build on its own (<c>FedSrv.CPP:11358-11366</c>). This
    /// flag reproduces that override at the port's builder default-order level:
    /// when <c>true</c>, <see cref="DecideBuilderDefaultOrder"/> travels/stands
    /// by at the rock it would have picked instead of starting a build
    /// (<see cref="Model.Sector.StartBuildingEffect"/>), leaving it to wait for
    /// a player's Build order (P425 <c>HandleDirectNpcBuildOrder</c> → the
    /// shared <c>StartBuildIfLegal</c> legality body). Defaults <c>false</c>, so
    /// a player-flown or pre-existing Builder behaves exactly as before.
    /// </summary>
    public bool WaitsForBuildOrder { get; set; }

    /// <summary>
    /// P149 — the narrowed port of the native <c>FindTarget(pship,
    /// c_ttFriendly|c_ttStation|c_ttNearest|c_ttAnyCluster, NULL, NULL, NULL,
    /// NULL, c_sabmRepair)</c> search (<c>src/Igc/common.cpp:470-486</c>),
    /// <b>minus</b> <c>c_ttAnyCluster</c>: the nearest friendly station in this
    /// ship's own sector whose station type carries the given ability bit, or
    /// <c>null</c> when none matches. This is the search primitive the
    /// <c>ORDER_CHANGE</c> "return to base" branch consumes — and, by passing a
    /// different ability bit (e.g. <c>c_sabmCapLand</c> for the native carrier
    /// case), any other station ability, one argument change, not a new
    /// function.
    /// </summary>
    /// <remarks>
    /// <para>Ports exactly the path the one real call site uses
    /// (<c>common.cpp:494-556</c>): iterate the ship's sector's station list,
    /// evaluate <c>FindableModel</c> per candidate, and keep the nearest by
    /// squared Euclidean distance (<c>dp.LengthSquared()</c>,
    /// <c>common.cpp:575-578</c>, strict-&lt; replace at <c>617</c>). The three
    /// filter conditions are the <c>FindableModel</c> steps
    /// (<c>common.cpp:254-353</c>) specialised to the <c>OT_station</c> case:</para>
    /// <list type="number">
    /// <item><b>Same side</b> — <c>station.SideId == SideId</c> is the
    /// <c>sidebits &amp;amp; c_ttFriendly</c> test. No alliance tier: this port
    /// has no alliance system, so <c>pside == pHisSide</c> is the whole story
    /// (<c>common.cpp:269-273</c>). A ship with no <see cref="SideId"/> finds
    /// nothing — native's null-<c>pside</c> path falls to <c>c_ttNeutral</c>,
    /// which never matches <c>c_ttFriendly</c>.</item>
    /// <item><b>Resolvable station type</b> — resolved through
    /// <c>mission.Core.StationTypes</c> exactly like <c>MountCombatWeapon</c>
    /// resolves hull/part types (<c>Server.cs:5244</c>). An unresolvable type
    /// has no station-type record to query for a capability, so it is skipped —
    /// the <c>GetStationType()-&gt;HasCapability</c> call
    /// (<c>common.cpp:321</c>) needs the type object to exist.</item>
    /// <item><b>Ability bit</b> — <see cref="DataStationTypeIGC.HasCapability"/>
    /// (<c>DataStationTypeIGC.cs:100</c>, the
    /// <c>StationTypeIGC::HasCapability</c> bit test,
    /// <c>stationtypeigc.h:168-170</c>).</item>
    /// </list>
    /// <para><b>Accepted, documented gap vs native.</b> The native call passes
    /// <c>c_ttAnyCluster</c>, so a local miss recurses through a warp-graph BFS
    /// into neighbouring sectors (<c>common.cpp:648-741</c>, the recursive
    /// <c>FindTarget</c> at <c>729</c>). That cross- cluster generality is
    /// deliberately out of scope (P149); a drone whose own sector has no
    /// qualifying station finds <c>null</c> (the early return at
    /// <c>common.cpp:648-652</c> when <c>c_ttAnyCluster</c> is unset), stated
    /// plainly here rather than silently narrowed.</para>
    /// </remarks>
    /// <param name="abilityBit">A station-ability bit (a <c>sabmCapabilities</c>
    /// mask value), e.g. <c>0x40</c> = <c>c_sabmRepair</c>
    /// (<c>Wopr/Wopr/Constants/StationAbilityBitMask.cs:16</c>) — the general
    /// form native's own <c>abmAbilities</c> parameter takes.</param>
    /// <returns>The nearest friendly station in this ship's sector carrying the
    /// ability, or <c>null</c> if the ship has no sector/side/mission or no
    /// station qualifies.</returns>
    public DataStationIGC? FindNearestFriendlyStation(short abilityBit)
        => FindNearestFriendlyStationIn(Sector, abilityBit);

    private DataStationIGC? FindNearestFriendlyStationIn(Sector? sector, short abilityBit)
    {
        var core = Mission?.Core;
        if (sector is null || core is null) return null;
        if (SideId is not { } sideId) return null;   // no side → c_ttNeutral, never matches c_ttFriendly

        DataStationIGC? best = null;
        float bestDistanceSquared = float.MaxValue;
        foreach (var station in sector.Stations)
        {
            if (station.SideId != sideId &&
                (!IsFriendlySide(station.SideId) || (abilityBit & (DataStationTypeIGC.SabmUnload |
                    DataStationTypeIGC.SabmRestart | DataStationTypeIGC.SabmRipcord)) != 0)) continue; // common.cpp:269-321
            if (!core.StationTypes.TryGetValue(station.StationTypeId, out var type)) continue;           // no type → no capability to test
            if (!type.HasCapability(abilityBit)) continue;                                               // FindableModel OT_station (common.cpp:321)

            float dx = station.Position[0] - Position.X;
            float dy = station.Position[1] - Position.Y;
            float dz = station.Position[2] - Position.Z;
            float d2 = dx * dx + dy * dy + dz * dz;                                                      // dp.LengthSquared() (common.cpp:575-578)
            if (d2 < bestDistanceSquared)
            {
                bestDistanceSquared = d2;
                best = station;
            }
        }
        return best;
    }

    /// <summary>
    /// P158 — the cross-cluster widening of <see cref="FindNearestFriendlyStation"/>:
    /// the nearest friendly <c>abilityBit</c>-capable station reachable from the
    /// ship's own sector via the sector-warp graph, walking outward in
    /// breadth-first order and returning the first qualifying sector's nearest
    /// station. This is the "nearest across sectors" bar the task adopts:
    /// <b>fewest hops, not true geodesic distance</b> — the same simplification
    /// <see cref="Model.Sector.FindPathToward"/> already establishes for
    /// pathfinding (the distances across sector coordinate frames are not
    /// comparable anyway), so BFS visit order is the honest, consistent bar.
    /// It closes the P149 gap the same-sector method states openly
    /// (<c>common.cpp:648-741</c>, the recursive <c>c_ttAnyCluster</c>
    /// <c>FindTarget</c> the native call passes).
    /// </summary>
    /// <remarks>
    /// <para><b>Hop 0 is the ship's own sector.</b> The BFS seeds with
    /// <see cref="Sector"/> and calls the per-sector core
    /// (<see cref="FindNearestFriendlyStationIn"/>) on it first, so a
    /// same-sector qualifying station is always returned before any
    /// cross-sector one — identical to the existing same-sector search for the
    /// common case, and what <see cref="DecideMiningOrSelling"/> relies on to
    /// prefer mining/selling locally when possible.</para>
    /// <para><b>Traverses the same graph as <see cref="Model.Sector.FindPathToward"/>.</b>
    /// Walks <see cref="Model.Sector.Warps"/>/<see cref="ResolvedWarp.Destination"/>
    /// (no second graph mechanism), each sector visited at most once
    /// (<see cref="HashSet{T}"/> by reference identity), so the search is O(E)
    /// on the small per-sector warp lists of the real corpus. Dangling edges
    /// (<c>Destination</c> <c>null</c>) are never traversed — the same rule
    /// <c>FindPathToward</c> applies (<c>Sector.cs:370</c>).</para>
    /// <para><b>No contention awareness</b> — unchanged from P156's accepted gap.</para>
    /// </remarks>
    /// <param name="abilityBit">A station-ability bit, as in
    /// <see cref="FindNearestFriendlyStation"/>.</param>
    /// <returns>The nearest friendly station carrying the ability in the ship's
    /// own sector, else the first one found in a wider sector by hop-count, or
    /// <c>null</c> if the ship has no sector/side/mission or the whole reachable
    /// graph has no qualifying station.</returns>
    public DataStationIGC? FindNearestFriendlyStationAnyCluster(short abilityBit, bool cowardly = false)
    {
        if (Sector is not { } start) return null;
        short? sideId = SideId;

        // Native FindTarget searches the ship's own cluster unconditionally
        // (common.cpp:474-648) and applies the c_ttCowardly filter only to the
        // DESTINATION clusters it expands into (common.cpp:693): an unfriendly
        // start sector is still searched, and the search simply never expands
        // into an unfriendly candidate cluster.
        if (FindNearestFriendlyStationIn(start, abilityBit) is { } startFound) return startFound;

        var visited = new HashSet<Sector> { start };
        var frontier = new Queue<Sector>();
        foreach (var w in start.Warps)
            if (w.Destination is { } dest && visited.Add(dest) &&
                (!cowardly || sideId is not { } s || dest.IsFriendlyCluster(s)))
                frontier.Enqueue(dest);
        while (frontier.TryDequeue(out var sector))
        {
            if (FindNearestFriendlyStationIn(sector, abilityBit) is { } found) return found;
            foreach (var w in sector.Warps)
                if (w.Destination is { } dest && visited.Add(dest) &&
                    (!cowardly || sideId is not { } s || dest.IsFriendlyCluster(s)))
                    frontier.Enqueue(dest);
        }
        return null;
    }

    /// <summary>
    /// P156 — the nearest mineable asteroid in this ship's own sector, or
    /// <c>null</c> when none qualifies. This is the asteroid-search mirror of
    /// <see cref="FindNearestFriendlyStation"/> (P149) — same structure (iterate
    /// this sector's candidates, keep the nearest by squared Euclidean distance,
    /// <c>common.cpp:575-578</c> strict-&lt; replace) — but over
    /// <see cref="Model.Sector.Mineable"/> (<c>Sector.cs:61</c>, already public)
    /// instead of <c>Sector.Stations</c>, and <b>without</b> the side/friendly
    /// filter: asteroids are unowned (confirmed by <c>ResolveMining</c>'s own
    /// doc comment, <c>Sector.cs:1999-2000</c>: "Asteroids are unowned (unlike
    /// stations) so there is no friendly-only gate at all"), so the search is
    /// one filter simpler than the station search. Same-cluster only by
    /// construction — it scans the ship's own sector, so any result is
    /// necessarily in the same cluster the ship is in (the same P149 gap:
    /// no cross-cluster <c>c_ttAnyCluster</c> recursion, <c>common.cpp:648-652</c>).
    /// </summary>
    /// <remarks>
    /// <para><b>Filters</b> — the two it keeps are exactly the two
    /// <see cref="Model.Sector.ResolveMining"/> itself already gates on,
    /// reused rather than reinvented:</para>
    /// <list type="number">
    /// <item><b>He3 gate</b> — <see cref="Asteroid.CanMineHe3"/>
    /// (<c>Asteroid.cs:93</c>, <c>shipIGC.cpp:1955</c>).</item>
    /// <item><b>Has a position</b> — <see cref="Asteroid.Data"/>'s
    /// <c>Position</c> is a <c>float[3]</c>; an asteroid with no usable position
    /// (not <c>{ Length: 3 }</c>) is skipped, the same guard
    /// <c>ResolveMining</c> uses (<c>Sector.cs:2044</c>).</item>
    /// </list>
    /// <para><b>No contention awareness</b> (accepted gap, per P156 scope):
    /// native's fair-share/least-targeted multi-miner logic
    /// (<c>shipIGC.cpp:2153-2202</c>) is not ported — this search has no idea
    /// which rocks other NPCs are already mining, so multiple miners may pick
    /// the same rock. Stated plainly, not silently hidden.</para>
    /// </remarks>
    /// <returns>The nearest <see cref="Asteroid.CanMineHe3"/> asteroid in this
    /// ship's sector with a usable position, or <c>null</c> if the ship has no
    /// sector or no such asteroid exists.</returns>
    public Asteroid? FindNearestMinableAsteroid()
        => FindNearestMinableAsteroidIn(Sector);

    private Asteroid? FindNearestMinableAsteroidIn(Sector? sector)
    {
        if (sector is null) return null;

        Asteroid? best = null;
        float bestDistanceSquared = float.MaxValue;
        foreach (var ast in sector.Mineable)
        {
            if (!ast.CanMineHe3) continue;                             // He3 gate (shipIGC.cpp:1955)
            // common.cpp:534-536,608-613: autonomous selection rejects rocks
            // with less than a quarter-load left after other miners'
            // reservations. D-12 — the reservation load is the BASE He3
            // constant (`capacity = pside->GetMission()->GetFloatConstant(
            // c_fcidCapacityHe3)`, common.cpp:535-536), with NO side
            // c_gaMiningCapacity factor; the side factor belongs to the
            // miner's own hold (shipIGC.h:330-334), not to this search.
            if (IsNpc && PilotType == PilotTypeMiner)
            {
                float capacity = LoadedHe3Capacity();
                int reserved = Mission?.Sectors.SelectMany(s => s.Models.OfType<Ship>()).Count(s =>
                    s != this && s.IsNpc && s.SideId == SideId && s.MiningAsteroidTarget == ast) ?? 0;
                if (ast.OreRemaining - reserved * capacity <= capacity * 0.25f)
                    continue;
            }
            if (ast.Data.Position is not { Length: 3 } p) continue;    // no position: can't measure (Sector.cs:2044)
            float dx = p[0] - Position.X;
            float dy = p[1] - Position.Y;
            float dz = p[2] - Position.Z;
            float d2 = dx * dx + dy * dy + dz * dz;                    // dp.LengthSquared() (common.cpp:575-578)
            if (d2 < bestDistanceSquared)
            {
                bestDistanceSquared = d2;
                best = ast;
            }
        }
        return best;
    }

    /// <summary>
    /// P158 — the cross-cluster widening of <see cref="FindNearestMinableAsteroid"/>:
    /// the nearest <see cref="Asteroid.CanMineHe3"/> asteroid reachable from the
    /// ship's own sector via the sector-warp graph, walking outward in
    /// breadth-first order and returning the first qualifying sector's nearest
    /// rock. Mirrors <see cref="FindNearestFriendlyStationAnyCluster"/> exactly
    /// (and shares the same "fewest hops, not geodesic distance" bar, so BFS
    /// visit order is the honest comparator across sector coordinate frames),
    /// minus the side/friendly filter — asteroids are unowned. Closes the P156
    /// gap the same-sector method states openly (no <c>c_ttAnyCluster</c>
    /// recursion, <c>common.cpp:648-652</c>).
    /// </summary>
    /// <remarks>
    /// <para><b>Hop 0 is the ship's own sector.</b> The BFS seeds with
    /// <see cref="Sector"/> and calls the per-sector core
    /// (<see cref="FindNearestMinableAsteroidIn"/>) on it first, so a same-sector
    /// mineable rock is always returned before any cross-sector one — identical
    /// to the existing same-sector search for the common case, and what
    /// <see cref="DecideMiningOrSelling"/> relies on to prefer mining locally
    /// when possible.</para>
    /// <para><b>Traverses the same graph as <see cref="Model.Sector.FindPathToward"/>.</b>
    /// Walks <see cref="Model.Sector.Warps"/>/<see cref="ResolvedWarp.Destination"/>,
    /// each sector visited at most once by reference identity (O(E)); dangling
    /// edges (<c>Destination</c> <c>null</c>) are never traversed
    /// (<c>Sector.cs:370</c>).</para>
    /// </remarks>
    /// <returns>The nearest mineable asteroid in the ship's own sector, else the
    /// first one found in a wider sector by hop-count, or <c>null</c> if the ship
    /// has no sector or the whole reachable graph has no mineable rock.</returns>
    public Asteroid? FindNearestMinableAsteroidAnyCluster()
    {
        if (Sector is not { } start) return null;
        var visited = new HashSet<Sector> { start };
        var frontier = new Queue<Sector>();
        frontier.Enqueue(start);
        while (frontier.TryDequeue(out var sector))
        {
            if (FindNearestMinableAsteroidIn(sector) is { } found) return found;
            foreach (var w in sector.Warps)
                if (w.Destination is { } dest && visited.Add(dest))
                    frontier.Enqueue(dest);
        }
        return null;
    }

    /// <summary>
    /// P161 — the "least-targeted, any-cluster" asteroid search for the idle
    /// <see cref="PilotTypeLayer"/> default order: the port of native
    /// <c>FindTarget(this, c_ttNeutral | c_ttAsteroid | c_ttNearest |
    /// c_ttLeastTargeted | c_ttAnyCluster | c_ttCowardly, NULL, pcluster,
    /// &amp;position, NULL, 0)</c> (<c>Igc/shipIGC.h:2422-2426</c>). Among the
    /// reachable neutral asteroids it returns the one with the fewest same-side
    /// NPC contenders already heading to it for the Layer purpose; first-found
    /// wins a tie.
    /// </summary>
    /// <remarks>
    /// <para><b>Any neutral asteroid, not specifically He3.</b> Native's mask is
    /// <c>c_ttNeutral | c_ttAsteroid</c> — any unowned asteroid. This port's
    /// asteroids are all unowned (the established finding P149/P156 document for
    /// <see cref="FindNearestMinableAsteroidIn"/>), so the search enumerates
    /// every runtime asteroid (<see cref="Model.Sector.Mineable"/>) in a
    /// reachable sector, with no <see cref="Asteroid.CanMineHe3"/> filter —
    /// deliberately broader than the miner search.</para>
    /// <para><b>Any-cluster</b> — walks the same sector-warp graph as
    /// <see cref="FindNearestFriendlyStationAnyCluster"/> /
    /// <see cref="FindNearestMinableAsteroidAnyCluster"/>
    /// (<see cref="Model.Sector.Warps"/> / <see cref="ResolvedWarp.Destination"/>,
    /// no second graph walk), hop 0 = own sector searched first. "Fewest
    /// contenders" is the <c>c_ttLeastTargeted</c> objective; the strict-<c>&lt;</c>
    /// replace keeps the <em>first-found</em> asteroid on a tie — the same
    /// first-found precedent P159 uses, and the port's honest stand-in for
    /// native's <c>(n == nTargeting &amp;&amp; d &lt; distance)</c> nearer-on-tie
    /// replace (<c>common.cpp:607</c>): because the own sector is searched before
    /// any other, and asteroids are enumerated in insertion order, first-found
    /// already prefers nearer rocks.</para>
    /// <para><b>Applied simplification vs native's counting rule.</b> Native
    /// counts every same-side/allied NPC whose <em>accepted</em> command target
    /// is this asteroid with a command id <c>&gt;= c_cidMine</c>
    /// (<c>common.cpp:591-605</c>), sweeping mission-wide over
    /// <c>pside-&gt;GetMission()-&gt;GetShips()</c>. This port has no
    /// <c>CidMine</c>/<c>CidBuild</c> command constants and nothing ever sets a
    /// ship's <c>AcceptedTarget</c> to an asteroid with a mine-class command, so
    /// that contention datum has no representation here to count. The closest
    /// faithful analogue, applied here: count the same-side NPCs (any sector)
    /// whose <see cref="LayerAsteroidTarget"/> is the same asteroid reference —
    /// other Layers already committed to the same rock for the same purpose.
    /// Stated plainly in NPC_LAYER_DEFAULT_ORDER_P161.md.</para>
    /// <para><b>Mission-wide enumeration.</b> No single <c>Mission.Ships</c>
    /// accessor exists, so it is built from <c>Mission.Sectors</c> plus each
    /// sector's <see cref="Model.Sector.GetShipUpdateCandidates()"/> — the same
    /// accessor P159 reused for same-sector arbitration, here generalized across
    /// all sectors (a legitimate dual-purpose read; no parallel <c>_models</c>
    /// walk is added). The counting rule only considers undocked NPCs, which is
    /// exactly <c>GetShipUpdateCandidates</c>'s physical-membership selection.
    /// The deciding ship itself is idle here (its <see cref="LayerAsteroidTarget"/>
    /// is null), so it contributes no contender to any count.</para>
    /// </remarks>
    private Asteroid? FindLeastTargetedAsteroidAnyCluster(short? requiredAabm = null)
    {
        if (Sector is not { } start) return null;
        if (SideId is not { } sideId) return null;   // native counts only same-side/allied drones (common.cpp:596)
        if (Mission is not { } mission) return null;

        // Mission-wide same-side NPC enumeration for the contention count, built
        // once: each undocked NPC on this side and the LayerAsteroidTarget (if
        // any) it currently holds. Reuses GetShipUpdateCandidates() per sector.
        var contenders = new List<(Ship Ship, Asteroid? Target)>();
        foreach (var sector in mission.Sectors)
            foreach (var ship in sector.GetShipUpdateCandidates())
                if (ship.IsNpc && ship.SideId == sideId)   // c_ttFriendly analogue: same side only (no alliance system)
                    contenders.Add((ship, ship.LayerAsteroidTarget));

        Asteroid? best = null;
        int bestContention = int.MaxValue;
        var visited = new HashSet<Sector> { start };
        var frontier = new Queue<Sector>();
        frontier.Enqueue(start);
        while (frontier.TryDequeue(out var sector))
        {
            foreach (var ast in sector.Mineable)
            {
                if (ast.Data.Position is not { Length: 3 }) continue;   // no position: can't steer to it (Sector.cs:2044 guard)
                // P280 — optional build-type filter: the Builder passes its
                // assigned station type's AabmBuild so only rocks of the
                // matching type are contenders (native FindTarget(m_abmOrders),
                // shipIGC.h:2393-2397). The Layer passes null and filters
                // nothing (native passes 0 for c_ptLayer, shipIGC.h:2422-2426).
                if (requiredAabm is { } req && !ast.Data.HasCapability(req)) continue;

                int n = 0;
                foreach (var (_, t) in contenders)
                    if (ReferenceEquals(t, ast)) n++;                  // same rock = identical reference (P159 precedent)

                if (n < bestContention) { bestContention = n; best = ast; }   // strict < : first-found wins a tie (common.cpp:607 shape)
            }
            foreach (var w in sector.Warps)
                if (w.Destination is { } dest && visited.Add(dest)
                    && dest.IsFriendlyCluster(sideId))   // common.cpp:693 c_ttCowardly filter
                    frontier.Enqueue(dest);
        }
        return best;
    }

    /// <summary>
    /// P162 — the nearest <b>enemy</b> ship in this ship's own sector, or
    /// <c>null</c> when none qualifies. This is the Wingman default order's
    /// target search, the port of the native Wingman <c>PickDefaultOrder</c>
    /// case's <c>FindTarget(this, c_ttEnemy | c_ttShip | c_ttNearest, NULL,
    /// pcluster, &amp;position, NULL, 0)</c> (<c>Igc/shipIGC.h:2441-2443</c>).
    /// <b>Same-sector only</b> — native passes <b>no</b> <c>c_ttAnyCluster</c>,
    /// so unlike the Miner's/Layer's searches a Wingman never travels to find a
    /// fight; it only reacts to enemies already in its current sector (a
    /// fleeing enemy that warps out is simply lost, target cleared, stand by).
    /// </summary>
    /// <remarks>
    /// <list type="number">
    /// <item><b>Enemy excludes same-side and live allies.</b> Native
    /// <c>common.cpp:269-273</c> uses <c>!AlliedSides</c>; the shared
    /// <see cref="IsFriendlySide"/> reads the current alliance groups.
    /// Side-less ships are neutral and never match an enemy search.</item>
    /// <item><b>Undocked, alive, not self.</b> Enumerates
    /// <see cref="Model.Sector.GetShipUpdateCandidates()"/> — the port's
    /// established per-sector ship-membership accessor (used by P138/P159/P161),
    /// which already selects undocked, non-boarded, non-dead ships
    /// (<c>Sector.cs:290-302</c>) — then applies the side inequality and a
    /// self-exclusion (a ship is never its own enemy). The "not self" filter
    /// is genuinely needed here (unlike the asteroid searches) because the
    /// enumeration includes the deciding ship itself.</item>
    /// <item><b>Nearest by squared distance.</b> Strict-<c>&lt;</c> replace on
    /// squared Euclidean distance (<c>dp.LengthSquared()</c>, <c>common.cpp:
    /// 575-578</c>, strict-<c>&lt;</c> at <c>617</c>) — the same nearest rule the
    /// station/asteroid searches reuse; first-enumerated wins a distance tie.
    /// No contention/fair-share logic: unlike two miners sharing a rock, two
    /// Wingmen may both pick the same enemy (native has no such arbitration for
    /// <c>c_cidAttack</c> either — not built, stated not assumed).</item>
    /// </list>
    /// </remarks>
    /// <returns>The nearest undocked, alive enemy ship with a non-null
    /// <see cref="SideId"/> in this sector, excluding self and live allies,
    /// or <c>null</c> if the ship has no sector/side or no such ship exists.</returns>
    private Ship? FindNearestEnemyShip()
    {
        if (Sector is not { } sector) return null;
        if (SideId is null) return null;   // no side → can't classify anyone as friendly/enemy (common.cpp:269-273)

        Ship? best = null;
        float bestDistanceSquared = float.MaxValue;
        foreach (var ship in sector.GetShipUpdateCandidates())
        {
            if (ReferenceEquals(ship, this)) continue;                 // a ship is never its own enemy
            if (ship.SideId is not { } otherSide) continue;            // no side → c_ttNeutral, never c_ttEnemy
            if (IsFriendlySide(otherSide)) continue;                  // common.cpp:269-273; igc.h:4297-4305

            if (!CanSeeWingmanTarget(ship)) continue;
            float dx = ship.Position.X - Position.X;
            float dy = ship.Position.Y - Position.Y;
            float dz = ship.Position.Z - Position.Z;
            float d2 = dx * dx + dy * dy + dz * dz;                    // dp.LengthSquared() (common.cpp:575-578)
            if (d2 < bestDistanceSquared)
            {
                bestDistanceSquared = d2;
                best = ship;
            }
        }
        return best;
    }

    /// <summary>
    /// P166 — the charge-centered enemy search, the port of native
    /// <c>FindTargetShip(this, &amp;chargePos, dist, c_ttEnemy | c_ttNearest, -2)</c>
    /// (<c>Igc/shipIGC.cpp:2384,2690</c>): the nearest enemy ship within
    /// <paramref name="radius"/> world units of an <b>arbitrary</b> center
    /// position <paramref name="center"/> (the charge's <b>live</b> position in
    /// the defend logic, not the Wingman's own), excluding this ship. "Enemy" is
    /// the identical different-<see cref="SideId"/> test
    /// <see cref="FindNearestEnemyShip"/> uses — the two share the same
    /// classification (<c>c_ttEnemy</c>, no alliance system), same-sector only
    /// (both walk <see cref="Model.Sector.GetShipUpdateCandidates"/>, so they
    /// can only see ships of <paramref name="center"/>'s sector; in the defend
    /// logic the charge is guaranteed same-sector — see
    /// <see cref="UpdateWingmanDefend"/>).
    /// <para><b>Radius-in / distance-out</b>, mirroring native's pass-by-value
    /// mutable <c>dist</c>: <paramref name="radius"/> is both the max search
    /// radius on entry and the distance to the returned target on success (used
    /// by the caller's <c>dist &lt; (distToProtectee - 1000)</c> comparison). On
    /// failure (no enemy within the bound) <paramref name="radius"/> is left
    /// unchanged and the method returns <c>null</c>.</para>
    /// <para><b>Why a sibling method, not an optional param on
    /// <see cref="FindNearestEnemyShip"/>.</b> The defend search needs <em>two</em>
    /// behaviors P162's method lacks — a radius bound and the found-distance
    /// output — and its signature must stay byte-for-byte unchanged for the P162
    /// call (<c>FindNearestEnemyShip()</c> is a hot-path, behavior-sensitive
    /// call). Folding center + radius + distance-out into optional params would
    /// overload one method with three orthogonal concerns and risk the existing
    /// call; a focused sibling that centers on an arbitrary position (radius in,
    /// distance out) matches native's <c>FindTargetShip</c> signature directly
    /// and leaves P162 untouched.</para>
    /// </summary>
    private Ship? FindNearestEnemyNear(Vector3 center, ref float radius)
    {
        if (SideId is null) return null;   // no side → can't classify anyone as friendly/enemy (common.cpp:269-273)
        if (Sector is not { } sector) return null;   // no sector → nothing to search (defend gate guarantees charge is same-sector)

        Ship? best = null;
        float bestDistanceSquared = float.MaxValue;
        float radiusSquared = radius * radius;
        foreach (var ship in sector.GetShipUpdateCandidates())
        {
            if (ReferenceEquals(ship, this)) continue;                 // a ship is never its own enemy
            if (ship.SideId is not { } otherSide) continue;            // no side → c_ttNeutral, never c_ttEnemy
            if (IsFriendlySide(otherSide)) continue;                  // common.cpp:269-273; igc.h:4297-4305

            if (ship.PilotType != PilotTypeWingman && ship.PilotType < PilotTypePlayer) continue;
            if (!CanSeeWingmanTarget(ship)) continue;
            float dx = ship.Position.X - center.X;
            float dy = ship.Position.Y - center.Y;
            float dz = ship.Position.Z - center.Z;
            float d2 = dx * dx + dy * dy + dz * dz;                    // dp.LengthSquared() (common.cpp:575-578)
            if (d2 < radiusSquared && d2 < bestDistanceSquared)
            {
                bestDistanceSquared = d2;
                best = ship;
            }
        }
        if (best is not null)
            radius = MathF.Sqrt(bestDistanceSquared);                  // dist-out: actual distance to the nearest enemy within the bound
        return best;
    }

    /// <summary>
    /// P151 — the port of the native <c>GetLocalStationToHide</c>
    /// (<c>src/Igc/shipIGC.h:2181-2212</c>): the station a damaged ship should
    /// flee to. Tries the nearest friendly <c>c_sabmLand</c> station in this
    /// ship's own sector; only if none exists <b>and</b> the shield is badly
    /// depleted (<c>&lt; 0.8</c>) does it fall back to the nearest friendly
    /// <c>c_sabmRipcord</c> station (<c>shipIGC.h:2185-2191</c>). Both searches
    /// are the P149 primitive, same-cluster only (<c>c_ttFriendly |
    /// c_ttStation | c_ttNearest</c>, no <c>c_ttAnyCluster</c>).
    /// </summary>
    /// <remarks>
    /// <para><b>Accepted simplification — no secret-location buoy
    /// substitution.</b> Native, on finding a ripcord-capable station,
    /// substitutes a fake waypoint buoy if any side doesn't know the teleport's
    /// real location (<c>shipIGC.h:2192-2210</c>). This port has no
    /// fog-of-war/<c>SeenBySide</c> model that substitution depends on, so the
    /// real ripcord station is returned directly — stated plainly, not silently
    /// narrowed (see NPC_TAKE_COVER_P151.md).</para>
    /// </remarks>
    /// <returns>The hiding station, or <c>null</c> when nothing qualifies
    /// (a friendly land station, or a friendly ripcord station while the
    /// shield is below 0.8).</returns>
    public DataStationIGC? TryFindHidingStation()
    {
        var land = FindNearestFriendlyStation(DataStationTypeIGC.SabmLand);   // shipIGC.h:2182-2184
        if (land is not null) return land;

        if (ShieldFraction < 0.8f)                                              // shipIGC.h:2188
            return FindNearestFriendlyStation(DataStationTypeIGC.SabmRipcord); // shipIGC.h:2189-2191

        return null;
    }

    /// <summary>
    /// P151 — the "take cover at a local station if too damaged" decision, the
    /// port of the self-contained sub-block at the head of native
    /// <c>PickDefaultOrder</c>'s <c>c_ptMiner</c> case
    /// (<c>src/Igc/shipIGC.h:2230-2247</c>). Evaluated by
    /// <see cref="OnUpdate"/> for <see cref="IsNpc"/> ships (real player ships
    /// never evaluate this), when no valid plan is pending. On firing it sets
    /// <see cref="PlanTarget"/>/<see cref="PlanCommandId"/> to the hiding
    /// station and returns <c>true</c>.
    /// </summary>
    /// <remarks>
    /// <para>The trigger (native <c>shipIGC.cpp:1934-1945</c>) first promotes a
    /// legal <c>Accepted</c> command into <c>Plan</c> before falling back to
    /// <c>PickDefaultOrder</c>; both legality checks here are the simplified
    /// <c>Target is not null</c> (see <see cref="PlanTarget"/>). This method is
    /// the <c>PickDefaultOrder</c> fallback half only — the <c>Accepted</c>
    /// promotion lives in <see cref="OnUpdate"/>.</para>
    /// <para>Ports the three conditions exactly: only when the hull is damaged
    /// (<c>GetFraction() &lt; 1.0f</c>) and not docked (<c>!bDocked</c>, this
    /// port's docked check is <see cref="StationId"/> not null), and one of
    /// shield-depleted (<c>== 0</c>), moderately-damaged-both
    /// (<c>shield &lt; 0.5 &amp;&amp; hull &lt; 0.7</c>), or hull-critical
    /// (<c>&lt; 0.5</c>) (<c>shipIGC.h:2230-2236</c>). The native's
    /// <c>ExportFractions</c>/<c>CompactShipFractions</c> roundtrip is this
    /// port's own already-decoded <see cref="Fraction"/>/<see cref="ShieldFraction"/>
    /// float fields — reused directly.</para>
    /// </remarks>
    /// <returns><c>true</c> if a hiding station was found and the Plan slot was
    /// set (the native <c>fGaveOrder = true</c> effect).</returns>
    public bool TryTakeCover()
    {
        if (PlanTarget is not null) return false;      // simplified LegalCommand(Plan): a valid plan suppresses re-deciding
        if (Fraction >= 1.0f) return false;            // GetFraction() < 1.0f (shipIGC.h:2230)
        if (StationId is not null) return false;       // !bDocked (shipIGC.h:2230)

        bool hide = ShieldFraction == 0.0f
                 || (ShieldFraction < 0.5f && Fraction < 0.7f)   // shipIGC.h:2233-2234
                 || Fraction < 0.5f;                              // shipIGC.h:2235
        if (!hide) return false;

        if (TryFindHidingStation() is { } station)
        {
            PlanTarget = station;
            PlanCommandId = OrderChange.CidGoto;       // SetCommand(c_cmdPlan, ..., c_cidGoto), shipIGC.h:2240
            return true;
        }
        return false;
    }

    /// <summary>
    /// The ships currently boarded on this one (its turret gunners and
    /// observers), read-only view of the native <c>m_shipsChildren</c>
    /// (<c>GetChildShips</c>, <c>shipIGC.h:1465-1468</c>). Maintained by
    /// <see cref="AddChildShip"/>/<see cref="RemoveChildShip"/>; the server's
    /// boarding handler calls them so the C++ invariant holds — every ship in
    /// this list has <c>this == child.ParentShip</c>. A ship boarded on another
    /// therefore appears in exactly one parent's child list. In the native this
    /// list also backs the turret-occupancy search
    /// (<c>FedSrv.CPP:2370-2377</c> walks it for occupied <c>TurretID</c>s) and
    /// the defensive detach-on-board loop (<c>FedSrv.CPP:2415-2420</c>).
    /// </summary>
    public IReadOnlyList<Ship> ChildShips => _childShips;

    /// <summary>P803 — native <c>CweaponIGC::SetMountID</c> (<c>weaponIGC.cpp:126-135</c>):
    /// a weapon mounted on a turret hardpoint picks up the turret gunner already
    /// sitting in that position ("Is there a turret gunner in this position"). Without
    /// it a loadout remount (e.g. the carrier's launch BUY_LOADOUT) left the boarded
    /// gunner holding a trigger bound to a discarded weapon object — the turret never
    /// fired.</summary>
    private void BindTurretGunner(Weapon weapon)
    {
        foreach (var child in _childShips)
            if (child.TurretId is { } t && t == weapon.MountId)
            {
                weapon.SetGunner(child);
                break;
            }
    }

    private readonly List<Ship> _childShips = [];

    /// <summary>Add a child to <see cref="ChildShips"/> — the port of the C++
    /// <c>AddChildShip</c> (<c>shipIGC.h:1470-1474</c>). Idempotent (never
    /// duplicates an already-present ship) so a re-board cannot corrupt the
    /// list.</summary>
    public void AddChildShip(Ship child)
    {
        if (!_childShips.Contains(child))
        {
            _childShips.Add(child);
            // P173: raise on the PARENT ship (this) whose passenger list grew,
            // matching native's LoadoutChangeEvent(pshipParent, NULL,
            // c_lcAddPassenger) at shipIGC.cpp:3668.
            RaiseLoadoutChange(null, LoadoutChange.AddPassenger);
        }
    }

    /// <summary>Remove a child from <see cref="ChildShips"/> — the port of the
    /// C++ <c>DeleteChildShip</c> (<c>shipIGC.h:1475-1479</c>). No-op if the
    /// ship is not in the list, so a double-leave cannot throw.</summary>
    public void RemoveChildShip(Ship child)
    {
        if (_childShips.Remove(child))
            // P173: raise on the parent (this) whose passenger list shrank
            // (native's LoadoutChangeEvent(pshipParent, NULL,
            // c_lcRemovePassenger), shipIGC.cpp:3670).
            RaiseLoadoutChange(null, LoadoutChange.RemovePassenger);
    }

    /// <summary>
    /// P140 — the real role-swap port of <c>CshipIGC::Promote</c>
    /// (<c>src/Igc/shipIGC.cpp:3509-3591</c>): the boarded gunner (<c>this</c>)
    /// takes over its carrier's command seat in place, <b>not</b> by
    /// destruction — the carrier is demoted into the exact turret mount the
    /// gunner just vacated. Invoked by the server's <c>FM_C_PROMOTE(190)</c>
    /// handler once the requesting player's ship has been validated to own a
    /// boarded child at the requested turret mount.
    /// <para>
    /// Sequence (each step cites the native line):
    /// <list type="bullet">
    /// <item><b>Gunner leaves the parent</b> — <c>SetParentShip(NULL)</c>
    /// (<c>shipIGC.cpp:3513</c>): remove from the parent's child list, clear the
    /// back-pointers, and release the parent's turret weapon-gunner binding at
    /// the vacated slot (the native <c>SetParentShip(NULL)</c> → <c>SetGunner(NULL)</c>,
    /// <c>shipIGC.cpp:3652</c>, reusing the P109 binding kept by
    /// <see cref="Weapon.SetGunner"/>).</item>
    /// <item><b>Take the parent's hull</b> — <c>SetBaseHullType(pshipParent-&gt;GetBaseHullType())</c>
    /// (<c>shipIGC.cpp:3515</c>) via <see cref="ChangeHull"/>.</item>
    /// <item><b>Copy the parent's inventory</b> — <c>CreateAndAddPart</c> per
    /// part preserving <c>GetMountID</c>/<c>GetAmount</c> and
    /// <c>SetMountedFraction</c> (<c>shipIGC.cpp:3519-3527</c>), then
    /// <c>SetAmmo</c>/<c>SetFuel</c>/<c>SetEnergy</c>
    /// (<c>shipIGC.cpp:3530-3532</c>). Reuses this port's
    /// <see cref="MountPart"/> (which preserves mount/amount/fraction and
    /// realizes weapon subtypes). The gunner's own loadout is empty by
    /// construction (boarding <c>ClearLoadout</c>-ed it, so no prior parts are
    /// displaced). <b>Fuel is a documented no-op:</b> this port has no fuel
    /// pool on <see cref="Ship"/> (only <see cref="Ammo"/>/<see cref="Energy"/>;
    /// <c>DataHullTypeIGC.MaxFuel</c> is static-core data, never tracked at
    /// runtime) — native <c>SetFuel</c> has no counterpart here, matching the
    /// P61-era decision to seed only ammo+energy in the constructor.</item>
    /// <item><b>Transfer every sibling gunner</b> — <c>while (psl =
    /// pships-&gt;first()) { ... pship-&gt;SetParentShip(this);
    /// pship-&gt;SetTurretID(turretID); }</c>
    /// (<c>shipIGC.cpp:3534-3546</c>). Each surviving child keeps its own turret
    /// mount id; its weapon-gunner binding is re-established against this
    /// ship's freshly-mounted weapon at that mount (the native
    /// <c>SetTurretID</c> → <c>SetGunner</c> effect, <c>shipIGC.h:1405-1437</c>).
    /// Observers (<c>TurretId</c> null) transfer with no binding.</item>
    /// <item><b>Adopt the parent's kinematics + state</b> — position, velocity,
    /// orientation (<c>shipIGC.cpp:3550-3552</c>), hull fraction
    /// <c>SetFraction</c> (<c>shipIGC.cpp:3554</c>), and the mounted shield's
    /// fraction (<c>shipIGC.cpp:3555-3563</c>). No fuel transfer here (as
    /// above); no damage-track bookkeeping (this port has none).</item>
    /// <item><b>Demote the old parent</b> — <c>pshipParent-&gt;SetParentShip(this);
    /// pshipParent-&gt;SetTurretID(turretid)</c>
    /// (<c>shipIGC.cpp:3567-3568</c>): the former commander rides the vacated
    /// mount. Its loadout is cleared per this port's "no parts allowed on a
    /// turret" convention (native terminates them in <c>SetParentShip</c> with a
    /// NULL old parent, <c>shipIGC.cpp:3619-3624</c>; the port's
    /// <see cref="ClearLoadout"/> — the same mechanism the P108
    /// <c>PerformBoard</c> uses). Its hull type is left in place, matching the
    /// port's boarding convention that gunners retain their hull type (P108
    /// <c>PerformBoard</c> never nulls the boarder's hull).</item>
    /// </list>
    /// The native's final model-list link-data swap (<c>shipIGC.cpp:3570-3580</c>)
    /// is <b>not needed here</b>: native keeps its sector models in a
    /// doubly-linked list where swapping the two ships' link payloads preserves
    /// identity-by-enumeration-slot, whereas this port's sector collection is a
    /// <see cref="Model.Sector"/> <c>List&lt;Model&gt;</c> keyed by object
    /// <see cref="Model.Id"/> (insertion order, no slot-identity coupling) — so
    /// updating each ship's own <c>ParentShip</c>/<c>TurretId</c>/hull fields
    /// suffices; both ships remain in the sector and enumerate identically
    /// either way. See <c>PROMOTE_P140.md</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">This ship is not boarded
    /// (<see cref="ParentShip"/> null) or has no turret mount
    /// (<see cref="TurretId"/> null). The server's departure overload also
    /// supports native observer promotion (fsmission.cpp:911).</exception>
    public void Promote() => Promote(allowObserver: false);

    // RemovePlayerFromSide promotes the first child even when it is an observer
    // (FedSrv/fsmission.cpp:904-921; Igc/shipIGC.cpp:3510-3515).
    internal void Promote(bool allowObserver)
    {
        if (!allowObserver && TurretId is null)
            throw new InvalidOperationException("cannot promote an observer (no turret mount)");
        var parent = ParentShip ?? throw new InvalidOperationException("cannot promote a ship with no parent");
        var turretid = TurretId;

        // 1. Gunner leaves the parent (SetParentShip(NULL), shipIGC.cpp:3513).
        parent.RemoveChildShip(this);
        ParentShip = null;
        TurretId = null;
        var oldParentWeapon = parent.Weapons.FirstOrDefault(w => w.MountId == turretid);
        oldParentWeapon?.SetGunner(null);   // SetParentShip(NULL)→SetGunner(NULL), shipIGC.cpp:3652

        // 2. Take the parent's hull (SetBaseHullType, shipIGC.cpp:3515).
        ChangeHull(parent.HullType);
        RefundableHullValue = parent.RefundableHullValue;
        parent.RefundableHullValue = 0;

        // 3. Copy the parent's inventory (shipIGC.cpp:3519-3532); fuel is N/A (see doc).
        foreach (var p in parent.Parts.ToArray())
            if (MountPart(p.Type, p.Amount, p.MountId, p.FractionMounted, p.FreeSpawn) is { } copy)
            {
                copy.MountedFraction = p.MountedFraction;
                copy.TimeLoaded = p.TimeLoaded;
            }
        for (int slot = 0; slot < parent.CargoHold.Count; slot++)
            if (parent.CargoHold[slot] is { } cargo
                && MountPart(cargo.Type, cargo.Amount, unchecked((byte)(-slot - 1)), cargo.FractionMounted, cargo.FreeSpawn) is not null)
            {
                _cargo[slot]!.MountedFraction = cargo.MountedFraction;
                _cargo[slot]!.TimeLoaded = cargo.TimeLoaded;
            }
        Ammo = parent.Ammo;
        SetFuel(parent.Fuel);   // SetFuel(pshipParent->GetFuel()), shipIGC.cpp:3538 (P412 real)
        Energy = parent.Energy;

        // 4. Transfer every remaining gunner/observer (shipIGC.cpp:3534-3546).
        foreach (var c in parent.ChildShips.ToArray())
        {
            var cmount = c.TurretId;
            parent.RemoveChildShip(c);          // native DeleteChildShip on old parent (SetParentShip, shipIGC.cpp:3677-3689)
            c.ParentShip = this;
            AddChildShip(c);
            if (cmount is { } slot)
            {
                var w = Weapons.FirstOrDefault(x => x.MountId == slot);
                w?.SetGunner(c);            // SetTurretID→SetGunner, shipIGC.h:1405-1437
            }
        }

        // 5. Adopt the parent's kinematics + hull/shield state (shipIGC.cpp:3550-3563).
        Position = parent.Position;
        Velocity = parent.Velocity;
        SetOrientation(parent.Orientation);
        _fraction = parent.Fraction;
        (PartDamage, parent.PartDamage) = (parent.PartDamage, null);   // MA-045: with the hull
        _shieldFraction = parent.ShieldFraction;

        // 6. Demote the old parent into the vacated turret slot
        //    (shipIGC.cpp:3567-3568).
        parent.ParentShip = this;
        AddChildShip(parent);
        parent.TurretId = turretid;
        parent.ClearLoadout();              // "no parts allowed on a turret", shipIGC.cpp:3619-3624
        var vacatedWeapon = Weapons.FirstOrDefault(w => w.MountId == turretid);
        vacatedWeapon?.SetGunner(parent);
    }

    /// <summary>
    /// Amount of mined ore this ship currently carries, in arbitrary ore units.
    /// Starts at 0 (plain value, not nullable — unlike <see cref=\"StationId\"/>,
    /// a cargo quantity has no meaningful \"absent\" state, 0 already encodes
    /// empty). Accumulated per tick by the sector's mining pass
    /// (<see cref=\"Model.Sector.ResolveMining\"/>) when the ship is adjacent
    /// to and stopped beside a minable asteroid, up to the GA-scaled
    /// <see cref="EffectiveMineCapacity"/> (the loaded core's
    /// <c>FloatConstants[c_fcidCapacityHe3 = 7]</c>, default 90, × the owning
    /// side's <c>c_gaMiningCapacity</c>, P477/P528). This
    /// mirrors the C++ <c>m_fOre</c> (<c>shipIGC.h:2634</c>), which the
    /// ship-fractions wire slot carries (<c>ServerShipUpdate</c> byte 45 =
    /// <c>Ore/EffectiveMineCapacity</c>, <c>shipIGC.h:1125,1148</c>
    /// <c>SetOre(GetOreCapacity(), current)</c>) and that the
    /// native sells back for credits via a <c>PaydayEvent</c> — the P56 sell
    /// step converts it to money at a friendly dock
    /// (<c>ServerHost.DockWithStationEvent</c>), which credits the owning
    /// side's treasury and zeroes this cargo.
    /// Written by the mining pass on the sim thread.
    /// </summary>
    public float Ore { get; set; }

    /// <summary>
    /// The native DEFAULT He3-cargo capacity constant
    /// <c>c_fCapacityHe3 = 90</c> (<c>missionigc.cpp:2692</c>, set at
    /// <c>:2747</c>) — the value <see cref="EffectiveMineCapacity"/> uses as its
    /// base when the loaded core provides no <c>FloatConstants[7]</c>
    /// (<c>c_fcidCapacityHe3 = 7</c>, <c>igc.h:66</c>). P528 replaced the
    /// port's <c>150</c> test stand-in with this native default; the production
    /// path reads the loaded core's <c>FloatConstants[7]</c> first (see
    /// <see cref="EffectiveMineCapacity"/>). The per-side GA scaling is applied
    /// by <see cref="EffectiveMineCapacity"/> (× the side's
    /// <c>c_gaMiningCapacity</c>, the native
    /// <c>GetOreCapacity() = c_fcidCapacityHe3 · GA[c_gaMiningCapacity]</c>).
    /// Saturating this value pauses mining
    /// (<see cref="Model.Sector.ResolveMining"/> continues only while
    /// <c>Ore &lt; EffectiveMineCapacity</c>), matching the native capacity
    /// clamp.
    /// </summary>
    public const float MineCapacity = DefaultHe3Capacity;

    /// <summary>
    /// The native DEFAULT credits-per-unit-of-ore
    /// <c>c_fValueHe3 = 80</c> (<c>missionigc.cpp:2693</c>, set at
    /// <c>:2748</c>) — the value <see cref="EffectiveOreCreditPerUnit"/> uses
    /// as its base when the loaded core provides no <c>FloatConstants[8]</c>
    /// (<c>c_fcidValueHe3 = 8</c>, <c>igc.h:67</c>). P528 replaced the port's
    /// <c>5</c> test stand-in with this native default; the production path
    /// reads the loaded core's <c>FloatConstants[8]</c> first (see
    /// <see cref="EffectiveOreCreditPerUnit"/>). The per-side GA scaling is
    /// applied by <see cref="EffectiveOreCreditPerUnit"/> (× the side's
    /// <c>c_gaMiningYield</c> — the native <c>PaydayEvent</c> He3 sale
    /// <c>m_fOre · value · GA[c_gaMiningYield]</c>, <c>shipIGC.cpp:1969-1990</c>).
    /// </summary>
    public const float OreCreditPerUnit = DefaultHe3Value;

    /// <summary>
    /// True while this ship is actively mining (has mined at least one tick
    /// against a rock and not yet detached). Latched by the mining pass on the
    /// first satisfied tick and never auto-cleared — there is no server-side
    /// concept of an un-mine command, and travel leaves proximity naturally
    /// (the pass simply stops accruing; the flag records the transition so the
    /// start-mining log fires once per engagement, matching the transition-only
    /// log the task asks for).
    /// </summary>
    public bool IsMining { get; set; }

    /// <summary>
    /// P165 — true while this ship has an active <see cref="BuildingEffect"/>
    /// registered against it (it is committed to constructing a station). A
    /// ship-side flag distinct from the sector's own
    /// <see cref="Model.Sector.BuildingEffects"/> list: nothing on the ship
    /// otherwise knows it is mid-build, and the Builder decision cycle needs
    /// that to avoid re-deciding (and re-registering a build) every idle tick.
    /// Mirroring <see cref="IsMining"/>'s shape: latched <c>true</c> by
    /// <see cref="Model.Sector.StartBuildingEffect"/> when it registers the
    /// effect for this builder, and cleared <c>false</c> in <b>both</b> of
    /// <see cref="Model.Sector.ResolveBuildingEffects"/>'s terminal branches —
    /// the interruption abort (Builder died, build dropped) and
    /// <see cref="Model.Sector.CompleteBuild"/> (build finished, the self-
    /// sacrificing transaction removes the Builder from the sector). Default
    /// <c>false</c> (a ship that has never started a build).</summary>
    public bool IsBuilding { get; set; }

    /// <summary>
    /// Mount a weapon on this ship and realise it against this ship's mission
    /// core (the analogue of the C++ <c>CweaponIGC::Initialize</c> resolving
    /// <c>m_projectileType</c> from the mission's core,
    /// <c>weaponIGC.cpp:45</c>). Requires a <see cref="Mission"/> (the ship must
    /// be placed first) and a <c>Weapon</c> part type; the referenced projectile
    /// type must exist in the core. The weapon is constructed <b>ready</b>
    /// (fully mounted), so the combat slice can fire without first spinning a
    /// mounting state machine. This is the combat/spawn entry point, kept as
    /// its pre-P61 self: it realizes into <see cref="Weapons"/> only (no
    /// <see cref="Parts"/> registration, since its argument is the bare weapon
    /// subtype and <see cref="DataPartTypeIGC.PartId"/> lives on the outer
    /// record). The <em>loadout</em> path that needs round-tripping calls
    /// <see cref="MountPart"/> with the full record instead — see that method.
    /// </summary>
    /// <exception cref="InvalidOperationException">The ship is not placed, or the weapon's projectile type is absent from the core.</exception>
    public Weapon MountWeapon(DataPartTypeIGC.Weapon type, short mountId = 0)
    {
        var mission = Mission
            ?? throw new InvalidOperationException("cannot mount a weapon on a ship that has not been placed (no mission to resolve its projectile type)");
        if (!mission.Core.ProjectileTypes.TryGetValue(type.ProjectileTypeId, out var projectileType))
            throw new InvalidOperationException(
                $"weapon '{type.ProjectileTypeId}' names projectile type {type.ProjectileTypeId} absent from core {mission.Core.Version}");
        var weapon = new Weapon(this, type, projectileType, mountId);
        _weapons.Add(weapon);
        BindTurretGunner(weapon);
        return weapon;
    }

    /// <summary>
    /// Mount an arbitrary part subtype on this ship and remember it in the
    /// generalized loadout (<see cref="Parts"/>). This is the loadout-path
    /// successor to the weapons-only <see cref="MountWeapon"/> (which it
    /// generalises: every weapon mounted here is realized in-sim just as
    /// <c>MountWeapon</c> realizes them) and covers every subtype:
    /// <list type="bullet">
    /// <item><b>Weapon</b> — realized in-sim: resolves the projectile against the
    /// mission core (needs a placed ship), constructs a <see cref="Weapon"/>,
    /// adds it to <see cref="Weapons"/>, and sets <see cref="MountedPart.FunctionalWeapon"/>.
    /// If the ship isn't placed or the projectile is absent from the core, the part
    /// is still recorded inertly (functional weapon null) — this slice never drops a
    /// requested part silently, it only downgrades its in-sim behavior.</item>
    /// <item><b>Cloak</b> — realized in-sim since P269: a mounted <c>ET_Cloak@0</c>
    /// part is picked up by <see cref="Ship.UpdateCloak"/>, which activates it from
    /// the <c>CloakActive</c> control bit, drains energy, and reduces
    /// <see cref="Ship.EffectiveSignature"/> (cloaking). Shield / Afterburner /
    /// Pack remain <b>inert bookkeeping</b> — recorded on the requested slot with
    /// the requested quantities so the loadout round-trips, but no simulation
    /// effect (no damage mitigation / thrust bonus / cargo) — those are Phase 2 of
    /// the roadmap.</item>
    /// </list>
    /// Returns the mounted-part record (always recorded, even when a weapon
    /// couldn't be realized). Callers that need the realized weapon should read
    /// <see cref="MountedPart.FunctionalWeapon"/> and handle a null when the
    /// subtype isn't weapon or realization failed.
    /// P314 — the wire's 1-byte <c>nParts</c> field (see
    /// <see cref="ExportShip.Encode"/>, which throws past 255) caps a ship's
    /// mounted-part count at <see cref="byte.MaxValue"/>. Enforced HERE as the
    /// port's single upstream choke point — <see cref="_parts"/> only ever grows
    /// through this method, so no ship can reach 256 parts via any path
    /// (BUY_LOADOUT's ApplyLoadout, TREASURE_ACK, Promote's inventory copy,
    /// cargo re-equip) and trip the Encode throw. A refused mount returns
    /// <c>null</c>; callers ignore the value, so the refusal is silent unless a
    /// caller chooses to log it.
    /// </summary>
    /// <returns>The mounted-part record, or <c>null</c> if the mount was refused
    /// because the ship is already at the wire's 255-part ceiling. Always recorded
    /// (even when a weapon couldn't be realized) unless refused.</returns>
    public MountedPart? MountPart(DataPartTypeIGC type, short amount, byte mountId, byte fractionMounted, bool freeSpawn = false)
    {
        if (amount < 0 || _parts.Count + _cargo.Count(p => p is not null) >= byte.MaxValue) return null;
        amount = ClampPartAmount(_hull, Mission?.Core, type, amount);
        int signedMount = unchecked((sbyte)mountId);
        if (signedMount < 0 && (signedMount < -CargoCapacity || _cargo[CargoSlotForMount(signedMount)] is not null)) return null;

        var part = new MountedPart
        {
            PartId = type.PartId,
            Amount = amount,
            MountId = mountId,
            FractionMounted = fractionMounted,
            Type = type,
            FreeSpawn = freeSpawn,
        };

        if (signedMount < 0)
        {
            _cargo[CargoSlotForMount(signedMount)] = AsCargoPart(part);
            BumpLoadout();
            RaiseLoadoutChange(part, LoadoutChange.Mounted);
            return part;
        }

        // A-08 — CcloakIGC::SetMountID (cloakigc.cpp:151-159): ANY mount-id
        // change of the cloak part runs Deactivate() first, which clears the
        // emitter and restores full visibility (cloakigc.h:87-95). The cloak
        // only acts from equipped mount 0 (cloakigc.h:66-69), so mounting a
        // cloak there always replaces the part the ship-level emitter state
        // belonged to — drop that state exactly like native.
        if (type.Type is DataPartTypeIGC.Cloak)
            DeactivateCloak();

        // Realize a weapon subtype against the mission core (best-effort).
        if (type.Type is DataPartTypeIGC.Weapon w && Mission is { } mission)
        {
            if (mission.Core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var projectileType))
            {
                var weapon = new Weapon(this, w, projectileType, mountId) { SourcePartId = type.PartId };
                _weapons.Add(weapon);
        BindTurretGunner(weapon);
                part.FunctionalWeapon = weapon;
            }
        }

        if (type.Type is DataPartTypeIGC.MissileLauncher ml && Mission is { } m
            && m.Core.MissileTypes.TryGetValue(ml.ExpendableTypeId, out var mt))
            part.TimeLoaded = part.MountedFraction >= 1f ? LastUpdate : LastUpdate + 1.0 / MountRate() + mt.LoadTime;
        if (DispenserLoadTime(part) is { } loadTime)
            part.TimeLoaded = part.MountedFraction >= 1f ? LastUpdate : LastUpdate + 1.0 / MountRate() + loadTime;
        _parts.Add(part);
        BumpLoadout();

        // Ready spawn/dock parts are armed (shieldIGC.h:99-103); a flight
        // mount starts discharged (shieldIGC.cpp:134) and later regenerates.
        if (type.Type is DataPartTypeIGC.Shield)
            _shieldFraction = part.MountedFraction >= 1f ? 1f : 0f;

        // P173: raise the host seam so the server can broadcast a real
        // FM_S_LOADOUT_CHANGE(96) carrying the current whole loadout (this
        // port collapses native's Added/Mounted distinction — both AddPart and
        // SetMountID boil down to a MountPart here — to one Mounted raise,
        // a stated simplification, not a silent gap).
        RaiseLoadoutChange(part, LoadoutChange.Mounted);

        return part;
    }

    /// <summary>
    /// P1148 — move an existing detached <see cref="MountedPart"/> object (the
    /// old ship's part saved aside before the loadout rebuild) onto this ship,
    /// the port of native <c>CshipIGC::PurchaseShipLoadout</c>'s salvage branch
    /// <c>ppart-&gt;SetShip(this, mountID); ppart-&gt;Arm();</c>
    /// (<c>Igc/shipIGC.h:1049-1052</c>). Keeps the instance (identity, part
    /// type, amount when the caller keeps it) and arms it exactly as
    /// <see cref="MountPart"/> arms a fresh part: weapon <c>NextFire</c> and
    /// launcher <c>TimeLoaded</c> reset to <see cref="LastUpdate"/>, shield
    /// charge full, mount fraction 1. Cargo mounts store the same instance in
    /// the hold (native cargo parts live in the same <c>m_parts</c> list).
    /// </summary>
    public MountedPart? RemountReusedPart(MountedPart part, short amount, byte mountId, byte fractionMounted, bool freeSpawn)
    {
        if (amount < 0 || _parts.Count + _cargo.Count(p => p is not null) >= byte.MaxValue) return null;
        int signedMount = unchecked((sbyte)mountId);
        if (signedMount < 0 && (signedMount < -CargoCapacity || _cargo[CargoSlotForMount(signedMount)] is not null)) return null;

        short clamped = ClampPartAmount(_hull, Mission?.Core, part.Type, amount);
        if (part.FunctionalWeapon is { } oldWeapon) _weapons.Remove(oldWeapon);
        part.Amount = clamped;
        part.FreeSpawn = freeSpawn;
        part.FractionMounted = fractionMounted;
        part.FunctionalWeapon = null;

        if (signedMount < 0)
        {
            part.MountId = 0;
            _cargo[CargoSlotForMount(signedMount)] = part;
            BumpLoadout();
            RaiseLoadoutChange(part, LoadoutChange.Mounted);
            return part;
        }

        part.MountId = mountId;
        if (part.Type.Type is DataPartTypeIGC.Cloak)
            DeactivateCloak();

        if (part.Type.Type is DataPartTypeIGC.Weapon w && Mission is { } mission
            && mission.Core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var projectileType))
        {
            var weapon = new Weapon(this, w, projectileType, mountId) { SourcePartId = part.Type.PartId };
            _weapons.Add(weapon);
            BindTurretGunner(weapon);
            part.FunctionalWeapon = weapon;
        }

        // Arm() readiness state (weaponIGC.h:149-153, magazineigc.h:100-104,
        // dispenserigc.h:101-105): a fully mounted launcher is loaded now.
        if (part.Type.Type is DataPartTypeIGC.MissileLauncher ml && Mission is { } m
            && m.Core.MissileTypes.TryGetValue(ml.ExpendableTypeId, out var mt))
            part.TimeLoaded = part.MountedFraction >= 1f ? LastUpdate : LastUpdate + 1.0 / MountRate() + mt.LoadTime;
        if (DispenserLoadTime(part) is { } loadTime)
            part.TimeLoaded = part.MountedFraction >= 1f ? LastUpdate : LastUpdate + 1.0 / MountRate() + loadTime;

        _parts.Add(part);
        BumpLoadout();
        if (part.Type.Type is DataPartTypeIGC.Shield)
            _shieldFraction = part.MountedFraction >= 1f ? 1f : 0f;
        RaiseLoadoutChange(part, LoadoutChange.Mounted);
        return part;
    }

    /// <summary>Install purchased cargo at a signed wire mount, without
    /// realizing equipment. Native ProcessShipLoadout/CreateAndAddPart uses
    /// the signed mount (shipIGC.h:901-921,1030-1039; shipIGC.cpp:1520-1548).</summary>
    public bool TryMountCargoPart(DataPartTypeIGC type, short amount, int mount, byte fractionMounted)
    {
        if (mount >= 0 || mount < -CargoCapacity) return false;
        // Share quantity/slot validation and the final purchase batch with
        // equipped parts (native FedSrv/fsship.cpp:694-735).
        return MountPart(type, amount, unchecked((byte)mount), fractionMounted) is not null;
    }

    /// <summary>
    /// P143 — the port of <c>CshipIGC::GetMountedPart</c>-based swap/move behind
    /// the native <c>FM_CS_SWAP_PART(34)</c> handler (<c>FedSrv.CPP:6485-6495</c>).
    /// Moves the mounted part at <c>(etOld, mountOld)</c> to <c>mountNew</c>;
    /// if a <b>different</b> part of the <b>same</b> <c>etOld</c> type already
    /// occupies <c>mountNew</c>, the two exchange slots (native swaps them via
    /// <c>ppart-&gt;SetMountID(c_mountNA)</c> → <c>ppartNew-&gt;SetMountID(mountOld)</c>
    /// → <c>ppart-&gt;SetMountID(mountNew)</c>, <c>FedSrv.CPP:6491-6495</c>; a
    /// list-based store has no mount-index collision, so the temporary NA hop
    /// is unnecessary and both parts are repointed directly). Otherwise it is a
    /// plain move — only the moved part's <c>MountId</c> changes.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><b>Return value mirrors the native broadcast condition.</b> Returns
    /// <c>true</c> iff a part was found at the source mount (native broadcasts
    /// whenever <c>GetMountedPart(etOld, mountOld)</c> is non-null,
    /// <c>FedSrv.CPP:6485-6498</c>); <c>false</c> when the source is empty — the
    /// native's silent no-op (no error, no broadcast, no ack).</item>
    /// <item><b>Same-slot request</b> (<c>mountOld == mountNew</c>) matches the
    /// source (and the same part again as occupant) → treated as a found
    /// no-op: returns <c>true</c> and changes nothing, exactly as native's
    /// sequence nets out to (<c>FedSrv.CPP:6485-6495</c>), so the handler still
    /// broadcasts the echo.</item>
    /// <item><b>Realized weapons stay in sync.</b> <see cref="MountedPart"/>
    /// is <c>init</c>-only, so the slot change is expressed by replacing the
    /// list entry; if the moved part is a realized weapon its
    /// <see cref="Weapon"/> <c>MountId</c> is updated too (<see cref="Weapon.SetMountId"/>)
    /// so firing/turret-binding read the new slot.</item>
    /// </list>
    /// </remarks>
    /// <returns><c>true</c> if a part was found at <c>mountOld</c> (a swap, a
    /// plain move, or a same-slot no-op all count — each warrants the echo
    /// broadcast); <c>false</c> if the source mount holds nothing.</returns>
    public bool TrySwapPart(EquipmentType etOld, byte mountOld, byte mountNew)
    {
        var src = _parts.FirstOrDefault(p => p.EquipmentType == etOld && p.MountId == mountOld);
        if (src is null) return false;

        // GetMountedPart(etOld, mountNew) — the SAME etOld, not a separate type
        // (FedSrv.CPP:6488): only a part of the same equipment type can occupy
        // and trade the destination slot.
        var dst = _parts.FirstOrDefault(p => p.EquipmentType == etOld && p.MountId == mountNew);
        if (dst is not null && !ReferenceEquals(dst, src))
        {
            RepointMount(src, mountNew);   // ppart->SetMountID(mountNew)
            RepointMount(dst, mountOld);   // ppartNew->SetMountID(mountOld)
        }
        else
        {
            RepointMount(src, mountNew);   // plain move (or same-slot no-op)
        }
        return true;
    }

    /// <summary>
    /// P192 — the <b>cargo-aware</b> generalization of <see cref="TrySwapPart"/>,
    /// backing native's <c>FM_CS_SWAP_PART(34)</c> handler when either mount is a
    /// negative cargo-bay slot (<c>FedSrv.CPP:6459-6501</c>; native's
    /// <c>GetMountedPart</c>/<c>SetMountID</c> route negative mounts to the
    /// <c>m_mountedCargos[]</c> array, <c>shipIGC.cpp:1520-1548</c>). Moves the
    /// part at <c>(etOld, mountOld)</c> to <c>mountNew</c>, swapping it with a
    /// different same-<c>EquipmentType</c> part already at <c>mountNew</c> if
    /// present, across the equipped-mount list (<c>_parts</c>, non-negative
    /// mounts) <em>and</em> the cargo hold (<c>_cargo</c>, negative mounts) — the
    /// same same-type/slot-trade semantics <see cref="TrySwapPart"/> already has,
    /// generalized so the source/destination can each be an equipped slot or a
    /// cargo slot. This is the real native mechanism for filling/emptying the
    /// cargo hold (a prerequisite for <c>RELOAD</c>(129) to have anything to
    /// operate on).
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><b>Return value mirrors <see cref="TrySwapPart"/>'s.</b> <c>true</c>
    /// iff a part was found at the source mount (the native broadcast condition);
    /// <c>false</c> on an empty source — the silent no-op.</item>
    /// <item><b>Mounts may mix signs.</b> All four combinations work (equipped→
    /// equipped, equipped→cargo, cargo→equipped, cargo→cargo), so a part moved
    /// into cargo earlier can round-trip back to an equipped slot.</item>
    /// <item><b>Cargo parts carry <see cref="MountedPart.MountId"/> 0.</b> The
    /// cargo slot is implicit in the array position (<see cref="CargoHold"/>);
    /// re-equipping a cargo part places it at the requested positive mount via
    /// <see cref="MountPart"/> (which re-realizes a weapon subtype).</item>
    /// </list>
    /// </remarks>
    /// <returns><c>true</c> if a part was found at <c>mountOld</c> (a swap, plain
    /// move, or same-slot no-op); <c>false</c> if the source holds nothing.</returns>
    public bool TrySwapPartWithCargo(EquipmentType etOld, int mountOld, int mountNew)
    {
        // M5 — reject an out-of-range negative cargo mount before ResolvePart
        // can index _cargo: CargoSlotForMount(mount) = -mount-1 goes past the
        // end of the array (IndexOutOfRangeException) for any mount below
        // -CargoCapacity. The wire Mount is a signed char (SwapPart.MountOld/
        // MountNew), so a client can send any value in [-128, 127] but only
        // [-1, -CargoCapacity] addresses a real cargo slot. Same range guard
        // TryApplyReloadEntry (RELOAD) already applies (mount < -c_maxCargo,
        // FedSrv.CPP:6531), so this is cleanly rejected as a silent no-op
        // instead of being an exception-driven control flow on attacker input
        // (caught only by the dispatch's generic catch, mislogged as a bad
        // message). Non-negative mounts address the equipped list and are
        // always safe (a FirstOrDefault scan, no indexing).
        if (mountOld < -CargoCapacity || mountNew < -CargoCapacity) return false;

        if ((short)etOld < -1 || (short)etOld > 7
            || mountOld >= 8 || mountNew >= 8
            || (mountOld > 0 || mountNew > 0) && etOld != EquipmentType.Weapon
            || (mountOld >= 0 || mountNew >= 0) && (short)etOld < 0) return false;
        var src = ResolvePart(etOld, mountOld);
        if (src is null || (short)etOld >= 0 && src.EquipmentType != etOld
            || !_hull.CanMountPart(src.Type, mountNew)) return false;

        var dst = ResolvePart(etOld, mountNew);              // GetMountedPart(etOld, mountNew)
        MountedPart? dstSwap = dst is not null && !ReferenceEquals(dst, src) ? dst : null;

        if (dstSwap is not null && ((short)etOld >= 0 && dstSwap.EquipmentType != etOld
            || !_hull.CanMountPart(dstSwap.Type, mountOld))) return false;
        if (mountOld == mountNew) return true;
        using var update = BeginLoadoutUpdate();
        RemoveFromHome(src, mountOld);                       // ppart->SetMountID(c_mountNA) prep
        if (dstSwap is not null) RemoveFromHome(dstSwap, mountNew);
        PlaceIntoHome(src, mountNew);                        // ppart->SetMountID(mountNew)
        if (dstSwap is not null) PlaceIntoHome(dstSwap, mountOld);  // ppartNew->SetMountID(mountOld)
        return true;
    }

    /// <summary>Locate a part by <c>(equipmentType, wireMount)</c>: a non-negative
    /// mount scans the equipped list, a negative mount indexes the cargo hold
    /// (native <c>PartLocation</c>, <c>shipIGC.cpp:1516-1549</c>).</summary>
    private MountedPart? ResolvePart(EquipmentType et, int mount)
        => mount < 0 ? _cargo[CargoSlotForMount(mount)]
                     : _parts.FirstOrDefault(p => p.EquipmentType == et && p.MountId == mount);

    /// <summary>Remove a part from its current home (equipped list + realized
    /// weapon, or the cargo slot), mirroring the detach half of a mount move.</summary>
    private void RemoveFromHome(MountedPart part, int mount)
    {
        if (mount < 0)
        {
            _cargo[CargoSlotForMount(mount)] = null;
            return;
        }
        // A-08 — dismounting is SetMountID(c_mountNA) in native (DeletePart,
        // shipIGC.cpp:1483) → CcloakIGC::Deactivate() (cloakigc.cpp:151-159):
        // the cloak stops burning energy and the ship returns to full visibility
        // before the part can be mounted anywhere else.
        if (part.EquipmentType == EquipmentType.Cloak) DeactivateCloak();
        _parts.Remove(part);
        BumpLoadout();
        if (part.FunctionalWeapon is { } w)
            _weapons.Remove(w);
    }

    /// <summary>Place a part into its new home: a negative mount stores it in a
    /// cargo slot (as a placeholder-<see cref="MountedPart.MountId"/> 0 copy);
    /// a non-negative mount equips it via <see cref="MountPart"/> (realizing a
    /// weapon subtype), the native <c>SetMountID</c> positive path.</summary>
    private void PlaceIntoHome(MountedPart part, int mount)
    {
        if (mount < 0)
        {
            _cargo[CargoSlotForMount(mount)] = AsCargoPart(WithFraction(part, 0));
            BumpLoadout();
            RaiseLoadoutChange(part, LoadoutChange.Mounted);
            return;
        }
        // Native shipIGC.cpp:1567 resets readiness on EVERY mount change.
        MountPart(part.Type, part.Amount, (byte)mount, 0, part.FreeSpawn);
        if (part.EquipmentType == EquipmentType.Shield) _shieldFraction = 0;
        if (part.EquipmentType == EquipmentType.Afterburner) DeactivateAfterburner();
    }

    /// <summary>Native weaponIGC.h:33-48, magazineigc.cpp:85-100 and
    /// shieldIGC.cpp:65-85 advance a float accumulator once per flight tick.
    /// Docked/boarded parts and cargo never mount (shipIGC.cpp:266-271).</summary>
    private void AdvanceFlightMounts(float dt)
    {
        if (StationId is not null || ParentShip is not null) return;
        foreach (var part in _parts.ToArray())
        {
            if (part.EquipmentType == EquipmentType.Afterburner || part.MountedFraction >= 1f) continue;
            // Igc/cloakigc.cpp:68-77 deliberately forces readiness on its
            // first update, even with a zero mount rate. Other parts ramp.
            part.MountedFraction = part.EquipmentType == EquipmentType.Cloak
                ? 1f : Math.Min(1f, part.MountedFraction + dt * MountRate());
            if (part.MountedFraction >= 1f)
            {
                if (part.EquipmentType is EquipmentType.Weapon or EquipmentType.Cloak or EquipmentType.Shield
                    or EquipmentType.Dispenser or EquipmentType.ChaffLauncher or EquipmentType.Magazine)
                    // weaponIGC.h:44-46; cloakigc.cpp:75-76; shieldIGC.cpp:82-83;
                    // magazineigc.cpp:96-97 (P816/SIM-0239 — the magazine plays the
                    // same mountedSound + "%s ready." notification when its
                    // m_mountedFraction reaches 1, identical to the other parts).
                    Mission?.Site.WeaponReady(this, part.Type.Name);
                RaiseLoadoutChange(part, LoadoutChange.Mounted);
            }
        }
    }

    /// <summary>A <see cref="MountedPart"/> as a cargo-hold entry: same wire
    /// quantities, <c>MountId</c> forced to the placeholder 0 (slot implicit in
    /// the array position), no realized weapon (a cargo weapon is inert until
    /// re-equipped).</summary>
    private static MountedPart AsCargoPart(MountedPart p) => new()
    {
        PartId = p.PartId,
        Amount = p.Amount,
        MountId = 0,
        FractionMounted = p.FractionMounted,
        MountedFraction = p.MountedFraction,
        TimeLoaded = p.TimeLoaded,
        Type = p.Type,
        FunctionalWeapon = null,
        FreeSpawn = p.FreeSpawn,
    };

    /// <summary>
    /// P192 — apply one <c>RELOAD(129)</c> entry to this ship's cargo hold, the
    /// port of one iteration of native's <c>FM_CS_RELOAD</c> loop
    /// (<c>FedSrv.CPP:6529-6643</c>). Returns <c>false</c> for a malformed entry
    /// (native's <c>bBoot = true</c>, <c>FedSrv.CPP:6531-6643</c>); the caller
    /// decides the divergent response (this port softens the hard
    /// <c>TrapHackBoot</c> disconnect to a log-and-stop, matching its established
    /// convention — see <c>CARGO_BAY_RELOAD_P192.md</c>). <b>Callers must not
    /// roll back earlier-in-batch transfers</b> when a later entry fails —
    /// native's <c>break</c> leaves them applied, a faithful quirk.
    /// </summary>
    /// <remarks>
    /// Faithful to native's per-entry body: <c>OT_pack</c> (ammo/fuel) drains the
    /// pack into the ship's live pool — ammo into <see cref="Ammo"/> + resetting
    /// every ammo-consuming weapon's mounted-fraction to 0 (<c>FedSrv.CPP:6570-
    /// 6582</c>); fuel into the ship's fuel pool, which this port deliberately
    /// does not track (<c>Ship.cs</c>'s documented no-op, so the fuel amount is
    /// ignored but the afterburner's mounted-fraction is still reset,
    /// <c>FedSrv.CPP:6583-6591</c>) — and a launcher (missile/chaff/dispenser;
    /// only <c>ChaffLauncher</c> is constructible in this port) swaps its
    /// <c>Amount</c> into the equipped same-type launcher at mount 0
    /// (<c>FedSrv.CPP:6593-6640</c>). <c>amountTransfered == -1</c> (native
    /// <c>NA</c>) terminates the cargo item outright rather than transferring a
    /// quantity. <c>ResetTimeLoaded()</c> (<c>FedSrv.CPP:6638</c>) is N/A: this
    /// port tracks no per-launcher "time since last reload" field.
    /// </remarks>
    /// <returns><c>true</c> if the entry was well-formed and applied; <c>false</c>
    /// if it is malformed (the native <c>bBoot</c> condition).</returns>
    public bool TryApplyReloadEntry(sbyte mount, short amountTransfered)
    {
        using var inventory = new StrategyInventoryUpdate(this);
        // (mount >= 0) || (mount < -c_maxCargo) → boot (FedSrv.CPP:6531).
        if (mount >= 0 || mount < -CargoCapacity) return false;

        int slot = CargoSlotForMount(mount);
        var part = _cargo[slot];
        if (part is null) return false;                  // GetMountedPart(NA, mount) null → boot

        if (part.Type.Type is DataPartTypeIGC.Pack pack)
        {
            byte packType = pack.PackType;
            short amount = part.Amount;

            if (amountTransfered == -1)                  // NA → terminate the whole pack
            {
                _cargo[slot] = null;                     // ppack->Terminate()
            }
            else
            {
                if (amountTransfered < 0 || amountTransfered >= amount) return false;  // boot
                SetCargoPartAmount(slot, (short)(amount - amountTransfered));
                amount = amountTransfered;
            }

            if (packType == cPackAmmo)                   // c_packAmmo = 0 (Igc/igc.h:549)
            {
                Ammo = (short)Math.Min(Math.Max(0, (int)_hull.MaxAmmo), (int)Ammo + amount);                          // SetAmmo(ammo + amount)
                ResetAmmoWeaponFractions();              // FedSrv.CPP:6574-6581
            }
            else                                         // c_packFuel = 1 (Igc/igc.h:550)
            {
                SetFuel(_fuel + amount);                 // SetFuel(fuel + amount), FedSrv.CPP:6587
                ResetEquippedFraction(EquipmentType.Afterburner);   // FedSrv.CPP:6588-6590
            }
            return true;
        }

        // Launcher branch (FedSrv.CPP:6593-6640).
        if (!IsLauncherType(part.Type.Type)) return false;   // !IsLauncher(type) → boot

        var launcherType = part.EquipmentType;
        var mounted = _parts.FirstOrDefault(p => p.EquipmentType == launcherType && p.MountId == 0);

        if (amountTransfered == -1)                      // NA
        {
            if (!_hull.CanMountPart(part.Type, 0)) return false;
            if (mounted is not null && mounted.Amount != 0) return false;   // boot (FedSrv.CPP:6607)
            if (mounted is not null)                     // terminate the equipped launcher
            {
                _parts.Remove(mounted);
                BumpLoadout();
                if (mounted.FunctionalWeapon is { } w) _weapons.Remove(w);
            }
            _cargo[slot] = null;                         // cargo launcher leaves cargo...
            // SetMountID resets readiness (shipIGC.cpp:1567); preserve refund provenance.
            MountPart(part.Type, part.Amount, 0, 0, part.FreeSpawn);
            return true;
        }
        else
        {
            short amount = part.Amount;
            if (mounted is null || mounted.PartId != part.PartId || amountTransfered <= 0 || amountTransfered > amount) return false;  // boot
            if (amount == amountTransfered) _cargo[slot] = null;            // terminate cargo launcher
            else SetCargoPartAmount(slot, (short)(amount - amountTransfered));
            SetPartAmount(mounted, (int)mounted.Amount + amountTransfered);  // add to equipped
            ResetEquippedFraction(launcherType);         // mounted-fraction reset (FedSrv.CPP:6637)
            // WithFraction resets the magazine load deadline too (magazineigc.h:146-149).
            return true;
        }
    }

    // ── P361 — auto-reload on empty ammo ──────────────────────────────────
    // Native: the zero-transition block inside CshipIGC::SetAmmo
    // (shipIGC.h:597-621). See the CshipIGC::SetFuel mirror (shipIGC.h:627-648)
    // for the structurally-identical fuel case — which this port deliberately
    // does not realise (no runtime fuel pool; see the MountPart/reload notes),
    // so only the ammo path has a live trigger below.
    /// <summary>
    /// P764 / SIM-0233 — route a depletion reload through the
    /// <see cref="IIgcSite.Reload"/> seam, exactly like native's
    /// <c>CshipIGC::SetAmmo</c>/<c>SetFuel</c> zero-transition blocks
    /// (<c>shipIGC.h:603-616 / 636-650</c>: <c>pigc-&gt;Reload(this, NULL,
    /// ET_Weapon|ET_Afterburner)</c>). The concrete host's
    /// <c>ServerHost.Reload</c> performs the real cargo drain (it calls back
    /// into <see cref="TryAutoReloadAmmo"/>/<see cref="TryAutoReloadFuel"/>,
    /// the P361/P412 machinery) and its return value decides; a DEFAULT site
    /// (native igc.h:4923 — <c>false</c>, e.g. headless missions) falls back to
    /// the direct attempt so the auto-reload behavior is unchanged there.
    /// Either way exactly one attempt fires per zero-transition.
    /// </summary>
    /// <remarks>
    /// <para><b>P764b — the fallback no longer rides the debounce.</b> The
    /// direct attempt below must fire only when the site made NO reload
    /// attempt of its own — not whenever the site answers <c>false</c>. When
    /// <see cref="Mission"/>'s site is the concrete host, its
    /// <c>Reload</c> already ran the P361/P412 machinery (and, on failure,
    /// raised <c>AutoReloadTriggered(success: false)</c>), so falling back on
    /// its <c>false</c> would re-enter <see cref="TryAutoReloadAmmo"/> — kept
    /// from firing a second <c>AutoReloadTriggered</c> only by the freshly
    /// re-armed <c>_timeReloadAmmo</c>/<c>_timeReloadFuel</c> debounce, an
    /// accident of the current implementation rather than the contract. So the
    /// deadlines are snapshotted before the ask and the fallback fires only
    /// when the deadline did NOT move (the site never attempted): a DEFAULT
    /// site (igc.h:4923 <c>false</c>) leaves them untouched and keeps the
    /// direct attempt; the host site, which arms the deadline inside the ask,
    /// suppresses it.</para>
    /// </remarks>
    public bool SiteReload(EquipmentType type, double now)
    {
        var site = Mission?.Site;
        if (site is not null)
        {
            // P764b — snapshot the debounce deadlines before the ask (native
            // arms m_timeReloadAmmo/m_timeReloadFuel inside the zero-transition
            // block BEFORE the ask, shipIGC.h:608/638, so a moved deadline is
            // exactly "the site attempted").
            double ammoDeadlineBefore = _timeReloadAmmo;
            double fuelDeadlineBefore = _timeReloadFuel;
            if (site.Reload(this, null!, type)) return true;

            bool siteAttempted = type switch
            {
                EquipmentType.Weapon => _timeReloadAmmo != ammoDeadlineBefore,
                EquipmentType.Afterburner => _timeReloadFuel != fuelDeadlineBefore,
                _ => false,
            };
            if (siteAttempted) return false;   // the site already answered — no second attempt
        }

        return type switch
        {
            EquipmentType.Weapon => TryAutoReloadAmmo(now) == AutoReloadOutcome.Reloaded,
            EquipmentType.Afterburner => TryAutoReloadFuel(now) == AutoReloadOutcome.Reloaded,
            _ => false,
        };
    }

    /// <summary>The P361 debounce deadline (<c>GetMyLastUpdate()</c> at or past
    /// which the next auto-reload attempt may fire) — the port of native
    /// <c>CshipIGC::m_timeReloadAmmo</c> (<c>shipIGC.h:2608</c>). Armed inside
    /// <see cref="TryAutoReloadAmmo"/> with <c>now + 0.5f /
    /// FloatConstants[c_fcidMountRate]</c> exactly like native
    /// (<c>shipIGC.h:608</c>), so a zero-ammo ship does not re-attempt every
    /// sim tick.</summary>
    private double _timeReloadAmmo;

    /// <summary>The native <c>c_fcidMountRate</c> float-constant index
    /// (<c>Igc/igc.h:69</c>) that rate-limits the auto-reload attempt frequency
    /// (<c>0.5f / FloatConstants[c_fcidMountRate]</c>, <c>shipIGC.h:608</c>).</summary>
    private const int MountRateConstantIndex = 10;

    /// <summary>The outcome of the most recent P361 auto-reload attempt, exposed
    /// so P362 (the reload-status HUD) can distinguish native's "Reloading
    /// ammo..." (a spare pack was consumed) from "Ammo depleted." (none in
    /// cargo). Defaults to <see cref="AutoReloadOutcome.NotAttempted"/> until a
    /// weapon-fire zero-transition triggers an attempt.</summary>
    public AutoReloadOutcome LastAutoReloadOutcome { get; private set; } = AutoReloadOutcome.NotAttempted;

    /// <summary>The sim time (<c>now</c>) of the most recent
    /// <see cref="TryAutoReloadAmmo"/> call, or <c>0</c> if none yet. Complements
    /// <see cref="LastAutoReloadOutcome"/> for P362's display timing.</summary>
    public double LastAutoReloadAt { get; private set; }

    /// <summary>The P361 debounce interval: <c>0.5f /
    /// FloatConstants[c_fcidMountRate]</c> (<c>shipIGC.h:608</c>), read from the
    /// loaded core's FloatConstants[10] like P279/P215 read their indices;
    /// 0.5 s fallback if the core/index is absent.</summary>
    private double ReloadDebounceInterval()
    {
        const double halfSecond = 0.5;
        if (Mission?.Core.Constants.FloatConstants is { } fc && fc.Length > MountRateConstantIndex)
        {
            float rate = fc[MountRateConstantIndex];
            return halfSecond / rate;
        }
        return halfSecond;
    }

    /// <summary>
    /// P361 — the auto-reload triggered when a weapon fires a ship's ammo down
    /// to exactly zero: the port of native <c>CshipIGC::SetAmmo</c>'s
    /// zero-transition block (<c>shipIGC.h:603-616</c>), which calls the same
    /// <c>IIgcSite::Reload(this, NULL, ET_Weapon)</c> the MANUAL reload key uses.
    /// Rate-limited by a real debounce deadline (<c>now + 0.5 /
    /// FloatConstants[c_fcidMountRate]</c>, armed unconditionally on the
    /// zero-transition exactly as native arms <c>m_timeReloadAmmo</c>
    /// <b>before</b> attempting, <c>shipIGC.h:608</c>), so a depleted ship never
    /// re-attempts every tick.
    /// </summary>
    /// <remarks>
    /// <para><b>Reuses the P192 reload machinery rather than building a new
    /// one.</b> The cargo→pool transfer runs through the SAME per-entry
    /// applicator the manual <c>FM_CS_RELOAD(129)</c> handler uses,
    /// <see cref="TryApplyReloadEntry"/> (<c>FedSrv.CPP:6529-6643</c>), and the
    /// entries chosen mirror native <c>BaseClient::Reload</c>'s ET_Weapon cargo
    /// scan (<c>clintlib.cpp:3438-3556</c>): scan the cargo hold for the LAST
    /// ammo pack (most-negative mount = highest cargo slot), then either drain
    /// it entirely (<c>NA</c>, terminating the pack) or just enough to reach
    /// <c>Hull.MaxAmmo</c> (leaving the remainder in cargo), repeating while the
    /// pool is still below max and packs remain. Because a real reload attempt
    /// is a SERVER-side sim event here (unlike the human manual key, which is a
    /// client→server wire round-trip), the outcome is surfaced synchronously to
    /// the mission site via <see cref="IIgcSite.AutoReloadTriggered"/> so the
    /// server can relay <c>RELOAD(129)</c> sector-wide on success — the faithful
    /// adaptation of the manual round-trip's relay leg.</para>
    /// <para><b>Success/failure</b> mirror native's two notifications: a spare
    /// consumed → <see cref="AutoReloadOutcome.Reloaded"/> ("Reloading ammo..."),
    /// no ammo pack in cargo → <see cref="AutoReloadOutcome.Depleted"/>
    /// ("Ammo depleted."). Either way the debounce has been armed, so repeated
    /// triggers are spaced by the real rate limit.</para>
    /// </remarks>
    /// <returns>The outcome of this attempt (debounced → NotAttempted).</returns>
    public AutoReloadOutcome TryAutoReloadAmmo(double now)
    {
        // Debounce gate: native only attempts when
        // GetMyLastUpdate() >= m_timeReloadAmmo (shipIGC.h:604). Once past, the
        // deadline is re-armed BEFORE the attempt (shipIGC.h:608), so a failed
        // "Ammo depleted." attempt also respects the rate limit on retry.
        if (now < _timeReloadAmmo)
            return AutoReloadOutcome.NotAttempted;
        _timeReloadAmmo = now + ReloadDebounceInterval();

        short maxAmmo = _hull.MaxAmmo;
        short ammo = Ammo;

        var entries = new List<ReloadData>();
        bool anyApplied = false;

        // BaseClient::Reload ET_Weapon loop (clintlib.cpp:3457-3530): keep
        // draining ammo packs into the pool until full or the hold is out.
        while (ammo < maxAmmo)
        {
            // Find the LAST ammo pack — native scans mount -1..-c_maxCargo and
            // keeps the last match (clintlib.cpp:3485-3504), i.e. the highest
            // cargo slot holding an ammo pack.
            int foundSlot = -1;
            for (int s = 0; s < _cargo.Length; s++)
            {
                var cp = _cargo[s];
                if (cp is null || cp.Type.Type is not DataPartTypeIGC.Pack pkt) continue;
                if (pkt.PackType == cPackAmmo) foundSlot = s;
            }

            if (foundSlot < 0) break;   // no ammo pack left → depleted

            sbyte mount = (sbyte)(-(foundSlot + 1));   // CargoSlotForMount⁻¹: slot → wire mount
            short amount = _cargo[foundSlot]!.Amount;
            short transfer;
            if (ammo + amount > maxAmmo)
            {
                // Partial: top the pool to max, leaving the rest in the pack.
                transfer = (short)(maxAmmo - ammo);
                ammo = maxAmmo;
            }
            else
            {
                // Whole pack: NA (-1) terminates the cargo item.
                transfer = -1;
                ammo = (short)(ammo + amount);
            }

            // Apply through the exact P192 per-entry applicator (the same method
            // Server.HandleReload calls for a manual FM_CS_RELOAD).
            if (!TryApplyReloadEntry(mount, transfer))
                break;   // defensive; a pack we just located should always apply
            anyApplied = true;
            entries.Add(new ReloadData(transfer, mount));
        }

        AutoReloadOutcome outcome = anyApplied ? AutoReloadOutcome.Reloaded : AutoReloadOutcome.Depleted;
        LastAutoReloadOutcome = outcome;
        LastAutoReloadAt = now;

        // Surface to the server so it can relay RELOAD(129) sector-wide on
        // success (the manual round-trip's relay leg) — and to any host/P362
        // observer that wants the success/depleted distinction.
        Mission?.Site.AutoReloadTriggered(this, entries, anyApplied);

        // P767 / SIM-0100 — native's wingman resupply trigger rides exactly
        // this failure: BaseClient::Reload's ET_Weapon branch, when the cargo
        // scan found nothing (nReloads <= 0) and the ship is a wingman
        // (clintlib.cpp:3700-3717). Fires only on a REAL depleted attempt —
        // debounced → NotAttempted never reaches it, and the IsGettingAmmo
        // latch inside makes it exactly-once per depletion (the P361 debounce
        // spacing applies as in native).
        if (outcome == AutoReloadOutcome.Depleted) TryStartAmmoResupply(now);
        return outcome;
    }

    /// <summary>
    /// P412 — the fuel auto-reload, the exact structural mirror of
    /// <see cref="TryAutoReloadAmmo"/> for the <c>ET_Afterburner</c> case
    /// (native's <c>SetFuel</c> zero-transition block, <c>shipIGC.h:636-650</c>,
    /// calls <c>IIgcSite::Reload(this, NULL, ET_Afterburner)</c>). Triggered by
    /// <see cref="SetFuel"/>'s &gt;0 → 0 transition. Rate-limited by the same
    /// half-mount-rate debounce (<see cref="_timeReloadFuel"/>, re-armed
    /// before the attempt exactly like <c>shipIGC.h:638</c>), then drains the
    /// LAST <c>c_packFuel</c> pack in the cargo hold into <see cref="Fuel"/>
    /// (topping up to <see cref="DataHullTypeIGC.MaxFuel"/>) through the SAME
    /// P192 per-entry applicator (<see cref="TryApplyReloadEntry"/>, whose fuel
    /// branch refills <see cref="Fuel"/> and resets the afterburner's
    /// mounted-fraction, <c>FedSrv.CPP:6583-6591</c>), and surfaces the
    /// success/depleted outcome via <see cref="IIgcSite.AutoReloadTriggered"/>
    /// exactly like its ammo sibling.
    /// </summary>
    public AutoReloadOutcome TryAutoReloadFuel(double now)
    {
        if (now < _timeReloadFuel)
            return AutoReloadOutcome.NotAttempted;
        _timeReloadFuel = now + ReloadDebounceInterval();

        float maxFuel = _hull.MaxFuel;
        float fuel = _fuel;

        var entries = new List<ReloadData>();
        bool anyApplied = false;

        // BaseClient::Reload ET_Afterburner loop — the ammo mirror scanning the
        // LAST c_packFuel pack (highest cargo slot) and draining it into Fuel.
        while (fuel < maxFuel)
        {
            int foundSlot = -1;
            for (int s = 0; s < _cargo.Length; s++)
            {
                var cp = _cargo[s];
                if (cp is null || cp.Type.Type is not DataPartTypeIGC.Pack pkt) continue;
                if (pkt.PackType == cPackFuel) foundSlot = s;   // c_packFuel = 1 (Igc/igc.h:550)
            }

            if (foundSlot < 0) break;   // no fuel pack left → depleted

            sbyte mount = (sbyte)(-(foundSlot + 1));   // CargoSlotForMount⁻¹: slot → wire mount
            short amount = _cargo[foundSlot]!.Amount;
            short transfer;
            if (fuel + amount > maxFuel)
            {
                transfer = (short)(maxFuel - fuel);
                fuel = maxFuel;
            }
            else
            {
                transfer = -1;              // NA terminates the pack
                fuel = fuel + amount;
            }

            if (!TryApplyReloadEntry(mount, transfer))
                break;
            anyApplied = true;
            entries.Add(new ReloadData(transfer, mount));
        }

        AutoReloadOutcome outcome = anyApplied ? AutoReloadOutcome.Reloaded : AutoReloadOutcome.Depleted;
        LastFuelAutoReloadOutcome = outcome;
        LastFuelAutoReloadAt = now;
        Mission?.Site.AutoReloadTriggered(this, entries, anyApplied);
        return outcome;
    }

    /// <summary>
    /// P787a — the launcher auto-reload, the port of native
    /// <c>BaseClient::Reload</c>'s <c>ET_Magazine</c>/<c>ET_Dispenser</c>/
    /// <c>ET_ChaffLauncher</c> branch (<c>clintlib.cpp:3560-3667</c>), executed
    /// SERVER-side at the native trigger — the fire that empties the launcher
    /// (<c>TryFireMissile</c>/<c>FireDispenser</c>). Native runs this on the
    /// client and sends the chosen <c>FM_CS_RELOAD</c> entries to the server;
    /// this port's client is a pure renderer and the server is the sole sim
    /// authority, so the same selection rules run here and the outcome rides
    /// the same wires: success → <see cref="IIgcSite.AutoReloadTriggered"/>
    /// with the applied entries (server relays <c>RELOAD(129)</c> sector-wide);
    /// failure → the empty launcher is dropped natively and
    /// <see cref="IIgcSite.LauncherReloadFailed"/> is raised (server relays
    /// <c>DROP_PART(33)</c>). Selection rules mirror native exactly: an empty
    /// launcher takes any mountable part of that equipment type (dropping
    /// itself, <c>clintlib.cpp:3599-3620</c>); otherwise it tops up from the
    /// same part type (<c>clintlib.cpp:3621-3626</c>); capped at
    /// <c>c_MaxReloads = 8</c> entries (<c>clintlib.cpp:3431</c>); every applied
    /// entry resets the mounted fraction and load deadline
    /// (<c>clintlib.cpp:3651-3652</c>, via <see cref="TryApplyReloadEntry"/>'s
    /// existing FedSrv.CPP:6637 reset). Debounce: none — native calls Reload
    /// straight from the fire path (<c>clintlib.cpp:3206,3382</c>) with no
    /// timer, because the reload only fires on the exact empty edge and a
    /// failure drops the launcher (so nothing re-triggers).
    /// </summary>
    public AutoReloadOutcome TryAutoReloadLauncher(double now, EquipmentType et)
    {
        if (et is not (EquipmentType.Magazine or EquipmentType.Dispenser or EquipmentType.ChaffLauncher))
            return AutoReloadOutcome.NotAttempted;
        if (Mission is null) return AutoReloadOutcome.NotAttempted;

        // The just-emptied launcher at mount 0 (native Reload receives plauncher).
        var mounted = _parts.FirstOrDefault(p => p.EquipmentType == et && p.MountId == 0);
        if (mounted is null || !IsLauncherType(mounted.Type.Type))
            return AutoReloadOutcome.NotAttempted;

        var entries = new List<ReloadData>();

        // Native mutable "current launcher" state (clintlib.cpp:3564-3578):
        // the equipped launcher's part type + its hull capacity; ammo starts at
        // the just-emptied amount (0). ppartType == null means "pick anything".
        DataPartTypeIGC? ppartType = mounted.Type;
        int ammo = mounted.Amount;
        int maxAmmo = LauncherCapacity(mounted.Type);
        var consumed = new HashSet<int>();   // cargo slots already committed to an entry

        while (ammo < maxAmmo)
        {
            int? topupSlot = null;

            // Scan cargo slot 0..4 (native mount -1..-c_maxCargo — slot 0 first,
            // CargoSlotForMount(-1)=0), keeping the LAST same-type match as the
            // top-up source (native's unconditional reassignment,
            // clintlib.cpp:3621-3626).
            for (int s = 0; s < _cargo.Length; s++)
            {
                if (consumed.Contains(s)) continue;
                var cp = _cargo[s];
                if (cp is null || cp.EquipmentType != et) continue;
                if (!_hull.CanMountPart(cp.Type, 0)) continue;

                if (ppartType is null)
                {
                    // Empty launcher with no same-type spare: "when one has
                    // nothing ... one will pick anything" (clintlib.cpp:3599-3620).
                    // The FIRST mountable match in scan order is picked (sets
                    // ppartType, so later matches in this pass take the top-up
                    // path); the NA entry drops the empty launcher and swaps the
                    // cargo one to mount 0.
                    consumed.Add(s);
                    entries.Add(new ReloadData(AmountTransfered: -1, Mount: (sbyte)(-(s + 1))));
                    ppartType = cp.Type;
                    ammo = cp.Amount;
                    maxAmmo = LauncherCapacity(cp.Type);
                    if (ammo == maxAmmo) break;   // full up — no point continuing (clintlib.cpp:3618-3619)
                }
                else if (cp.Type == ppartType)
                {
                    topupSlot = s;
                }
            }

            if (topupSlot is { } ts)
            {
                consumed.Add(ts);
                int amount = _cargo[ts]!.Amount;
                int transfer;
                if (ammo + amount <= maxAmmo)
                {
                    transfer = amount;                     // consume the whole cargo launcher (clintlib.cpp:3639)
                }
                else
                {
                    transfer = maxAmmo - ammo;             // partial top-up (clintlib.cpp:3644)
                }
                ammo += transfer;
                entries.Add(new ReloadData(AmountTransfered: (short)transfer, Mount: (sbyte)(-(ts + 1))));
            }
            else if (ppartType is not null && ammo == 0)
            {
                // Couldn't reload the existing launcher — retry being less
                // picky (clintlib.cpp:3656-3664).
                ppartType = null;
                maxAmmo = int.MaxValue;
            }
            else break;
        }

        AutoReloadOutcome outcome;
        if (entries.Count > 0)
        {
            // Apply each entry through the EXACT P192 per-entry applicator (the
            // same method Server.HandleReload calls for a manual FM_CS_RELOAD),
            // which swaps/terminates/moves launchers and resets mounted fractions
            // (FedSrv.CPP:6593-6640). The NA pick must come before its top-ups
            // (native records it first, clintlib.cpp:3602-3603), which this
            // ordering preserves.
            foreach (var e in entries)
                TryApplyReloadEntry(e.Mount, e.AmountTransfered);

            outcome = AutoReloadOutcome.Reloaded;
            LastLauncherAutoReloadOutcome = outcome;
            LastLauncherAutoReloadAt = now;
            Mission?.Site.AutoReloadTriggered(this, entries, true);
        }
        else
        {
            // Reload-failure leg: drop the empty launcher the native way
            // (plauncher->Terminate() + FM_CS_DROP_PART, clintlib.cpp:3685-3695).
            // The sim removes it (no treasure — native's empty-launcher guard,
            // FedSrv.CPP:6323); the site seam lets the server relay DROP_PART(33).
            outcome = AutoReloadOutcome.Depleted;
            LastLauncherAutoReloadOutcome = outcome;
            LastLauncherAutoReloadAt = now;
            _parts.Remove(mounted);
            BumpLoadout();
            Mission?.Site.LauncherReloadFailed(this, et, mounted.MountId);
        }
        return outcome;
    }

    /// <summary>The P787a analogue of <see cref="LastAutoReloadOutcome"/>: the
    /// outcome of the most recent launcher auto-reload attempt ("Reloading
    /// missiles/chaff/dispenser..." vs "…depleted.").</summary>
    public AutoReloadOutcome LastLauncherAutoReloadOutcome { get; private set; } = AutoReloadOutcome.NotAttempted;

    /// <summary>The P787a analogue of <see cref="LastAutoReloadAt"/>.</summary>
    public double LastLauncherAutoReloadAt { get; private set; }

    /// <summary>P787a — the hull's capacity for a launcher, the port of native
    /// <c>((IlauncherTypeIGC*)pparttype)-&gt;GetAmount(pship)</c>
    /// (clintlib.cpp:3571,3614): <c>max(1, hullCapacity / expendableSize)</c>
    /// for the launcher's equipment type — exactly what
    /// <see cref="ClampPartAmount"/> clamps to, so that helper yields it.</summary>
    private int LauncherCapacity(DataPartTypeIGC type)
        => ClampPartAmount(_hull, Mission?.Core, type, int.MaxValue);

    /// <summary>The P412 fuel analogue of <see cref="LastAutoReloadOutcome"/>:
    /// the outcome of the most recent fuel auto-reload attempt ("Reloading
    /// fuel..." vs "Fuel depleted."), mirroring <see cref="Ship.Ammo"/>'s shape.</summary>
    public AutoReloadOutcome LastFuelAutoReloadOutcome { get; private set; } = AutoReloadOutcome.NotAttempted;

    /// <summary>The P412 fuel analogue of <see cref="LastAutoReloadAt"/>.</summary>
    public double LastFuelAutoReloadAt { get; private set; }

    /// <summary>Whether a part subtype is a launcher (native
    /// <c>IlauncherIGC::IsLauncher</c>: magazine/dispenser/chaff-launcher).
    /// Only <c>ChaffLauncher</c> is constructible in this port (the
    /// <c>DataLauncherTypeIGC</c> subtypes have no corpus part-record to
    /// decode); the magazine/dispenser cases are enumerated for completeness.</summary>
    private static bool IsLauncherType(DataPartTypeIGC.Subtype t)
        => t is DataPartTypeIGC.ChaffLauncher
        || t.EquipmentType is EquipmentType.Magazine or EquipmentType.Dispenser;

    /// <summary>Reset the mounted-fraction of a single equipped part
    /// (<c>et</c>, mount 0) to 0, the native <c>ppart-&gt;SetMountedFraction(0.0f)</c>
    /// on the afterburner (fuel pack) and equipped launcher (launcher swap) reload
    /// paths (<c>FedSrv.CPP:6590,6637</c>). A reload resets the load delay, so the
    /// wire <c>fractionMounted</c> byte is cleared to 0.</summary>
    private void ResetEquippedFraction(EquipmentType et)
    {
        for (int i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            if (p.EquipmentType == et && p.MountId == 0)
            {
                _parts[i] = WithFraction(p, 0);
                RaiseLoadoutChange(_parts[i], LoadoutChange.Mounted);
            }
        }
    }

    /// <summary>Reset the mounted-fraction to 0 of every mounted ammo-consuming
    /// weapon — the native "disable all mounted weapons that use ammo"
    /// (<c>FedSrv.CPP:6574-6581</c>), a reload-delay reset after an ammo-pack
    /// transfer into <see cref="Ammo"/>.</summary>
    private void ResetAmmoWeaponFractions()
    {
        for (int i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            if (p.Type.Type is DataPartTypeIGC.Weapon wp && wp.CAmmoPerShot != 0)
            {
                _parts[i] = WithFraction(p, 0);
                RaiseLoadoutChange(_parts[i], LoadoutChange.Mounted);
            }
        }
    }

    /// <summary>Rewrite a <see cref="MountedPart"/>'s <c>FractionMounted</c> wire
    /// byte via list-entry replacement (the properties are <c>init</c>-only).</summary>
    private MountedPart WithFraction(MountedPart p, byte fractionMounted) => new()
    {
        PartId = p.PartId,
        Amount = p.Amount,
        MountId = p.MountId,
        FractionMounted = fractionMounted,
        TimeLoaded = fractionMounted == 0 && DispenserLoadTime(p) is { } loadTime
            ? LastUpdate + 1.0 / MountRate() + loadTime
            : fractionMounted == 0 && p.Type.Type is DataPartTypeIGC.MissileLauncher ml
                && Mission is { } mission && mission.Core.MissileTypes.TryGetValue(ml.ExpendableTypeId, out var mt)
                ? LastUpdate + 1.0 / MountRate() + mt.LoadTime : p.TimeLoaded,
        Type = p.Type,
        FunctionalWeapon = p.FunctionalWeapon,
        FreeSpawn = p.FreeSpawn,
    };

    /// <summary>Rewrite a <see cref="MountedPart"/>'s <c>Amount</c> via
    /// list-entry replacement (the properties are <c>init</c>-only), returning
    /// the replacement for direct assignment — the <c>Amount</c>-analogue of
    /// <see cref="WithFraction"/> (used by the launch reload's pack top-up,
    /// <see cref="RepairAndRefuel"/>).</summary>
    private static MountedPart WithAmount(MountedPart p, short amount) => new()
    {
        PartId = p.PartId,
        Amount = amount,
        MountId = p.MountId,
        FractionMounted = p.FractionMounted,
        MountedFraction = p.MountedFraction,
        TimeLoaded = p.TimeLoaded,
        Type = p.Type,
        FunctionalWeapon = p.FunctionalWeapon,
        FreeSpawn = p.FreeSpawn,
    };

    /// <summary>Rewrite a cargo slot's part <c>Amount</c> via list-entry
    /// replacement (native <c>ppack-&gt;SetAmount</c> / <c>plauncher-&gt;SetAmount</c>).</summary>
    public void SetCargoPartAmount(int slot, int amount)
    {
        if (slot < 0 || slot >= _cargo.Length || _cargo[slot] is not { } p) return;
        _cargo[slot] = new MountedPart
        {
            PartId = p.PartId,
            Amount = ClampPartAmount(_hull, Mission?.Core, p.Type, amount),
            MountId = p.MountId,
            FractionMounted = p.FractionMounted,
            MountedFraction = p.MountedFraction,
            TimeLoaded = p.TimeLoaded,
            Type = p.Type,
            FunctionalWeapon = p.FunctionalWeapon,
            FreeSpawn = p.FreeSpawn,
        };
        ObserveStrategyInventory();
    }

    /// <summary>Empty a cargo slot (native <c>ppart-&gt;Terminate()</c> on a
    /// fully-drained/NA cargo item, <c>FedSrv.CPP:6555,6614,6632</c>).</summary>
    public void ClearCargoSlot(int slot)
    {
        if (slot >= 0 && slot < _cargo.Length) { _cargo[slot] = null; ObserveStrategyInventory(); }
    }

    /// <summary>The native <c>c_packAmmo</c> pack type (<c>Igc/igc.h:549</c>).</summary>
    private const byte cPackAmmo = 0;
    /// <summary>The native <c>c_packFuel</c> pack type (<c>Igc/igc.h:550</c>).</summary>
    private const byte cPackFuel = 1;

    /// <summary>Rebind an existing <see cref="MountedPart"/> to a new mount slot
    /// by replacing its list entry (the properties are <c>init</c>-only) and
    /// pushing the new slot into any realized <see cref="Weapon"/>.</summary>
    private void RepointMount(MountedPart part, byte mountId)
    {
        int idx = _parts.IndexOf(part);
        if (idx < 0 || part.MountId == mountId) return;
        part.FunctionalWeapon?.Deactivate(); // weaponIGC.cpp:110
        part = WithFraction(part, 0); // shipIGC.cpp:1567
        _parts[idx] = new MountedPart
        {
            PartId = part.PartId,
            Amount = part.Amount,
            MountId = mountId,
            FractionMounted = part.FractionMounted,
            MountedFraction = part.MountedFraction,
            TimeLoaded = part.TimeLoaded,
            Type = part.Type,
            FunctionalWeapon = part.FunctionalWeapon,
            FreeSpawn = part.FreeSpawn,
        };
        BumpLoadout();
        part.FunctionalWeapon?.SetMountId(mountId);
        RaiseLoadoutChange(_parts[idx], LoadoutChange.Mounted);
    }

    /// <summary>
    /// P145 — rewrite an existing <see cref="MountedPart"/>'s <c>Amount</c>
    /// (e.g. merging a picked part-treasure quantity into an already-mounted
    /// same-type part, native <c>ppart-&gt;SetAmount(ppart-&gt;GetAmount() + amount)</c>,
    /// <c>FedSrv.CPP:6102-6103</c>) by replacing the list entry — the properties
    /// are <c>init</c>-only, so the same list-entry-replacement idiom
    /// <see cref="RepointMount"/> uses. The realized weapon (if any) is carried
    /// over untouched; only the wire <c>Amount</c> changes.
    /// </summary>
    public void SetPartAmount(MountedPart part, int amount)
    {
        int idx = _parts.IndexOf(part);
        if (idx < 0) return;
        _parts[idx] = new MountedPart
        {
            PartId = part.PartId,
            Amount = ClampPartAmount(_hull, Mission?.Core, part.Type, amount),
            MountId = part.MountId,
            FractionMounted = part.FractionMounted,
            MountedFraction = part.MountedFraction,
            TimeLoaded = part.TimeLoaded,
            Type = part.Type,
            FunctionalWeapon = part.FunctionalWeapon,
            FreeSpawn = part.FreeSpawn,
        };
        BumpLoadout();
    }

    /// <summary>
    /// P494 — replace a mounted part's <em>type</em> in place (the dock
    /// auto-restock's successor upgrade, native <c>RefillPart</c> creating the
    /// successor part at the same mount, FedSrv.CPP:12614-12619), carrying over
    /// the part's <see cref="MountedPart.MountId"/> and
    /// <see cref="MountedPart.FractionMounted"/> and setting the wire
    /// <c>Amount</c> to <paramref name="amount"/>. If the new type is a
    /// <c>Weapon</c> it re-realizes the in-sim weapon (dropping the old one)
    /// against the mission core, mirroring <see cref="MountPart"/>'s realization;
    /// other subtypes carry no realized behavior (the same inert-bookkeeping
    /// convention <see cref="MountPart"/> documents).
    /// </summary>
    public MountedPart ReplacePartType(MountedPart part, DataPartTypeIGC newType, short amount)
    {
        int idx = _parts.IndexOf(part);
        if (idx < 0) return part;   // defensive; every caller passes a live member

        // Tear down the previous realized weapon (if any) so its entries do not
        // leak across the type change.
        if (part.FunctionalWeapon is { } oldW)
        {
            _weapons.Remove(oldW);
            part.FunctionalWeapon = null;
        }

        var replacement = new MountedPart
        {
            PartId = newType.PartId,
            Amount = ClampPartAmount(_hull, Mission?.Core, newType, amount),
            MountId = part.MountId,
            FractionMounted = part.FractionMounted,
            Type = newType,
        };

        if (newType.Type is DataPartTypeIGC.Weapon w && Mission is { } mission &&
            mission.Core.ProjectileTypes.TryGetValue(w.ProjectileTypeId, out var projectileType))
        {
            var weapon = new Weapon(this, w, projectileType, part.MountId) { SourcePartId = newType.PartId };
            _weapons.Add(weapon);
        BindTurretGunner(weapon);
            replacement.FunctionalWeapon = weapon;
        }

        _parts[idx] = replacement;
        BumpLoadout();
        RaiseLoadoutChange(replacement, LoadoutChange.Mounted);
        return replacement;
    }

    /// <summary>P1140 C-04 — the cargo-hold twin of <see cref="ReplacePartType"/>:
    /// replace the type of a cargo part in place, keeping its slot (the mount is
    /// implicit in the array position) and fraction. Native <c>RefillPart</c>'s
    /// successor branch (<c>ppart-&gt;Terminate(); CreateAndAddPart(ppt,
    /// oldMount, newAmount)</c>, FedSrv.CPP:12614-12619) reaches cargo parts
    /// because they are ordinary <c>m_parts</c> members at negative mounts
    /// (<c>CmagazineIGC::SetShip</c> → <c>AddPart</c>, magazineigc.cpp:65-88);
    /// the port's cargo lives in <c>_cargo</c>, so it needs its own primitive.
    /// Used by the dock-restock core's cargo RefillPart pass
    /// (<c>Server.Docking.cs</c> <c>RefillAndRestock</c>).</summary>
    public void ReplaceCargoPartType(int slot, DataPartTypeIGC newType, short amount)
    {
        if (slot < 0 || slot >= _cargo.Length || _cargo[slot] is not { } old) return;
        var replacement = new MountedPart
        {
            PartId = newType.PartId,
            Amount = ClampPartAmount(_hull, Mission?.Core, newType, amount),
            MountId = 0,
            FractionMounted = old.FractionMounted,
            MountedFraction = old.MountedFraction,
            Type = newType,
            FreeSpawn = old.FreeSpawn,
        };
        _cargo[slot] = replacement;
        BumpLoadout();
        RaiseLoadoutChange(replacement, LoadoutChange.Mounted);
    }

    /// <summary>
    /// P144 — the port of the <c>GetMountedPart</c>-based part resolution +
    /// <c>ppart-&gt;Terminate()</c> removal behind the native
    /// <c>FM_CS_DROP_PART(33)</c> handler (<c>FedSrv.CPP:6321-6327</c>): locate
    /// the mounted part at <c>(et, mount)</c> and <b>remove it from the ship's
    /// loadout entirely</b> — unlike <c>SWAP_PART</c> (a reposition,
    /// <see cref="TrySwapPart"/>) this is a removal, and unlike the re-point of
    /// <see cref="RepointMount"/> it leaves <c>_parts</c> altogether (the
    /// drop's <c>ppart-&gt;Terminate()</c>), so the same
    /// <c>_parts.FirstOrDefault(p =&gt; p.EquipmentType == et &amp;&amp;
    /// p.MountId == mount)</c> lookup <see cref="TrySwapPart"/> uses is reused
    /// rather than duplicated.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><b>Returns false when the source mount is empty</b> — native's
    /// silent no-op (no error, no broadcast, no treasure,
    /// <c>FedSrv.CPP:6322</c>), the same contract
    /// <see cref="TrySwapPart"/>'s return value establishes.</item>
    /// <item><b>Termination of a realized weapon.</b> Native's
    /// <c>ppart-&gt;Terminate()</c> destroys the mounted part object; this
    /// port's analogue is dropping the part from <c>_parts</c> <em>and</em>,
    /// when it carried a realized in-sim <see cref="Weapon"/>, dropping that
    /// from <see cref="Weapons"/> too so it can no longer fire (the functional
    /// weapon is ship-local — never added to a sector — so no sector-side
    /// cleanup is needed; cf. <see cref="MountPart"/>).</item>
    /// </list>
    /// </remarks>
    /// <returns><c>true</c> if a part was found and removed (the caller may
    /// then read its <see cref="MountedPart.PartId"/>/<c>Amount</c>/<c>Type</c>
    /// to build the treasure); <c>false</c> if the mount held nothing.</returns>
    public bool TryRemovePart(EquipmentType et, byte mount, out MountedPart dropped)
    {
        var part = _parts.FirstOrDefault(p => p.EquipmentType == et && p.MountId == mount);
        if (part is null)
        {
            dropped = null!;
            return false;
        }

        _parts.Remove(part);
        BumpLoadout();
        if (part.FunctionalWeapon is { } w)
            _weapons.Remove(w);   // ppart->Terminate(): the realized weapon leaves too
        dropped = part;
        // A-08 — a dropped/removed cloak part leaves its mount
        // (SetMountID(c_mountNA), shipIGC.cpp:1483) → CcloakIGC::Deactivate()
        // (cloakigc.cpp:151-159): visibility returns immediately, not on the
        // next tick.
        if (et == EquipmentType.Cloak) DeactivateCloak();

        // P173: raise the host seam so the server can broadcast a real
        // FM_S_LOADOUT_CHANGE(96) reflecting the loadout without this part
        // (native raises c_lcRemoved, shipIGC.cpp:1510, passing the part).
        RaiseLoadoutChange(part, LoadoutChange.Removed);
        return true;
    }

    /// <summary>P626 — remove a CARGO part (a negative wire mount) from the
    /// cargo hold, mirroring <see cref="TryRemovePart"/>'s equipped-path removal
    /// for the cargo bay. Native's TK_DropCargo drops a cargo part into space
    /// (WinTrek.cpp:9698-9730), and the DROP_PART handler routes a negative
    /// mount here. Returns <c>false</c> (silent no-op) when the slot is empty or
    /// the mount is not a valid cargo slot.</summary>
    public bool TryRemoveCargoPart(int mount, out MountedPart dropped)
    {
        dropped = null!;
        if (mount >= 0 || mount < -CargoCapacity) return false;   // FedSrv.CPP:6531-style range guard
        int slot = CargoSlotForMount(mount);
        var part = _cargo[slot];
        if (part is null) return false;                          // empty slot -> silent no-op
        _cargo[slot] = null;
        dropped = part;
        // Native: a dropped cargo part is not an equipped mount, so no _parts /
        // _weapons mutation and no loadout bump (the cargo bay is not part of
        // the equipped LoadoutChange surface).
        return true;
    }

    /// <summary>P626 — the whole inventory the owning client must know, in the
    /// order native's BUY_LOADOUT_ACK / ProcessShipLoadout delivers it: the
    /// equipped parts (non-negative <see cref="ExpandedPartData.MountId"/>) then
    /// the cargo hold (negative mounts, synthesized from each cargo slot index
    /// and encoded as a high-bit byte — native Mount is a signed char). The
    /// client splits these back into <c>Loadout</c> and <c>Cargo</c>.</summary>
    public IReadOnlyList<ExpandedPartData> ExportInventoryForAck()
    {
        var list = new List<ExpandedPartData>(_parts.Count + CargoCapacity);
        foreach (var p in _parts)
            list.Add(p.ToExpandedPartData());
        for (int i = 0; i < CargoCapacity; i++)
        {
            var cargo = _cargo[i];
            if (cargo is null) continue;
            int mount = -(i + 1);                             // -1..-5
            list.Add(new ExpandedPartData(cargo.PartId, cargo.Amount,
                unchecked((byte)mount), cargo.FractionMounted));
        }
        return list;
    }

    /// <summary>
    /// P144 — create the part-type treasure a <c>DROP_PART</c> leaves in space,
    /// the port of the third <c>CreateTreasure(..., IpartIGC*, ...)</c> overload
    /// (<c>FedSrv.CPP:4380-4396</c>) delegating to the second overload
    /// (<c>FedSrv.CPP:4366-4378</c>) delegating to the <c>DataTreasureIGC</c>
    /// builder (<c>FedSrv.CPP:4324-4362</c>). Computes the real treasure math,
    /// builds the <see cref="DataTreasureIGC"/>, constructs the
    /// <see cref="Treasure"/> model, and places it in the ship's sector
    /// (<c>sector.Add</c>). The caller is responsible for sending the resulting
    /// <c>FM_S_TREASURE(28)</c> notice.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><b>Call only for a non-skipped drop.</b> The native DROP_PART
    /// handler guards creation with <c>((type != OT_pack) &amp;&amp;
    /// !IlauncherIGC::IsLauncher(type)) || (ppart-&gt;GetAmount() != 0)</c>
    /// (<c>FedSrv.CPP:6323</c>) — a non-consumable (weapon/shield/cloak/
    /// afterburner) always drops, a consumable (pack / magazine / dispenser /
    /// chaff launcher) only when it still has something in it. The handler
    /// applies that gate.</item>
    /// <item><b>Amount</b> (P847) — the native third overload's switch
    /// (<c>FedSrv.CPP:4380-4396</c>): a MAGAZINE / DISPENSER / PACK carries its
    /// <c>GetAmount()</c> into the treasure and returns <c>NULL</c> from the
    /// overload when that amount is 0 (<c>FedSrv.CPP:4385-4387</c>); every other
    /// object type falls to <c>default: amount = 0</c> (<c>FedSrv.CPP:4392</c>).
    /// So a dropped weapon produces a treasure with <c>amount = 0</c> (the client
    /// mounts it from the treasure's part type, not from a quantity), and an
    /// empty launcher produces no treasure at all. Both were previously spliced
    /// to <c>part.Amount</c>, which sent a bogus quantity for every non-consumable
    /// and a 0-amount launcher treasure native never creates.</item>
    /// <item><b>Radius</b> = the port's established
    /// <c>0.5 × HullType.Length</c> ship-radius convention (analogue of native
    /// <c>pship-&gt;GetRadius()</c>, <c>FedSrv.CPP:4330</c>) — the same sphere
    /// P113's ripcord / P116's landing probes use (<c>Ship.cs:411-415</c>).</item>
    /// <item><b>Velocity:</b> <c>v0 = direction × 25.0f + ship velocity</c>
    /// (<c>dv = 25.0f</c> is the DROP_PART call's argument,
    /// <c>FedSrv.CPP:6326</c>). Treasure integrates this initial velocity with
    /// native deceleration (Igc/treasureIGC.cpp:18,221-259).</item>
    /// <item><b>Amount:</b> carried per the caller — the <c>IpartIGC</c> overload
    /// derives it from the part's object type (see the entry above); the
    /// <c>(short amount, IpartTypeIGC*)</c> overload passes its argument
    /// straight through (<c>FedSrv.CPP:4366-4378</c>).</item>
    /// </list>
    /// </remarks>
    /// <param name="part">The just-removed mounted part (already out of the
    /// ship's <c>_parts</c>).</param>
    /// <param name="now">Current sim time (seeds the treasure's clock).</param>
    /// <param name="time0">Wire creation epoch in server simulation milliseconds.</param>
    /// <returns>The placed treasure, or <c>null</c> when native's overload
    /// declines to create one (an empty consumable, <c>FedSrv.CPP:4385-4387</c>).</returns>
    public Treasure? CreateDropTreasure(MountedPart part, double now, uint time0, float dv = 25.0f, float lifespan = 120.0f)
    {
        // Native third overload (FedSrv.CPP:4380-4396): only magazine /
        // dispenser / pack carry a quantity; everything else is amount 0, and an
        // empty consumable yields no treasure at all.
        short amount;
        switch (part.Type.EquipmentType)
        {
            case EquipmentType.Magazine:
            case EquipmentType.Dispenser:
            case EquipmentType.Pack:
                amount = part.Amount;
                if (amount == 0) return null;   // FedSrv.CPP:4385-4387
                break;
            default:
                amount = 0;                     // FedSrv.CPP:4392
                break;
        }
        return CreateDropTreasure(part.Type, amount, now, time0, dv, lifespan);
    }

    /// <summary>
    /// P145 — the same drop-treasure creation as the
    /// <see cref="CreateDropTreasure(MountedPart,double,uint)"/> overload, but
    /// built from a part <em>type</em> record + quantity rather than a mounted
    /// part instance. This is exactly the shape the <c>FM_C_TREASURE_ACK</c>
    /// decline branch needs (native <c>CreateTreasure(g.timeNow, pfsPlayer-&gt;
    /// GetIGCShip(), amount, ppt, GetPosition(), 25.0f, 120.0f)</c>,
    /// <c>FedSrv.CPP:6127-6129</c>): after declining, the buffered part-type id +
    /// amount are re-created as a fresh treasure at the ship's current position.
    /// Because native's DROP_PART and decline call <em>the same</em>
    /// <c>CreateTreasure</c> overload (identical dv=25 / lifespan=120 args), the
    /// geometry here is identical to the DROP_PART case: <c>P0</c> = ship
    /// position + <c>(0.5·hull.Length + 10)·</c>random-unit-direction, <c>V0</c> =
    /// that direction × 25 + ship velocity — the re-created treasure lands
    /// "roughly at the ship's current position", exactly as the P145
    /// verification demands.
    /// </summary>
    /// <param name="type">The offered part's resolved static-core type record
    /// (its <see cref="DataPartTypeIGC.PartId"/> becomes the treasure's
    /// <c>TreasureId</c>).</param>
    /// <param name="amount">The buffered offered quantity (the treasure's
    /// <c>Amount</c>).</param>
    /// <param name="now">Current sim time (seeds the treasure's clock).</param>
    /// <param name="time0">Wire creation epoch in server simulation milliseconds.</param>
    public Treasure CreateDropTreasure(DataPartTypeIGC type, short amount, double now, uint time0, float dv = 25.0f, float lifespan = 120.0f)
    {
        var sector = Sector
            ?? throw new InvalidOperationException("a placed ship must be in a sector before it can drop a part treasure");
        var mission = Mission
            ?? throw new InvalidOperationException("cannot drop a part treasure on a ship that has not been placed (no mission/core)");

        Vector3 direction = RandomDirection();
        float shipRadius = 0.5f * HullType.Length;   // GetRadius() analogue (FedSrv.CPP:4330)

        // p0 = position + (radius + 10)·direction ; v0 = direction·dv + velocity
        // (FedSrv.CPP:4329-4333). Default dv 25.0f / lifespan 120.0f are the
        // DROP_PART handler's call arguments (FedSrv.CPP:6326), reused verbatim by
        // the TREASURE_ACK decline (FedSrv.CPP:6127-6129); P411's kill-ship drops
        // pass native KillShipEvent's own dv=100.0f / lifespan 60s (parts) /
        // 30s (ammo) (FedSrv.CPP:11694,11709,11724) through these parameters —
        // the construction math is unchanged, only the constants vary.
        Vector3 p0 = Position + direction * (shipRadius + 10.0f);
        Vector3 v0 = direction * dv + Velocity;

        var data = new DataTreasureIGC(
            P0: [p0.X, p0.Y, p0.Z],
            V0: [v0.X, v0.Y, v0.Z],
            Lifespan: lifespan,
            Time0: time0,
            ObjectId: mission.NextObjectId(),          // GenerateNewTreasureID() (FedSrv.CPP:4326)
            TreasureId: type.PartId,                   // ppt->GetObjectID() (FedSrv.CPP:4369)
            ClusterId: sector.Id,                      // pcluster->GetObjectID() (FedSrv.CPP:4335)
            Amount: amount,
            TreasureCode: TreasureCode.Part,           // c_tcPart (FedSrv.CPP:4367)
            CreateNow: false);                         // createNow = false (FedSrv.CPP:4372)

        var treasure = new Treasure(data.ObjectId, sector, data, now, Mission);
        sector.Add(treasure);
        // P1031 — the instant creation broadcast is a side-visibility export
        // (native treasureIGC.cpp:167-177), so score the new object against the
        // sector's scanner net before the caller announces it (FedSrv.CPP:10750-10778).
        sector.RefreshTreasureVisibility(treasure);
        return treasure;
    }

    /// <summary>
    /// P411 — create the <c>c_tcFlag</c> treasure a dying ship jettisons, the
    /// port of native <c>KillShipEvent</c>'s in-universe flag drop leg
    /// (<c>FedSrv.CPP:11744-11753</c>): a flag treasure with
    /// <c>TreasureId = sidFlag</c> (the ORIGINAL side whose flag this is),
    /// <c>Amount = 0</c>, a 10-day lifespan, and the same base
    /// <c>DataTreasureIGC</c> <c>CreateTreasure</c> builder geometry as
    /// <see cref="CreateDropTreasure(DataPartTypeIGC,short,double,uint,float,float)"/>
    /// (position + <c>(0.5·hull.Length + 10)·</c>random-unit-direction, dv =
    /// 100.0f — the kill-ship call's argument, <c>FedSrv.CPP:11752</c>), placed
    /// in the ship's sector. The caller broadcasts the <c>FM_S_TREASURE(28)</c>
    /// notice.
    /// </summary>
    /// <param name="sidFlag">The carried flag's original side id (becomes the
    /// treasure's <c>TreasureId</c>).</param>
    /// <param name="now">Current sim time (seeds the treasure's clock).</param>
    /// <param name="time0">Wire creation epoch in server simulation milliseconds.</param>
    public Treasure CreateFlagTreasure(short sidFlag, double now, uint time0)
    {
        var sector = Sector
            ?? throw new InvalidOperationException("a placed ship must be in a sector before it can jettison a flag treasure");
        var mission = Mission
            ?? throw new InvalidOperationException("cannot jettison a flag treasure on a ship that has not been placed");

        Vector3 direction = RandomDirection();
        float shipRadius = 0.5f * HullType.Length;   // GetRadius() analogue (FedSrv.CPP:4330)

        // Same builder as the part treasure: p0 = position + (radius + 10)·direction ;
        // v0 = direction·dv + velocity, dv = 100.0f (FedSrv.CPP:4329-4333,11752).
        Vector3 p0 = Position + direction * (shipRadius + 10.0f);
        Vector3 v0 = direction * 100.0f + Velocity;

        var data = new DataTreasureIGC(
            P0: [p0.X, p0.Y, p0.Z],
            V0: [v0.X, v0.Y, v0.Z],
            Lifespan: 10.0f * 24.0f * 3600.0f,       // 10 days (FedSrv.CPP:11750)
            Time0: time0,
            ObjectId: mission.NextObjectId(),          // GenerateNewTreasureID() (FedSrv.CPP:4326)
            TreasureId: sidFlag,                       // the ORIGINAL side (FedSrv.CPP:11748)
            ClusterId: sector.Id,                      // pcluster->GetObjectID() (FedSrv.CPP:4335)
            Amount: 0,                                 // (FedSrv.CPP:11749)
            TreasureCode: TreasureCode.Flag,           // c_tcFlag (FedSrv.CPP:11747)
            CreateNow: false);                         // createNow = false (FedSrv.CPP:11751)

        var treasure = new Treasure(data.ObjectId, sector, data, now, Mission);
        sector.Add(treasure);
        // P1031 — same side-visibility refresh as the part drop (a flag treasure
        // is c_mtSeenBySide too, treasureIGC.cpp:167-177).
        sector.RefreshTreasureVisibility(treasure);
        return treasure;
    }

    /// <summary>A uniform random unit vector — the port of <c>Vector::RandomDirection()</c>
    /// (<c>zlib/vector.h</c>, used at <c>FedSrv.CPP:4329</c>), sampled on the
    /// unit sphere via the equirectangular (latitude/longitude) construction.</summary>
    private Vector3 RandomDirection()
    {
        double u = Rng.NextDouble(Mission?.Random ?? Random.Shared, TapeSites.ShipHullVector) * 2.0 - 1.0;   // z ∈ [-1, 1]
        double phi = Rng.NextDouble(Mission?.Random ?? Random.Shared, TapeSites.ShipHullVector) * 2.0 * Math.PI;
        double r = Math.Sqrt(Math.Max(0.0, 1.0 - u * u));
        return new Vector3((float)(r * Math.Cos(phi)), (float)(r * Math.Sin(phi)), (float)u);
    }

    /// <summary>
    /// Fire a missile directly at mission time <paramref name="now"/>, creating a
    /// real <see cref="Missile"/> model in the ship's sector along the ship's
    /// current <see cref="Orientation.GetForward()"/> at
    /// <c>missileType.InitialSpeed</c> plus the ship's own velocity (the same
    /// "inherit the launcher's velocity" convention <c>Weapon.FireWeapon</c> uses
    /// for projectiles — <c>Weapon.cs:213-215</c>, <c>velocity = speed·forward;
    /// if (!absoluteF) velocity += myVelocity</c>). Spawn position is the ship's
    /// centre (no hull mesh ⇒ no muzzle offset, the same simplifying assumption
    /// <c>Weapon.cs</c> documents), pushed forward by the ship's movement over
    /// the interval <c>now − LastUpdate</c> exactly like <c>Weapon.cs:217</c>.
    /// Raises the host seam's <see cref="IIgcSite.MissileCreatedEvent"/> right
    /// after <c>sector.Add(missile)</c> so the server can broadcast a real
    /// <c>FM_CS_FIRE_MISSILE(70)</c>.
    /// </summary>
    /// <remarks>
    /// <b>Directly-callable only</b> — this method exists to be called directly
    /// (by a test now, by a future dispatch path later). It is <em>not</em>
    /// wired into live <c>ControlData</c>/<c>StateM</c> dispatch because there is
    /// no "fire missile" input bit in <see cref=\"ShipControlState\"/> today
    /// (confirmed: the only declared bits are the thrust buttons, afterburner,
    /// and the weapon-selection mask — <c>ShipControlState.cs:13-44</c>); adding
    /// such a control-input bit is a separate, later task. Nor does it consult a
    /// launcher loadout: as <see cref=\"DataPartTypeIGC\"/> documents, there is
    /// no <c>EquipmentType.Launcher</c> case (only
    /// <c>ChaffLauncher/Weapon/Magazine/Dispenser/Shield/Cloak/Pack/Afterburner</c>,
    /// <c>DataPartTypeIGC.cs:9-19</c>) — a launcher is a separate <c>OT_partType</c>
    /// size-class record (<c>DataLauncherTypeIGC.cs:6-14</c>), so the
    /// <c>Ship.Parts</c>/<c>MountPart</c> mounting system cannot represent a
    /// mounted launcher at all today. The caller supplies the missile type
    /// directly, mirroring <c>Ship.MountWeapon</c>'s own precedent
    /// (<c>Ship.cs:301-311</c>).
    /// <para>P179 — an optional <paramref name="target"/> is threaded straight
    /// through to the <see cref="Missile"/> constructor. When provided, the
    /// missile homes (turn-rate-limited steering + real acceleration, P179);
    /// when omitted (every pre-existing call site) it flies the identical
    /// straight-line course as before — purely additive.</para>
    /// <para>P181 — an optional <paramref name="lockFraction"/> (default <c>1f</c>,
    /// preserving Stage 1's exact <c>m_lock ≡ 1.0</c> behavior at every
    /// pre-existing call site) is threaded to the <see cref="Missile"/>
    /// constructor, where it scales the target velocity fed to the homing lead
    /// solve — the <see cref="Ship.UpdateMissileLock"/>-produced lock quality
    /// a caller may supply once the buildup mechanic exists.</para>
    /// </remarks>
    public Missile FireMissile(DataMissileTypeIGC missileType, double now, Model? target = null, float lockFraction = 1f, bool dud = false)
    {
        var sector = Sector
            ?? throw new InvalidOperationException("a placed ship must be in a sector before it can fire a missile");
        var mission = Mission
            ?? throw new InvalidOperationException("cannot fire a missile on a ship that has not been placed (no mission/core/site)");

        Vector3 forward = Orientation.GetForward();
        float speed = missileType.InitialSpeed;

        // B-05 — native's missile launch data (clintlib.cpp:3137-3168, the client
        // that builds every missile the server creates): the magazine's launch
        // point is the ship position advanced to the fire instant, each round's
        // forward is scattered inside the missile type's Dispersion cone —
        // random(-0.75,0.75)·Dispersion on the right axis plus
        // random(-0.1,0.1)·Dispersion on the up axis, renormalized — and the round
        // is placed ahead of that point by InitialSpeed·random(0.1,0.2). With the
        // single-round launch count this port fires, the native uniform band
        // (2·Dispersion/iNumMissiles split into equal slots) collapses to the
        // ±0.75·Dispersion draw above. No emission-point offset: this port has no
        // mounted launcher part to serve one (see the FireMissile remarks).
        var missileRng = Mission.Random;
        if (missileType.Dispersion != 0f)
        {
            float rightOff = (float)(Rng.NextDouble(missileRng, TapeSites.WeaponSpread) * 1.5 - 0.75) * missileType.Dispersion;
            float upOff = (float)(Rng.NextDouble(missileRng, TapeSites.WeaponSpread) * 0.2 - 0.1) * missileType.Dispersion;
            forward += rightOff * Orientation.GetRight() + upOff * Orientation.GetUp();
            forward = forward.Normalize();
        }
        float launchAhead = speed * (float)(0.1 + Rng.NextDouble(missileRng, TapeSites.WeaponSpread) * 0.1);   // random(0.1,0.2)

        Vector3 velocity = speed * forward + Velocity;   // inherit launcher velocity (Weapon.cs:213-215)
        Vector3 position = Position + Velocity * (float)(now - LastUpdate) + forward * launchAhead;

        var missile = new Missile(mission.NextObjectId(), sector, missileType, position, velocity, forward, now, this, target, lockFraction, dud);
        sector.Add(missile);

        // P90: raise the host seam so the server can broadcast the real
        // FM_CS_FIRE_MISSILE(70) about this fresh missile (a no-op default for a
        // headless host). Follows Weapon.cs:232-237's ProjectileCreatedEvent use
        // of Mission?.Site — the authoritative mission's site.
        mission.Skills?.Record(SideId, ShowcaseSkill.Missiles);
        mission.Site.MissileCreatedEvent(missile);
        return missile;
    }

    /// <summary>Normalized magazine lock quality. Launches multiply by the missile
    /// type's MaxLock (magazineigc.cpp:110-123).</summary>
    public float MissileLock { get; private set; }

    /// <summary>Native magazineigc.cpp:104-178 lock acquisition: same-cluster,
    /// hostile visible damageable targets, or warps for warp bombs. Non-ship
    /// targets use LockTime without the ship-only hull ECM multiplier.</summary>
    public void UpdateMissileLock(DataMissileTypeIGC missileType, double dt)
    {
        // 1. Mid-ripcord ⇒ lock resets to zero (magazineigc.cpp:104-105).
        if (IsRipcordActive) { MissileLock = 0f; return; }

        // magazineigc.cpp:127-132: hostile, visible, same cluster, damageable
        // (warp bombs require a warp instead). Static objects use model views.
        if (CommandTarget is not { } target || Sector is not { } sector
            || SideId is null || target is Ship { StationId: not null }
            || !EquipmentTarget.IsPresent(target, sector)
            || Mission?.AreSidesFriendly(SideId, EquipmentTarget.SideOf(target)) == true
            || (missileType.HasWarpBombCapability ? target is not EquipmentTarget { ObjectType: IgcObjectType.Warp }
                : !EquipmentTarget.IsDamageable(target)))
        { MissileLock = 0f; return; }
        if (SideId is { } sid && !EquipmentTarget.CanSee(target, sid, sector))
        { MissileLock = 0f; return; }

        // 4. Range gate (magazineigc.cpp:134-143): 1.0 < |dP|² < maxRange² where
        //    maxRange = InitialSpeed·Lifespan + 0.5·Acceleration·Lifespan².
        float lifespan = missileType.Lifespan;
        float maxRange = missileType.InitialSpeed * lifespan + 0.5f * missileType.Acceleration * lifespan * lifespan;
        Vector3 dP = target.Position - Position;
        float l2 = dP.LengthSquared();
        if (!(l2 > 1.0f && l2 < maxRange * maxRange)) { MissileLock = 0f; return; }

        // 5. Some missile types need no lock at all (magazineigc.cpp:145-146).
        if (missileType.MaxLock == 0f) { MissileLock = 1f; return; }

        // 6. Real angle-off-bow buildup/decay (magazineigc.cpp:148-167),
        //    including the target's ECM in the denominator (see below).
        //    angleOffBow is the angle between the direction to the target
        //    and the ship's nose:
        //    dot = -(normalized dP · GetBackward()), clamped to [-1,1] before
        //    acos. (GetBackward() = −GetForward(), so −(dP·backward) = dP·forward.)
        if (missileType.LockAngle <= 0f) { MissileLock = 0f; return; }   // defensive: div-by-zero guard, unreachable in real data
        Vector3 dir = dP.Normalize();
        double dot = -(dir * Orientation.GetBackward());
        float angleOffBow = dot >= 1.0 ? 0.0f
                          : dot <= -1.0 ? MathF.PI
                          : MathF.Acos((float)dot);

        float lockTime = missileType.LockTime;
        float lockAngle = missileType.LockAngle;
        float v = (lockAngle - angleOffBow) / lockAngle;
        if (v < 0.0f) v *= lockTime;
        // magazineigc.cpp:165-167: hull ECM applies only to a ship target.
        // Degenerate non-positive ECM retains the port's defensive fallback.
        float ecm = target is Ship ts && ts.HullType.Ecm > 0f ? ts.HullType.Ecm : 1f;
        MissileLock = Math.Clamp(MissileLock + v * (float)dt / (lockTime * ecm), 0f, 1f);
    }

    /// <summary>P1030 — the shared wire tolerance for a fire request that arrives
    /// just before a launcher's load deadline (native's server marks an early
    /// player missile <c>bDud</c> when <c>timeFired + 0.5 &lt; timeLoaded</c>,
    /// <c>FedSrv.CPP:5433-5434</c>). Both the magazine and the dispenser request
    /// paths use one named value so the authority rules stay in step.</summary>
    public const double FireLoadToleranceSeconds = 0.5;

    /// <summary>
    /// P226 — the per-tick lock-buildup half of <see cref="OnUpdate"/>'s
    /// missile armament leg: for a mounted missile launcher
    /// (<see cref="DataPartTypeIGC.MissileLauncher"/>, <c>ET_Magazine</c>@0)
    /// with ammo remaining, advance <see cref="MissileLock"/> one chunk toward
    /// <see cref="CommandTarget"/> via <see cref="UpdateMissileLock"/>. This is
    /// what makes the server's lock authoritative (native builds lock in the
    /// magazine's own per-tick <c>Update</c>, magazineigc.cpp:104-176) — both
    /// the held-bit OnUpdate path and the wire <c>FIRE_MISSILE(70)</c> handler
    /// fire against the lock built here. No launcher / no ammo / unknown
    /// missile type ⇒ nothing to do.
    /// </summary>
    private void UpdateMountedMissileLock(float dt)
    {
        if (Mission is not { } mission) return;
        var launcher = _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Magazine && p.MountId == 0);
        if (launcher is not { Type.Type: DataPartTypeIGC.MissileLauncher ml }) return;
        if (launcher.Amount <= 0 || launcher.MountedFraction < 1f || launcher.TimeLoaded >= LastUpdate + dt)
        { MissileLock = 0f; return; }
        if ((StateM & ShipControlState.MissileFire) != 0) return; // native fires using the OLD lock
        if (!mission.Core.MissileTypes.TryGetValue(ml.ExpendableTypeId, out var missileType)) return;
        UpdateMissileLock(missileType, dt);
    }

    /// <summary>
    /// Fire the mounted magazine with any lock quality, including zero.
    /// Native local/NPC fire is gated by mount/load readiness (magazineigc.cpp:85-120).
    /// Player wire requests use the reported normalized lock and create a dud
    /// when more than 0.5s early (FedSrv.CPP:5433-5434,5468); every shot consumes
    /// ammunition, clears lock and starts LoadTime (FedSrv.CPP:5507-5510).
    /// </summary>
    public bool TryFireMissile(double now, bool clientRequest = false, float? requestedLock = null)
    {
        if (Mission is not { } mission) return false;
        var launcher = _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Magazine && p.MountId == 0);
        if (launcher is not { Type.Type: DataPartTypeIGC.MissileLauncher ml }) return false;
        if (launcher.Amount <= 0) return false;
        if (!mission.Core.MissileTypes.TryGetValue(ml.ExpendableTypeId, out var missileType)) return false;

        // Native local/NPC update waits for strict load readiness; the server
        // accepts an early player request as a disarmed dud with 0.5s tolerance
        // (magazineigc.cpp:103,118; FedSrv.CPP:5433-5434,5468). P1030 — a rack
        // that is still mounting (MountedFraction &lt; 1) is a disarmed dud for a
        // player request; a dead ship or one with no real side never fires
        // (native's dm.pLauncher is a live, sided ship, FedSrv.CPP:5416-5426).
        if (Sector is null || StationId is not null || ParentShip is not null || IsRipcordActive) return false;
        if (Dead || SideId is not >= 0) return false;
        bool mounting = launcher.MountedFraction < 1f;
        if (!clientRequest && (mounting || launcher.TimeLoaded >= now)) return false;
        bool dud = clientRequest && (mounting || now + FireLoadToleranceSeconds < launcher.TimeLoaded);
        Model? target = CommandTarget;
        // Recheck the selected target at fire time: selection may predate
        // detection, or visibility may have disappeared after lock acquisition.
        // Preserve native zero/partial-lock and untargeted dumbfire behavior.
        if (target is not null && (!EquipmentTarget.IsPresent(target, Sector)
            || SideId is not { } sid || !EquipmentTarget.CanSee(target, sid, Sector)
            || mission.AreSidesFriendly(SideId, EquipmentTarget.SideOf(target))
            || target is Ship { StationId: not null }
            || (missileType.HasWarpBombCapability ? target is not EquipmentTarget { ObjectType: IgcObjectType.Warp }
                : !EquipmentTarget.IsDamageable(target))))
        {
            MissileLock = 0f;
            if (missileType.MaxLock != 0f) return false;
            target = null;
        }
        launcher.TimeLoaded = Math.Max(now, launcher.TimeLoaded) + missileType.LoadTime;
        // P1030 — the client's reported normalized lock is bounded by the server's
        // own per-tick tracking (UpdateMountedMissileLock / MissileLock), so a
        // modified client cannot claim a lock it never built. An honest client
        // echoes the server's last broadcast lock (ConnectionSession.SendFireMissile
        // sends World.MissileLock.LockFraction), so min() is an identity for it.
        float requested = requestedLock is { } l && float.IsFinite(l)
            ? Math.Clamp(l, 0f, 1f) : MissileLock;
        if (clientRequest) requested = Math.Min(requested, MissileLock);
        float launchLock = requested * missileType.MaxLock;
        MissileLock = 0f; // magazineigc.cpp:115-118: reset before the fire callback
        // P754 — invoke the IIgcSite.FireMissile seam (igc.h:4868;
        // magazineigc.cpp:118). The port has no mountable magazine model, so
        // the IMagazineIgc argument is a sentinel marker; the actual missile
        // creation and wire broadcast follow immediately via FireMissile and
        // MissileCreatedEvent.
        mission.Site.FireMissile(this, MagazineSentinel.Instance, now, target,
            missileType.MaxLock > 0f ? launchLock / missileType.MaxLock : 1f);
        FireMissile(missileType, now, target, launchLock, dud);
        short remainingMissiles = (short)(launcher.Amount - 1);
        SetPartAmount(launcher, remainingMissiles);         // ammo decrement (FedSrv.CPP:5509-5510)
        // P787a — native's fire-emptied launcher reload (clintlib.cpp:3206-3228):
        // a missile fired the magazine to exactly zero → auto-reload from cargo.
        if (remainingMissiles == 0) TryAutoReloadLauncher(now, EquipmentType.Magazine);
        return true;
    }

    /// <summary>P754 sentinel: the port has no mountable magazine model, but
    /// the IIgcSite.FireMissile seam requires an IMagazineIgc argument. This
    /// empty marker satisfies the contract without inventing a persisted
    /// magazine entity.</summary>
    private sealed class MagazineSentinel : IMagazineIgc
    {
        public static readonly MagazineSentinel Instance = new();
        private MagazineSentinel() { }
    }

    /// <summary>
    /// Deploy a mine directly at mission time <paramref name="now"/>, creating a
    /// real <see cref="Mine"/> model in the ship's sector at the ship's
    /// <b>current</b> position (<c>Position</c>). A mine has no velocity and no
    /// heading — unlike <see cref="FireMissile"/> there is no muzzle offset, no
    /// forward vector and no inherited velocity, exactly the native
    /// <c>CmineIGC</c> (<c>SetMass(0.0f)</c> + <c>c_mtStatic</c>,
    /// <c>src/Igc/mineigc.cpp:103-104,116</c>; <c>DataMineBase</c> carries only
    /// a position <c>p0</c>, <c>src/Igc/igc.h:2549-2554</c>) — so the mine sits
    /// where it is placed until it expires.
    /// </summary>
    /// <remarks>
    /// <b>Directly-callable only</b> — this method exists to be called directly
    /// (by a test now, by a future dispatch path later). It is <em>not</em> wired
    /// into live <c>ControlData</c>/<c>StateM</c> dispatch, the same explicit
    /// deferral P90 established for <see cref="FireMissile"/>: there is no
    /// \"deploy mine\" control-input bit in <see cref="ShipControlState"/> today.
    /// Nor does it consult a mounted dispenser: like
    /// <see cref="DataPartTypeIGC.EquipmentType"/>'s situation for missile
    /// launchers, there is <em>still</em> no <c>mountable</c> mine-dispenser
    /// equipment subtype — the <c>Dispenser(3)</c> enum member
    /// (<c>DataPartTypeIGC.cs:14</c>) is not a mountable launcher, and the
    /// actual dispenser/magazine/chaff launcher records are compact 24-byte
    /// <c>DataLauncherTypeIGC</c> records (whose doc explicitly names
    /// <c>magazine</c>/<c>dispenser</c>/<c>chaff</c> as the expendables they
    /// cover, <c>DataLauncherTypeIGC.cs:16-18</c>) that the <c>Ship.Parts</c>/
    /// <c>MountPart</c> mounting system cannot represent (no <c>Launcher</c> case
    /// in <c>EquipmentType</c>). So the caller supplies the mine type directly —
    /// the identical resolution <see cref="FireMissile"/> documents for missiles
    /// (<c>Sim/Ship.cs:390-401</c>).
    /// </remarks>
    public Mine DeployMine(DataMineTypeIGC mineType, double now)
    {
        var sector = Sector
            ?? throw new InvalidOperationException("a placed ship must be in a sector before it can deploy a mine");
        var mission = Mission
            ?? throw new InvalidOperationException("cannot deploy a mine on a ship that has not been placed (no mission/core/site)");

        // No offset, no inherited velocity — the mine sits exactly at the ship's
        // current position (DataMineBase.p0 is a lone position, igc.h:2549-2554).
        var mine = new Mine(mission.NextObjectId(), sector, mineType, Position, now, this);
        sector.Add(mine);

        // P94: raise the host seam so the server can broadcast the real
        // FM_S_EXPORT(26)/OT_mine about this fresh mine (a no-op default for a
        // headless host). Follows FireMissile's use of Mission?.Site (Ship.cs:421)
        // — the authoritative mission's site.
        mission.Skills?.Record(SideId, ShowcaseSkill.Mines);
        mission.Site.MineCreatedEvent(mine);
        return mine;
    }

    /// <summary>
    /// Deploy a probe at this ship's current position. The probe inherits the
    /// deploying ship's <see cref="SideId"/> (the deliberate improvement over
    /// <see cref="Mine"/>'s P94 construction, which took no side) and sits
    /// exactly where the ship is, no target — matching the wire's own no-target
    /// case (<c>ExportProbe.FromProbe</c> leaves <c>otTarget</c>/<c>oidTarget</c>
    /// at NA/-1, as <c>CprobeIGC::Export</c> does for a targetless probe,
    /// <c>probeigc.cpp:558-562</c>). A probe has no velocity/forward: it is
    /// <c>c_mtStatic</c> with <c>SetMass(0.0f)</c>
    /// (<c>probeigc.cpp:115,142</c>), so no inherited motion is carried over —
    /// the identical <see cref="DeployMine"/> simplification
    /// (<c>DataMineBase.p0</c> is a lone position, <c>igc.h:2549-2554</c>;
    /// <c>DataProbeBase</c> likewise, <c>igc.h:2598-2604</c>).
    /// </summary>
    /// <remarks>
    /// <b>Directly-callable only</b> — this method exists to be called directly
    /// (by a test now, by a future dispatch path later). It is <em>not</em>
    /// wired into live <c>ControlData</c>/<c>StateM</c> dispatch, the same
    /// explicit deferral every prior deploy/fire method in this arc makes
    /// (<c>FireMissile</c>, <c>DeployMine</c>): there is no &quot;deploy
    /// probe&quot; control-input bit in <see cref="ShipControlState"/> today.
    /// As with <see cref="DeployMine"/> and missiles, the caller supplies the
    /// probe type directly — there is no mountable probe-dispenser equipment
    /// subtype (see <c>DeployMine</c>'s remark about <c>DataLauncherTypeIGC</c>
    /// covering <c>magazine</c>/<c>dispenser</c>/<c>chaff</c>), so no dispenser
    /// is consulted.
    /// </remarks>
    public Probe? DeployProbe(DataProbeTypeIGC probeType, double now)
    {
        var sector = Sector
            ?? throw new InvalidOperationException("a placed ship must be in a sector before it can deploy a probe");
        var mission = Mission
            ?? throw new InvalidOperationException("cannot deploy a probe on a ship that has not been placed (no mission/core/site)");

        // No offset, no inherited velocity — the probe sits exactly at the
        // ship's current position (DataProbeBase.p0 is a lone position,
        // igc.h:2598-2604). Side carried from the deploying ship's own side
        // (mirroring DataProbeExport.sideID), the deliberate day-one improvement
        // over P94's side-less Mine.
        var probe = new Probe(mission.NextObjectId(), sector, probeType, Position, now, SideId, this);
        sector.Add(probe);

        // P851 — CprobeIGC::Initialize's S_FALSE rejection: a teleport probe
        // dropped INSIDE an asteroid is destroyed by the object factory
        // (`return S_FALSE`, probeigc.cpp:200-212; CmissionIGC::CreateObject then
        // Terminates and Releases it and hands back NULL, missionigc.cpp:3370-3378),
        // so the layer/dispenser path never exports it. The probe is already
        // registered at that point (pMission->AddProbe, probeigc.cpp:148), which is
        // why the teleport-probe activation/destruction notices still fire — the
        // Probe constructor and OnRemoved below own those halves. Native's sibling
        // aleph-tip rejection (probeigc.cpp:161-198) is gated on
        // MissionParams::bExperimental, a game type this port does not model (era).
        if (probeType.DtRipcord >= 0)
            foreach (var rock in sector.Mineable)
            {
                if (rock.Data.Position is not { Length: 3 } rp) continue;
                var rockPosition = new Vector3(rp[0], rp[1], rp[2]);
                if ((Position - rockPosition).Length() < rock.Radius - 5.0f)
                {
                    ConsoleLog.Write($"[probe] teleport probe dropped inside asteroid {rock.Data.AsteroidId} " +
                        $"(dist {(Position - rockPosition).Length():0} < radius-5 {rock.Radius - 5:0}) — destroyed " +
                        $"by the object factory (probeigc.cpp:200-212, the S_FALSE branch)");
                    sector.Terminate(probe);   // TerminateModelEvent + DestroyTeleportProbe (probeigc.cpp:222-245)
                    return null;
                }
            }

        // Raise the host seam so the server can broadcast the real
        // FM_S_EXPORT(26)/OT_probe about this fresh probe (a no-op default for a
        // headless host). Follows DeployMine's use of Mission?.Site
        // (Ship.cs:472) — the authoritative mission's site.
        mission.Skills?.Record(SideId, ShowcaseSkill.Probes);
        mission.Site.ProbeCreatedEvent(probe);
        return probe;
    }

    /// <summary>
    /// P591 — the per-tick arrival check for a commanded
    /// <see cref="PilotTypeLayer"/> (<see cref="LayerBuildOrder"/> set): when
    /// the ship is in the lay sector and within
    /// <see cref="AutopilotArrivalRadius"/> of the lay point, it lays its
    /// expendable (<see cref="PerformLayerLay"/>) and is consumed. Returns
    /// <c>true</c> exactly when the ship laid (or gave up) this tick — the
    /// caller skips the rest of the update because a laying layer is being
    /// consumed, matching native where <c>LayExpendable</c> terminates the
    /// ship (<c>FedSrv.CPP:13842-13860</c>). Otherwise <c>false</c> (not yet
    /// arrived / not a layer / no order) — the tick proceeds normally. This is
    /// the port of native <c>shipIGC.cpp:2810-2828</c>: when <c>gotoplan</c>
    /// completes for a <c>c_ptLayer</c> whose plan command is <c>c_cidBuild</c>,
    /// the ship calls <c>GetIgcSite()-&gt;LayExpendable(...)</c> at the buoy.
    /// </summary>
    private bool TryPerformLayerLay(double now)
    {
        if (PilotType != PilotTypeLayer || LayerBuildOrder is not { } lb) return false;
        if (Sector is not { } sector || sector.Id != lb.ClusterId) return false;
        if (IsNpc && Mission?.NativeGotoPlanEnabled == true)
        {
            if (!_nativeLayerPlanFinished || StationId is not null) return false;
            _nativeLayerPlanFinished = false;
            PerformLayerLay(now);
            return true;
        }
        // Lay when within the goal's reach radius. ArmLayerBuild sizes this to
        // span the warp's transit volume + the mine standoff, so a drone that
        // emerges AT the aleph it is ordered to lay at (its transit entry point)
        // lays immediately rather than warping through it (the live ping-pong
        // fix); a drone that must travel lays on approach. Default (a test
        // constructing the goal directly) covers the autopilot's settle radius.
        float reach = lb.ReachRadius;
        if ((lb.Position - Position).Length() > reach) return false;
        PerformLayerLay(now);
        return true;
    }

    /// <summary>
    /// P591 — actually lay this <see cref="PilotTypeLayer"/>'s expendable at its
    /// current position and consume the drone, the port of native
    /// <c>FedSrvSiteBase::LayExpendable</c> (<c>FedSrv.CPP:13769-13863</c>):
    /// <list type="number">
    /// <item><b>Resolve the laid expendable</b> from
    /// <see cref="LayerLaidExpendableTypeId"/> (the drone type's
    /// <c>GetLaidExpendable()</c>, <c>FedSrv.CPP:11523-11525</c>): a mine type →
    /// <see cref="DeployMine"/>; a probe type → <see cref="DeployProbe"/>.
    /// Neither (a non-layer, or an unknown id) → nothing laid, order dropped
    /// (the drone stands down and returns to its idle default order).</item>
    /// <item><b>Consume the drone</b> — native's "Quietly kill the ship (after
    /// nuking its parts to prevent treasure from being created)"
    /// (<c>FedSrv.CPP:13842-13860</c>): terminate the parts
    /// (<see cref="ClearLoadout"/>), <c>SetAmmo(0)</c>/<c>SetFuel(0)</c>, then
    /// <c>KillShipEvent(now, layer, NULL, 0, pos, zero)</c> — the same seam the
    /// ship-death path uses, which (for this ownerless drone) removes it from
    /// the sector and marks it dead.</item>
    /// </list>
    /// Runs on the sim thread (called from the ship's own
    /// <see cref="OnUpdate"/>), so both the mine/probe broadcasts and the
    /// death handling are on the thread that owns them.
    /// </summary>
    private void PerformLayerLay(double now)
    {
        LayerBuildOrder = null;
        var mission = Mission;
        var core = mission?.Core;
        short etid = LayerLaidExpendableTypeId;
        bool laid = false;
        if (etid >= 0 && core is not null && core.MineTypes.TryGetValue(etid, out var mineType))
        {
            DeployMine(mineType, now);          // native CreateObject(OT_mine) half of LayExpendable (FedSrv.CPP:13780-13799)
            laid = true;
            ConsoleLog.Write($"[layer] ship {Id} (side {SideId}) laid MINE expendable {etid} at ({Position.X:0},{Position.Y:0},{Position.Z:0}) sector {Sector?.Id} — LayExpendable (FedSrv.CPP:13780-13799)");
        }
        else if (etid >= 0 && core is not null && core.ProbeTypes.TryGetValue(etid, out var probeType))
        {
            DeployProbe(probeType, now);        // native CreateObject(OT_probe) half of LayExpendable (FedSrv.CPP:13801-13818)
            laid = true;
            ConsoleLog.Write($"[layer] ship {Id} (side {SideId}) laid PROBE expendable {etid} at ({Position.X:0},{Position.Y:0},{Position.Z:0}) sector {Sector?.Id} — LayExpendable (FedSrv.CPP:13801-13818)");
        }
        else
        {
            // Unknown/non-expendable id — native asserts OT_mineType/OT_probeType
            // (shipIGC.cpp:2823-2828); the port logs and stands the layer down.
            ConsoleLog.Write($"[layer] ship {Id} (side {SideId}) arrived at lay point but laid-expendable {etid} is not a known mine/probe type — nothing laid, order dropped (native assert, shipIGC.cpp:2823-2828)");
            return;
        }

        if (!laid) return;

        // Consume the drone (native "Quietly kill the ship (after nuking its
        // parts to prevent treasure...)", FedSrv.CPP:13842-13860).
        ClearLoadout();
        Ammo = 0;
        SetFuel(0f);
        Mission?.Site.KillShipEvent(now, this, null, 0.0f, Position, Vector3.Zero);
        ConsoleLog.Write($"[layer] ship {Id} (side {SideId}) consumed after laying expendable {etid} — KillShipEvent(launcher NULL, 0.0) (FedSrv.CPP:13860)");
    }

    /// <summary>
    /// P182 — deploy a chaff decoy at this ship's current position, then run
    /// the native missile-retarget ("spoof") loop against every missile in this
    /// ship's cluster whose <see cref="Missile.Target"/> is <em>this</em> ship.
    /// Returns the new <see cref="Chaff"/> object plus the list of missiles that
    /// were successfully spoofed onto it, so the caller (a future
    /// <c>FIRE_EXPENDABLE</c> dispatch) can raise the right broadcasts. The chaff
    /// coasts at the ship's <b>plain</b> <see cref="Velocity"/> and is dropped at
    /// the ship's <b>plain</b> <see cref="Position"/> — deliberate simplifications,
    /// stated rather than silent: native offsets the drop by a per-hull
    /// <c>ChaffPosition</c> (<c>FedSrv.CPP:5680</c>: <c>p0 = myPosition +
    /// GetBaseHullType()->GetChaffPosition() * myOrientation</c>) and kicks the
    /// velocity up by <c>GetUp()·5</c> (<c>FedSrv.CPP:5681</c>); neither field nor
    /// the <c>Up</c> decomposition is decoded/modeled in this port (the singleplayer
    /// branch of native itself drops at plain position, <c>clintlib.cpp:3276</c>), so
    /// the port uses the ship's own position and velocity. <b>Directly-callable
    /// only</b> — it exists to be called directly (by a test now, by the server
    /// dispatch later); it is <em>not</em> wired into live
    /// <c>ControlData</c>/<c>StateM</c> dispatch, the same Layer-1 deferral every
    /// prior fire/deploy method in this arc makes (<c>FireMissile</c>,
    /// <c>DeployMine</c>, <c>DeployProbe</c>).
    /// </summary>
    /// <remarks>
    /// The retarget resolution is the port of the <c>OT_chaffType</c> branch of the
    /// native <c>FM_C_FIRE_EXPENDABLE</c> handler (<c>FedSrv.CPP:5672-5711</c>). For
    /// each missile in the cluster whose target is this ship:
    /// <code>
    ///   chaff   = chaffType.ChaffStrength
    ///   missile = m.MissileType.ChaffResistance
    ///   cm = chaff * missile
    ///   f  = (chaff &gt; missile) ? (cm − 0.5·missile·missile) : (0.5·chaff·chaff)
    ///   spoofed = random(0, cm) &lt;= f        // FedSrv.CPP:5688-5707
    /// </code>
    /// ("equivalent to <c>random(0, chaff) &gt; random(0, missile)</c>",
    /// <c>FedSrv.CPP:5690</c>). On success the missile's <see cref="Missile.Target"/>
    /// is reassigned to the fresh chaff (the P179 homing field), and the missile is
    /// added to the returned <see cref="DeployChaffResult.Spoofed"/> list so the
    /// caller can broadcast the <c>FM_S_MISSILE_SPOOFED(110)</c>. A missile whose
    /// <c>ChaffResistance</c> is <c>0</c> always spoofs (cm = 0 ⇒
    /// <c>random(0,0)=0 &lt;= f</c>), which is how the tests force a deterministic
    /// outcome; <paramref name="rng"/> (default the mission generator) is the
    /// injectable uniform source for the roll, mirroring <see cref="Weapon"/>'s
    /// injectable dispersion RNG (<c>Sim/Weapon.cs:52,72,378</c>). The spoof does not
    /// re-derive an orientation or accelerate the chaff; and per the task's scope
    /// boundary, a chaff object that later expires or is left behind needs no
    /// special-casing here — <see cref="Missile.OnUpdate"/>'s existing
    /// per-tick <c>!_sector.Models.Contains(t)</c> target-drop (P179,
    /// <c>Missile.cs:205-208</c>) already handles a chaff target that leaves the
    /// cluster.
    /// </remarks>
    public DeployChaffResult DeployChaff(DataChaffTypeIGC chaffType, double now, Random? rng = null, bool useHullEmission = false)
    {
        var sector = Sector
            ?? throw new InvalidOperationException("a placed ship must be in a sector before it can deploy chaff");
        var mission = Mission
            ?? throw new InvalidOperationException("cannot deploy chaff on a ship that has not been placed (no mission/core/site)");

        var position = Position;
        var velocity = Velocity;
        if (useHullEmission)
        {
            var hull = Hull ?? sector.CollisionHulls?.Resolve(HullType.ModelName);
            if (hull is { Radius: > 0 })
                foreach (var frame in hull.Frames)
                    if (frame.Name == "chaff")
                    {
                        position += HullLandingBay.Transform(frame).Position * (.5f * HullType.Length / hull.Radius) * Orientation;
                        break;
                    }
            velocity += Orientation.GetUp() * 5;
        }
        var chaff = new Chaff(mission.NextObjectId(), sector, chaffType, position, velocity, now, this);
        sector.Add(chaff);
        mission.Skills?.Record(SideId, ShowcaseSkill.Chaff);

        var r = rng ?? Mission?.Random ?? Random.Shared;
        var spoofed = new List<Missile>();
        foreach (var m in sector.Models.OfType<Missile>())
        {
            if (!ReferenceEquals(m.Target, this)) continue;   // only missiles aimed at ME get confused (FedSrv.CPP:5697-5698)
            float chaffStrength = chaffType.ChaffStrength;
            float resistance = m.MissileType.ChaffResistance;
            float cm = chaffStrength * resistance;
            float f = chaffStrength > resistance
                ? cm - 0.5f * resistance * resistance
                : 0.5f * chaffStrength * chaffStrength;
            float roll = (float)(Rng.NextDouble(r, TapeSites.ShipRoll) * cm);
            if (roll <= f)
            {
                m.Target = chaff;          // pmissile->SetTarget(c) (FedSrv.CPP:5705)
                spoofed.Add(m);
            }
        }

        return new DeployChaffResult(chaff, spoofed);
    }

    /// <summary>
    /// P182 — the outcome of <see cref="DeployChaff"/>: the freshly-deployed
    /// <see cref="Chaff"/> model plus the ordered list of missiles whose target
    /// was reassigned onto it (empty when nothing was spoofed). The caller builds
    /// the <c>FM_S_CREATE_CHAFF(109)</c> broadcast from <see cref="Chaff"/> and one
    /// <c>FM_S_MISSILE_SPOOFED(110)</c> per <see cref="Spoofed"/> entry.
    /// </summary>
    public sealed record DeployChaffResult(Chaff Chaff, IReadOnlyList<Missile> Spoofed);

    /// <summary>The three current angular rates (yaw, pitch, roll), rad/s. Indexed by <see cref="ControlData"/> axis constants.</summary>
    public IReadOnlyList<float> TurnRates => _turnRates;

    /// <summary>
    /// <c>CshipIGC::SetCurrentTurnRate(axis, rate)</c> — set one current
    /// turn rate outright (rad/s). Added for P107's eject: the native eject
    /// branch spins the fresh lifepod about its roll axis
    /// (<c>pship-&gt;SetCurrentTurnRate(c_axisRoll, pi*2)</c>,
    /// <c>FedSrv.CPP:12008</c> — only <b>roll</b> is touched; yaw/pitch keep
    /// their pre-eject values, exactly matching the native which sets no other
    /// axis). <c>axis</c> is a <see cref="ControlData"/> axis constant (0=yaw,
    /// 1=pitch, 2=roll).
    /// </summary>
    public void SetTurnRate(int axis, float rate) => _turnRates[axis] = rate;

    /// <summary>Remove every mounted part (functional weapons and inert alike),
    /// so a subsequently applied <c>BUY_LOADOUT</c> replaces rather than
    /// appends to the previous configuration — the native
    /// <c>ProcessShipLoadout</c> rebuilds the ship's mounts wholesale.</summary>
    public void ClearLoadout() => ClearParts(raiseLoadoutChange: true);

    /// <summary>
    /// P998 — terminate every part of a DYING root ship, the port of the
    /// <c>p-&gt;Terminate()</c> half of native <c>KillShipEvent</c>'s loot loop
    /// (<c>FedSrv/FedSrv.CPP:11686-11696</c>: "Dead ship ... create treasures for
    /// all of its parts … p-&gt;Terminate();") plus the scalar resets of the hull
    /// swap that immediately follows it (<c>CshipIGC::SetBaseHullType</c>,
    /// <c>Igc/shipIGC.cpp:1428-1437</c>: <c>m_fOre = 0; m_fuel = 0; m_ammo = 0;
    /// m_energy = 0;</c>).
    /// <para><b>Why every part, cargo included.</b> Native's <c>m_parts</c> is one
    /// list holding both the equipped mounts and the cargo hold (a cargo part is
    /// an <c>IpartIGC</c> with a negative <c>Mount</c>,
    /// <c>Igc/shipIGC.cpp:1516-1549</c>), so <c>Terminate()</c> empties the cargo
    /// bay too. This port keeps cargo in its own <see cref="_cargo"/> array, so
    /// the strip must clear both or the pod would still carry the dead ship's
    /// packs.</para>
    /// <para><b>Why no wire event.</b> Native's per-part <c>Terminate()</c> raises
    /// <c>LoadoutChangeEvent(c_lcRemoved)</c>, which on the server side only
    /// re-sends an area-effect weapon's target (<c>FedSrv/FedSrv.CPP:13530-13545</c>)
    /// — the loadout itself reaches clients only on a cluster (re-)entry
    /// (<c>CFSShip::SetCluster</c> → <c>QueueLoadoutChange</c>,
    /// <c>FedSrv/fsship.cpp:511-542</c>) or from the clients' own EJECT /
    /// ENTER_LIFEPOD handlers terminating their local parts
    /// (<c>clintlib/appmsg.cpp:193-201</c>, <c>:1973-1981</c>). The hull swap that
    /// always follows a death in this port raises its own whole-loadout
    /// <c>LOADOUT_CHANGE</c> (P173) carrying the pod hull with zero parts, which
    /// is the port's equivalent of that message path — so this strip deliberately
    /// stays silent instead of publishing an intermediate "old hull, no parts"
    /// snapshot that no native client would ever see.</para>
    /// <para><b>Ordering.</b> The caller runs this AFTER the loot rolls
    /// (<c>Server.Combat.DropKillShipLoot</c>, P411), so the 1-in-5 rolls still
    /// see the intact loadout, ammo and fuel; the pools are zeroed here last so
    /// the <see cref="SetFuel"/> zero-transition cannot auto-reload from a cargo
    /// pack this same call just removed (native's final state is the same: its
    /// <c>SetFuel(0.0f)</c> at <c>FedSrv.CPP:11727</c> runs before
    /// <c>SetBaseHullType</c> zeroes the tank again at
    /// <c>Igc/shipIGC.cpp:1429</c>).</para>
    /// </summary>
    public void TerminatePartsOnDeath()
    {
        ClearParts(raiseLoadoutChange: false);

        // CshipIGC::SetBaseHullType's scalar resets (Igc/shipIGC.cpp:1428-1437).
        // Ammo/fuel keep the P411 zeroing behaviour; ore and energy are the
        // remaining pools the dying hull carried, and native drops all four on the
        // same swap. (This port's ChangeHull deliberately leaves the pools alone —
        // its contract is pinned to "swap only the hull record", and the purchase
        // path re-seeds them instead — so the death path is where the native
        // reset belongs.) SetFuel runs last, after the cargo clear, so its
        // zero-transition reload finds no spare pack.
        Ore = 0f;             // m_fOre = 0.0f, shipIGC.cpp:1428
        Ammo = 0;             // m_ammo = 0, shipIGC.cpp:1430
        Energy = 0f;          // m_energy = 0.0f, shipIGC.cpp:1437
        SetFuel(0.0f);        // m_fuel = 0.0f, shipIGC.cpp:1429
    }

    /// <summary>The shared mechanics behind <see cref="ClearLoadout"/> and
    /// <see cref="TerminatePartsOnDeath"/>: drop every realized weapon, every
    /// equipped part, the whole cargo hold and any mounted shield's charge,
    /// raising the P173 host seam only when
    /// <paramref name="raiseLoadoutChange"/> asks for it.</summary>
    private void ClearParts(bool raiseLoadoutChange)
    {
        _weapons.Clear();
        _parts.Clear();
        BumpLoadout();
        Array.Clear(_cargo);   // P192: a rebuilt loadout empties the cargo hold too
        // A-08 — a wholesale clear terminates every part in native
        // (DeletePart → SetMountID(c_mountNA) → CcloakIGC::Deactivate,
        // cloakigc.cpp:151-159), so a mounted cloak's emitter cannot survive it.
        DeactivateCloak();
        // Clearing the loadout removes any mounted shield, so the charge
        // fraction returns to 0 (no shield mounted ⇒ no shield capacity), the
        // same invariant a fresh ship has.
        _shieldFraction = 0.0f;

        // P173: raise the host seam so the server can broadcast a real
        // FM_S_LOADOUT_CHANGE(96). Exactly one Removed raise for the whole
        // clear (mirrors native ProcessShipLoadout triggering one
        // QueueLoadoutChange, not one event per part); NULL part.
        if (raiseLoadoutChange)
            RaiseLoadoutChange(null, LoadoutChange.Removed);
    }


    /// <summary>
    /// <c>CshipIGC::ReceiveDamage</c> (<c>shipIGC.cpp:1212-1350</c>): apply
    /// <paramref name="amount"/> of <paramref name="type"/> damage to this
    /// ship's hull at mission time <paramref name="now"/>. The reference
    /// signature is preserved so the projectile's
    /// <c>HandleCollision</c> (<c>projectileIGC.cpp:185-190</c>) maps 1:1.
    /// Returns a <see cref="DamageResult"/> (a projectile checks
    /// <c>dr &lt;= c_drHullDamage</c> to decide whether impact visibly damaged
    /// the hull, <c>projectileIGC.cpp:193</c>).
    /// </summary>
    /// <remarks>
    /// Faithful to the C++ within this slice's stated scope, with every
    /// deviation explicit:
    /// <list type="bullet">
    /// <item><b>Friendly-fire gate.</b> Native shipIGC.cpp:1222-1228: friendly
    /// and allied damage is suppressed when Mission.AllowFriendlyFire is off
    /// and amount is nonnegative. Repairs bypass immunity; self splash can
    /// damage the launcher when friendly fire is on.</item>
    /// <item><b>Shields ported (P87).</b> A mounted <c>Shield</c> part
    /// (<c>EquipmentType.Shield</c>) now participates in damage absorption:
    /// <c>leakage = ApplyShieldDamage(...)</c> (ported <c>CshieldIGC::ApplyDamage</c>,
    /// <c>shieldIGC.cpp:140-195</c>), otherwise the no-shield branch
    /// (<c>leakage = amount</c>, <c>shipIGC.cpp:1287-1291</c>) is unchanged and
    /// still routes all damage to the hull. No shield regeneration (out of this
    /// slice's scope): a shield that has absorbed stays down until re-armed by a
    /// fresh <see cref=\"MountPart\"/>. See <c>SHIELD_DAMAGE_P87.md</c>.</item>
    /// <item><b>No damage track.</b> The bookkeeping bucket tally
    /// (<c>common.cpp:2592</c>) only decides <em>who</em> gets kill credit at
    /// death (<c>shipIGC.cpp:1320-1332</c>); with a single identifiable launcher
    /// and no need to split credit, it is omitted (README).</item>
    /// <item><b>Kill Bonus multiplier applied (P278).</b> The launcher ship's
    /// <see cref="ExperienceMultiplier"/> scales the amount ONCE before the
    /// repair/damage branch — native applies the "experience modifier (kb)"
    /// earlier so it reaches repairs too (<c>shipIGC.cpp:1238-1242</c>, the
    /// <c>Student 8/3/2022 ... to apply to repairs</c> placement). Both weapon
    /// damage (positive) and nanite repair (negative) output scale by it.</item>
    /// <item><b>Repair path is live.</b> A negative <paramref name="amount"/>
    /// (repair) restores hull fraction capped at 1.0, per
    /// <c>shipIGC.cpp:1244-1267</c>, and awards the launcher's nanite repair
    /// credit (P299, the <c>shipIGC.cpp:1257-1266</c> points below). Real repair
    /// sources deliver it: a nanite gun is a weapon whose projectile
    /// <c>Power</c> is negative (the wingman retreat exemption reads the same
    /// sign, <c>Ship.cs:9601</c>), so the combat pass's direct hit
    /// (<see cref="Sector"/>'s <c>ReceiveDamage</c> call at
    /// <c>Model/Sector.cs:2511-2517</c>, <c>ord.Power * gaMul</c>) and the blast
    /// queue (<c>Model/Sector.cs:4326</c>) both reach this branch, and the
    /// friendly-fire gate lets a negative round through to a same-side hull
    /// (<c>Model/Sector.cs:2469-2482</c>). Exercised with real shots by
    /// <c>tests/Allegiance.ClientCore.Tests/P911TrainingArenaTests.cs:218</c> and
    /// <c>SC2NaniteSupportLiveTests.cs:120</c>, and directly by
    /// <c>tests/Allegiance.Core.Tests/NaniteThreatBonusTests.cs:160</c>.</item>
    /// </list>
    /// The armor factor <c>dtmArmor</c> is <b>not</b> hardcoded: it is the
    /// decoded damage matrix <c>DamageConstants[type][hull.DefenseType]</c>
    /// from the mission's <see cref="DataConstantsIGC"/> (the C++
    /// <c>GetDamageConstant(type, defenseType)</c>, <c>shipIGC.cpp:1233</c>).
    /// </remarks>
    public DamageResult ReceiveDamage(
        byte type,
        float amount,
        double now,
        Vector3 position1,
        Vector3 position2,
        Model? launcher)
    {
        var hit = PendingHit;
        PendingHit = default;
        var hitLog = Mission?.HitLocations;     // MA043 developer log; null unless the server option is set
        HitContact contact = Mission?.HitContacts?.Take(this) ?? default;
        // Native shipIGC.cpp:1222-1228: friendly immunity only with FF off
        // and amount >= 0; self damage with FF on and repair both reach this path.
        if (BlastDamage.Suppressed(Mission, SideId, launcher, amount))
            return DamageResult.NoDamage;

        float skillHullBefore = _fraction, skillShieldBefore = _shieldFraction;
        float maxHP = EffectiveMaxHitPoints();   // GetHitPoints() (shipIGC.cpp:1232) — GA-scaled max armor
        float dtmArmor = DamageConstant(type);

        bool skillDamageRecorded = false;
        void RecordSkillDamage()
        {
            if (skillDamageRecorded || amount <= 0 || launcher is not Ship attacker
                || (_fraction >= skillHullBefore && _shieldFraction >= skillShieldBefore)) return;
            skillDamageRecorded = true;
            if (Mission?.Site.StrategyDamageEnabled == true)
            {
                double removed = Math.Max(0, skillHullBefore - _fraction) * maxHP;
                if (MountedShieldType() is { } observedShield)
                    removed += Math.Max(0, skillShieldBefore - _shieldFraction) * EffectiveMaxShieldStrength(observedShield);
                Mission.Site.StrategyDamageEvent(this, launcher, hit, type, amount, removed);
            }
            Mission?.Skills?.Record(attacker.SideId, ShowcaseSkill.ShipDamage);
            Mission?.Skills?.Damage(attacker.SideId, false, type);
        }
        DamageResult dr;
        float leakage;

        // P278 — native shipIGC.cpp:1238-1242: the LAUNCHER's Kill Bonus
        // (experience) multiplier scales the round's amount, applied ONCE
        // before the repair/damage branch so it reaches BOTH weapon damage
        // (positive) and nanite repair (negative) output. A non-ship launcher
        // (missile blast, environmental) applies no multiplier, exactly native.
        if (launcher is Ship ls)
            amount *= ls.ExperienceMultiplier;

        // Native physical contacts use row zero with effect-suppression flags (igc.h:558–564).
        var hitKind = hit.Kind == HitKind.None && (type & BlastDamage.Mask) == 0 ? HitKind.Collision : hit.Kind;
        if (amount > 0 && Mission?.ObserveIncomingDamage is { } observe)
            observe(this, hitKind, amount);

        if (amount < 0.0f)
        {
            // Repair path (shipIGC.cpp:1244-1267), minus the ThingSite noise.
            // Restores hull fraction, clipped at 1.0 (can't over-repair).
            _fraction -= amount * dtmArmor / maxHP;

            // The fraction this round actually restored — the P299 credit basis.
            // Native shrinks `amount` to "the amount that had effect for stat"
            // when over-repairing (shipIGC.cpp:1250-1251) so the credited stat
            // matches the real repair; we derive the same clipped value directly
            // from the fraction delta instead of rewriting `amount`.
            float restored = -amount * dtmArmor / maxHP;
            if (_fraction > 1.0f)
            {
                restored -= _fraction - 1.0f;   // drop the over-repair tail
                _fraction = 1.0f;
            }
            RepairParts(-amount * dtmArmor / maxHP);   // MA-045, port-only: also when the hull is already full
            if (_fraction > skillHullBefore && launcher is Ship repairer)
            {
                Mission?.Skills?.Record(repairer.SideId, ShowcaseSkill.NaniteShip);
                Mission?.Skills?.Damage(repairer.SideId, false, type);
            }
            leakage = 0.0f;
            dr = DamageResult.NoDamage;

            // P299 — award the launcher's nanite repair credit (the port of
            // shipIGC.cpp:1257-1266, the "points" the 2x bonus doubles). Native
            // gates on OT_ship AND friendly-or-allied (pside == launcher side ||
            // AlliedSides); this port has no alliance/AlliedSides concept, so the
            // allied leg collapses to same-side (the established P107/P112/P115/
            // P203 precedent). Double the credit when the TARGET's base hull type
            // carries c_habmThreatToStation — "double points for nanning a
            // bomber/htt" (shipIGC.cpp:1262-1263). The hull-restore amount above
            // is NOT doubled; only this launcher-side credit is.
            if (launcher is Ship friendlyLauncher
                && SideId is { } mySide && mySide == friendlyLauncher.SideId)
            {
                float credit = restored;
                if (HullType.HasCapability(DataHullTypeIGC.HabmThreatToStation))
                    credit *= 2.0f;
                friendlyLauncher.AddRepair(credit);
            }
        }
        else
        {
            dr = DamageResult.ShieldDamage;

            // P549 — port of native's `m_damageTrack->ApplyDamage(timeCollision,
            // launcher, amount)` (shipIGC.cpp:1277-1278): record the full
            // pre-shield amount against the launcher so kill credit can go to the
            // top damage dealer. Native gates on the launcher existing AND being
            // in the same mission; here launchers are Ships (missiles/mines/
            // explosions route through a Ship launcher, environmental damage has
            // none), so the same-mission gate is `ReferenceEquals(ls.Mission,
            // Mission)`. Created lazily at the first real hit.
            if (launcher is Ship trackLauncher
                && trackLauncher.Mission is { } trackMission
                && ReferenceEquals(trackMission, Mission))
            {
                _damageTrack ??= Mission is { } damageMission
                    ? new DamageTrack(damageMission.DamageClock) : new DamageTrack(now);
                _damageTrack.ApplyDamage(now, trackLauncher, amount);
            }

            // Shields: when a real Shield part is mounted, the ported
            // CshieldIGC::ApplyDamage (shieldIGC.cpp:140-195) decides how much
            // leaks to the hull; otherwise the no-shield branch (shipIGC.cpp:1287-1291)
            // routes ALL damage through — the ship's existing pre-shield
            // behavior, unchanged.
            var shieldType = MountedShieldType();
            // NG2 — any damage to a shield that is not already down flares, whether or not it
            // breaks through (shieldIGC.cpp:145-171); collisions carry c_dmgidNoFlare.
            if (shieldType is not null && (type & BlastDamage.NoFlare) == 0
                && amount * DamageConstant(type, shieldType.DefenseType) > 0f && _shieldFraction > ShieldDownFraction)
                Mission?.Site.ShieldFlareEvent(this, position2 - position1);
            leakage = shieldType is not null
                ? ApplyShieldDamage(type, amount, EffectiveMaxShieldStrength(shieldType), shieldType.DefenseType)
                : amount;

            float oldFraction = _fraction;
            if (leakage > 0.0f)
            {
                leakage *= dtmArmor;
                _fraction -= leakage / maxHP;
                dr = DamageResult.HullDamage;

                // P1166 — port-only seam. Before the death event, so the host still sees the hull that was hit.
                float hullLost = oldFraction - Math.Max(0f, _fraction);
                if (hullLost > 0f)
                    Mission?.Site.HullDamagedEvent(now, this, launcher, hit.GunPartId, hullLost);

                // MA-045 — ruleset modern-1. A shield that was up when the hit landed is an ellipse, not the hull
                // (shieldIGC.h:126-147), so a hit that breaks it has no place either.
                if (Mission?.PartDamage is { } partRules && hullLost > 0f && _fraction > 0f && hitKind is HitKind.Gun or HitKind.Missile
                    && (shieldType is null || skillShieldBefore <= ShieldDownFraction))
                    DamagePartAt(partRules, contact, hullLost, now);
            }

            // MA043 — before the damage and kill events, which may replace this hull with a pod.
            if (hitLog is not null && amount > 0f)
                RecordHitLocation(hitLog, now, hit with { Kind = hitKind, DamageType = type }, contact, launcher,
                    amount, shieldType, skillShieldBefore, oldFraction * maxHP, leakage);

            if (_fraction > 0.0f)
            {
                Mission?.Site.DamageShipEvent(now, this, launcher, type, amount, leakage, position1, position2);
            }
            else
            {
                _fraction = 0.0f;
                PendingTreasureOffer = null;
                if (oldFraction > 0.0f)   // Only send the death message once (shipIGC.cpp:1317)
                {
                    // P549 — native shipIGC.cpp:1319-1331: the kill is credited
                    // to the launcher that dealt the MOST total damage (the
                    // DamageTrack's first, highest-sorted bucket), falling back to
                    // the final hitter only when there is no track or its top
                    // dealer left this mission. Not the last hitter.
                    Model? credit = launcher;
                    if (_damageTrack is { } dt && dt.TopDealer is { } top)
                    {
                        if (top is Ship topShip && ReferenceEquals(topShip.Mission, Mission))
                            credit = top;
                    }
                    RecordSkillDamage();
                    if (credit is Ship creditedShip) Mission?.Skills?.Record(creditedShip.SideId, ShowcaseSkill.ShipKills);
                    KillingHit = hit with
                    {
                        Kind = hitKind,
                        DamageType = type, Time = now,
                    };
                    using (Allegiance.Core.Profiling.TickProfiler.Enter("combat.killEject"))
                        Mission?.Site.KillShipEvent(now, this, credit, amount, position1, position2);
                    dr = DamageResult.Killed;
                }
            }
        }

        RecordSkillDamage();
        return dr;
    }

    /// <summary>MA043 — describe one finished hit to the developer log. Reads state only.</summary>
    private void RecordHitLocation(HitLocationRecorder log, double now, HitSource source, HitContact contact,
        Model? launcher, float amount, DataPartTypeIGC.Shield? shield, float shieldBefore, float hullBefore, float hullLeakage)
    {
        // Native swaps the ship to its shield ellipse above this fraction (shieldIGC.h:129-143), so
        // a hit that starts there has no hull part, even when it breaks the shield and leaks.
        bool shieldUp = shield is not null && shieldBefore > ShieldDownFraction;
        float shieldDamage = shieldUp
            ? Math.Min(shieldBefore - ShieldDownFraction, amount * DamageConstant(source.DamageType, shield!.DefenseType)
                / EffectiveMaxShieldStrength(shield)) * EffectiveMaxShieldStrength(shield)
            : 0f;
        log.Record(this, launcher, now, source, contact, shieldUp, amount, shieldDamage, Math.Min(hullBefore, hullLeakage),
            killed: hullBefore > 0f && _fraction <= 0f);
    }

    /// <summary>
    /// <c>CstationIGC::RepairAndRefuel</c> (<c>stationIGC.cpp:449-489</c>) — the
    /// instant full-restore a ship gets when it <b>launches</b> from a station,
    /// ported faithfully. Native calls it in <c>FedSrvSiteBase::ChangeStation</c>'s
    /// undock branch (<c>FedSrv.CPP:13189-13191</c>): <c>pstationNew == NULL</c>
    /// i.e. at LAUNCH, not the moment of docking — so a docked-but-not-yet-
    /// relaunched ship keeps whatever damage it came in with, and the restore is
    /// complete the instant it flies again. It is <b>instant</b> by nature (a
    /// flat set-to-full, not a gradual repair-over-time).
    /// <para>Steps, exactly matching native, with the port's honest deviations
    /// stated:</para>
    /// <list type="number">
    /// <item><b>Fully mount every part</b> — <c>SetMountedFraction(1.0f)</c> on
    /// each (native <c>stationIGC.cpp:453-456</c>). The wire <c>fractionMounted</c>
    /// byte is rewritten to 255 (= <c>BytePercentage</c> 1.0, <c>_Utility/
    /// Utility.h:1311-1327</c>), the same list-entry-replacement idiom
    /// <see cref="SetPartAmount"/> uses.</item>
    /// <item><b>Hull → 1.0</b> — <c>SetFraction(1.0f)</c>
    /// (<c>stationIGC.cpp:457-460</c>), but <b>only if the station type carries
    /// the <c>c_sabmRepair</c> capability</b> (<see cref="DataStationTypeIGC.SabmRepair"/>).</item>
    /// <item><b>Shield → 1.0</b> — unconditional, if a shield is mounted
    /// (<c>stationIGC.cpp:461-465</c>).</item>
    /// <item><b>Afterburner deactivated</b> (<c>stationIGC.cpp:474-478</c>) —
    /// clears the runtime activation and power ramp.</item>
    /// <item><b>Ammo + fuel → max</b> (<c>stationIGC.cpp:470-485</c>), but only
    /// if the station type carries the <c>c_sabmReload</c> capability
    /// (<see cref="DataStationTypeIGC.SabmReload"/>). <see cref="Ammo"/> →
    /// <see cref="DataHullTypeIGC.MaxAmmo"/>; every mounted pack's
    /// <c>Amount</c> → maxAmmo (ammo pack) / maxFuel (fuel pack), per
    /// <c>ppack-&gt;SetAmount(...)</c>. The runtime <see cref="Fuel"/>
    /// pool is refilled through <see cref="SetFuel"/>.</item>
    /// <item><b>Energy → max</b> — <c>SetEnergy(pht-&gt;GetMaxEnergy())</c>,
    /// unconditional (<c>stationIGC.cpp:487-488</c>).</item>
    /// </list>
    /// Invoked by the server's shared undock core (<c>Server.UndockShipState</c>)
    /// with the <b>docked</b> station's type resolved from the mission core —
    /// the station the ship is launching from, exactly native's
    /// <c>pstationOld-&gt;RepairAndRefuel(pship)</c>.
    /// </summary>
    public void RepairAndRefuel(DataStationTypeIGC stationType)
    {
        // 1. Fully mount every part (SetMountedFraction(1.0f), stationIGC.cpp:453-456).
        const byte fullyMounted = ExpandedPartData.FullyMounted; // BytePercentage(1) == 240
        for (int i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            if (p.MountedFraction < 1f)
                _parts[i] = WithFraction(p, fullyMounted);
        }

        // 2. Hull → 1.0, gated on the station's c_sabmRepair capability.
        if (stationType.HasCapability(DataStationTypeIGC.SabmRepair))
            SetFraction(1.0f);

        // 3. Shield → 1.0, unconditional if a shield is mounted.
        if (_parts.Any(p => p.EquipmentType == EquipmentType.Shield))
            _shieldFraction = 1.0f;

        // 4. stationIGC.cpp:474-478 — resupply clears the active power ramp.
        DeactivateAfterburner();

        // 5. Ammo + fuel → max, gated on the station's c_sabmReload capability.
        if (stationType.HasCapability(DataStationTypeIGC.SabmReload))
        {
            short maxAmmo = _hull.MaxAmmo;
            short maxFuel = (short)_hull.MaxFuel;      // short(GetMaxFuel()), stationIGC.cpp:473

            Ammo = maxAmmo;                            // SetAmmo(maxAmmo)
            SetFuel(maxFuel);                          // SetFuel(maxFuel), stationIGC.cpp:474 (P412 real)

            // ppack->SetAmount(packType == c_packAmmo ? maxAmmo : maxFuel) on
            // every mounted pack (stationIGC.cpp:476-483).
            for (int i = 0; i < _parts.Count; i++)
            {
                var p = _parts[i];
                if (p.Type.Type is DataPartTypeIGC.Pack pk)
                {
                    short full = pk.PackType == cPackAmmo ? maxAmmo : maxFuel;
                    if (p.Amount != full) { _parts[i] = WithAmount(p, full); BumpLoadout(); }
                }
            }
        }

        // 6. Energy → max, unconditional (SetEnergy(GetMaxEnergy()), stationIGC.cpp:487-488 —
        //    the GA-scaled ceiling via EffectiveMaxEnergy()).
        Energy = EffectiveMaxEnergy();
    }

    /// (<c>shipIGC.cpp:1233</c>): the decoded damage matrix
    /// <c>DamageConstants[dmgid][defid]</c>. Returns 1.0 (neutral) when the
    /// ship has no mission (unplaced) or the indexes lie outside the 20×20
    /// matrix, so a stray damage type can never amplify/dilute a hit into
    /// nonsense. Not a hardcoded constant — it is data-driven from
    /// <see cref="DataConstantsIGC"/>.
    /// </summary>
    private float DamageConstant(byte type, byte defenseType)
    {
        var core = Mission?.Core;
        if (core is null) return 1.0f;
        var dm = core.Constants.DamageConstants;
        int dmg = type & BlastDamage.Mask, def = defenseType; // missionigc.h:155
        if (dmg < 0 || dmg >= DataConstantsIGC.DmgidMax || def < 0 || def >= DataConstantsIGC.DefidMax)
            return 1.0f;
        return MathF.Max(dm[dmg][def], 0.0f);
    }

    /// <summary>The hull's own <see cref="DamageConstant(byte,byte)"/> for the
    /// ship's hull defense type — the C++ <c>GetDamageConstant(type, hull
    /// defenseType)</c> (<c>shipIGC.cpp:1233</c>) computed once per hit.</summary>
    private float DamageConstant(byte type) => DamageConstant(type, _hull.DefenseType);

    /// <summary>The mounted shield's decoded type, or <c>null</c> when the ship
    /// carries no <see cref="EquipmentType.Shield"/> part. The single shared
    /// shield-detection seam used by BOTH <see cref="ReceiveDamage"/> (absorption)
    /// and <see cref="UpdateShield"/> (regeneration) so the two never disagree
    /// on what counts as "a shield is mounted". Matches native's single-slotted
    /// <c>m_mountedOthers[ET_Shield]</c> lookup (P87 §2.5): the first mounted
    /// <c>EquipmentType.Shield</c> part in <c>_parts</c>.</summary>
    private DataPartTypeIGC.Shield? MountedShieldType()
    {
        var shieldPart = _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Shield);
        return shieldPart is { MountedFraction: >= 1f } ? shieldPart.Type.Type as DataPartTypeIGC.Shield : null;
    }

    /// <summary>P389 — the mounted shield's per-tick regeneration, the port of
    /// <c>CshieldIGC::Update</c>'s regen line (<c>shieldIGC.cpp:88</c>):
    /// <c>SetFraction(m_fraction + GetRegeneration() * dt / GetMaxStrength())</c>,
    /// clamped to [0,1] by <c>SetFraction</c> (<c>shieldIGC.h:126-147</c>).
    /// <c>GetRegeneration()</c> = <c>rateRegen · c_gaShieldRegenerationShip</c>
    /// and <c>GetMaxStrength()</c> = <c>maxStrength · c_gaMaxShieldShip</c>
    /// (<c>shieldIGC.h:106-117</c>). Both side-global-attribute terms are
    /// applied via <see cref="EffectiveShieldRegen"/> /
    /// <see cref="EffectiveMaxShieldStrength"/> (P467b), which read this ship's
    /// side GA (identity when sideless); the fraction gain below is
    /// <c>GetRegeneration()·dt/GetMaxStrength()</c> exactly.
    /// <para>CRITICAL SEMANTIC (faithful): regeneration is <b>unconditional</b>
    /// every tick — it is NOT gated on the <c>c_fcidDownedShield</c> (0.1)
    /// threshold. That threshold only gates <i>absorption</i> in
    /// <c>ApplyDamage</c> (a down shield lets damage straight through); regen
    /// climbs from any fraction including 0.0 with no special-casing. Called from
    /// <see cref="OnUpdate"/> like <c>CshipIGC::Update</c> calls its mounted
    /// parts' <c>Update</c>, alongside the cloak sim. No per-tick log: the
    /// port's regen precedent (<c>Station.Regenerate</c>) is silent.</summary>
    private void UpdateShield(float dt)
    {
        if (_parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Shield && p.MountId == 0)
            // Igc/shieldIGC.cpp:67-79: wait without overwriting a fraction
            // received from the server while local mounting is still behind.
            is { MountedFraction: < 1f }) return;
        if (MountedShieldType() is not { } st) return;
        // shieldIGC.cpp:88: m_fraction += GetRegeneration()*dt/GetMaxStrength();
        // clamped to [0,1] (SetFraction, shieldIGC.h:126-147); the defensive clamp
        // (rather than native's branchy SetFraction) is the same defensive style
        // Station.Regenerate / Asteroid.Regenerate already use.
        _shieldFraction = Math.Clamp(
            _shieldFraction + EffectiveShieldRegen(st) * dt / EffectiveMaxShieldStrength(st), 0f, 1f);
    }

    /// <summary>At or below this fraction the shield is down (<c>c_fcidDownedShield</c>).</summary>
    private float ShieldDownFraction => Mission?.Core.Constants.FloatConstants[5] ?? 0.1f;

    /// <summary>Port of <c>CshieldIGC::ApplyDamage</c> (<c>shieldIGC.cpp:140-195</c>),
    /// the shield's own absorption math. <paramref name="amount"/> is the raw,
    /// un-multiplied incoming damage (the caller passes its unmultiplied
    /// <c>amount</c>, <c>shipIGC.cpp:1285</c>); inside, <c>ApplyDamage</c>
    /// multiplies by the <b>shield's</b> damage constant <c>dtm</c>
    /// (<c>shieldIGC.cpp:145-146</c>), does its absorption in armor-multiplied
    /// units, then divides back out by <c>dtm</c> (<c>shieldIGC.cpp:163,182</c>)
    /// so the caller's own <c>leakage *= dtmArmor</c> (<c>shipIGC.cpp:1297</c>)
    /// re-applies the <b>hull's</b> constant exactly once. That multiplication
    /// order is the crux: the shield's <c>dtm</c> cancels inside, the hull's
    /// <c>dtmArmor</c> stays outside. The <paramref name="maxStrength"/> the
    /// caller supplies is the GA-scaled effective max strength (P467b —
    /// <c>shieldIGC.h:112-117</c>: <c>maxStrength · c_gaMaxShieldShip</c>), so
    /// absorption capacity rises with the side's research just as it does in
    /// native.</summary>
    private float ApplyShieldDamage(byte type, float amount, float maxStrength, byte defenseType)
    {
        float dtm = DamageConstant(type, defenseType);   // shieldIGC.cpp:145 (the SHIELD's defense type, not the hull's)
        amount *= dtm;                                    // shieldIGC.cpp:146

        float leakage;
        if (amount > 0.0f)
        {
            float absorbed = amount / maxStrength;        // shieldIGC.cpp:155-156
            float down = ShieldDownFraction;               // shieldIGC.cpp:158

            if (_shieldFraction <= down)                   // shieldIGC.cpp:160-164
            {
                // Previously knocked down (fraction ≤ 0.1): the shield absorbs
                // nothing, all damage leaks. amount/dt un-multiplies the armor
                // the shield applied internally, returning the original raw
                // amount — so the caller re-applies the hull's dtmArmor exactly
                // once, byte-for-byte the same as the no-shield path. This is
                // the "as if unshielded" behaviour tests must assert.
                leakage = amount / dtm;
            }
            else
            {
                float useful = _shieldFraction - down;     // shieldIGC.cpp:167
                if (absorbed <= useful)                    // shieldIGC.cpp:173-177
                    leakage = 0.0f;                        // shield is strong enough to stop the entire hit
                else                                       // shieldIGC.cpp:178-187
                    leakage = (absorbed - useful) * maxStrength / dtm;
            }

            // CshieldIGC::SetFraction (shieldIGC.h:126-147): subtract the
            // absorbed fraction and clamp to [0,1]. (The hit-shape toggle —
            // SetShape ellipse↔convex — is native collision/rendering
            // bookkeeping with no analogue in this port; skipped.)
            _shieldFraction = Math.Clamp(_shieldFraction - absorbed, 0f, 1f);
        }
        else
            leakage = 0.0f;                                // shieldIGC.cpp:191-192

        return leakage;
    }


    /// <summary>Copies the turn rates into <paramref name="dest"/> and returns it (avoids exposing the backing array for mutation at a distance).</summary>
    public float[] GetTurnRates(float[] dest)
    {
        Array.Copy(_turnRates, dest, 3);
        return dest;
    }

    /// <summary>
    /// Advance the ship's kinematics from <paramref name="timeStart"/> to
    /// <paramref name="timeStop"/> given the current controls — the port of
    /// <c>CshipIGC::ExecuteShipMove(timeStart, timeStop, &amp;vel, &amp;ori)</c>
    /// (<c>shipIGC.cpp:2852-3054</c>). Mutates <see cref="Velocity"/> and
    /// <see cref="Orientation"/>. <b>Does not move <see cref="Position"/></b> —
    /// the C++ does not either; integrating <c>Δposition = velocity·ΔT</c> is
    /// the mission/cluster slice.
    /// </summary>
    /// <param name="timeStart">Start instant (seconds).</param>
    /// <param name="timeStop">End instant (seconds); must exceed <paramref name="timeStart"/> (the C++ <c>assert(dT &gt; 0)</c>).</param>
    public void ExecuteMove(double timeStart, double timeStop)
    {
        if (!(timeStop > timeStart))
            throw new ArgumentOutOfRangeException(nameof(timeStop), "ExecuteMove requires timeStop > timeStart");

        // P448a — this port of ExecuteShipMove is now a thin delegate to the
        // pure <see cref="ShipKinematics.Step"/> (same file-of-record: the
        // one-source-of-truth flight integrator the client dead-reckoner also
        // reuses). The effective GA-scaled hull stats are computed HERE (the
        // delegate takes already-effective numbers) so the delegation is
        // behaviour-identical to the previous inline body — verified by the
        // golden ShipKinematics equivalence tests. Ripcording pins everything
        // (ramp + engine thrust) via the input flag, matching the two
        // `if (_ripcordModel is null)` guards in the native.
        float dT = (float)(timeStop - timeStart);
        UpdateAfterburner(dT, useFuel: false); // shipIGC.cpp:2950: ramp before this step
        var kin = BuildKinematicsInputs();

        Vector3 velocity = Velocity;
        ShipKinematics.Step(in kin, ref velocity, _orientation, _turnRates, dT);
        Velocity = velocity;
    }

    /// <summary>P655 movement envelope. Cruise drag/thrust and afterburner boost
    /// use the same effective inputs as ExecuteMove (Igc/shipIGC.cpp:2922-2957).
    /// The 10% margin covers discrete integration and wire quantisation. Server
    /// collision/launch impulses are accounted for separately by the caller.</summary>
    public float MovementSpeedLimit()
    {
        float thrust = EffectiveThrust();
        float boost = _mountedAfterburner is { FractionMounted: >= ExpandedPartData.FullyMounted, Type.Type: DataPartTypeIGC.Afterburner ab }
            && (((StateM & ShipControlState.AfterburnerButton) != 0 && Fuel > 0f)
                || _afterburnerPower > 0f)
            ? ab.MaxThrust * SideGlobalAttributes().Get(GlobalAttributeSet.Thrust) : 0f;
        float ratio = thrust > 0 ? boost / thrust : 0;
        float engines = PartDamage?.SpeedShare(LastUpdate) ?? 1f;   // MA-045
        return MathF.Max(0, EffectiveMaxSpeed()) * (engines + MathF.Max(0, ratio)) * 1.1f + 1f;
    }

    /// <summary>
    /// Build the shared effective flight inputs used by ExecuteMove and
    /// CalculateShipPose. The golden ShipKinematics equivalence tests pin
    /// identity with the original inline construction.
    /// </summary>
    private ShipKinematics.Inputs BuildKinematicsInputs()
    {
        float abThrust = 0f;
        if (_mountedAfterburner is { Type.Type: DataPartTypeIGC.Afterburner ab })
            abThrust = ab.MaxThrust * SideGlobalAttributes().Get(GlobalAttributeSet.Thrust); // afterburnerIGC.h:113-116

        return new ShipKinematics.Inputs(
            Controls: Controls,
            StateM: StateM,
            Thrust: EffectiveThrust(),                        // shipIGC.cpp:2863 — GA-scaled
            MaxSpeed: EffectiveMaxSpeed(),                    // shipIGC.cpp:2922 — GA-scaled
            Mass: Mass,                                       // GetMass(); hull mass (Ship.cs:174)
            SideMultiplier: _hull.SideMultiplier,
            BackMultiplier: _hull.BackMultiplier,
            MaxTurnRateYaw: EffectiveMaxTurnRate(ControlData.AxisYaw),
            MaxTurnRatePitch: EffectiveMaxTurnRate(ControlData.AxisPitch),
            MaxTurnRateRoll: EffectiveMaxTurnRate(ControlData.AxisRoll),
            TurnTorqueYaw: EffectiveTurnTorque(ControlData.AxisYaw),
            TurnTorquePitch: EffectiveTurnTorque(ControlData.AxisPitch),
            TurnTorqueRoll: EffectiveTurnTorque(ControlData.AxisRoll),
            AfterburnerMaxThrust: abThrust,
            AfterburnerPower: _afterburnerPower,
            Ripcording: _ripcordModel is not null,
            EngineShare: EngineShare);                        // MA-045: 1 without the ruleset
    }

    /// <summary>
    /// P507 — the port of native <c>CshipIGC::CalculateShip</c>
    /// (<c>shipIGC.cpp:3244-3297</c>), the flight-model replay the server uses to
    /// advance a client-reported pose to its own "now" inside
    /// <c>ProcessShipUpdate</c>. Given the client's claimed
    /// <paramref name="position"/>/<paramref name="velocity"/>/
    /// <paramref name="orientation"/> and the client-reported turn rates (in
    /// <paramref name="turnRates"/>, a caller-owned 3-element array mutated in
    /// place), advance them by <paramref name="deltaT"/> seconds using the same
    /// <see cref="ShipKinematics"/> flight step the server tick simulates (not a
    /// second integrator), chunked so no step exceeds <see cref="Mission.TimeIncrement"/>.
    /// Like the P448a client dead-reckoner (which is the same native routine),
    /// the <c>deltaT ≤ 0</c> branch backs the pose out linearly with the turn
    /// rates (<c>shipIGC.cpp:3249-3266</c>). Mutates the passed-in pose in place.
    /// </summary>
    public void CalculateShipPose(float deltaT, ref Vector3 position, ref Vector3 velocity, Orientation orientation, float[] turnRates)
    {
        if (deltaT <= 0f)
        {
            position += velocity * deltaT;
            orientation.Roll(-turnRates[ControlData.AxisRoll] * deltaT);
            orientation.Pitch(turnRates[ControlData.AxisPitch] * deltaT);
            orientation.Yaw(-turnRates[ControlData.AxisYaw] * deltaT);
            orientation.Renormalize();
            return;
        }

        int n = 1 + (int)(deltaT / Mission.TimeIncrement);
        float elapsed = 0f;
        for (int i = 1; i <= n; i++)
        {
            float next = deltaT * (i / (float)n);
            float dt = next - elapsed;
            UpdateAfterburner(dt, useFuel: false); // shipIGC.cpp:3244-3297 calls ExecuteShipMove
            var kin = BuildKinematicsInputs();
            ShipKinematics.Step(in kin, ref velocity, orientation, turnRates, dt);
            position += velocity * dt;
            elapsed = next;
        }
    }

    /// <summary>P788c: validate a server-flown scripted echo with the same
    /// native replay (shipIGC.cpp:3244-3297), retaining its authoritative
    /// afterburner ramp. The existing five-argument flight API is unchanged.</summary>
    public void CalculateShipPose(float deltaT, ref Vector3 position, ref Vector3 velocity,
        Orientation orientation, float[] turnRates, bool preserveAfterburner)
    {
        if (!preserveAfterburner)
        {
            CalculateShipPose(deltaT, ref position, ref velocity, orientation, turnRates);
            return;
        }
        bool active = _afterburnerActive;
        float power = _afterburnerPower;
        try { CalculateShipPose(deltaT, ref position, ref velocity, orientation, turnRates); }
        finally { _afterburnerActive = active; _afterburnerPower = power; }
    }

    /// <summary>
    /// <c>CshipIGC::ExecuteTurretMove(timeStart, timeStop, &amp;pOrientation)</c>
    /// (<c>shipIGC.cpp:1618-1702</c>): advance the gunner's facing from
    /// <paramref name="timeStart"/> to <paramref name="timeStop"/> according to
    /// <em>this</em> ship's controls/turn-rates, writing the result into
    /// <paramref name="pOrientation"/> in place (the native signature takes the
    /// orientation by pointer and mutates it — this is a real turret-gunner
    /// move, not a full ship move). The gunner never translates, only turns.
    /// <list type="bullet">
    /// <item>Controls constrained to a sphere (not a box), exactly as
    /// <c>ExecuteShipMove</c> does (<c>shipIGC.cpp:1627-1634</c>).</item>
    /// <item>Slew rate scales with throttle between 7.5° and 75°/s
    /// (<c>c_minRate</c>/<c>c_maxRate</c>, <c>shipIGC.cpp:1640-1643</c>).</item>
    /// <item>Turn rates set outright (not ramped) to
    /// <c>controls·l·slewVelocity</c> (<c>shipIGC.cpp:1645-1646</c>).</item>
    /// <item>The turret-limit clamp block (hardpoint <c>minDot</c>) is
    /// <c>/* commented out */</c> in the native (<c>shipIGC.cpp:1656-1697</c>),
    /// leaving only the re-normalize — reproduced here (the turret limit is
    /// native-cosmetic and its mesh data is absent in this headless port).</item>
    /// </list>
    /// Called from both real sites native has: (1) the
    /// <c>ACTIVE_TURRET_UPDATE(99)</c> snapshot catch-up
    /// (<c>shipIGC.cpp:3333-3338,3378-3383</c>) and (2) the carrier ship's own
    /// per-tick prediction (<c>shipIGC.cpp:316-339</c>) — they share this one
    /// implementation, never duplicating the math.
    /// </summary>
    /// <param name="timeStart">Start instant (seconds).</param>
    /// <param name="timeStop">End instant (seconds); native allows turret time
    /// to run forwards <em>or</em> backwards, so no <c>timeStop &gt; timeStart</c>
    /// assertion here.</param>
    /// <param name="pOrientation">The orientation to integrate in place — the
    /// gunner's current facing on entry, the predicted facing on exit. Mutated
    /// (yaw/pitch/roll applied, then re-orthonormalized).</param>
    public void ExecuteTurretMove(double timeStart, double timeStop, Orientation pOrientation)
    {
        float dT = (float)(timeStop - timeStart);

        // Constrain desired yaw/pitch/roll to a circle, not a box
        // (shipIGC.cpp:1627-1634).
        float l = Controls.Yaw * Controls.Yaw
                + Controls.Pitch * Controls.Pitch
                + Controls.Roll * Controls.Roll;
        l = l > 1f ? 1f / MathF.Sqrt(l) : 1f;

        // Slew velocity scales with throttle (shipIGC.cpp:1640-1643).
        const float cMinRate = 7.5f * MathF.PI / 180.0f;
        const float cMaxRate = 75.0f * MathF.PI / 180.0f;
        float slewVelocity = (cMinRate + 0.5f * (cMaxRate - cMinRate))
                           + (0.5f * (cMaxRate - cMinRate)) * Controls.Throttle;

        for (int i = 0; i < 3; i++)
            _turnRates[i] = Controls.TurnAxis(i) * l * slewVelocity;

        pOrientation.Yaw(_turnRates[ControlData.AxisYaw] * dT);
        pOrientation.Pitch(-_turnRates[ControlData.AxisPitch] * dT);
        pOrientation.Roll(_turnRates[ControlData.AxisRoll] * dT);
        pOrientation.Renormalize();
    }

    /// <summary>P155 — arrival radius (units). Inside this distance from the
    /// autopilot target the ship holds <c>Throttle = -1</c> (kill throttle),
    /// decelerating to settle near the target instead of thrusting onward. A
    /// fixed reasonable margin (well below every spawn-target separation the
    /// P155 tests exercise, and large relative to a station's footprint); it is
    /// a simplified arrival heuristic, <b>not</b> native's closed-form braking
    /// solve — see NPC_AUTOPILOT_P155.md.</summary>
    private const float AutopilotArrivalRadius = 60f;

    /// <summary>P155 — brake-start distance (units). While the ship is farther
    /// than this from the target it commands full forward throttle
    /// (<c>+1</c>); between here and <see cref="AutopilotArrivalRadius"/> the
    /// throttle ramps linearly from <c>+1</c> down to <c>-1</c>, so the ship
    /// begins shedding speed well before arrival rather than slamming the
    /// brakes at the last instant (which would overshoot and oscillate). Chosen
    /// generously relative to typical hull cruise speeds for a smooth settle.
    /// Same accepted-simplification caveat as the arrival radius.</summary>
    private const float AutopilotBrakeStartDistance = 420f;

    /// <summary>P168 — distance (units) from the ship's current position to the
    /// temporary "away" goal point produced when an imminent collision is
    /// detected. Native's <c>Dodge</c> emits raw strafe-thrust buttons; this
    /// port has no strafe physics, so (per the arc's established strategy) the
    /// avoidance vector is turned into a plain world-space goal point fed to the
    /// same <see cref="SteerToward"/> primitive every other goal uses. Chosen
    /// just past <see cref="AutopilotBrakeStartDistance"/> so the escape target
    /// sits at the top of the throttle ramp (full forward once the nose aligns)
    /// — a firm, unambiguous "break away" cue rather than a timid nearby point.
    /// The distance itself is immaterial to correctness (only the <em>direction</em>
    /// away from the threat matters); the value is a convenient magnitude.</summary>
    private const float DodgeGoalDistance = 520f;

    /// <summary>P168 — fallback imminence horizon (seconds) used only when the
    /// hull reports a non-positive acceleration (<c>Thrust / Mass</c> ≤ 0), which
    /// would make native's acceleration-based default threshold degenerate. The
    /// default threshold is native's <c>t² ≤ 4·r/acceleration</c>
    /// (<c>common.cpp:1749-1751</c>); this constant stands in for that formula
    /// only in the degenerate case, so the check can never divide by zero.</summary>
    private const float DodgeFallbackTMax = 3f;

    /// <summary>P155 — turn gain for the proportional face-toward law. The turn
    /// command is the target-relative rotation axis (forward × directionToTarget,
    /// continuous even when the target is astern) expressed in ship-local space,
    /// scaled by this gain and clamped to <c>[−1,1]</c>: a target ~30° off the
    /// nose drives a full turn command, smaller offsets a gentler proportional
    /// one. Aggressiveness is additionally limited for free by the hull's real
    /// <c>TurnTorques</c> (the manoeuvre ramp at <c>Ship.cs:1790-1804</c>).</summary>
    private const float AutopilotTurnGain = 2.0f;

    // Existing engagement standoff; the native lead/turn/fire law lives below.
    private const float WingmanMaxEngagementStandoff = 350f;
    private const float WingmanShootSkill = 0.75f; // Igc/shipIGC.cpp:2359

    // P166 — the native c_cidDefend re-evaluation thresholds, ported with their
    // exact native values (Igc/shipIGC.cpp:2373-2407). Distance in world units,
    // speeds in u/s. WingmanDefendAbandonDistance/EvaluateDistance govern when a
    // defending Wingman gives up the chase and returns to its charge;
    // WingmanDefendScanRadius + WingmanDefendSwitchMargin drive the "switch to a
    // closer threat near the charge" search; WingmanDefendAbandonRunawaySpeed is
    // the "just running away" threshold (only −30 belongs to the defend block —
    // the −20/−50 the brief loosely groups with it are the EXCLUDED relative-
    // speed maneuvering of the larger combat block, shipIGC.cpp:2494-2502, not
    // the defend logic, so only −30 is ported here).
    private const float WingmanDefendAbandonDistance = 3500f;       // shipIGC.cpp:2380
    private const float WingmanDefendEvaluateDistance = 2200f;      // shipIGC.cpp:2382
    private const float WingmanDefendScanRadius = 2500f;            // shipIGC.cpp:2383
    private const float WingmanDefendSwitchMargin = 1000f;          // shipIGC.cpp:2385
    private const float WingmanDefendAbandonRunawaySpeed = -30f;    // shipIGC.cpp:2395
    private const float WingmanDefendAcquireRadius = 1500f;         // shipIGC.cpp:2689 (the c_cidDefend plan-slot scan)

    // P171 — native's Wingman relative-speed range maintenance (band 1 of the
    // closing/maneuvering block, Igc/shipIGC.cpp:2492-2512). relativeSpeed is
    // positive when CLOSING (ownDirSpeed − targetDirSpeed, shipIGC.cpp:2479-
    // 2481): beyond +WingmanClosingSpeedThreshold the Wingman backs off
    // (backwardButtonIGC → Throttle −1, :2499-2502); below −threshold it
    // presses in (forwardButtonIGC → Throttle +1, :2494-2498); in between it
    // matches the target's along-forward speed via the graduated throttle
    // formula (:2507-2509). Only this single in-the-heat band is ported
    // (Stage-1 reduction): the approach / long-range / give-up-re-target bands
    // and the afterburner / criticalMovement outputs are explicitly deferred.
    // Named+cited following the WingmanFireFacingCosine precedent (P162).
    private const float WingmanClosingSpeedThreshold = 20f;         // shipIGC.cpp:2494,2499 (±20)

    // P157 — transition-guarded logging for the cross-cluster autopilot leg
    // (<see cref="CrossClusterWarpGoal"/>). ApplyNpcAutopilot runs every tick,
    // so each of these is a one-shot per episode: they log the departure toward
    // a warp and the no-path stand-by exactly once each (and re-arm the other),
    // preventing a 20 Hz log flood while still surfacing every distinct outcome
    // a sustained journey or a permanently-unreachable target produces.
    private bool _npcCrossClusterDepartureLogged;
    private bool _npcCrossClusterNoPathLogged;

    // P324 (M8) — NPC cross-cluster pathfinding cache. ApplyNpcAutopilot re-runs
    // a warp-graph BFS every tick per NPC to resolve (a) the next-warp steering
    // goal (CrossClusterWarpGoal → Sector.FindPathToward) and (b) the ripcord
    // anchor cluster (TryRipcordOrDefer → FindRipcordAnchorCluster). Both depend
    // only on the ship's CURRENT sector id and the TARGET cluster id — both
    // stable between the NPC's warps, and the warp graph is static per mission —
    // so each result is cached and re-resolved only when that (sector, target)
    // key changes: a new target (mining→selling switch, a different
    // station/asteroid) or the ship warping to a new sector (the key's sector
    // half changes, which is exactly the re-path-after-warp the P157 comment
    // relied on). A station changing sides (capture) is the only stale risk for
    // the ripcord half: downstream RequestRipcord re-validates the anchor, and a
    // stale miss merely forfeits a ripcord shortcut (the caller falls through to
    // the warp leg), so reaching the real destination is preserved.
    // P923 extends ONLY the warp-goal cache with the ship's visibility view;
    // discovery invalidation is shared with native travel in Ship.WarpNavigation.cs.
    private long _npcNavKey = long.MinValue;         // (shipSector.Id, targetClusterId) → warp-goal
    private bool _npcNavCached;                      // whether _npcCachedWarpGoal is a valid cached entry (incl. null = unreachable)
    private long _npcNavViewVersion;
    private Vector3? _npcCachedWarpGoal;             // cached steering goal world position (null when unreachable)
    private int _npcCachedWarpGoalWarpId = -1;       // P591c: the warp id behind _npcCachedWarpGoal (for IntendedNextWarpId on the cached path)
    private long _npcRipcordKey = long.MinValue;     // (shipSector.Id, target.Id) → ripcord anchor
    private bool _npcRipcordCached;                  // whether _npcCachedRipcordAnchor is a valid cached entry
    private Sector? _npcCachedRipcordAnchor;         // cached FindRipcordAnchorCluster result (null = none)

    private static long NavKey(short fromSectorId, short targetClusterId) =>
        ((long)fromSectorId << 16) | (ushort)targetClusterId;

    // P318 — transition guard for the per-tick NPC "standing by" decision lines
    // (DecideMiningOrSelling / DecideLayerDefaultOrder / DecideWingmanDefaultOrder /
    // DecideBuilderDefaultOrder). The decision cycle runs every tick for an idle,
    // undocked NPC, so an unresolvable condition (no rock, no station, no enemy,
    // no builder target) would otherwise log once per tick at 20 Hz. Log only on
    // ENTERING the stuck state; re-arm when the ship becomes productive again.
    private bool _npcStuckLogged;

    /// <summary>P528b — the asteroid a Miner is pulling away from after its bag
    /// filled. The miner cycle clears <see cref="MiningAsteroidTarget"/> the moment
    /// the bag is full (so the sell leg can decide), but the P168 dodge scan
    /// exempts <see cref="MiningAsteroidTarget"/> from its obstacle set — so once
    /// cleared, the (usually huge) rock the ship is parked against becomes an
    /// "imminent collision" and <see cref="TryComputeDodgeGoal"/> overrides the
    /// sell-leg cross-cluster steering every tick, trapping a full miner in a
    /// perpetual dodge orbit around its rock (never warping home to sell). This
    /// remembers that rock so the dodge scan keeps ignoring it until the ship has
    /// visibly departed (moved well clear, or warped/docked), restoring the
    /// mining→full→sell→warp flow. Released by <see cref="UpdateMineDeparture"/>.</summary>
    private Asteroid? _departingMineAsteroid;

    /// <summary>P528b — release <see cref="_departingMineAsteroid"/> once the ship
    /// has clearly left it (moved beyond <c>rock.Radius + hull radius + 300</c>,
    /// or docked — a docked ship has definitely departed). Until then the rock stays
    /// out of the dodge-obstacle set so the full miner can fly out of mining
    /// proximity instead of orbiting it. Cheap no-op when no rock is remembered.</summary>
    private void UpdateMineDeparture()
    {
        if (_departingMineAsteroid is not { } rock) return;
        if (StationId is not null) { _departingMineAsteroid = null; return; }
        if (rock.Data.Position is not { Length: 3 } p) { _departingMineAsteroid = null; return; }
        var center = new Vector3(p[0], p[1], p[2]);
        float myRadius = 0.5f * HullType.Length + 1.0f;
        float clear = rock.Radius + myRadius + 300f;
        if ((center - Position).LengthSquared() > clear * clear)
            _departingMineAsteroid = null;
    }

    /// <summary>P318 — emit a stuck/stand-by line only on the transition into the
    /// stuck state (not every tick it holds). Caller is the per-tick decision
    /// cycle; the productive branches re-arm via <see cref="_npcStuckLogged"/> = false.</summary>
    private void LogNpcStuckOnce(string line)
    {
        if (!_npcStuckLogged)
        {
            ConsoleLog.Write(line);
            _npcStuckLogged = true;
        }
    }

    // P172 — NPC ripcord-as-travel (stage 1): the retry latch mirroring native's
    // m_pclusterRequestRipcord / m_timeRequestRipcord (shipIGC.cpp:4153-4172,
    // 2059-2080). When a friendly ripcord anchor is reachable for the current
    // cross-cluster goal but IsSafeToRipcord() fails, the ripcord is deferred
    // (this tick is NOT spent warp-pathing — the ripcord path owns it) and
    // re-attempted after <see cref="RipcordRetryInterval"/> seconds, rather than
    // falling straight through to P157/158 warp-pathing. Latched because
    // ApplyNpcAutopilot re-evaluates every tick; without the latch the unsafe
    // refusal would just re-fire each tick instead of pacing at native's 5 s.
    private Sector? _npcPendingRipcordTarget;
    private double _npcRipcordRetryAt = double.NegativeInfinity;
    private const double RipcordRetryInterval = 5.0;   // shipIGC.cpp:4166, :2067 ("5.0f")
    // Transition guards for one-shot logging (same pattern as the
    // _npcCrossCluster*Logged pair): exactly one line per distinct outcome.
    private bool _npcRipcordInitiatedLogged;
    private bool _npcRipcordUnsafeLogged;

    /// <summary>
    /// P155 — the simplified same-cluster "face and thrust" autopilot: computes
    /// a <see cref="ControlData"/> that steers an <see cref="IsNpc"/> ship
    /// toward <see cref="PlanTarget"/>'s position and assigns it to
    /// <see cref="Controls"/> <em>before</em> <see cref="ExecuteMove"/> reads it
    /// each tick. Real player ships (<see cref="IsNpc"/> false) return early —
    /// their <see cref="Controls"/> stay exclusively wire-driven.
    /// <para>This is a deliberate radical simplification of native
    /// <c>GotoPlan::SetControls</c> (<c>src/Igc/common.cpp:1830-2000+</c>), a
    /// physics-optimal autopilot deriving braking distance from a closed-form
    /// solution of the ship's own drag differential equation, warp-chasing
    /// across clusters, and dodging. The only physics reused here is the port's
    /// existing throttle-cruise branch of <see cref="ExecuteMove"/>
    /// (<c>Ship.cs:1844-1850</c>) — a plain <c>Controls.Throttle</c> scalar
    /// already converts into real drag-cancelling thrust. The yaw/pitch are
    /// simple proportional turn-toward commands whose rate is naturally limited
    /// by the hull's real <c>TurnTorques</c> via the manoeuvre-ramp block
    /// earlier in <c>ExecuteMove</c> (<c>Ship.cs:1790-1804</c>). Cross-cluster
    /// chasing, <c>FindPath</c>, dodge behaviour and warp waypoints are all out
    /// of scope (same-cluster only).</para>
    /// <para><b>Same-cluster gate.</b> Moves only when <see cref="Sector"/>'s id
    /// (its <c>ClusterId</c>, <c>Sector.cs:33</c>) equals the target's
    /// <c>ClusterId</c>; otherwise does nothing (does not guess) — the same
    /// honest gap this session already established for <c>FindTarget</c>'s
    /// <c>c_ttAnyCluster</c> exclusion.</para>
    /// <para><b>Face.</b> The turn command is the target-relative rotation axis
    /// (forward × directionToTarget) expressed in ship-local space with
    /// <c>Orientation.TimesInverse</c>: its up-component drives yaw, its
    /// right-component drives pitch. Unlike a scalar bearing, this cross-product
    /// signal is continuous through the target-astern case (a dead-behind target
    /// gives ~0, breaking the symmetry to a definite turn as the ship drifts)
    /// rather than flipping between full-left/full-right and stalling the nose.
    /// Signs match how <c>ExecuteMove</c> applies the axes (<c>Yaw(+rate·dT)</c>,
    /// <c>Pitch(−rate·dT)</c>, <c>Ship.cs:1806-1808</c>; this port's left-handed
    /// frame, <c>Orientation.cs:16-35</c>).</para>
    /// <para><b>Thrust.</b> A two-zone distance law, not native's closed-form
    /// braking solve: full forward (<c>+1</c>) while farther than
    /// <see cref="AutopilotBrakeStartDistance"/> and well-aligned, then a
    /// distance+alignment-scaled ramp down to <c>-1</c> (native's "kill
    /// throttle" intent near a goal) across to
    /// <see cref="AutopilotArrivalRadius"/>, holding <c>-1</c> within the
    /// arrival radius so the ship decelerates and settles rather than thrashes.
    /// Power is additionally cut while the nose is far off the target, letting a
    /// slow-turning hull tighten its turn instead of orbiting at full speed —
    /// the "turn then burn" simplification of native's velocity-managed
    /// <c>GotoPlan</c>. An accepted simplification — a drone may overshoot or
    /// wiggle slightly near arrival compared to native's exact stop.</para>
    /// </summary>
    /// <summary>
    /// P403 — issue (or clear) a player-issued "goto" order. Establishing a goto
    /// clears the station <see cref="PlanTarget"/> and every other NPC goal slot
    /// (mutual exclusion, native single <c>c_cmdPlan</c>), and a docked ship refuses
    /// the order (it cannot autopilot while berthed). Passing <c>null</c> cancels an
    /// active goto (control returns to the wire/pilot). Cross-cluster nav + ripcord
    /// caches are re-armed so the new target is resolved afresh, not from a stale key.
    /// </summary>
    public void SetGoto(GotoOrder? order)
    {
        if (order is null && !_updatingPlanWrite && Mission?.IsTraining == true)
            SetCommand(OrderChange.CmdPlan, null, OrderChange.CidNone);
        if (order is { } g)
        {
            if (StationId is not null)
            {
                ConsoleLog.Write($"[goto] ship {Id} (side {SideId}) — goto to sector {g.ClusterId} refused: docked at station {StationId} (cannot autopilot while berthed)");
                return;
            }
            _attackStaticTarget = null;
            _acceptedWingmanAttackTarget = null;
            _wingmanInterruptedGoto = null;
            // Mutual exclusion (native single c_cmdPlan): exactly one active objective.
            PlanTarget = null; PlanCommandId = OrderChange.CidNone;
            BuilderAsteroidTarget = null;
            MiningAsteroidTarget = null; LayerAsteroidTarget = null;
            AttackTarget = null; DefendTarget = null; LayerBuildOrder = null;
            RepairTarget = null; RepairStationTarget = null;
            // Re-arm cross-cluster nav + ripcord caches for the fresh target.
            _npcNavCached = false; _npcRipcordCached = false;
            _npcCrossClusterDepartureLogged = false; _npcCrossClusterNoPathLogged = false;
            _npcRipcordInitiatedLogged = false; _npcRipcordUnsafeLogged = false;
            GotoWaypoint = g;
            ConsoleLog.Write($"[goto] ship {Id} (side {SideId}) — {g.Kind} goto to sector {g.ClusterId} issued (position ({g.Position.X:0},{g.Position.Y:0},{g.Position.Z:0}))");
        }
        else if (GotoWaypoint is { } current)
        {
            ConsoleLog.Write($"[goto] ship {Id} (side {SideId}) — goto to sector {current.ClusterId} cancelled");
            GotoWaypoint = null;
        }
    }

    /// <summary>
    /// P591 — issue (or clear) a Layer-drone build/lay order to a target point
    /// (the port of native's <c>c_cmdPlan == c_cidBuild</c> + waypoint-buoy
    /// assignment for a <c>c_ptLayer</c>, <c>shipIGC.cpp:4050-4110,2810-2828</c>).
    /// Setting an order clears every other NPC goal slot (mutual exclusion,
    /// native's single <c>c_cmdPlan</c>) so the Layer's idle default order does
    /// not park it at a rock instead; passing <c>null</c> cancels it (the Layer
    /// falls back to its idle default order cycle). The actual deployment —
    /// flying here then calling <c>LayExpendable</c> on arrival — is
    /// <see cref="TryPerformLayerLay"/> / <see cref="PerformLayerLay"/>.
    /// </summary>
    public void SetLayerBuild(LayerBuildGoal? goal)
    {
        if (goal is { } g)
        {
            // Mutual exclusion (native single c_cmdPlan): exactly one objective.
            GotoWaypoint = null;
            PlanTarget = null; PlanCommandId = OrderChange.CidNone;
            BuilderAsteroidTarget = null;
            MiningAsteroidTarget = null; LayerAsteroidTarget = null;
            AttackTarget = null; DefendTarget = null; PickupTarget = null;
            RepairTarget = null; RepairStationTarget = null;
            LayerBuildOrder = g;
            _npcNavCached = false; _npcRipcordCached = false;
            ConsoleLog.Write($"[layer] ship {Id} (side {SideId}) — layer BUILD order to sector {g.ClusterId} position ({g.Position.X:0},{g.Position.Y:0},{g.Position.Z:0}) armed (native c_cmdPlan=c_cidBuild, shipIGC.cpp:2810-2828)");
        }
        else if (LayerBuildOrder is { } cur)
        {
            ConsoleLog.Write($"[layer] ship {Id} (side {SideId}) — layer BUILD order to sector {cur.ClusterId} cancelled");
            LayerBuildOrder = null;
        }
    }

    private void ApplyNpcAutopilot(double now)
    {
        if (StationId is not null) return;
        // A real player's controls are wire-only (P155) — UNLESS a player-issued
        // goto is active (P403) or the training host engaged the native autopilot
        // latch (SetAutopilotAction, training/setautopilotaction.cpp:41-43) so the
        // ship flies its station plan home.
        if (!IsNpc && GotoWaypoint is null && !(Autopilot && PlanTarget is not null)) return;
        if (Sector is not { } sector) return;
        if (!_skillAutopilot && Velocity.LengthSquared() > 1 && Mission?.Skills is { } skills)
        {
            skills.Record(SideId, ShowcaseSkill.Autopilot);
            _skillAutopilot = true;
        }
        StateM &= ~ShipControlState.MoveButtonsMask; // recompute this frame's docking RCS

        // P652b: an arrived miner holds its stopped mining position before
        // travel avoidance. Native mining controls precede generic movement
        // (shipIGC.cpp:2249-2260). Letting Dodge accelerate a ready contender
        // near a station drops it from arbitration and lets an enemy collect
        // ore from a rock that is still contested. Departure/retreat plans
        // fail readiness and continue through the ordinary travel path.
        if (IsNpc && MiningAsteroidTarget is { } mine && IsReadyToMine(mine))
        {
            ApplyMiningControls(mine, (float)Math.Max(0.001, now - LastUpdate));
            return;
        }

        // P817 experimental native waypoint/control path; player and MCP pilots stay on their own controls.
        if (ApplyNativeNpcAutopilot(now)) return;

        // P168 — Stage 1 universal collision avoidance (native Dodge), a
        // PRE-EMPTING check that runs ahead of every goal-resolution branch for
        // every pilot type (incl. idle), mirroring native's call-site precedence
        // (Dodge fires before the pilot-type per-tick movement logic at
        // common.cpp:1920,1932 / shipIGC.cpp:2334). When an imminent collision
        // is found, the tick's steering is overridden with the temporary away
        // goal and the rest of the chain is skipped; otherwise we fall through
        // to the normal goal resolution unchanged.
        _wingmanDodgedThisTick = false;
        if (TryComputeDodgeGoal(out var dodgeGoal))
        {
            _wingmanDodgedThisTick = true;
            _wingmanDodgeState = WingmanDodgeButtons(dodgeGoal - Position);
            SteerToward(dodgeGoal, AutopilotArrivalRadius, AutopilotBrakeStartDistance);
            return;
        }

        // P156/P161/P162 — resolve the current navigation goal to a single
        // plain world-space position: the station PlanTarget (P151/P150), the
        // asteroid MiningAsteroidTarget (P156), the Layer's LayerAsteroidTarget
        // (P161), or the Wingman's AttackTarget (P162). All four feed the SAME
        // steering computation (<see cref="SteerToward"/>) — no fourth copy of
        // the steering code. The targets are mutually exclusive by construction
        // (a ship is one pilot type, so only the slot for its type is ever
        // populated; PlanTarget wins defensively if both were somehow set).
        Vector3? goal = null;
        bool goalIsWarp = false;          // P591c: true when the goal is an intermediate warp (cross-cluster leg) → fly through, no arrival brake
        bool podPickupIntercept = false;  // P594: true for a pod-pickup goal → fly at the intercept at full speed (native c_gpmFast)
        IntendedNextWarpId = -1;          // P591c: re-set each tick; CrossClusterWarpGoal stamps the warp it routes toward
        float arrivalRadius = AutopilotArrivalRadius;
        float brakeStartDistance = AutopilotBrakeStartDistance;
        // P171 — when the Wingman is ENGAGED (within its engagement standoff)
        // this carries the relative-speed range-maintenance throttle that
        // replaces the fixed standoff-hold THROTTLE; null means no override
        // (the distance ramp below stands, e.g. the approach phase).
        float? rangeThrottle = null;
        // P403 — the player-issued "goto" order (native ResetWaypoint's default
        // c_oGoto objective for an OT_buoy target: fly toward the point/sector with
        // no special dock/enter behavior — shipIGC.cpp:4053,4160). Highest-priority
        // objective: a ship under a goto is commanded, so it neither mines/sells/
        // wingman-attacks nor takes cover meanwhile (those decision gates are
        // widened elsewhere to treat an active GotoWaypoint as "not idle"). Feeds
        // the SAME SteerToward/CrossClusterWarpGoal machinery as every other goal.
        if (IsRunningAway && _retreatRepairShip is { Dead: false, Sector: { } repairSector } repairShip)
        {
            if (sector == repairSector) goal = repairShip.Position;
            else if (!TryRipcordOrDefer(repairSector.Id, now, $"repair carrier {repairShip.Id}"))
            {
                goal = CrossClusterWarpGoal(repairSector.Id, $"repair carrier {repairShip.Id}");
                goalIsWarp = goal is not null;
            }
        }
        else if (HasRepairOrder)
        {
            short? targetSector = RepairTarget?.Sector?.Id ?? RepairStationTarget?.ClusterId;
            if (targetSector == sector.Id)
                goal = RepairTarget?.Position ?? RepairStationTarget?.Center;
            else if (targetSector is { } destination &&
                !TryRipcordOrDefer(destination, now, "repair"))
            {
                goal = CrossClusterWarpGoal(destination, "repair");
                goalIsWarp = goal is not null;
            }
        }
        // P767 / SIM-0100 — the carrier leg of the wingman resupply trip
        // (clintlib.cpp:3706-3709): a c_habmLandOnCarrier wingman whose latch
        // is set flies to the friendly c_habmCarrier ship it picked, through
        // the SAME same-sector / ripcord / cross-cluster-warp resolution the
        // P652 repair-retreat branch above uses. Landing resupplies through
        // the existing P117 carrier-land core (PerformRelaunch refills the
        // ammo pool, Server.Docking.cs:1236-1238) and the next undocked
        // pre-plot clears the latch (shipIGC.cpp:1713-1720).
        else if (_isGettingAmmo && _gettingAmmoCarrier is { Dead: false, Sector: { } ammoSector } ammoCarrier)
        {
            if (sector == ammoSector) goal = ammoCarrier.Position;
            else if (!TryRipcordOrDefer(ammoSector.Id, now, $"resupply at carrier {ammoCarrier.Id}"))
            {
                goal = CrossClusterWarpGoal(ammoSector.Id, $"resupply at carrier {ammoCarrier.Id}");
                goalIsWarp = goal is not null;
            }
        }
        else if (GotoWaypoint is { } gw)
        {
            if (sector.Id == gw.ClusterId)
            {
                // In the target sector: a Cluster goto is satisfied on arrival
                // (native deletes c_buoyCluster "as soon as we are in the cluster",
                // FedSrv.CPP:3302); a Waypoint goto flies to the exact point and
                // clears once it settles within the arrival radius.
                if (gw.Kind == GotoKind.Cluster ||
                    (gw.Kind == GotoKind.Waypoint && (gw.Position - Position).Length() <= AutopilotArrivalRadius))
                {
                    ConsoleLog.Write($"[goto] ship {Id} (side {SideId}) — arrived {(gw.Kind == GotoKind.Cluster ? $"in sector {gw.ClusterId}" : $"at waypoint ({gw.Position.X:0},{gw.Position.Y:0},{gw.Position.Z:0})")}; clearing goto");
                    // P766 / SIM-0119 — native gotoplan completion for a c_cidGoto
                    // plan clears EVERY command slot whose target is the plan
                    // target, the accepted slot included (shipIGC.cpp:2802-2810:
                    // for i < c_cmdMax, if m_commandTargets[i] == pmodelPlan →
                    // SetCommand(i, NULL, c_cidNone)). The port's c_cmdAccepted is
                    // AcceptedTarget/AcceptedCommandId; it matches the goto by the
                    // target STATION OBJECT (StationId), never by position. An
                    // accepted goto to any other target survives, exactly like
                    // native's loop (only slots naming pmodelPlan are cleared).
                    if (gw.TargetStationId is { } gotoStation &&
                        AcceptedCommandId == OrderChange.CidGoto &&
                        AcceptedTarget is { } accepted && accepted.StationId == gotoStation)
                    {
                        AcceptedTarget = null;
                        AcceptedCommandId = OrderChange.CidNone;
                        ConsoleLog.Write($"[goto] ship {Id} (side {SideId}) — goto completion clears the accepted goto to station {gotoStation} (shipIGC.cpp:2802-2810)");
                    }
                    GotoWaypoint = null;
                    return;
                }
                goal = gw.Position;
                goalIsWarp = false;
            }
            else if (!TryRipcordOrDefer(gw.ClusterId, now, $"goto {gw.ClusterId}"))
            {
                goal = CrossClusterWarpGoal(gw.ClusterId, $"goto {gw.ClusterId}");   // P157 leg — steer toward the first warp toward the target sector
                goalIsWarp = goal is not null;                                        // P591c — a warp goal is flown through, not braked on
            }
            // If the ripcord path owned this tick (TryRipcordOrDefer true), goal stays
            // null and the ship does not warp-steer — the ripcord owns the journey.
        }
        else if (PlanTarget is { } st && st.Position is { Length: 3 } sp)
        {
            if (sector.Id == st.ClusterId)
            {
                // P575 — a same-cluster DOCKABLE station target uses the shared
                // native bay-approach planner (DockApproach) instead of flying
                // straight at the centre, which grinds on the outer ring when the
                // line misses a bay (the bug Domingo reported live). When the
                // station has bays of this hull's class the dock-steer owns the
                // tick (return); otherwise we fall through to the plain
                // centre/goto — the native no-bay "power glide in".
                if (TryDockApproach(st, sector, (float)(now - LastUpdate)))
                    return;
                goal = new Vector3(sp[0], sp[1], sp[2]);      // same-cluster gate (Sector.cs:33) — direct flight
                goalIsWarp = false;
            }
            // P172 — when the PlanTarget is cross-cluster, the ripcord pre-check
            // runs first: if a friendly ripcord station is reachable in/around the
            // target cluster, the NPC ripcords (initiated now if safe, deferred &
            // retried in 5 s if not) instead of warp-pathing. Only when no anchor
            // is reachable does it fall through to the existing P157 warp leg.
            else if (!TryRipcordOrDefer(st.ClusterId, now, $"station {st.StationId} '{st.Name}'"))
            {
                goal = CrossClusterWarpGoal(st.ClusterId, $"station {st.StationId} '{st.Name}'");  // P157 — steer toward the first warp toward the target sector
                goalIsWarp = goal is not null;
            }
        }
        // P591 — the commanded Layer's build/lay objective (native
        // c_cmdPlan == c_cidBuild for a c_ptLayer, shipIGC.cpp:4050-4110).
        // Flies to the lay point through the SAME shared resolution as every
        // other goal: same-cluster direct flight, or the identical cross-cluster
        // warp/ripcord leg when the lay point is another sector (a layer ordered
        // to lay in a foreign sector must traverse warps to get there, exactly
        // like a Miner's/Layer's cross-cluster trip). No new steering logic — the
        // slot is just another goal source feeding the one shared face+thrust
        // computation. Arrival is detected in <see cref="TryPerformLayerLay"/>.
        else if (LayerBuildOrder is { } lb)
        {
            if (sector.Id == lb.ClusterId)
            {
                goal = lb.Position;                       // same-cluster — direct flight
                goalIsWarp = false;
            }
            else if (!TryRipcordOrDefer(lb.ClusterId, now, $"layer-build {lb.ClusterId}"))
            {
                goal = CrossClusterWarpGoal(lb.ClusterId, $"layer-build {lb.ClusterId}");
                goalIsWarp = goal is not null;
            }
        }
        else if ((MiningAsteroidTarget ?? BuilderAsteroidTarget) is { } rock && rock.Data.Position is { Length: 3 } rp)
        {
            if (sector.Id == rock.Data.ClusterId)
            {
                // SIM-0109 (b) — native BUILD approach (a constructor's c_cidBuild
                // plan is Waypoint::c_oEnter, shipIGC.cpp:4014-4016): the goal is
                // NOT the centre — DoApproach flies the ship down the rock's
                // SPIN AXIS (the ±axis strips, common.cpp:1390-1402) to a rest
                // point at r_rock + r_ship + 10 (common.cpp:1187), coasts onto
                // the line and charges in; the drill latch + collision then own
                // the build (shipIGC.cpp:871-893, 2810-2822). The old centre
                // approach stopped 25 units outside contact, off the axis: the
                // latch could never fire and the stopped-sphere substitute
                // (TryStartBuilderBuild) built instead. Miners keep the centre
                // approach: native mines from any bearing (c_oGoto,
                // shipIGC.cpp:4014-4016; readiness is radius-only,
                // shipIGC.cpp:1957-1964).
                if (ReferenceEquals(rock, BuilderAsteroidTarget) && PilotType == PilotTypeBuilder &&
                    TryBuilderRockApproach(rock))
                    return;   // the axis approach owns the tick, like TryDockApproach
                goal = new Vector3(rp[0], rp[1], rp[2]);      // same-cluster — direct flight
                goalIsWarp = false;
                // Native mines only while stopped inside radius sum +30
                // (shipIGC.cpp:1957-1964). Hold just inside that envelope;
                // steering toward the center pulled a working miner back out
                // of its stopped state and bypassed readiness intermittently.
                arrivalRadius = rock.Radius + 0.5f * HullType.Length + 25f;
                brakeStartDistance = Math.Max(AutopilotBrakeStartDistance, arrivalRadius + 100f);
            }
            else if (!TryRipcordOrDefer(rock.Data.ClusterId, now, $"asteroid {rock.Data.AsteroidId} '{rock.Data.Name}'"))
            {
                goal = CrossClusterWarpGoal(rock.Data.ClusterId, $"asteroid {rock.Data.AsteroidId} '{rock.Data.Name}'");  // P158 — fixed: was steering at a foreign-sector raw position as if local
                goalIsWarp = goal is not null;
            }
        }
        // P161 — the Layer default order steers toward its chosen low-contention
        // asteroid through the SAME resolution: same-cluster direct flight, or the
        // identical cross-cluster warp-goal leg when the rock is another sector.
        // No new steering logic — LayerAsteroidTarget is just a third goal source
        // feeding the one shared face+thrust computation below.
        else if (LayerAsteroidTarget is { } lar && lar.Data.Position is { Length: 3 } lap)
        {
            if (sector.Id == lar.Data.ClusterId)
            {
                goal = new Vector3(lap[0], lap[1], lap[2]);      // same-cluster — direct flight
                goalIsWarp = false;
            }
            // P172 — the same ripcord pre-check ahead of the Layer's cross-cluster
            // warp leg (native's single c_cmdPlan trigger is pilot-type agnostic).
            else if (!TryRipcordOrDefer(lar.Data.ClusterId, now, $"layer-asteroid {lar.Data.AsteroidId} '{lar.Data.Name}'"))
            {
                goal = CrossClusterWarpGoal(lar.Data.ClusterId, $"layer-asteroid {lar.Data.AsteroidId} '{lar.Data.Name}'");
                goalIsWarp = goal is not null;
            }
        }
        // P162 — the Wingman's combat approach. Steers toward the enemy's LIVE
        // current position (re-read fresh every tick, exactly like the other
        // goals — the shared primitive needs no re-aim logic for a moving
        // target), same-sector only by construction (a stale cross-sector target
        // is cleared in UpdateWingmanCombat). The arrival condition is swapped
        // from "stopped on the point" (AutopilotArrivalRadius) to "close enough
        // to fire": a standoff inside the mounted weapon's effective range, so
        // the Wingman closes to engagement range and holds there, nose-on,
        // rather than trying to stop exactly on top of the enemy. This is the
        // stated, honest replacement for the static-point brake heuristic — no
        // orbit/strafe geometry is invented.
        else if (AttackTarget is { } enemy && enemy.Sector == sector)
        {
            goal = enemy.Position;
            if (Weapons.FirstOrDefault(w => w.MountId == 0) is { } leadWeapon)
            {
                SolveForLead(enemy, leadWeapon, WingmanShootSkill, out var lead);
                if (lead.LengthSquared() > 1e-6f)
                    goal = Position + lead * (enemy.Position - Position).Length();
            }
            float range = EstimateWeaponRange();
            float standoff = Math.Clamp(range * 0.7f, AutopilotArrivalRadius, WingmanMaxEngagementStandoff);
            arrivalRadius = standoff;
            brakeStartDistance = Math.Max(AutopilotBrakeStartDistance, standoff + 200f);

            // P171 — dynamic range maintenance. Once the Wingman is ENGAGED
            // (has reached its engagement standoff — the in-the-heat condition),
            // the fixed standoff-hold THROTTLE is replaced by native's
            // relative-speed response (band 1, shipIGC.cpp:2492-2512): back off
            // when the target is closing too fast, press in when it pulls away,
            // else match its speed. Facing is still SteerToward's — only the
            // throttle is overridden below, so the nose keeps tracking the
            // enemy. Beyond the standoff the ship is still APPROACHING, so the
            // unchanged distance ramp closes distance exactly as before
            // (P162/P166/P169 pursuit preserved).
            float dist = (enemy.Position - Position).Length();
            rangeThrottle = dist <= standoff ? ComputeWingmanRangeThrottle(enemy) : null;
        }
        // P166 — the defending Wingman's escort fallback (Scope item 5). When the
        // Wingman is assigned to protect a charge (DefendTarget set) but is not
        // currently engaging anyone (AttackTarget null — UpdateWingmanDefend
        // cleared it on return-to-escort, or it never acquired a threat), steer
        // toward the charge's LIVE position through the SAME shared
        // SteerToward primitive — plain "stop on the point" arrival, exactly
        // like every stationary goal branch; no new steering code. The combat
        // approach branch above takes precedence whenever AttackTarget is set,
        // so an actively-engaging defender pursues rather than escorts. Same-
        // sector only: a cross-sector charge is not reachable in this port
        // (UpdateWingmanDefend disengages it, and this branch's
        // `charge.Sector == sector` gate then yields no goal — the ship holds
        // position, the faithful same-sector stand-by).
        else if (DefendTarget is { } charge && AttackTarget is null && charge.Sector == sector)
        {
            goal = charge.Position;
        }
        // P590 — the pod-pickup diversion. A rescue-capable ship that has been
        // tasked to pick up a friendly pod (c_cidPickup order, or the proactive
        // assignment pass) steers toward the pod. Being the LAST goal branch, it
        // only wins when every higher-priority goal is unset (goto / station
        // plan / mine / layer / attack / defend): a ship that is mining,
        // attacking, or protecting someone does not abandon that task to go
        // pick up a pod — the combat-priority rule. Same-sector only (a
        // cross-sector pod is not approached autonomously).
        //
        // P594 — the steering is native's "mmf pod pickup" goto
        // (common.cpp:1430-1446): solve the INTERCEPT point (where the pod will
        // be when the ship gets there) via NavMath.SolveForImpact
        // (common.cpp:1443-1444, speed = GetMaxSpeed()) and fly at it at FULL
        // SPEED (gpm = c_gpmFast, brakeOnArrival:false) plowing THROUGH the pod
        // (pmodelSkip = the pod — already the dodge skip). The rescue pass
        // (ResolveRescueEvents, d² <= threshold) fires on penetration and docks
        // the pod; once it is no longer a valid rescuee the goal clears and the
        // ship returns to its normal task cycle.
        else if (PickupTarget is { } pod)
        {
            if (pod.Dead || pod.StationId is not null || pod.Sector != sector
                || !pod.HullType.HasCapability(DataHullTypeIGC.HabmLifepod))
            {
                // Pod rescued / docked / gone / no longer a pod → done; return
                // to the task cycle (clear the goal, hold this tick).
                PickupTarget = null;
                ConsoleLog.Write($"[pickup] ship {Id} (side {SideId}): pickup target pod {pod.Id} no longer valid — cleared, returning to task");
                return;
            }
            // Native: dp = itsPosition − myPosition, dv = target->GetVelocity(),
            // t = solveForImpact(dp, dv, GetMaxSpeed(), 0, &dir),
            // *pvectorGoto = itsPosition + t·dv (common.cpp:1440-1445).
            Vector3 dp = pod.Position - Position;
            float t = NavMath.SolveForImpact(dp, pod.Velocity, HullType.Speed, 0f, out _);
            goal = pod.Position + pod.Velocity * t;
            podPickupIntercept = true;
            // Brake radii are unused (brakeOnArrival:false below), kept sane.
            arrivalRadius = Math.Max(0.25f * (HullType.Length + pod.HullType.Length), 1f);
            brakeStartDistance = Math.Max(AutopilotBrakeStartDistance, arrivalRadius + 100f);
        }

        if (goal is not { } targetPos) return;                // no decided destination → nothing to steer toward

        SteerToward(targetPos, arrivalRadius, brakeStartDistance,
            brakeOnArrival: !goalIsWarp && !podPickupIntercept);   // P594: pod pickup flies THROUGH at full speed (c_gpmFast)

        // P171 — override the fixed standoff-hold THROTTLE with the dynamic
        // relative-speed range-maintenance value when engaged (facing from
        // SteerToward above is untouched).
        if (rangeThrottle is { } rt)
            Controls = Controls with { Throttle = rt };

        // P767 / SIM-0100 — the resupply goto burns the afterburner (native
        // shipIGC.cpp:2752-2754 sets bWingmanUseAfterburner for
        // m_bRunningAway || m_bGettingAmmo on a c_cidGoto plan, applied after
        // the move at :2830-2833 when the throttle is 1 — full send). The
        // running-away half is the P652 retreat's business and stays untouched;
        // this adds only the getting-ammo half.
        if (_isGettingAmmo && Controls.Throttle >= 1f)
            StateM |= ShipControlState.AfterburnerButton;
    }

    /// <summary>
    /// SIM-0109 (b, P769b) — the NPC constructor's BUILD approach, native
    /// <c>Waypoint::c_oEnter</c> (<c>shipIGC.cpp:4014-4016</c>) →
    /// <c>Waypoint::DoApproach</c> over the rock's SPIN-AXIS strips
    /// (<c>Igc/common.cpp:1385-1429</c>): the goal is NOT the centre — native
    /// flies the strip rest point on the ±axis line at r_rock + r_ship + 10
    /// (<c>common.cpp:1170,1187</c>; the ±axis strip directions,
    /// common.cpp:1399-1400, with the per-ship unique centre offsets
    /// common.cpp:1392-1398), coasts onto the line, pivots to face the centre
    /// and charges (<c>common.cpp:1281-1318</c>); the charge completes the plan
    /// and gotoplan completion latches the drilling mask
    /// (<c>shipIGC.cpp:2810-2817</c>) — from there
    /// <see cref="ApplyBuilderDrillingControls"/> (which runs right after this
    /// in the tick, like native's PlotShipMove builder block,
    /// shipIGC.cpp:2272-2300) holds yaw 0 / pitch 0 / roll 1 / throttle 0 (50%
    /// thrust) on the axis and the contact collision creates the building
    /// effect (<c>shipIGC.cpp:871-893</c>, drill-masked at :874).
    /// </summary>
    /// <para>
    /// The port re-expresses the same state machine with its own primitives
    /// (stated simplification): phase 1 (off the on-track band, offset² ≥ 50,
    /// shipIGC.cpp:2293) seeks the STRIP REST POINT — the ±axis pole at the
    /// rest radius contact + 10 (native DoApproach goal, common.cpp:1202-1219);
    /// native picks the
    /// strip by rest-error and never seeks the bare projection (its best-strip
    /// tie order, common.cpp:1239-1249, resolves to the first ±axis pole for
    /// off-line ships), so the port seeks the pole on the ship's side of the
    /// axis (first-strip preference for the equatorial tie). The managed
    /// creep (<c>SteerToward</c> with the d/T ramp) settles the ship ON the
    /// line at the rest point, which native's velocity-managed braking does.
    /// Phase 2 (on the line, inside the drill band distance² &lt;
    /// (contact + 25)², shipIGC.cpp:2288-2296): pivot — kill throttle and turn
    /// the nose onto the centre (native's on-line facing,
    /// common.cpp:1294-1296). The charge/completion (native gates it on
    /// alignment AND turn rates, common.cpp:1302-1311) is the drill block's
    /// aligned+stopped latch — the port gates on alignment and rest velocity
    /// because its proportional face law wobbles around the facing instead of
    /// settling the turn rates to native's rateMax — the same
    /// "on track, right way, not turning" intent, stated not silent. The
    /// latch is POSITIONAL (on the line within radius + 25, ≈ the rest point,
    /// plus the native alignment), never on speed alone.
    /// </para>
    /// <para>Returns false (plain centre-approach fallback in the caller) when
    /// the rock has no usable spin axis — real art rocks always rotate (native
    /// asserts the axis, common.cpp:1178); axis-less rocks keep the
    /// P652-era stopped-sphere start.</para>
    /// <remarks>The seek time constant (seconds). Must exceed the flight model's
    /// thrust time constant (mass·maxSpeed/thrust — ≈7 s for the constructor
    /// hull at cruise) so the commanded speed is trackable and the approach
    /// overshoots nothing.</remarks>
    private const float BuilderApproachSeekTime = 8f;

    private bool TryBuilderRockApproach(Asteroid rock)
    {
        if (rock.Data.Position is not { Length: 3 } rp ||
            rock.Data.Rotation is not { Length: >= 3 } rot) return false;
        var axis = new Vector3(rot[0], rot[1], rot[2]);
        if (axis.LengthSquared() <= 0.25f) return false;
        axis /= axis.Length();
        var center = new Vector3(rp[0], rp[1], rp[2]);
        float contact = rock.Radius + 0.5f * HullType.Length;   // touching distance (ship radius = 0.5·length, shipIGC.cpp:1419)

        Vector3 dp = Position - center;
        float along = axis * dp;
        float offset2 = dp.LengthSquared() - along * along;
        float band2 = (contact + 25f) * (contact + 25f);        // drill band, shipIGC.cpp:2288-2296
        // The strip rest point: the ±axis pole at the rest radius contact + 10
        // (native DoApproach goal, common.cpp:1170,1187,1202-1219) — the pole on
        // the ship's side of the axis (native's first ±axis strip wins the
        // off-line tie, common.cpp:1239-1249,1399-1400).
        var pole = center + axis * MathF.Sign(along == 0f ? 1f : along) * (contact + 10f);

        if (offset2 < 50f && dp.LengthSquared() < band2)
        {
            // On the line, inside the drill sphere — native's on-line branch
            // (common.cpp:1294-1311): pivot — kill throttle and turn the nose
            // onto the centre. The latch itself is the drill block's
            // aligned+stopped stand-in for the gotoplan completion
            // (ApplyBuilderDrillingControls, native common.cpp:1302-1311 →
            // shipIGC.cpp:2810-2817), which runs right after this steer and
            // takes over the controls the tick the nose is on the centre.
            var facing = center - Position;
            var forward = Orientation.GetForward();
            float d = facing.Length();
            if (d > 1e-3f)
            {
                var dir = facing / d;
                var body = Orientation.TimesInverse(Vector3.CrossProduct(forward, dir));
                if (forward * dir < 0f && body.LengthSquared() < 1e-4f)
                    body = new Vector3(0f, 1f, 0f);   // dead-behind tie-break (Ship.SteerToward)
                Controls = Controls with
                {
                    Yaw = Math.Clamp(AutopilotTurnGain * body.Y, -1f, 1f),
                    Pitch = Math.Clamp(AutopilotTurnGain * -body.X, -1f, 1f),
                    Roll = 0f,
                    Throttle = -1f,
                };
            }
            return true;
        }

        // Off the line or outside the drill band: seek the strip rest point.
        SteerToward(pole, 0f, BuilderApproachSeekTime * EffectiveMaxSpeed());
        return true;
    }

    /// <summary>
    /// P575 — the shared native dock-approach for a same-cluster DOCKABLE station
    /// target (<see cref="PlanTarget"/>): choose the best landing bay, stage on
    /// its approach line, face and enter via <see cref="DockApproach"/>, exactly
    /// as the player autopilot and the bots do (the "ONE shared routine" the task
    /// asks for). Returns <c>true</c> (and owns <see cref="Controls"/> for this
    /// tick) when the station is dockable by this hull and its bay geometry is
    /// resolvable; returns <c>false</c> otherwise so the caller falls through to
    /// the plain centre/goto — the native no-bay "power glide in"
    /// (<c>common.cpp:1517-1524</c>).
    /// <para>Gates (each mirrors the server's own P550 dock dispatch at
    /// <c>Sector.cs:3563-3566</c>): the hull must be capable of docking at this
    /// station type (<c>SabmLand</c> for a fighter, <c>SabmCapLand</c> otherwise),
    /// and the type's <c>capgarage</c> geometry must resolve. The bay data comes
    /// from the production <see cref="Model.Sector.StationLandingBays"/> cache —
    /// the same source the server's <c>InGarage</c> dock test consumes — so the
    /// approach physically enters the bay the gate checks.</para>
    /// </summary>
    private bool TryDockApproach(DataStationIGC station, in Sector sector, float dt)
    {
        if (sector.StationLandingBays is not { } cache) return false;

        Station? rt = null;
        foreach (var s in sector.StationRuntimes)
            if (s.StationId == station.StationId) { rt = s; break; }
        if (rt is null) return false;

        // Ability gate — same need the server's dock dispatch applies
        // (Sector.cs:3563-3566): fighters need SabmLand, others SabmCapLand.
        short need = HullType.HasCapability(DataHullTypeIGC.HabmFighter)
            ? DataStationTypeIGC.SabmLand
            : DataStationTypeIGC.SabmCapLand;
        if (!rt.Type.HasCapability(need)) return false;

        var geom = cache.Bay(rt.Type);
        if (geom is null || geom.LandSlots.Count == 0) return false;   // no bays → power glide / centre

        // World-space bays: plane 0 of each land slot, rotated by the station
        // orientation (native centers[i] = GetLandPosition(i,0)*itsOrientation,
        // common.cpp:1528-1531). Centre stays the station-relative offset;
        // DoApproach adds itsPosition back.
        var bays = new List<DockApproach.DockBay>(geom.LandSlots.Count);
        foreach (var slot in geom.LandSlots)
        {
            var p0 = slot.Planes[0];
            bays.Add(new DockApproach.DockBay(
                p0.Position * rt.Orientation,
                p0.Direction.Normalize() * rt.Orientation));
        }
        int nLand = DockApproach.StationBaysForClass(
            HullType.HasCapability(DataHullTypeIGC.HabmFighter), bays, geom.CapLandSlots);

        float speed = Velocity.Length();
        float distanceRest = DockApproach.StoppingDistance(speed, EffectiveThrust(), Mass,
            EffectiveMaxSpeed(), HullType.BackMultiplier * EngineShare);   // MA-045: weak engines brake later
        Vector3 positionRest = speed > .1f ? Position + Velocity * (distanceRest / speed) : Position;

        float shipRadius = 0.5f * HullType.Length;
        float totalRadius = shipRadius + rt.Radius + 10f;    // native myRadius, common.cpp:1170

        var step = DockApproach.DockStation(
            Position, Velocity, Orientation, rt.Center, bays, nLand,
            distanceRest, positionRest, totalRadius,
            TurnRates[ControlData.AxisYaw], TurnRates[ControlData.AxisPitch],
            experimental: false, bayPreference: HullType.HasCapability(DataHullTypeIGC.HabmLifepod) ? Id : 0);

        Controls = DockApproach.Steer(
            step, Position, Orientation, Velocity, distanceRest,
            dt: Math.Max(dt, .001f), maxTurnRateRoll: EffectiveMaxTurnRate(ControlData.AxisRoll), turnState: DockApproach.TurnState.FromShip(this));
        StateM = (StateM & ~ShipControlState.MoveButtonsMask) | DockApproach.MovementButtons(
            step, Position, Orientation, Velocity, DockApproach.TurnState.FromShip(this));
        return true;
    }

    /// <summary>
    /// P168 — Stage 1 NPC collision avoidance (<c>Dodge</c>,
    /// <c>src/Igc/common.cpp:1693-1791</c>), reduced to this port's single
    /// steering primitive. Scans the ship's own sector for an imminent
    /// collision with another ship or an asteroid, and if one exists returns
    /// (<c>true</c>) a temporary world-space <em>away</em> goal point for
    /// <see cref="SteerToward"/> to steer toward, replacing whatever the ship's
    /// real objective is for that tick. Returns <c>false</c> (no override) when
    /// nothing is imminent, leaving <see cref="ApplyNpcAutopilot"/>'s normal
    /// goal-resolution chain untouched.
    /// <para><b>Faithful pieces.</b> The imminence <em>timing</em> question is
    /// answered exactly as native does: <see cref="SolveForImpact"/> (a faithful
    /// port of <c>solveForImpact</c>, <c>common.cpp:59-119</c>) gives the
    /// time-to-closest-approach for each candidate, and the collision is judged
    /// imminent by native's default acceleration-based bound
    /// <c>t² ≤ 4·r/acceleration</c> (<c>common.cpp:1749-1751</c>), with
    /// <c>acceleration = Thrust / Mass</c> (<c>common.cpp:1707</c>). The winning
    /// obstacle's closest-approach "away" vector is computed identically to
    /// native's <c>ca</c> (<c>common.cpp:1761-1783</c>), including the
    /// dead-center orthogonal fallback.</para>
    /// <para><b>Radical simplification (the arc's stated strategy).</b> Native
    /// feeds <c>ca</c> into <c>getDirection</c> (<c>common.cpp:1575-1636</c>) to
    /// produce omnidirectional <em>strafe-thrust buttons</em>; this port has no
    /// strafe physics, so <c>getDirection</c> is <em>not</em> ported. Instead the
    /// normalized away vector is turned into a plain goal point
    /// (<c>Position + away·<see cref="DodgeGoalDistance"/></c>) for the same
    /// nose-pointing <see cref="SteerToward"/> every other goal uses — exactly
    /// the apply-this-arc's-strategy treatment given to <c>GotoPlan</c> and the
    /// Wingman combat block before it.</para>
    /// <para><b>Candidate scope (stated, not silent).</b> Same-sector only
    /// (native scans <c>pcluster-&gt;GetShips()</c>/<c>GetPickableModels()</c>):
    /// <b>(1) other ships</b> via <see cref="Model.Sector.GetShipUpdateCandidates()"/>
    /// (the established per-sector ship enumeration), excluding <em>enemy</em>
    /// ships — native's <c>Ignore()</c> (<c>common.cpp:1642-1690</c>), read
    /// closely: for a <b>same-side</b> candidate, <c>ignore</c> stays
    /// <c>false</c> in the general case (a drone <em>does</em> dodge its own
    /// side — only a narrow symmetric tie-break, lower object id + both drones
    /// + neither mining nor ripcording, skips it, to stop two drones deadlocking
    /// by each dodging the other forever, <c>:1661-1667</c> — not ported here,
    /// an accepted further simplification, stated not silent); for a
    /// <b>different-side</b> candidate, a drone (<c>pilotType &lt; c_ptPlayer</c>)
    /// always ignores it — <c>"trucker rules of road: we're heavier"</c>
    /// (<c>:1679-1680</c>). So the faithful port excludes <em>enemies</em>, not
    /// friendlies, from the scan — a drone dodges its own formation but is
    /// willing to plow through/past an enemy; and <b>(2) asteroids</b> via
    /// <see cref="Model.Sector.Mineable"/> (this
    /// port's runtime rock list — one entry per static rock, so it is the full
    /// asteroid set, not just He3-capable ones); and <b>(3) stations</b> via
    /// <see cref="Model.Sector.StationRuntimes"/> (the runtime station models,
    /// each with its real collision radius <see cref="Station.Radius"/> and
    /// world position <see cref="Station.Center"/>). <b>Why stations are now
    /// scanned (P170).</b> Native's <em>default</em> Dodge scan is every
    /// pickable model in the cluster (<c>pcluster-&gt;GetPickableModels()</c>,
    /// <c>common.cpp:1920,1932,2003</c>) — ships, asteroids, stations alike —
    /// and only narrows to ships-only (<c>common.cpp:2003</c>:
    /// <c>c_gpmDodgeShips</c>) during specific fine-maneuver waypoint phases
    /// (docking/warp-entry) of <c>GotoPlan</c>'s phased system, which this
    /// port's flat single-goal steering has no equivalent for (genuinely N/A,
    /// not a gap). So the faithful general case is "dodge everything," and the
    /// P168 stage's exclusion of stations was a stated departure from that
    /// default; P170 corrects it. Stations are static like asteroids, so their
    /// imminence check reuses the identical <c>−Velocity</c> relative-motion
    /// shape — no new math. The ship's <em>current navigation goal</em> — the
    /// very object it intends to reach — is <b>ignored</b> in every category,
    /// matching native's active-pursuit
    /// <c>pmodelSkip</c> (<c>common.cpp:2003</c>): the ship/asteroid goals
    /// <c>AttackTarget</c>/<c>DefendTarget</c>/<c>MiningAsteroidTarget</c>/
    /// <c>LayerAsteroidTarget</c>, and — new in P170 — the station-typed
    /// <c>PlanTarget</c> of Miner-selling / Layer / Builder-adjacent flows;
    /// without these a miner would dodge the asteroid it is converging on, or
    /// an NPC the very station it is docking at, and never arrive.</para>
    /// </summary>
    private bool TryComputeDodgeGoal(out Vector3 goal)
    {
        goal = default;
        if (Sector is not { } sector) return false;

        // P769b/SIM-0109 — native's BUILD-approach dodge masks
        // (Waypoint::Execute's OT_asteroid case, common.cpp:1385-1429, with
        // DoApproach's masks at common.cpp:1250-1318): the strip seek and coast
        // phases carry at most c_gpmDodgeShips, and the on-line pivot and the
        // charge are c_gpmPivot | c_gpmNoDodge / c_gpmEnter | c_gpmNoDodge — a
        // constructor flying its BUILD approach never dodges rocks or
        // stations, and not at all once on the approach line. (The build-target
        // rock itself is already pmodelSkip, common.cpp:2003.) The port's dodge
        // runs before the goal chain, so the same exclusion lives here: without
        // it a constructor resting inside any map rock's bounding sphere
        // dodge-jitters forever and never reaches its rest point (observed,
        // P769b radius-60 flight). Builders not in the build approach are
        // untouched.
        Asteroid? buildRock = PilotType == PilotTypeBuilder ? BuilderAsteroidTarget : null;
        bool buildApproach = buildRock is { } approachRock && approachRock.Data.ClusterId == sector.Id;
        if (buildApproach && BuildApproachOnLine(buildRock!))
            return false;   // c_gpmNoDodge on the line (common.cpp:1302-1318)

        // P489 — the dodge LAW is the pure shared module <see cref="ShipDodgeLaw"/>
        // (a faithful port of native Dodge, common.cpp:1692-1790). This method is
        // now a thin adapter that (a) resolves the mover's own inputs the way the
        // server always has — radius <c>0.5·HullType.Length + 1</c> and
        // acceleration <c>Thrust/Mass</c>, GA-scaled — and (b) enumerates the
        // same candidate categories in the SAME order the pre-P489 inline scan
        // did (ships, then asteroids, then stations), so the byte-identical
        // server behaviour the P168/P170 tests rely on is preserved exactly
        // (the module's strict <c>t &lt; tCollide</c> scan honours that order).
        float myRadius = 0.5f * HullType.Length + 1.0f;        // GetRadius()+1 (common.cpp:1706)
        float accel = Mass > 0f ? EffectiveThrust() * EngineShare / Mass : 0f; // Thrust/Mass (common.cpp:1707 — GetHullType()->GetThrust(), GA-scaled)

        var mover = new ShipDodgeLaw.Mover(Position, Velocity, myRadius, accel);
        return ShipDodgeLaw.TryComputeDodgeGoal(mover, EnumerateDodgeObstacles(sector, shipsOnly: buildApproach),
            DodgeGoalDistance, DodgeFallbackTMax, out goal);
    }

    /// <summary>P769b — whether the ship is ON its build approach line inside
    /// the drill band (the same geometry <see cref="TryBuilderRockApproach"/>
    /// steers by): offset² &lt; 50 and distance² &lt; (r_ship + r_rock + 25)²
    /// (<c>shipIGC.cpp:2288-2296</c>).</summary>
    private bool BuildApproachOnLine(Asteroid rock)
    {
        if (rock.Data.Position is not { Length: 3 } rp ||
            rock.Data.Rotation is not { Length: >= 3 } rot) return false;
        var axis = new Vector3(rot[0], rot[1], rot[2]);
        if (axis.LengthSquared() <= 0.25f) return false;
        axis /= axis.Length();
        var dp = Position - new Vector3(rp[0], rp[1], rp[2]);
        float along = axis * dp;
        float offset2 = dp.LengthSquared() - along * along;
        float band = 0.5f * HullType.Length + rock.Radius + 25f;
        return offset2 < 50f && dp.LengthSquared() < band * band;
    }

    /// <summary>P489 — the candidate obstacles for <see cref="TryComputeDodgeGoal"/>,
    /// enumerated in the pre-extraction scan order (ships → asteroids →
    /// stations) so the shared <see cref="ShipDodgeLaw"/> produces byte-identical
    /// server behaviour. Each category applies the same skip predicate the inline
    /// P168/P170 scan used (navigation-goal / self exclusion, the same-side-only
    /// enemy rule, dead-object guard), folded into <see cref="ShipDodgeLaw.Obstacle.Ignore"/>.</summary>
    private IEnumerable<ShipDodgeLaw.Obstacle> EnumerateDodgeObstacles(Sector sector, bool shipsOnly = false)
    {
        // Candidates the ship is deliberately heading toward must not count as
        // obstacles (native pmodelSkip, common.cpp:2003); also never self.
        bool ignoreShip(Ship s) => ReferenceEquals(s, this)
            || ReferenceEquals(s, AttackTarget) || ReferenceEquals(s, DefendTarget)
            || ReferenceEquals(s, PickupTarget);   // P590 — don't dodge the pod being approached
        bool ignoreAsteroid(Asteroid a) => ReferenceEquals(a, BuilderAsteroidTarget) || ReferenceEquals(a, MiningAsteroidTarget)
            || ReferenceEquals(a, LayerAsteroidTarget)
            || ReferenceEquals(a, _departingMineAsteroid);   // P528b: the rock a full miner is leaving (until departed)
        // P170 — a station that is the ship's OWN docking/approach goal must not
        // become its own dodge obstacle (the station-typed PlanTarget of
        // Miner-selling / Layer / Builder-adjacent flows, P151). Without this an
        // NPC would dodge the very station it is docking at and never arrive.
        bool ignoreStation(Station st) => st.Data == PlanTarget;

        // (1) Other ships in this sector (same-cluster only, like native's
        // pcluster->GetShips()). Skip ENEMIES — native's Ignore() (common.cpp:
        // 1642-1690): a drone dodges its own side (the common case, formations/
        // escorts) but never bothers dodging a different-side ship ("trucker
        // rules of road: we're heavier", :1679-1680). The narrow same-side
        // symmetric tie-break (:1661-1667) is not ported (accepted, stated
        // simplification). Radius is other.GetRadius() (common.cpp:1731).
        foreach (var other in sector.GetShipUpdateCandidates())
        {
            bool enemy = SideId is not { } ms || other.SideId is not { } os || os != ms;   // enemy/sideless skip — only dodge a same, non-null side
            yield return new ShipDodgeLaw.Obstacle(
                other.Position, other.Velocity, 0.5f * other.HullType.Length, ignoreShip(other) || enemy);
        }

        // (2) Asteroids (sector.Mineable — every runtime rock, all static so
        // deltaV is just −our velocity). Dead rocks are removed anyway, but
        // belt-and-suspenders like the rescue pass.
        // P769b — skipped entirely for a builder flying its BUILD approach:
        // native's seek/coast masks carry at most c_gpmDodgeShips
        // (common.cpp:1262-1264, 1281-1291).
        if (!shipsOnly)
        foreach (var rock in sector.Mineable)
        {
            if (ignoreAsteroid(rock) || rock.Dead) continue;
            if (rock.Data.Position is not { Length: 3 } p) continue;
            yield return new ShipDodgeLaw.Obstacle(
                new Vector3(p[0], p[1], p[2]), Vector3.Zero, rock.Radius, false);
        }

        // (3) Stations in this sector (sector.StationRuntimes — the runtime
        // Station objects carrying their real collision radius via Station.Radius
        // and world position via Station.Center). Native's DEFAULT Dodge scan is
        // every pickable model in the cluster — stations included; the ships-only
        // narrowing (c_gpmDodgeShips) is tied to GotoPlan's phased waypoints this
        // flat steering has no equivalent for, so "dodge everything" is faithful.
        // P769b — skipped for the BUILD approach like the rocks above
        // (c_gpmDodgeShips at most, common.cpp:1262-1264, 1281-1291).
        if (!shipsOnly)
        foreach (var station in sector.StationRuntimes)
        {
            if (ignoreStation(station) || station.Dead) continue;
            yield return new ShipDodgeLaw.Obstacle(
                station.Center, Vector3.Zero, station.Radius, false);
        }
    }

    /// <summary>
    /// P168 — faithful port of the native quadratic solve for time-to-closest-
    /// approach, <c>solveForImpact</c> (<c>src/Igc/common.cpp:59-119</c>). Returns
    /// the time <c>t ≥ 0</c> at which the projectile/separation
    /// <c>deltaP + t·deltaV</c> first reaches distance <c>radius</c> from the
    /// target, or a huge value when no such future encounter exists (moving
    /// apart / already separating). <paramref name="direction"/> receives the
    /// aiming direction when a solution exists (native sets it only in the
    /// solved branches); this port's <c>Dodge</c> call discards it, but the
    /// utility is general — the same math native's <c>solveForLead</c> reuses
    /// for shot prediction (<c>common.cpp:121-149</c>).
    /// <para><b>Formula</b> (<c>common.cpp:82-108</c>):
    /// <c>c = deltaP² − radius²</c> (≤ 0 ⇒ already overlapping ⇒ <c>t = 0</c>);
    /// <c>a = deltaV² − speed²</c>; <c>b = 2(deltaV·deltaP − radius·speed)</c>;
    /// the smallest positive root of <c>a·t² + b·t + c = 0</c> is
    /// <c>t = (b + √(b²−4ac)) / (−2a)</c>. The no-solution branch
    /// (<c>common.cpp:87-92</c>) returns the same huge sentinel (the mmf
    /// <c>FLT_MAX / 500000000</c> divisor). Native's inner <c>b24ac&lt;0 → 0.1f</c>
    /// clamp (<c>common.cpp:97-100</c>) is unreachable — the negative-discriminant
    /// case is already diverted by the outer guard — and is reproduced as dead
    /// code for fidelity.</para>
    /// <para><b>Tiny C# deviation.</b> C# <c>out</c> requires <c>direction</c> be
    /// assigned on every path, whereas native leaves <c>*direction</c> unset in
    /// the no-solution branch; here it is initialized to <see cref="Vector3.Zero"/>
    /// and simply not overwritten there — no behaviour difference for any caller.</para>
    /// </summary>
    internal static float SolveForImpact(Vector3 deltaP, Vector3 deltaV, float speed, float radius, out Vector3 direction)
        => ShipDodgeLaw.SolveForImpact(deltaP, deltaV, speed, radius, out direction);

    /// <summary>
    /// P169 — the Wingman's aim-leading intercept solve, a faithful port of
    /// native <c>solveForLead</c> (<c>src/Igc/common.cpp:121-149</c>). Since
    /// P804 the arithmetic lives in the shared, pure
    /// <see cref="LeadSolver"/> — the SAME implementation the client HUD calls
    /// (native also shares it between the AI and the client,
    /// <c>Igc/shipIGC.cpp:2464,2617</c> vs <c>WinTrek/indicator.cpp:221</c>) —
    /// and this method only gathers the sim's inputs. Predicts where to
    /// point the mounted weapon so a round fired at its projectile's speed
    /// intercepts <paramref name="target"/> as it moves — the "lead" aim point
    /// — rather than aiming at the target's current position. Returns the
    /// time <c>t ≥ 0</c> to intercept and fills <paramref name="direction"/>
    /// with the world-space unit aim direction.
    /// <para><b>Faithful formula</b> (<c>common.cpp:132-148</c>):
    /// the shooter's position is <see cref="Ship.Position"/> directly — the
    /// muzzle-offset term <c>weapon-&gt;GetPosition() * myOrientation</c>
    /// (<c>common.cpp:143</c>) has no analogue here (no hull mesh), the same
    /// omission the existing fire path already accepts at <c>Weapon.cs:230</c>;
    /// the target's velocity is skill-scaled, <c>hisVelocity * skill</c>
    /// (<c>common.cpp:137</c>); the projectile speed is
    /// <paramref name="weapon"/>'s <see cref="DataProjectileTypeIGC.Speed"/>
    /// (<c>common.cpp:141</c>, scaled by the side's <c>c_gaSpeedAmmo</c> for an
    /// ammo weapon exactly as native does); and
    /// <see cref="DataProjectileTypeIGC.AbsoluteF"/>
    /// selects which velocity term feeds the solve — the (skill-scaled) target
    /// velocity alone for an absolute projectile, else that velocity relative
    /// to the shooter's own (<c>common.cpp:144-146</c>). The target's radius is
    /// this port's <c>0.5 × HullType.Length</c> ship-radius convention
    /// (GetRadius() analogue, <c>Ship.cs:1873</c>).</para>
    /// <para><b>Why this port solves instead of reading the fired round.</b>
    /// The weapon's own physics (<c>Weapon.FireWeapon</c>) already reads
    /// <c>ProjectileType.Speed</c>/<c>AbsoluteF</c> for the actual shot
    /// (<c>Weapon.cs:233-234</c>); this method reads the SAME two fields for the
    /// predict, keeping the fire-aim and the fire-physics on one projectile
    /// definition. No weapon means no lead to solve — the caller
    /// (<see cref="UpdateWingmanCombat"/>) guards on a mounted weapon first.</para>
    /// </summary>
    private float SolveForLead(Ship target, Weapon weapon, float skill, out Vector3 direction)
    {
        DataProjectileTypeIGC pt = weapon.ProjectileType;
        float speed = pt.Speed;
        // c_gaSpeedAmmo (common.cpp:141): the lead solve scales the round's
        // speed by the shooter's side attribute, exactly as FireWeapon does —
        // an ammo weapon only (weapon->GetAmmoPerShot() nonzero).
        if (weapon.Type.CAmmoPerShot != 0)
            speed *= GlobalAttributeFactor(GlobalAttributeSet.SpeedAmmo);

        return LeadSolver.SolveForLead(new LeadSolver.Input(
            ShooterPosition: Position,                    // + muzzle offset (none: no hull mesh), cf Weapon.cs:230
            ShooterVelocity: Velocity,
            TargetPosition: target.Position,
            TargetVelocity: target.Velocity * skill,      // common.cpp:137 (skill scales the TARGET's motion)
            MuzzleOffsetWorld: Vector3.Zero,
            ProjectileSpeed: speed,
            Absolute: pt.AbsoluteF,                       // common.cpp:144-146
            TargetRadius: 0.5f * target.HullType.Length), // target.GetRadius() analogue (Ship.cs:1873)
            out direction);
    }

    /// <summary>
    /// P155 — the shared "face and thrust" steering primitive reused by every
    /// goal of <see cref="ApplyNpcAutopilot"/> (extracted intact from the
    /// original inline body in P162 so the combat leg can vary only the
    /// arrival/brake radii, never the steering law). Computes a
    /// <see cref="ControlData"/> that points the nose at <paramref name="targetPos"/>
    /// and throttles appropriately, assigning it to <see cref="Controls"/>
    /// <em>before</em> <see cref="ExecuteMove"/> reads it each tick.
    /// <paramref name="arrivalRadius"/> is the "close enough to stop" distance
    /// — <see cref="AutopilotArrivalRadius"/> for a stationary goal, a
    /// fire-range standoff for the Wingman's combat approach — and
    /// <paramref name="brakeStartDistance"/> where the two-zone ramp begins
    /// shedding speed.
    /// </summary>
    private void SteerToward(Vector3 targetPos, float arrivalRadius, float brakeStartDistance, bool brakeOnArrival = true)
    {
        Vector3 toTarget = targetPos - Position;
        float distance = toTarget.Length();
        if (distance <= 1e-3f)
        {
            Controls = Controls with { Throttle = -1f };      // dead-centre: hold the kill-throttle
            return;
        }

        // Face: the signed rotation axis that turns the ship's nose onto the
        // target is forward × directionToTarget. Expressed in ship-local space
        // (Orientation.TimesInverse), its up-component drives yaw and its
        // right-component drives pitch. Unlike a scalar bearing (atan2), this
        // cross-product signal is CONTINUOUS through the target-astern case — a
        // dead-behind target gives ~0 (breaking the symmetry to a definite turn
        // as the ship drifts) instead of flipping between full-left/full-right
        // each tick, so the nose never stalls pointing the wrong way. Yaw/pitch
        // signs are chosen to match how ExecuteMove applies the turn axes
        // (Yaw(+rate·dT), Pitch(−rate·dT), Ship.cs:1806-1808; this port's
        // left-handed frame, Orientation.cs:16-35).
        Vector3 dir = toTarget / distance;
        Vector3 forward = Orientation.GetForward();
        Vector3 body = Orientation.TimesInverse(Vector3.CrossProduct(forward, dir));
        // P769b — degenerate tie-break ONLY: when the goal is (numerically)
        // exactly dead-behind (forward·dir < 0) the cross-product signal
        // collapses to noise around the anti-parallel axis and a stopped ship
        // dithers there forever. Everything else keeps the signed proportional
        // turn: forcing a fixed +yaw whenever the goal is anywhere in the rear
        // hemisphere turned NPCs up to 270° with pitch zeroed (the P769b
        // review finding) — the broad form was reverted.
        if (forward * dir < 0f && body.LengthSquared() < 1e-4f)
            body = new Vector3(0f, 1f, 0f);
        float yaw = Math.Clamp(AutopilotTurnGain * body.Y, -1f, 1f);
        float pitch = Math.Clamp(AutopilotTurnGain * -body.X, -1f, 1f);

        // Thrust: a two-zone distance ramp (simplified arrival, not closed-form)
        // scaled by how well the nose is aligned with the target
        // (forward·dir = −local.Z). Cutting power while misaligned lets the
        // ship slow and turn tightly (a small hull's turn radius is
        // ~v/ω — at full speed it cannot track the target and would orbit it
        // forever instead of converging); aligned, it accelerates. This is the
        // "turn then burn" simplification of native's velocity-managed
        // GotoPlan, stated plainly rather than silently hidden.
        //
        // P591c — brakeOnArrival=false for an INTERMEDIATE WARP goal (the
        // cross-cluster leg): native GotoPlan flies a ship THROUGH a warp at
        // cruise speed ("Hit the front: go through", shipIGC.cpp:629-636) —
        // it only decelerates for the FINAL waypoint. The port must mirror
        // that: collapsing speed on warp approach makes the ship transit at
        // ~0 and exit with a weak push (fsship.cpp:126, exit = |v|+15), so it
        // cannot clear the destination aleph's transit volume within native's
        // ~2 s m_warpState re-arm (fsship.cpp:1185-1191) and re-crosses the
        // aleph it just came through (the measured mine-layer ping-pong). By
        // sustaining thrust through the warp the ship transits at speed, exits
        // with the full +15 push, and clears the arrival aleph on its own —
        // exactly why a native drone never turns back.
        float distFactor = (brakeOnArrival && distance < brakeStartDistance)
            ? Math.Clamp((distance - arrivalRadius) / (brakeStartDistance - arrivalRadius), 0f, 1f)
            : 1f;
        float alignment = Math.Clamp(-Orientation.TimesInverse(dir).Z, 0f, 1f);   // forward·dir
        float throttle = Math.Clamp(2f * distFactor * alignment - 1f, -1f, 1f);

        Controls = Controls with { Yaw = yaw, Pitch = pitch, Roll = 0f, Throttle = throttle };
    }

    /// <summary>
    /// P162 — the greatest effective range, in world units, that any currently
    /// mounted weapon can reach: the maximum over the ship's weapons of
    /// <c>projectileSpeed · projectileLifespan</c> (the furthest a round travels
    /// before despawning, <see cref="Weapon.GetLifespan"/> ·
    /// <see cref="Weapon.ProjectileType"/>'s <c>Speed</c>), or <c>0</c> when no
    /// weapon is mounted. Used to gate the Wingman's fire decision (fire only
    /// while the target is reachable) and to size the combat approach standoff
    /// so the ship settles inside range. Confirmed against the real data:
    /// <c>DataProjectileTypeIGC</c> carries both <c>Speed</c> and <c>Lifespan</c>
    /// (DataProjectileTypeIGC.cs:22-23) and <c>Weapon.FireWeapon</c> flies a
    /// round at <c>Speed</c> for <c>Lifespan</c> (Weapon.cs:232-233), so
    /// <c>Speed · Lifespan</c> is the honest reach — not a guessed constant.
    /// </summary>
    private float EstimateWeaponRange()
    {
        float max = 0f;
        foreach (var w in _weapons)
        {
            float reach = w.GetLifespan() * w.ProjectileType.Speed;
            if (reach > max) max = reach;
        }
        return max;
    }

    /// <summary>
    /// P171 — relative closing speed of <paramref name="target"/> as seen along
    /// THIS ship's own forward: <c>ownDirSpeed − targetDirSpeed</c>, each the
    /// <c>CosForward(v)·|v|</c> projection native computes
    /// (<c>shipIGC.cpp:2479-2481</c>). Here <c>forward·v = −Orientation.TimesInverse(v).Z</c>
    /// (the same CosForward-style dot product the P155 turn law and
    /// <see cref="SteerToward"/> already use, <c>Ship.cs:147-151, 3119</c>) —
    /// no new projection primitive. Positive means closing on the target,
    /// negative falling behind (matching the sign conventions of the native
    /// thresholds in <see cref="UpdateWingmanCombat"/>'s maneuvering block).
    /// </summary>
    private float ComputeRelativeSpeed(Ship target)
    {
        float ownDirSpeed = -Orientation.TimesInverse(Velocity).Z;              // shipIGC.cpp:2479
        float targetDirSpeed = -Orientation.TimesInverse(target.Velocity).Z;    // shipIGC.cpp:2480
        return ownDirSpeed - targetDirSpeed;                                    // shipIGC.cpp:2481
    }

    /// <summary>
    /// P171 — the reduced single-band range-maintenance throttle, the port of
    /// native's in-the-heat band (<c>shipIGC.cpp:2492-2512</c>). A strongly
    /// negative <see cref="ComputeRelativeSpeed"/> (falling behind / target
    /// pulling away) presses in with full forward throttle (<c>+1</c> =
    /// native's <c>forwardButtonIGC</c>); a strongly positive one (closing too
    /// fast / target inbound) backs off with full brake (<c>−1</c> = native's
    /// <c>backwardButtonIGC</c>); in between it matches the target's along-
    /// forward speed with native's graduated formula (:2507-2509) exactly.
    /// <para>The native block ALSO sets move-button bits alongside these
    /// throttles; in this port the only longitudinal control is the
    /// <c>Controls.Throttle</c> axis (<see cref="ExecuteMove"/>'s throttle-cruise
    /// branch, <c>Ship.cs:2379-2385</c>: <c>+1</c> = max forward, <c>−1</c> =
    /// brake/stop), so <c>forwardButtonIGC → +1</c> and
    /// <c>backwardButtonIGC → −1</c> is the exact translation — the buttons and
    /// the graduated axis are mutually exclusive longitudinal commands in
    /// native, never issued together (:2495 vs :2511), exactly as one
    /// <c>Throttle</c> scalar expresses either.</para>
    /// <para>Deliberately excluded (Stage-1 reduction, see writeup): the other
    /// three distance/time bands (approach, long-range close, give-up/re-target),
    /// the afterburner kicks, and the <c>criticalMovement</c> flag.</para>
    /// </summary>
    private float ComputeWingmanRangeThrottle(Ship target)
    {
        float relativeSpeed = ComputeRelativeSpeed(target);                     // shipIGC.cpp:2479-2481 (positive = closing)

        if (relativeSpeed < -WingmanClosingSpeedThreshold)
            return 1f;        // forwardButtonIGC → press in (:2494-2498)
        if (relativeSpeed > WingmanClosingSpeedThreshold)
            return -1f;       // backwardButtonIGC → back off (:2499-2502)

        // match speed — the graduated throttle (:2504-2512), ported exactly
        float targetDirSpeed = -Orientation.TimesInverse(target.Velocity).Z;    // shipIGC.cpp:2480
        float myMaxSpeed = EffectiveMaxSpeed();   // GetHullType()->GetMaxSpeed() (shipIGC.cpp:2506) — GA-scaled (GetHullType returns &m_myHullType)
        return targetDirSpeed >= myMaxSpeed
            ? 1f
            : targetDirSpeed <= 0f
                ? -1f
                : 2f * targetDirSpeed / myMaxSpeed - 1f;                        // shipIGC.cpp:2507-2509
    }


    /// <summary>
    /// P172 — the NPC ripcord-as-travel decision, wired ahead of every
    /// cross-cluster <see cref="CrossClusterWarpGoal"/> call site in
    /// <see cref="ApplyNpcAutopilot"/> (station / mining-asteroid / layer-asteroid
    /// branches — native's single <c>c_cmdPlan</c> trigger is pilot-type
    /// agnostic). Decides whether the current cross-cluster goal is travelled by
    /// <b>ripcord</b> instead of warp-pathing. Returns <c>true</c> when the
    /// ripcord path owns this tick (initiated now, or active already, or deferred
    /// awaiting a safety retry), in which case the caller must <b>not</b> warp-
    /// path; returns <c>false</c> when no ripcord anchor is reachable, in which
    /// case the caller falls through to the existing P157/158 warp-pathing
    /// unchanged. Mirrors native's call-site-2 structure (<c>shipIGC.cpp:4153-4172</c>),
    /// which runs <c>bShouldUseRipcord</c>/<c>IsSafeToRipcord</c> ahead of the
    /// plan-driven GotoPlan warp movement.</para>
    /// <para><b>Composition with warp-pathing (confirmed).</b> Ripcord takes
    /// priority whenever a valid friendly ripcord anchor is reachable in/around
    /// the target cluster — that is the whole point of native's
    /// <c>bShouldUseRipcord(pclusterTarget)</c> gate at <c>:4154</c>; the
    /// warp-path only engages in the <c>else</c> (no-anchor) case. This task
    /// adds the alternative, it does not touch the existing warp leg.</para>
    /// <para><b>Unsafe retry (simplified, stated).</b> Native's unsafe branch
    /// (<c>:4162-4166</c>) stores a pending ripcord and re-tests 5&nbsp;s later
    /// (<c>:2066-2067</c>) while GotoPlan simultaneously warp-paths. This port
    /// deliberately simplifies to "the ripcord path owns the tick": when an
    /// anchor is reachable but <c>IsSafeToRipcord()</c> fails, the ship defers
    /// (holds, not warp-pathing) and re-attempts after
    /// <see cref="RipcordRetryInterval"/> — guaranteeing the cross-cluster
    /// journey happens by ripcord, never racing a physical warp transit. Stated
    /// as the applied simplification in NPC_RIPCORD_TRAVEL_P172.md.</para>
    /// </summary>
    private bool TryRipcordOrDefer(short targetClusterId, double now, string what)
    {
        if (Mission is not { } mission) return false;
        Sector? target = null;
        for (int i = 0; i < mission.Sectors.Count; i++)
            if (mission.Sectors[i].Id == targetClusterId) { target = mission.Sectors[i]; break; }
        if (target is null) return false;                 // unknown sector — no ripcord possible; caller warp-paths

        // Already ripcording to exactly this cluster: the active countdown owns
        // the travel; never fight it with warp-steering (avoids a physical warp
        // transit racing the ripcord teleport).
        if (IsRipcordActive && RipcordModel is { } rm && rm.ClusterId == target.Id)
        {
            _npcPendingRipcordTarget = null;
            return true;
        }

        // Native :4154 — bShouldUseRipcord(pclusterTarget): is a friendly ripcord
        // station reachable in/around the target cluster? None reachable → the
        // ripcord alternative is unavailable; return false so the caller falls
        // through to the untouched P157/158 warp-pathing.
        // P324 (M8): the reachability BFS (FindRipcordAnchorCluster) depends only
        // on (this ship's current sector, the target sector) — both stable between
        // the ship's warps with a static warp graph — so its result is cached and
        // re-resolved only when that nav context changes (new target, or the ship
        // warped). The dynamic safety test (IsSafeToRipcord) below still runs every
        // tick; only the expensive static BFS is cached.
        long ripKey = NavKey(Sector?.Id ?? -1, target.Id);
        if (!_npcRipcordCached || _npcRipcordKey != ripKey)
        {
            _npcRipcordKey = ripKey;
            _npcRipcordRetryAt = double.NegativeInfinity;
            _npcRipcordCached = true;
            _npcCachedRipcordAnchor = FindRipcordAnchorCluster(target);
        }
        if (_npcCachedRipcordAnchor is null)
        {
            _npcPendingRipcordTarget = null;
            return false;
        }

        // Inside a prior unsafe refusal's 5 s retry window → keep deferring (no
        // warp-path, no repeated ripcord attempt) until the window lapses, then
        // re-test. Mirrors native's latched m_timeRequestRipcord cadence.
        if (now < _npcRipcordRetryAt)
        {
            _npcPendingRipcordTarget = target;
            return true;
        }

        if (IsSafeToRipcord())
        {
            _npcPendingRipcordTarget = null;
            _npcRipcordRetryAt = double.NegativeInfinity;
            mission.Site.RequestRipcord(this, target);
            StateM = (StateM | ShipControlState.DroneRip) & ~ShipControlState.MiningMask;
            IsMining = false; MiningAsteroid = null; // shipIGC.cpp:2073-2074
            // IIgcSite seam (native pigc->RequestRipcord, :4161)
            if (!_npcRipcordInitiatedLogged)
            {
                ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) — cross-cluster {what} in sector '{target.Name}' ({target.Id}): ripcord anchor reachable & safe → initiating ripcord");
                _npcRipcordInitiatedLogged = true;
                _npcRipcordUnsafeLogged = false;
            }
        }
        else
        {
            _npcPendingRipcordTarget = target;
            _npcRipcordRetryAt = now + RipcordRetryInterval;   // 5 s retry (native :4166, :2067)
            if (!_npcRipcordUnsafeLogged)
            {
                ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) — cross-cluster {what} in sector '{target.Name}' ({target.Id}): ripcord anchor reachable but UNSAFE → defer & retry in {RipcordRetryInterval}s");
                _npcRipcordUnsafeLogged = true;
                _npcRipcordInitiatedLogged = false;
            }
        }
        return true;   // the ripcord path owns this tick (initiated or deferred)
    }

    /// <summary>
    /// P172 — the port of native <c>CshipIGC::bShouldUseRipcord</c>
    /// (<c>shipIGC.cpp:4231-~4390</c>) narrowed to the <b>pilot-type-agnostic
    /// station-anchor core</b> (this task's scope): a breadth-first walk outward
    /// from <paramref name="target"/> through the warp graph, returning the first
    /// cluster (target itself or a neighbour) that hosts a <b>friendly</b>
    /// <c>c_sabmRipcord</c>-capable station, or <c>null</c> when none is reachable
    /// within the search bound. Returns the <em>anchor cluster</em> (scope item 2
    /// "return the anchor cluster if found").
    /// <para><b>Real-vs-drone split (confirmed by the gate, not assumed).</b>
    /// Native wraps the ship/probe-anchor tiers — allied <c>GetRipcordCluster</c>
    /// ships (<c>:4238-4286</c>) and <c>pcluster->GetProbes()</c> ripcord probes
    /// (<c>:4316-4333</c>) — in <c>if (m_pilotType &gt;= c_ptPlayer)</c>. A drone
    /// (<c>pilotType &lt; c_ptPlayer</c>) only ever considers the <c>FindTarget(
    /// this, c_ttFriendly | c_ttStation, NULL, pcluster, NULL, NULL,
    /// c_sabmRipcord)</c> station test (<c>:4307-4311</c>) plus the pure warp-graph
    /// BFS that repeatedly applies it. This task ports exactly that station core
    /// and no ship/probe branch (explicitly out of scope).</para>
    /// <para><b>BFS shape.</b> Mirrors <see cref="Model.Sector.FindPathToward"/>'s
    /// plain unweighted traversal (and native's own two-list bracket walk,
    /// <c>:4361-4381</c>) as a level-order sweep, bounded by native's two
    /// termination conditions: no further frontier (<c>:4372</c>) or the search
    /// stepping no closer than the ship (<c>dShip-- &lt;= 1</c>, <c>:4373</c>),
    /// where <c>dShip</c> is the warp-hop distance from the ship to the target
    /// (<c>GetDistance</c>, <c>:4236</c>).</para>
    /// </summary>
    private Sector? FindRipcordAnchorCluster(Sector target)
    {
        if (HullType.HasCapability(DataHullTypeIGC.HabmNoRipcord))
            return null;                                  // :4232-4233 (no ripcord capability)
        if (Sector is not { } shipSector || ReferenceEquals(target, shipSector))
            return null;                                  // :4234 (already there → nothing to ripcord across)
        if (Mission is not { } mission) return null;

        int dShip = WarpHopDistance(shipSector, target);  // GetDistance(this, target, shipSector), :4236

        // P1144 — the bracket walk itself is the shared RipcordAnchor core (the
        // same search the player client autopilot now runs). This adapter answers
        // the STATION tier only: native gates the ship/probe tiers behind
        // `m_pilotType >= c_ptPlayer` (:4238, :4316) and an NPC is a drone, so
        // those return false. The bound argument is `dShip - 1` so the NPC's
        // established pre-P1144 reach is EXACTLY preserved (the old local
        // level-order loop searched dShip-1 levels; RipcordAnchor.Find tests
        // native's `dShip-- <= 1`, which is one level wider at dShip == 2) —
        // "do not change NPC behaviour" wins over silently widening it here.
        var anchor = RipcordAnchor.Find(target.Id, dShip - 1, new NpcAnchorView(this));
        return anchor is { } id ? mission.GetCluster(id) : null;
    }

    /// <summary>P1144 — the NPC (drone) <see cref="RipcordAnchor.IAnchorView"/>:
    /// friendly <c>c_sabmRipcord</c> stations only, warp neighbours over the
    /// mission's own warp graph (native <c>CanSee(w)</c> is the port's existing
    /// all-warps simplification in this path, kept).</summary>
    private readonly struct NpcAnchorView(Ship ship) : RipcordAnchor.IAnchorView
    {
        public bool HasStation(short cluster) =>
            ship.Mission!.GetCluster(cluster) is { } c && ship.HasFriendlyRipcordStation(c);
        public bool HasShip(short cluster) => false;      // :4238-4286 — player tier only
        public bool HasProbe(short cluster) => false;     // :4316-4333 — player tier only
        public IReadOnlyList<short> Neighbours(short cluster)
        {
            var sector = ship.Mission!.GetCluster(cluster);
            if (sector is null) return Array.Empty<short>();
            var into = new List<short>(sector.Warps.Count);
            foreach (var w in sector.Warps)
                if (w.Destination is { } dest) into.Add(dest.Id);
            return into;
        }
    }

    /// <summary>P172 — does <paramref name="c"/> hold a station on this ship's own
    /// side whose station type is <c>c_sabmRipcord</c>-capable? The faithful,
    /// concrete port of native's <c>FindTarget(this, c_ttFriendly | c_ttStation,
    /// NULL, pcluster, NULL, NULL, c_sabmRipcord)</c> (<c>shipIGC.cpp:4307-4311</c>)
    /// — the same friendly-station tier <c>Server.FindRipcordModel</c> (P111)
    /// uses for the actual anchor resolution (<c>Server.cs:4932-4938</c>).</summary>
    private bool HasFriendlyRipcordStation(Sector c)
    {
        if (SideId is not { } side || Mission is not { } mission) return false;
        var core = mission.Core;
        foreach (var st in c.Stations)
        {
            if (st.SideId != side) continue;
            if (core.StationTypes.TryGetValue(st.StationTypeId, out var stype) &&
                stype.HasCapability(DataStationTypeIGC.SabmRipcord))
                return true;
        }
        return false;
    }

    /// <summary>P172 — warp-graph hop distance from <paramref name="a"/> to
    /// <paramref name="b"/> (the port of <c>GetDistance(this, pcluster,
    /// pclusterShip)</c>, <c>shipIGC.cpp:4236</c>): 0 if the same sector, else the
    /// number of warps in a shortest path, or <see cref="int.MaxValue"/> when the
    /// two are disconnected (the search then terminates purely on the empty-
    /// frontier condition). Plain unweighted BFS, same shape as
    /// <see cref="Model.Sector.FindPathToward"/>.</summary>
    private static int WarpHopDistance(Sector a, Sector b)
    {
        if (ReferenceEquals(a, b)) return 0;
        var visited = new HashSet<Sector> { a };
        var frontier = new Queue<(Sector, int)>();
        foreach (var w in a.Warps)
            if (w.Destination is { } d && visited.Add(d))
                frontier.Enqueue((d, 1));
        while (frontier.TryDequeue(out var cur))
        {
            if (ReferenceEquals(cur.Item1, b)) return cur.Item2;
            foreach (var w in cur.Item1.Warps)
                if (w.Destination is { } d && visited.Add(d))
                    frontier.Enqueue((d, cur.Item2 + 1));
        }
        return int.MaxValue;
    }

    /// <summary>
    /// P172 — the port of native <c>CshipIGC::IsSafeToRipcord</c>
    /// (<c>shipIGC.cpp:4200-4229</c>), the pure predicate "may I begin a ripcord
    /// spin-up without colliding with anything in my drift path?" Native computes
    /// how far the ship will drift during the ripcord's spin-up under the same
    /// <c>dV/dT = −kV</c> drag the port's own P155 <c>GotoPlan</c> doc discusses,
    /// folds it into an <em>effective horizon</em> <c>tMax = 1 + s/v0</c>, and
    /// runs <c>Dodge(this, NULL, &amp;state, false, tMax)</c>, returning
    /// <c>state == 0</c> (no avoidance needed) as "safe".
    /// <para><b>Formula</b> (<c>:4204-4219</c>): stopped (<c>speed² &lt; 1</c>)
    /// is safe outright; otherwise <c>tRipcord = GetRipcordSpeed()</c> — the
    /// hull's ripcord-speed field used as the <em>full spin-up duration</em>,
    /// matching <see cref="RipcordSpeed"/>'s interpretation (this port's
    /// <c>Ship.cs:494-497</c>), <em>not</em> the live countdown
    /// (<see cref="RipcordTimeLeft"/>) — <c>v0 = |velocity|</c>,
    /// <c>k = thrust / (vMax·mass)</c>, <c>s = v0·(1−e^(−k·tRipcord))/k</c>
    /// (the drifted distance), <c>tMax = 1 + s/v0</c> ("a bit of a fudge",
    /// <c>:4220</c>). The ship is safe iff no scan candidate has a closest-approach
    /// time <c>t ≤ tMax</c> — <c>Dodge</c>'s positive-<c>tMax</c> branch
    /// (<c>common.cpp:1749</c>).</para>
    /// <para><b>Scan reuse.</b> The imminence question is answered with the SAME
    /// utility <see cref="TryComputeDodgeGoal"/> (P168) uses —
    /// <see cref="SolveForImpact"/> — over the same candidate universe (same-side
    /// ships, asteroids, stations), with the same relative-motion shapes
    /// (<c>other.Velocity − Velocity</c> for a ship, <c>−Velocity</c> for a
    /// static asteroid/station). Native passes <c>pmodelIgnore = NULL</c> to this
    /// particular <c>Dodge</c> call (<c>:4222</c>), so the ship's own nav target
    /// is deliberately NOT excluded here (unlike the P168/P170 waypoint dodges
    /// that pass <c>pmodelSkip</c>).</para>
    /// </summary>
    public bool IsSafeToRipcord()
    {
        // P1144 — the formula + scan is now the shared <see cref="RipcordSafety"/>
        // core so the P1144 client autopilot runs the SAME predicate (native runs
        // it in the player's own IGC, shipIGC.cpp:4154-4170). Candidate universe
        // and filter are unchanged (this ship's own sector models).
        var hazards = CollectRipcordHazards();
        return RipcordSafety.IsSafe(Position, Velocity, 0.5f * HullType.Length + 1.0f,
            RipcordSpeed,                     // GetRipcordSpeed() — the full spin-up time (:4208)
            EffectiveMaxSpeed(),              // GetMaxSpeed() (shipIGC.cpp:4210 — GA-scaled)
            EffectiveThrust(),                // GetThrust() (shipIGC.cpp:4211 — GA-scaled)
            Mass,                             // GetMass()
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(hazards));
    }

    // P1144 — the per-call hazard snapshot <see cref="IsSafeToRipcord"/> scans.
    // Reused across ticks (a ripcord decision can run every tick while deferred),
    // so a safety test does not allocate a list per call.
    private List<ShipDodgeLaw.Obstacle>? _ripcordHazards;

    /// <summary>
    /// P1144 — build the <see cref="ShipDodgeLaw.Obstacle"/> snapshot native's
    /// <c>Dodge(this, NULL, &amp;state, false, tMax)</c> walks: the ship's own
    /// cluster models with <c>Ignore()</c> (common.cpp:1642-1690) resolved to the
    /// <c>Ignore</c> flag. Same universe and order as the pre-P1144 local scan
    /// before the P1144 extraction (ships → asteroids → stations → probes &
    /// enemy mines), so NPC behaviour is byte-identical.
    /// </summary>
    private List<ShipDodgeLaw.Obstacle> CollectRipcordHazards()
    {
        var hazards = _ripcordHazards ??= new(32);
        hazards.Clear();
        if (Sector is not { } sector) return hazards;
        float speed2 = Velocity.LengthSquared();

        foreach (var other in sector.GetShipUpdateCandidates())
        {
            if (ReferenceEquals(other, this)) continue;
            hazards.Add(new(other.Position, other.Velocity, 0.5f * other.HullType.Length,
                IgnoreRipcordShip(other))); // Igc/common.cpp:1648-1680
        }
        foreach (var rock in sector.Mineable)
        {
            if (rock.Dead || rock.Data.Position is not { Length: 3 } p) continue;
            hazards.Add(new(new Vector3(p[0], p[1], p[2]), Vector3.Zero, rock.Radius, false));
        }
        foreach (var station in sector.StationRuntimes)
        {
            if (station.Dead) continue;
            hazards.Add(new(station.Center, Vector3.Zero, station.Radius, false));
        }
        foreach (var model in sector.Models)
        {
            float radius;
            if (model is Probe { Dead: false } probe) radius = probe.ProbeType.Radius;
            else if (model is Mine { Fraction: > 0 } mine && speed2 > 50 * 50 && !IsFriendlySide(mine.SideId))
                radius = mine.MineType.Radius;
            else continue;
            hazards.Add(new(model.Position, Vector3.Zero, radius, false));
        }
        return hazards;
    }


    /// <summary>
    /// P157/P158 — the cross-cluster leg of <see cref="ApplyNpcAutopilot"/>'s
    /// goal resolution. When the decided target's <c>ClusterId</c> (a station's
    /// <see cref="DataStationIGC.ClusterId"/> or an asteroid's
    /// <see cref="DataAsteroidIGC.ClusterId"/>) differs from the ship's own
    /// <see cref="Sector"/>, resolve the target's <see cref="Sector"/> and
    /// path-find (<see cref="Model.Sector.FindPathToward"/>) the next warp on
    /// the way, returning that warp's world position as the steering goal;
    /// <see cref="Model.Sector.ResolveAlephCollisions"/> then transits the ship
    /// through it automatically once it arrives (Sector.cs:1653) — no new
    /// transit code (the session's "mechanics already built" finding). Because
    /// the goal is re-resolved every tick, a ship that warps mid-journey
    /// naturally re-paths from its new sector on the next tick; once it reaches
    /// the target's sector the same-cluster branch in the caller takes over and
    /// steers directly at the target. P324 caches each leg; P923 adds discovery
    /// invalidation under the seen-routing opt-in.
    /// <para><b>Generalized in P158.</b> P157 built this hardcoded to
    /// <see cref="DataStationIGC"/> (though it only ever read
    /// <c>st.ClusterId</c> — the station's own position is irrelevant here, the
    /// method returns the <em>warp's</em> position, not the final destination's),
    /// so P158 parametrizes it on the bare <c>targetClusterId</c> plus a log
    /// descriptor <c>what</c>, letting the <b>asteroid</b> branch of
    /// <see cref="ApplyNpcAutopilot"/> reuse the identical cross-cluster leg it
    /// previously lacked entirely — that branch had no cross-cluster check or
    /// path-finding at all and would otherwise have steered at a foreign
    /// sector's raw position coordinates as if they were local (a real, silent
    /// bug that only the now-shipped cross-cluster asteroid search would ever
    /// trigger).</para>
    /// </summary>
    /// <remarks>
    /// <para><b>Fallbacks are silent stand-bys, never guesses.</b> If the
    /// mission is unbound, the target sector is absent from it, or no warp path
    /// exists, the method returns <c>null</c> — the caller then leaves the ship
    /// with no goal and leaves the existing controls alone, exactly the pre-P157
    /// no-goal behavior. P324 caches a miss; P923 retries after discovery or a
    /// personal scanner-view change (one logged line, not a per-tick thrash).</para>
    /// </remarks>
    private Vector3? CrossClusterWarpGoal(short targetClusterId, string what)
    {
        if (Mission is not { } mission)
        {
            LogNoPath($"no mission — cannot resolve target sector {targetClusterId}");
            return null;
        }

        // The target sector is resolved through this port's existing
        // sectors-by-id lookup (Mission.Sectors searched by Sector.Id — the
        // same shape Server.cs:2748 / Mission.cs:366 use); no new index added.
        Sector? target = null;
        foreach (var candidate in mission.Sectors)
            if (candidate.Id == targetClusterId) { target = candidate; break; }
        if (target is null)
        {
            LogNoPath($"{what} is in sector {targetClusterId}, not present in the mission");
            return null;
        }

        if (Sector is not { } sector)
        {
            LogNoPath($"no warp path from sector '{Sector?.Name}' to '{target.Name}' ({targetClusterId}) for {what}");
            return null;
        }

        // P324/P923: retain hits AND misses until the navigation context changes.
        // With seen routing, discovery or a changed personal view also invalidates.
        long key = NavKey(sector.Id, targetClusterId);
        long viewVersion = WarpNavigationViewVersion();
        if (_npcNavCached && _npcNavKey == key && _npcNavViewVersion == viewVersion)
        {
            if (_npcCachedWarpGoal is { } cachedGoal)
            {
                IntendedNextWarpId = _npcCachedWarpGoalWarpId;   // P591c — stamp the warp this leg routes toward
                return cachedGoal;
            }
            _npcCrossClusterDepartureLogged = false;
            return null;
        }

        _npcNavViewVersion = viewVersion;
        if (sector.FindPathToward(target, this) is not { } warp)
        {
            _npcNavKey = key;
            _npcNavCached = true;
            _npcCachedWarpGoal = null;
            LogNoPath($"no warp path from sector '{Sector?.Name}' to '{target.Name}' ({targetClusterId}) for {what}");
            return null;
        }
        if (warp.Warp.Position is not { Length: 3 } wp)
        {
            LogNoPath($"warp {warp.Warp.WarpId} toward '{target.Name}' has no position");
            return null;
        }

        // A steerable warp goal exists: log the departure once so a sustained
        // cross-cluster journey yields a single line, not one per tick.
        if (!_npcCrossClusterDepartureLogged)
        {
            ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) — cross-cluster {what} is in sector " +
                              $"'{target.Name}' ({targetClusterId}); steering toward warp {warp.Warp.WarpId} at ({wp[0]:0},{wp[1]:0},{wp[2]:0})");
            _npcCrossClusterDepartureLogged = true;
        }
        _npcCrossClusterNoPathLogged = false;     // re-arm the stand-by log — we found a way this tick

        var goal = new Vector3(wp[0], wp[1], wp[2]);
        IntendedNextWarpId = warp.Warp.WarpId;      // P591c — stamp the warp this leg routes toward
        _npcNavKey = key;
        _npcNavCached = true;
        _npcCachedWarpGoal = goal;
        _npcCachedWarpGoalWarpId = warp.Warp.WarpId;
        return goal;
    }

    /// <summary>P157 — log a cross-cluster stand-by exactly once (transition-guarded
    /// by <see cref="_npcCrossClusterNoPathLogged"/>), so a permanently unreachable
    /// target reports a single clean line instead of a per-tick flood or a silent
    /// stall. Returns the caller's <c>null</c> goal.</summary>
    private void LogNoPath(string why)
    {
        if (!_npcCrossClusterNoPathLogged)
        {
            ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) — cross-cluster PlanTarget: {why}; standing by (clean no-op, no crash/no thrash)");
            _npcCrossClusterNoPathLogged = true;
        }
        _npcCrossClusterDepartureLogged = false;  // leaving cross-cluster steering
    }

    /// <summary>
    /// P156 — the miner decision cycle, the decision-only remainder of the
    /// autonomous NPC economy loop (everything it dispatches — movement
    /// <see cref="ApplyNpcAutopilot"/>, mining <see cref="Model.Sector.ResolveMining"/>,
    /// selling <c>ServerHost</c>'s dock-sell path — already exists; this method
    /// only picks which of the two already-working halves the ship walks toward
    /// right now). Called for an idle, undocked <see cref="IsNpc"/> ship: when
    /// the bag is not full (<see cref="Ore"/> &lt; <see cref="MineCapacity"/>)
    /// it targets the nearest mineable asteroid
    /// (<see cref="FindNearestMinableAsteroidAnyCluster"/> — widened in P158 to
    /// search other sectors when its own has no rock); when the bag is full
    /// (<see cref="Ore"/> &gt;= <see cref="MineCapacity"/>) it targets the
    /// nearest friendly <see cref="DataStationTypeIGC.SabmUnload"/>-capable
    /// station (<see cref="FindNearestFriendlyStationAnyCluster"/>, likewise
    /// widened — no second station search). Both widenings search the ship's
    /// own sector first (hop 0), so the common local case behaves exactly as
    /// before; the cross-cluster fallback only fires when the own sector has
    /// nothing, closing the loop the P149/P156 same-sector-only searches left
    /// open.
    /// </summary>
    /// <remarks>
    /// <para><b>Mutual exclusion</b> — native models "heading to mine OR
    /// heading to sell" as the single <c>c_cmdPlan</c> pointer, so whenever this
    /// cycle sets one target it clears the other (<see cref="MiningAsteroidTarget"/>
    /// ↔ <see cref="PlanTarget"/>): an NPC is never heading to both at once.</para>
    /// <para>Only Miner pilots run this cycle. P652 also applies the native
    /// default hide decision before selecting a new mining trip.</para>
    /// <para><b>Full bag (P1141/D-01).</b> Native decides the sell leg while the
    /// asteroid is still the plan target (shipIGC.cpp:2224-2233): a rock that
    /// still holds at least half a capacity becomes a PLAN goto and
    /// <c>c_cmdAccepted</c> stays the mine order ("will come back"), while a
    /// nearly mined-out rock (<c>GetOre() &lt; capacity * 0.5f</c>, :2226-2227)
    /// replaces the accepted mine order with the sell. The caller therefore no
    /// longer clears <see cref="MiningAsteroidTarget"/> first; this method keeps
    /// it for the "will come back" case and clears it only when the rock is
    /// nearly tapped out.</para>
    /// </remarks>
    private void DecideMiningOrSelling(bool tapped = false)
    {
        _runawayCheckInterval = 5f; // PickDefaultOrder, shipIGC.h:2216
        if (TryTakeCover())
        {
            _runawayCheckInterval = 90f; // shipIGC.h:2243
            return;
        }

        if (Ore < EffectiveMineCapacity() * (tapped ? 0.5f : 1f))
        {
            if (FindNearestMinableAsteroidAnyCluster() is { } rock && rock.Data.Position is { Length: 3 } rp)
            {
                MiningAsteroidTarget = rock;
                PlanTarget = null;                         // mutual exclusion: mining XOR selling (native single c_cmdPlan)
                _npcStuckLogged = false;   // P318: leaving the stuck state — re-arm the stand-by guard
                ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) idle, ore {Ore:0}/{EffectiveMineCapacity():0} < cap → mining asteroid {rock.Data.AsteroidId} '{rock.Data.Name}' at ({rp[0]:0},{rp[1]:0},{rp[2]:0})");
            }
            else
            {
                // No mineable rock reachable: stand by (do not spin — the
                // next tick retries naturally since the ship still has no target).
                LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) idle, ore {Ore:0}/{EffectiveMineCapacity():0} — no mineable asteroid reachable from sector '{Sector?.Name}', standing by");
            }
        }
        else
        {
            // SIM-0107: native shipIGC.cpp:2224-2232 prefers a safe (cowardly)
            // unload station first, then any friendly unload station.
            if ((FindNearestFriendlyStationAnyCluster(DataStationTypeIGC.SabmUnload, cowardly: true)
                 ?? FindNearestFriendlyStationAnyCluster(DataStationTypeIGC.SabmUnload)) is { } station)
            {
                // SIM-0107 / D-01: if the rock we just filled at still holds
                // less than half a capacity of ore, native sets the sell as
                // Accepted (so the miner does not return); otherwise it stays
                // Plan, the accepted mine order survives and brings the ship
                // back (shipIGC.cpp:2226-2229).
                var filledRock = MiningAsteroidTarget ?? _departingMineAsteroid;
                bool rockNearlyDepleted = filledRock is { } rock &&
                    rock.OreRemaining < EffectiveMineCapacity() * 0.5f;
                if (rockNearlyDepleted)
                {
                    // Depleted rock: make the sell the accepted order so the
                    // miner does not return.
                    AcceptedTarget = station;
                    AcceptedCommandId = OrderChange.CidGoto;
                    PlanTarget = null;
                    PlanCommandId = OrderChange.CidNone;
                    MiningAsteroidTarget = null;               // the sell replaces the mine order (shipIGC.cpp:2226-2227)
                }
                else
                {
                    // Plenty of ore left: plan the sell trip and KEEP the
                    // accepted mine order (MiningAsteroidTarget) so the miner
                    // comes back after unloading (shipIGC.cpp:2228-2229).
                    PlanTarget = station;
                    PlanCommandId = OrderChange.CidGoto;       // SetCommand(c_cmdPlan, ..., c_cidGoto) — same tag as take-cover (shipIGC.h:2240)
                }
                _npcStuckLogged = false;   // P318: leaving the stuck state — re-arm the stand-by guard
                ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) full, ore {Ore:0}/{EffectiveMineCapacity():0} → selling at station {station.StationId} '{station.Name}' (SabmUnload)");
            }
            else
            {
                // Bag full but no unload-capable friendly station reachable:
                // stand by (do not spin — the next tick retries naturally).
                LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) full, ore {Ore:0}/{EffectiveMineCapacity():0} — no unload-capable friendly station reachable from sector '{Sector?.Name}', standing by");
            }
        }
    }

    /// <summary>
    /// P161 — the <see cref="PilotTypeLayer"/> default-order decision: for an
    /// idle, undocked Layer NPC, pick the least-targeted reachable neutral
    /// asteroid (<see cref="FindLeastTargetedAsteroidAnyCluster"/>) and commit
    /// to it via <see cref="LayerAsteroidTarget"/>, which
    /// <see cref="ApplyNpcAutopilot"/> then steers toward. This is the port of
    /// native <c>PickDefaultOrder</c>'s <c>c_ptLayer</c> case
    /// (<c>Igc/shipIGC.h:2417-2434</c>): <c>FindTarget</c> for the least-targeted
    /// neutral asteroid then <c>SetCommand(c_cmdAccepted, pmodel, c_cidGoto)</c>.
    /// It deliberately does <b>not</b> deploy anything once there — matching
    /// native's bounded default-order behavior (the actual mine/probe-laying is
    /// a separate, later deployable-object system; see the explicit exclusion in
    /// NPC_LAYER_DEFAULT_ORDER_P161.md).
    /// </summary>
    /// <remarks>
    /// <para><b>Idle-undocked gate, not native's <c>bDocked</c> gate.</b> Native
    /// breaks out unless <c>bDocked</c> (<c>shipIGC.h:2419-2420</c>) — Layer
    /// ships there are spawned docked and get their first order on launch. This
    /// port's <see cref="Server.SpawnNpcShip"/> places ships flying directly in
    /// a sector (no docking concept at spawn), so the already-established port
    /// convention — the Miner cycle decides when idle and undocked
    /// (<see cref="DecideMiningOrSelling"/>'s
    /// <c>MiningAsteroidTarget is null &amp;&amp; StationId is null</c> gate) —
    /// is followed here: decide when <see cref="LayerAsteroidTarget"/> is null
    /// and undocked (<see cref="StationId"/> null). A deliberate, consistent
    /// deviation from native's literal <c>bDocked</c> gate, stated not silently
    /// dropped.</para>
    /// <para><b>Separation from the Miner cycle.</b> Sets only
    /// <see cref="LayerAsteroidTarget"/> — never <see cref="MiningAsteroidTarget"/>
    /// — so a Layer and a Miner on the same side never contend over the same
    /// target slot (native's single <c>c_cmdPlan</c> pointer distinction is
    /// reflected here as separate per-purpose slots).</para>
    /// </remarks>
    private void DecideLayerDefaultOrder()
    {
        _runawayCheckInterval = 5f; // PickDefaultOrder, shipIGC.h:2216

        if (FindLeastTargetedAsteroidAnyCluster() is { } rock && rock.Data.Position is { Length: 3 } rp)
        {
            LayerAsteroidTarget = rock;
            _npcStuckLogged = false;   // P318: leaving the stuck state — re-arm the stand-by guard
            ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) idle layer (pilotType {PilotType}) → least-targeted asteroid {rock.Data.AsteroidId} '{rock.Data.Name}' at ({rp[0]:0},{rp[1]:0},{rp[2]:0})");
        }
        else
        {
            // No reachable neutral asteroid: stand by (do not spin — the next
            // tick retries naturally since the ship still has no target), the
            // same no-op the Miner cycle's no-rock branch uses.
            LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) idle layer — no reachable neutral asteroid from sector '{Sector?.Name}', standing by");
        }
    }

    /// <summary>
    /// P162 — the <see cref="PilotTypeWingman"/> default-order decision: for an
    /// idle, undocked Wingman NPC, pick the nearest enemy ship in its current
    /// sector (<see cref="FindNearestEnemyShip"/>) and commit to it via
    /// <see cref="AttackTarget"/>. This is the port of native
    /// <c>PickDefaultOrder</c>'s <c>c_ptWingman</c> case
    /// (<c>Igc/shipIGC.h:2436-2455</c>): offer the training/co-op
    /// <c>HandlePickDefaultOrder</c> hook first, then use the <c>FindTarget(this, c_ttEnemy | c_ttShip |
    /// c_ttNearest, NULL, pcluster, ...)</c> fallback, and
    /// <c>SetCommand(c_cmdAccepted, pmodel, c_cidAttack)</c>
    /// (<c>shipIGC.h:2441-2447</c>).
    /// </summary>
    /// <remarks>
    /// <para><b>Idle-undocked gate.</b> Follows the already-established port
    /// convention — decide only when fully idle (<see cref="AttackTarget"/>
    /// null) and undocked (<see cref="StationId"/> null) — the same shape the
    /// Miner (<see cref="DecideMiningOrSelling"/>) and Layer
    /// (<see cref="DecideLayerDefaultOrder"/>) cycles use, and a deliberate,
    /// consistent stand-in for native's <c>bDocked</c> gate (this port's NPCs
    /// spawn flying, not docked). Once it commits to an enemy it is no longer
    /// idle, so it does not churn.</para>
    /// <para>Default acquisition stays in the current sector (shipIGC.h:2441-2443).
    /// Ship.NpcUpdates.cs owns native combat, sight-loss memory, and the
    /// accepted-order pursuit/goto transitions.</para>
    /// </remarks>
    private void DecideWingmanDefaultOrder()
    {
        _runawayCheckInterval = 5f; // PickDefaultOrder, shipIGC.h:2216

        // Native Igc/shipIGC.h:2438-2440: a host-provided order suppresses
        // ordinary enemy acquisition (training/co-op use this override).
        if (Mission?.Site.HandlePickDefaultOrder(this) == true) return;

        if (FindNearestEnemyShip() is { } enemy)
        {
            // Local training uses native model-valued command slots. The
            // fallback must accept the attack too, just like the M6/M10 hook;
            // merely setting the execution target leaves c_cmdAccepted empty.
            // Igc/shipIGC.h:2438-2447,766-773.
            if (Mission?.IsTraining == true) SetCommand(OrderChange.CmdAccepted, enemy, OrderChange.CidAttack);
            else SetWingmanAttackOrder(enemy);
            _npcStuckLogged = false;   // P318: leaving the stuck state — re-arm the stand-by guard
            // P872/SIM-0270 — native emits "Attacking %s" with the target's
            // model name on the accepted default attack, only when the host
            // override returned false and a target exists (shipIGC.h:2441-2450).
            SendDroneChat(DroneInTransitSound, $"Attacking {ModelName(enemy)}");
            ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) idle wingman (pilotType {PilotType}) → attacking enemy ship {enemy.Id} (side {enemy.SideId}) at ({enemy.Position.X:0},{enemy.Position.Y:0},{enemy.Position.Z:0})");
        }
        else
        {
            // No hook order and no enemy: native clears the accepted slot,
            // rather than retaining an obsolete repair command or going home.
            // Igc/shipIGC.h:2458-2459.
            if (Mission?.IsTraining == true) SetCommand(OrderChange.CmdAccepted, null, OrderChange.CidNone);
            // No enemy in this sector: stand by (do not spin — the next tick
            // retries naturally since the ship still has no target), the same
            // no-op the Miner's/Layer's no-target branches use.
            LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) idle wingman — no enemy ship in sector '{Sector?.Name}', standing by");
        }
    }

    /// <summary>
    /// P165 — the <see cref="PilotTypeBuilder"/> default-order decision: for an
    /// idle, undocked Builder NPC with a configured
    /// <see cref="BuilderStationType"/>, pick the least-targeted reachable
    /// neutral asteroid (<see cref="FindLeastTargetedAsteroidAnyCluster"/>) and
    /// actually <b>start a build</b> on it via
    /// <see cref="Model.Sector.StartBuildingEffect"/>. This is the port of
    /// native <c>PickDefaultOrder</c>'s <c>c_ptBuilder</c> case
    /// (<c>Igc/shipIGC.h:2388-2415</c>): <c>FindTarget</c> for the least-
    /// targeted neutral asteroid then <c>SetCommand(c_cmdAccepted, pmodel,
    /// c_cidBuild)</c>. Unlike the Layer case (which only travels to the rock),
    /// a Builder commits to an actual construction — the loop this task closes,
    /// letting Stage 1's (P163) mechanic trigger autonomously instead of by a
    /// test calling <see cref="Model.Sector.StartBuildingEffect"/> directly.
    /// </summary>
    /// <remarks>
    /// <para><b>Identical search to the Layer case, reused not reimplemented.</b>
    /// Native's <c>c_ptBuilder</c> (<c>shipIGC.h:2388-2415</c>) and
    /// <c>c_ptLayer</c> (<c>shipIGC.h:2417-2434</c>) cases share the exact
    /// <c>FindTarget</c> shape — <c>c_ttNeutral | c_ttAsteroid | c_ttNearest |
    /// c_ttLeastTargeted | c_ttAnyCluster | c_ttCowardly</c> — differing only in
    /// the trailing ability-bitmask argument (<c>m_abmOrders</c> for Builder, a
    /// a plain <c>0</c> for Layer). P280 added the optional
    /// <c>requiredAabm</c> mask to
    /// <see cref="FindLeastTargetedAsteroidAnyCluster"/> so the Builder filters
    /// contenders to rocks matching its station type's
    /// <see cref="DataStationTypeIGC.AabmBuild"/> (native
    /// <c>FindTarget(m_abmOrders)</c>, shipIGC.h:2393-2397), while the Layer
    /// passes <c>null</c> and stays unfiltered (native's <c>0</c>).</para>
    /// <para><b>Configured station type, not discovered.</b> Decides only when
    /// <see cref="BuilderStationType"/> is non-null; if it is null the Builder
    /// has nothing to build and stands by (logged), matching the no-target
    /// no-op precedent of <see cref="DecideMiningOrSelling"/> /
    /// <see cref="DecideLayerDefaultOrder"/> / <see cref="DecideWingmanDefaultOrder"/>.</para>
    /// <para><b>Idle-undocked gate, mirroring the other cycles.</b> Decides only
    /// when not already building (<c>!<see cref="IsBuilding"/></c>) and undocked
    /// (<see cref="StationId"/> null) — the same shape the Miner
    /// (<see cref="DecideMiningOrSelling"/>) / Layer (<see cref="DecideLayerDefaultOrder"/>) /
    /// Wingman (<see cref="DecideWingmanDefaultOrder"/>) cycles use, and a
    /// deliberate, consistent stand-in for native's <c>bDocked</c> gate (this
    /// port's NPCs spawn flying, not docked). Once a build is registered
    /// <see cref="IsBuilding"/> becomes <c>true</c>, so the ship is no longer
    /// idle and does not churn.</para>
    /// <para><b>Edge case explicitly out of scope.</b> Native's
    /// <c>m_abmOrders == c_aabmBuildable → c_cidGoto</c> special case
    /// (<c>shipIGC.h:2390,2403</c>) has no clean port given the ability-mask
    /// simplification above; a Builder here always starts a real build when it
    /// finds a target, never a plain Goto.</para>
    /// </remarks>
    private void DecideBuilderDefaultOrder()
    {
        _runawayCheckInterval = 5f; // PickDefaultOrder, shipIGC.h:2216

        if (BuilderStationType is not { } stationType)
        {
            // No configured station type: nothing to build — stand by (do not
            // spin; the next tick retries naturally since IsBuilding is false),
            // the same no-op the other decision cycles' no-config branches use.
            LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) idle builder (pilotType {PilotType}) — no configured BuilderStationType, standing by");
            return;
        }
        // A build registers against the ship's sector; a placed (ticking) ship
        // is always in one, but be explicit/defensive like the other cycles.
        if (Sector is not { } sector)
        {
            LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) idle builder — no sector, cannot build, standing by");
            return;
        }

        // P458 — a bucket-spawned constructor (WaitsForBuildOrder) does NOT
        // auto-build: native rewrites its default c_cidBuild to a goto-then-
        // DoNothing so it waits for a Build order (FedSrv.CPP:11358-11366).
        // The port collapses the travel phase away, so the gate is simply "stand
        // by instead of starting a build" — a subsequent P425 Build order at a
        // matching rock starts the construction via StartBuildIfLegal →
        // StartBuildingEffect.
        if (WaitsForBuildOrder)
        {
            LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) constructor standing by — bucket-spawned (WaitsForBuildOrder), no auto-build (native 'Don't auto-build', FedSrv.CPP:11358-11366); awaits a Build order");
            return;
        }

        if (FindLeastTargetedAsteroidAnyCluster(stationType.AabmBuild) is { } rock && rock.Data.Position is { Length: 3 } rp)
        {
            // H-18: single-commitment — never send two constructors to the same
            // asteroid. Another builder already owns this rock, so pick again
            // next tick rather than duplicating the build (avoid occupied rocks).
            if (HasBuildAt(rock)) return;
            BuilderAsteroidTarget = rock; // fly before drilling; shipIGC.cpp:2810-2827
            TryStartBuilderBuild(sector.LastUpdate);
            _npcStuckLogged = false;   // P318: leaving the stuck state — re-arm the stand-by guard
            // P872/SIM-0269 — native builder default-order chatter: "Building
            // %s at %s" (station type name at the asteroid's model name) is
            // emitted only for an accepted c_cidBuild (NOT the goto branch) at
            // SetCommand acceptance (shipIGC.h:2404-2410). The port's decision
            // commit is the accepted build; WaitsForBuildOrder constructors
            // (the native goto rewrite, FedSrv.CPP:11358-11366) and
            // occupied-rock retries return above without emitting.
            SendDroneChat(DroneInTransitSound, $"Building {stationType.Name} at {rock.Data.Name}");
            ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) idle builder (pilotType {PilotType}) → traveling to build '{stationType.Name}' (type {stationType.StationTypeId}) at asteroid {rock.Data.AsteroidId} '{rock.Data.Name}' at ({rp[0]:0},{rp[1]:0},{rp[2]:0})");
        }
        else
        {
            // No reachable neutral asteroid: stand by (do not spin — the next
            // tick retries naturally since the ship still has no build), the
            // same no-op the Miner's/Layer's no-rock branches use.
            LogNpcStuckOnce($"[npc] ship {Id} (side {SideId}) idle builder — no reachable neutral asteroid from sector '{Sector?.Name}', standing by");
        }
    }

    /// <summary>Native turnToFace (Igc/common.cpp:152-254), including
    /// skill-scaled angular stopping drift and coupled yaw/pitch normalization.</summary>
    private float TurnWingmanToFace(Vector3 direction, float dt, float skill)
    {
        Vector3 local = Orientation.TimesInverse(direction);
        float cosine = Math.Clamp(-local.Z, -1f, 1f);
        if (cosine <= -0.999f)
        {
            Controls = Controls with { Yaw = 1, Pitch = 0, Roll = 0 };
            return MathF.PI;
        }
        float angle, yaw, pitch;
        if (cosine < 0.98f)
        {
            angle = MathF.Acos(cosine);
            var twist = Orientation.TimesInverse(Vector3.CrossProduct(Orientation.GetBackward(), direction).Normalize());
            yaw = -twist.Y * angle;
            pitch = twist.X * angle;
        }
        else
        {
            yaw = MathF.Acos(Math.Clamp(local.X, -1f, 1f)) - MathF.PI * 0.5f;
            pitch = MathF.Acos(Math.Clamp(local.Y, -1f, 1f)) - MathF.PI * 0.5f;
            angle = MathF.Sqrt(yaw * yaw + pitch * pitch);
        }
        float fraction = EffectiveMaxSpeed() > 0 ? Velocity.Length() / EffectiveMaxSpeed() : 0;
        float tm = 0.5f + fraction / (fraction + 1f); // shipIGC.h:542-549
        float Drift(int axis)
        {
            float torque = tm * EffectiveTurnTorque(axis);
            float rate = TurnRates[axis];
            return torque > 0 ? skill * MathF.Abs(rate) * (0.5f * rate * Mass / torque) : 0;
        }
        float Axis(float error, int axis)
        {
            float maximum = dt * EffectiveMaxTurnRate(axis);
            return maximum > 0 ? error / maximum : 0;
        }
        yaw = Axis(yaw - Drift(ControlData.AxisYaw), ControlData.AxisYaw);
        pitch = Axis(pitch - Drift(ControlData.AxisPitch), ControlData.AxisPitch);
        float length = MathF.Sqrt(yaw * yaw + pitch * pitch);
        if (length > 1) { yaw /= length; pitch /= length; }
        Controls = Controls with { Yaw = yaw, Pitch = pitch, Roll = 0 };
        return angle;
    }

    /// <summary>Native attack gate: angle to the lead <= 0.10 rad and
    /// intercept time <= 95% of effective lifespan (shipIGC.cpp:2463-2477,2600).
    /// Time, rather than centre distance, includes radius and relative velocity.</summary>
    private void UpdateWingmanCombat(float dt) => PlotWingmanCombat(dt);

    /// <summary>Native c_cidRepair target (shipIGC.cpp:2608-2678). Stations
    /// have a separate runtime representation in this port.</summary>
    public Ship? RepairTarget { get; private set; }
    public Station? RepairStationTarget { get; private set; }
    public bool HasRepairOrder => RepairTarget is not null || RepairStationTarget is not null;

    public void SetRepairOrder(Ship? target, Station? station = null)
    {
        _attackStaticTarget = null;
        _acceptedWingmanAttackTarget = null;
        _wingmanInterruptedGoto = null;
        AttackTarget = null;
        DefendTarget = null;
        GotoWaypoint = null;
        PlanTarget = null; PlanCommandId = OrderChange.CidNone;
        AcceptedTarget = null; AcceptedCommandId = OrderChange.CidNone;
        MiningAsteroidTarget = null; LayerAsteroidTarget = null; BuilderAsteroidTarget = null;
        LayerBuildOrder = null; PickupTarget = null;
        RepairTarget = target;
        RepairStationTarget = station;
        DronePlanChanged();
    }

    private void UpdateWingmanRepair(double now, float dt)
    {
        // Igc/shipIGC.cpp:2673-2677 replaces all non-selection inputs,
        // including missile and boost inputs from the preceding attack plot.
        StateM &= ShipControlState.SelectedWeaponMask;
        if (Dead || StationId is not null || ParentShip is not null) return;
        var weapon = Weapons.FirstOrDefault(w => w.MountId == 0);
        if (weapon is null || weapon.ProjectileType.Power >= 0 || Sector is null) return;
        Vector3 position, velocity;
        float radius;
        bool needsRepair;
        if (RepairTarget is { } ship)
        {
            if (ship.Dead || ship.StationId is not null || ship.Sector is null ||
                !IsFriendlySide(ship.SideId))
            { SetRepairOrder(null); return; }
            if (ship.Sector != Sector) return;
            position = ship.Position; velocity = ship.Velocity;
            radius = ship.HullType.Length * 0.5f;
            needsRepair = ship.Fraction != 1f; // shipIGC.cpp:2669-2671
        }
        else if (RepairStationTarget is { } station)
        {
            if (!IsFriendlySide(station.SideId) ||
                !IsLiveRepairStation(station))
            { SetRepairOrder(null); return; }
            if (!Sector.StationRuntimes.Contains(station)) return;
            position = station.Center; velocity = Vector3.Zero;
            radius = station.Radius;
            needsRepair = true; // native tests full health only for OT_ship
        }
        else return;

        float speed = weapon.ProjectileType.Speed;
        if (weapon.Type.CAmmoPerShot != 0) speed *= GlobalAttributeFactor(GlobalAttributeSet.SpeedAmmo);
        float t = SolveForImpact(position - Position,
            weapon.ProjectileType.AbsoluteF ? velocity : velocity - Velocity,
            speed, radius, out var direction); // common.cpp:121-149, skill=1
        if (direction.LengthSquared() < 1e-6f) return;
        float angle = TurnWingmanToFace(direction, dt, 1f); // shipIGC.cpp:2612-2627
        Controls = Controls with { Throttle = 0.5f + (MathF.PI - angle) / (2f * MathF.PI) };
        bool dodging = TryComputeDodgeGoal(out _);
        int state = 0;
        if (!dodging && t <= weapon.GetLifespan() * 0.25f)
        {
            if ((WingmanBehaviour & 1) != 0) state |= ShipControlState.LeftButton;
            if (angle < MathF.PI * 0.5f)
                state |= angle > 0.10f ? ShipControlState.BackwardButton : ShipControlState.ForwardButton;
        }
        // Native deliberately tests different sides here, including allies,
        // and only wingmen / player pilots (shipIGC.cpp:2653-2665).
        if ((WingmanBehaviour & 4) != 0 &&
            _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Dispenser && p.MountId == 0)
                is { Type.Type: DataPartTypeIGC.MineLauncher } &&
            HasNearbyMineThreat(Sector))
            state |= ShipControlState.MineFire;
        if (angle <= 0.10f && t <= weapon.GetLifespan() * 0.95f && needsRepair)
            state |= ShipControlState.AllWeapons;
        StateM = (StateM & ~(ShipControlState.MoveButtonsMask | ShipControlState.WeaponsMask |
            ShipControlState.MineFire)) | state;
        if ((state & ShipControlState.MineFire) != 0) TryDeployRepairMine(now);
    }

    private bool IsLiveRepairStation(Station station)
    {
        if (Mission is not { } mission) return false;
        foreach (var sector in mission.Sectors)
            if (sector.Id == station.ClusterId) return sector.StationRuntimes.Contains(station);
        return false;
    }

    private bool HasNearbyMineThreat(Sector sector)
    {
        foreach (var model in sector.Models)
            if (model is Ship ship && ship.SideId != SideId &&
                (ship.PilotType == PilotTypeWingman || ship.PilotType >= PilotTypePlayer) &&
                (ship.Position - Position).Length() < 2500f) return true;
        return false;
    }

    private void TryDeployRepairMine(double now)
    {
        var part = _parts.FirstOrDefault(p => p.Type.Type is DataPartTypeIGC.MineLauncher && p.MountId == 0);
        if (part is not null) UpdateDispenser(part, now);
    }

    /// <summary>Native defend scan and return decisions, paced by the shared
    /// 200-pass cooldown (Igc/shipIGC.cpp:2370-2407,2682-2705).</summary>
    private void UpdateWingmanDefend()
    {
        if (DefendTarget is not { } charge) return;
        if (_wingmanCheckCooldown > 0)
        {
            _wingmanCheckCooldown--;
            // P1141/D-14 — while the cooldown holds, native carries the tick's
            // afterburner input into the latch (Igc/shipIGC.cpp:2683-2686:
            // `if (GetStateM() & afterburnerButtonIGC) bWingmanUseAfterburner = true`),
            // so an escorting wingman that is boosting keeps boosting instead of
            // losing the input when the combat plot rebuilds its state.
            if ((StateM & ShipControlState.AfterburnerButton) != 0) _wingmanUseAfterburner = true;
            return;
        }
        // P1141/D-13 — native writes 200 BEFORE the scan (shipIGC.cpp:2687), so
        // a plan write inside the scan (the c_cidAttack SetCommand at :2695,
        // whose CmdPlan case resets the cooldown, shipIGC.h:763) leaves 0. The
        // old port wrote 200 in a finally, which overwrote that reset every
        // time and delayed the next defend/attack decision by 200 passes.
        _wingmanCheckCooldown = 200;
        EvaluateWingmanDefend(charge);
    }

    private void EvaluateWingmanDefend(Ship charge)
    {

        // Cross-sector charge: disengage. (Native: GetCluster() !=
        // charge->GetCluster() → shouldReturn, shipIGC.cpp:2376-2377. Same-sector
        // only in this port, so with the charge unreachable the disengaged
        // Wingman holds position — the ApplyNpcAutopilot escort branch requires
        // charge.Sector == Sector, yielding no goal.)
        if (charge.Sector != Sector)
        {
            if (AttackTarget is not null)
            {
                ConsoleLog.Write($"[npc] ship {Id} — defending {charge.Id} left sector; disengaging target {AttackTarget.Id}");
                AttackTarget = null;
            }
            return;
        }

        // Escorting (no valid current attack target): try to acquire a threat
        // within WingmanDefendAcquireRadius of the charge. This is native's
        // c_cidDefend plan-slot scan (shipIGC.cpp:2689-2695) — when the Wingman
        // is guarding (plan == c_cidDefend) it hunts enemies near the charge,
        // not near itself. P872/SIM-0261 — the branch is entered only with a
        // mounted, damaging primary weapon (shipIGC.cpp:2683:
        // m_mountedWeapons[0] && projectile power > 0); an unarmed guard just
        // escorts.
        if (AttackTarget is not { } target
            || target.Dead
            || target.StationId is not null
            || target.Sector != Sector
            || SideId is null || target.SideId is null || target.SideId == SideId)
        {
            if (AttackTarget is not null)
            {
                ConsoleLog.Write($"[npc] ship {Id} — defending {charge.Id}; dropped stale attack target {AttackTarget.Id}");
                AttackTarget = null;
            }
            if (!HasDamagingPrimaryWeapon) return;            // shipIGC.cpp:2683 weapon gate
            float dist = WingmanDefendAcquireRadius;                 // 1500 (shipIGC.cpp:2689)
            if (FindNearestEnemyNear(charge.Position, ref dist) is { } threat)
            {
                // P872/SIM-0261 — native text "Attacking %s (%f) to defend %s*"
                // (shipIGC.cpp:2692-2694): model names, the scan distance in
                // native %f (six-decimal) formatting, and the trailing star on
                // the defend target. Reached only with a mounted damaging
                // primary weapon and a 200-pass cooldown (both native guards).
                SendDroneChat(DroneInTransitSound, $"Attacking {ModelName(threat)} ({dist.ToString("F6", CultureInfo.InvariantCulture)}) to defend {ModelName(charge)}*");
                AttackTarget = threat;                               // SetCommand(c_cmdPlan, pTarget, c_cidAttack) (:2695)
                ConsoleLog.Write($"[npc] ship {Id} — escorting {charge.Id}; engaging threat {threat.Id} at {dist:0}u");
            }
            else if ((Position - charge.Position).Length() > 1000f)
            {
                // P1141/D-14 — native shipIGC.cpp:2697-2702: no threat near the
                // charge and the charge is more than 1000 units away, so a
                // nearby attacker means "boost back to the charge": latch the
                // afterburner for the escort leg.
                float near = 1000f;
                if (FindNearestEnemyNear(Position, ref near) is not null)
                    _wingmanUseAfterburner = true;
            }
            return;
        }

        // Attacking a valid enemy — the native c_cidDefend re-evaluation
        // (shipIGC.cpp:2373-2407). Decide each tick: keep chasing, switch to a
        // closer threat near the charge, or fall back to escorting.
        bool shouldReturn = false;
        float distToProtectee = (charge.Position - target.Position).Length();   // (:2379)
        if (distToProtectee > WingmanDefendAbandonDistance)                      // > 3500 → (:2380)
        {
            shouldReturn = true;
        }
        else if (distToProtectee > WingmanDefendEvaluateDistance)                // > 2200 → (:2382)
        {
            float dist = WingmanDefendScanRadius;                                // 2500 search radius, in/out (:2383)
            if (FindNearestEnemyNear(charge.Position, ref dist) is { } closer
                && dist < (distToProtectee - WingmanDefendSwitchMargin))         // dist < distToProtectee − 1000 (:2385)
            {
                // P872/SIM-0258 — native text "Attacking %s (%fm) to defend %s"
                // (shipIGC.cpp:2386-2388): model names and the new scan distance
                // with the trailing 'm' (no star) for the >2200/<dist−1000 retarget.
                SendDroneChat(DroneInTransitSound, $"Attacking {ModelName(closer)} ({dist.ToString("F6", CultureInfo.InvariantCulture)}m) to defend {ModelName(charge)}");
                AttackTarget = closer;                                           // switch to the closer threat (:2389)
                ConsoleLog.Write($"[npc] ship {Id} — defending {charge.Id}; switching to closer threat {closer.Id} at {dist:0}u");
            }
            else
            {
                // don't follow if he is just running away (:2391-2396)
                Vector3 toCharge = charge.Position - Position;
                float len = toCharge.Length();
                Vector3 dir = len > 1e-6f ? toCharge / len : Vector3.Zero;
                float targetDirSpeed = dir * target.Velocity;                    // oToDefendee.CosForward(vel)·|vel| (:2393-2394)
                if (targetDirSpeed < WingmanDefendAbandonRunawaySpeed)           // < −30 → (:2395)
                    shouldReturn = true;
            }
        }
        if (shouldReturn)
        {
            // Fall back to escorting (:2400-2404: SetCommand(c_cmdPlan, charge,
            // c_cidDefend)). Clearing AttackTarget IS the port's "return to
            // escort": the next ApplyNpcAutopilot resolves no combat goal and the
            // DefendTarget branch steers toward the charge instead.
            ConsoleLog.Write($"[npc] ship {Id} — defending {charge.Id}; returning to escort (gave up chasing {target.Id})");
            AttackTarget = null;
            // P872/SIM-0259 — native text "Returning to defend %s" with the
            // protectee's model name (shipIGC.cpp:2401-2403), emitted once per
            // disengage transition with droneInTransitSound (1337).
            SendDroneChat(DroneInTransitSound, $"Returning to defend {ModelName(charge)}");
        }
    }

    // P652 — SetCommand(c_cmdPlan) damage baseline and runaway clock
    // (Igc/shipIGC.h:748-764); initial interval: shipIGC.cpp:186.
    private float _fractionLastOrder = 1f;
    private double _timeRanAway;
    private float _runawayCheckInterval = 31f;
    private bool _changingRetreatPlan;
    private bool _droneClockInitialized;
    public bool IsRunningAway { get; private set; }

    private bool _isGettingAmmo;
    /// <summary>P767 / SIM-0100 — the wingman "getting ammo" latch, the port
    /// of native <c>CshipIGC::m_bGettingAmmo</c> (shipIGC.h:2604; set by
    /// <c>SetGettingAmmo(true)</c> from <c>BaseClient::Reload</c>'s wingman
    /// branch, clintlib.cpp:3716). Set when a depleted NPC wingman plans a
    /// goto to the nearest friendly reload-capable station (or a landable
    /// carrier), cleared when ammo arrives in the pre-plot
    /// (shipIGC.cpp:1713-1720) and on any new plan (shipIGC.h:761). While it
    /// holds, the resupply goto burns the afterburner (shipIGC.cpp:2752-2754
    /// → :2830-2833) and the in-range target scan is skipped.</summary>
    public bool IsGettingAmmo => _isGettingAmmo;

    /// <summary>P767 test seam — the carrier leg's target, when the trip is to
    /// a carrier rather than a station (InternalsVisibleTo).</summary>
    internal Ship? GettingAmmoCarrier => _gettingAmmoCarrier;

    /// <summary>P767 — the friendly carrier a c_habmLandOnCarrier wingman is
    /// flying to for resupply (native's <c>c_ttShip</c> branch of the same
    /// FindTarget, clintlib.cpp:3706-3709 with the OT_ship ability
    /// interpretation c_sabmReload → c_habmCarrier, common.cpp:541-551). The
    /// port's plan slot for stations (<see cref="PlanTarget"/>) is
    /// station-typed, so the carrier target rides its own slot consumed by
    /// <see cref="ApplyNpcAutopilot"/> like the P652 repair-retreat ship.</summary>
    private Ship? _gettingAmmoCarrier;

    /// <summary>P767 / SIM-0100 — salNoAmmoSound, the voice-over the native
    /// wingman resupply chat carries (clintlib.cpp:3713-3714, commented
    /// "//salNoAmmoSound"). The id is native's own: Igc/sounds.h:489 with the
    /// dead `/* NYI no turrets */` block (443-459) removed by the preprocessor
    /// gives 1396 — P767/P871's 1409 was the +13 generator bug (P871b).</summary>
    private const short SalNoAmmoSound = 1396;

    private Asteroid? _builderAsteroidTarget;
    /// <summary>The accepted constructor build target while traveling, before
    /// drilling begins (shipIGC.cpp:1756-1777,2810-2827).</summary>
    public Asteroid? BuilderAsteroidTarget
    {
        get => _builderAsteroidTarget;
        set
        {
            if (_builderAsteroidTarget == value) return;
            _builderAsteroidTarget = value;
            // P766 — a new plan (or the effect registering, which nulls the
            // target) ends the drilling state, the port of SetCommand(c_cmdPlan)
            // clearing drillingMaskIGC for drones (shipIGC.h:755-757) and of the
            // drilling|building mask rewrite in buildingeffectigc.h:66.
            _isDrilling = false;
            DronePlanChanged();
        }
    }

    private bool _isDrilling;
    /// <summary>P766 — the drilling latch, the port's stand-in for the native
    /// <c>drillingMaskIGC</c> state bit (Igc/igc.h:819; the port's
    /// <see cref="ShipControlState"/> declares only the movement/weapon bits).
    /// Native sets it ONLY on goto arrival at the build approach
    /// (shipIGC.cpp:2817, <c>c_cmdPlan == c_cidBuild</c> + gotoplan completion)
    /// and clears it on any new plan (shipIGC.h:755-757), on drifting off-track
    /// (shipIGC.cpp:2303, <c>SetStateM(0)</c>) and when the building effect
    /// registers (buildingeffectigc.h:66 rewrites the mask as
    /// drilling|building). Exposed for tests.</summary>
    public bool IsDrilling => _isDrilling;

    /// <summary>Native WingmanBehaviour bits (igc.h:789-790); default from
    /// shipIGC.cpp:197; repair consumes Strafe/UseMines as well as retreat policy.</summary>
    public int WingmanBehaviour { get; set; } = 0x22; // UseMissiles | RunAt60Hull

    private sealed record DroneOrder(DataStationIGC? Station, short Command,
        Asteroid? Mine, Asteroid? Build, Asteroid? Layer, GotoOrder? Goto, LayerBuildGoal? Lay,
        Ship? Attack, Ship? Defend, Ship? Pickup);
    private DroneOrder? _orderBeforeRetreat;
    private Ship? _retreatRepairShip;

    /// <summary>
    /// SIM-0663 — the plan-slot half of the carrier-relaunch re-task, called by
    /// the host's <c>LandOnCarrierEvent</c> port for the re-task's ELSE branch
    /// (<c>FedSrv.CPP:13026-13027</c>: <c>SetCommand(c_cmdPlan, NULL,
    /// c_cidNone)</c> — "drones will do c_cmdAccepted"). Clears exactly the
    /// content this port keeps in the single native <c>c_cmdPlan</c> slot —
    /// the station <see cref="PlanTarget"/>/<see cref="PlanCommandId"/> pair and
    /// the P403 goto — and performs the resets native's own plan-write performs
    /// (<c>shipIGC.h:755-762</c>, this port's <see cref="DronePlanChanged"/>):
    /// the P652 damage retreat (including its carrier leg) and the P767 ammo
    /// latch end, so a lander that was flying into the carrier it just landed
    /// on does not fly straight back into the bay. The ACCEPTED slot is
    /// untouched — the drone re-promotes it into a fresh plan on its next
    /// decision tick (<c>shipIGC.cpp:1936-1939</c>).</summary>
    internal void ClearRelaunchPlan()
    {
        PlanTarget = null;
        PlanCommandId = OrderChange.CidNone;
        GotoWaypoint = null;
        IsRunningAway = false;
        _orderBeforeRetreat = null;
        _retreatRepairShip = null;
        _isGettingAmmo = false;
        _gettingAmmoCarrier = null;
    }

    private void DronePlanChanged()
    {
        if (_updatingPlanWrite || _changingRetreatPlan || !IsNpc) return;
        _wingmanCheckCooldown = 0;
        _targetFirstNotSeen = null;
        _fractionLastOrder = Fraction;
        _timeRanAway = LastUpdate;
        IsRunningAway = false;
        _orderBeforeRetreat = null;
        _retreatRepairShip = null;
        // P767 / SIM-0100 — a new plan clears the getting-ammo latch (native
        // SetCommand(c_cmdPlan) for a pilot below c_ptPlayer resets
        // m_bGettingAmmo alongside m_bRunningAway, shipIGC.h:755-762).
        _isGettingAmmo = false;
        _gettingAmmoCarrier = null;
    }

    /// <summary>
    /// P767 / SIM-0100 — the NPC wingman resupply trigger, the port of
    /// native <c>BaseClient::Reload</c>'s wingman branch
    /// (clintlib.cpp:3700-3717): a FAILED weapon reload (no pack in the cargo
    /// hold, <c>nReloads &lt;= 0</c>) on a <c>c_ptWingman</c> ship finds the
    /// nearest friendly reload target — a station whose type carries
    /// <c>c_sabmReload</c>, or, when the wingman's hull can land on one, a
    /// friendly carrier whose base hull carries <c>c_habmCarrier</c>
    /// (common.cpp:541-551 interprets <c>c_sabmReload</c> on OT_ship) — sets
    /// the plan to goto it, sends the team chat "Out of ammo, I'm getting
    /// resupplies." (salNoAmmoSound) and latches
    /// <see cref="IsGettingAmmo"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Gate.</b> Native only reaches this in the OFFLINE branch of
    /// <c>BaseClient::Reload</c> (<c>!m_fm.IsConnected()</c>, clintlib.cpp:3697;
    /// the else at ~3697 that continues past the cargo scan) — FedSrv inherits
    /// <c>IgcSite::Reload</c>'s <c>false</c> default (igc.h:4923), so native
    /// multiplayer wingmen never resupply-travel. This port runs the sim
    /// server-side in both modes, so the gate is the explicit
    /// <see cref="Model.Mission.NpcWingmanAmmoResupply"/> option (default
    /// false = native multiplayer; <c>SkirmishHost</c> turns it on for
    /// single-player games).</para>
    /// <para><b>Exactly once per depletion.</b> Called only from
    /// <see cref="TryAutoReloadAmmo"/>'s Depleted outcome — itself debounced by
    /// the P361 rate limit — and the latch inside suppresses repeats once a
    /// target has been picked (native re-runs the branch only on the next
    /// failed <c>Reload</c> ask, i.e. the next zero-transition).
    /// <see cref="FindResupplyTarget"/> returning null (no qualifying station
    /// or carrier reachable) leaves the latch unset and stays quiet, exactly
    /// like native's <c>if (pmodel)</c> guard (clintlib.cpp:3711).</para>
    /// <para><b>Order matters</b>: the plan writes run FIRST and
    /// <c>SetGettingAmmo(true)</c> comes after, the same order as native
    /// (clintlib.cpp:3711-3716). The plan writes run under the
    /// <c>_changingRetreatPlan</c> guard (the same pattern as the
    /// damage-retreat writes, <see cref="UpdateDamageRetreat"/>), so the
    /// <see cref="PlanTarget"/> setter neither forgets the accepted wingman
    /// attack order (native writes ONLY the plan slot here — the accepted slot
    /// is untouched and the post-trip "check for running" logic resumes it,
    /// shipIGC.cpp:1936-1939) nor resets the still-unset latch. Because the
    /// guard makes <see cref="DronePlanChanged"/> return early, that method's
    /// new-plan resets (running-away ends, shipIGC.h:758-760) are done by hand.</para>
    /// </remarks>
    private void TryStartAmmoResupply(double now)
    {
        if (_isGettingAmmo || !IsNpc || PilotType != PilotTypeWingman || Dead ||
            StationId is not null || ParentShip is not null ||
            Mission?.NpcWingmanAmmoResupply != true) return;

        var (station, carrier) = FindResupplyTarget();
        if (station is null && carrier is null) return;   // clintlib.cpp:3711 — no target: no plan, no chat, no latch

        // Native writes ONLY the plan slot (SetCommand(c_cmdPlan, pmodel,
        // c_cidGoto), clintlib.cpp:3711-3712); the accepted slot is untouched,
        // and after the trip the "check for running" plan logic resumes the
        // accepted order (shipIGC.cpp:1936-1939). The PlanTarget setter's
        // accepted-attack forget is a plan-write side effect, so it is
        // suppressed with the same _changingRetreatPlan guard the retreat
        // writes use (Ship.cs:8155) — the accepted order survives the trip.
        _changingRetreatPlan = true;
        try
        {
            if (station is { } st)
            {
                PlanTarget = st;                          // SetCommand(c_cmdPlan, pmodel, c_cidGoto) — station leg
                PlanCommandId = OrderChange.CidGoto;
            }
            else
            {
                // Carrier leg (clintlib.cpp:3706-3709): the plan slot still gets
                // its write — goto with no station target — so a stale PlanTarget
                // cannot outrank the carrier branch in ApplyNpcAutopilot and the
                // SIM-0110 recovery cannot promote the accepted order over the
                // trip; the carrier itself rides <see cref="_gettingAmmoCarrier"/>.
                PlanTarget = null;
                PlanCommandId = OrderChange.CidGoto;
            }
            // The guard makes DronePlanChanged return early, so its new-plan
            // resets run here by hand (native SetCommand(c_cmdPlan) for a
            // sub-player pilot ends running-away, shipIGC.h:758-760).
            IsRunningAway = false;
            _orderBeforeRetreat = null;
            _retreatRepairShip = null;
            // P767c — the remaining SetCommand(c_cmdPlan) sub-player resets
            // (shipIGC.h:758-763), mirrored from DronePlanChanged:
            // m_fractionLastOrder, m_timeRanAway, m_targetFirstNotSeen and
            // m_checkCooldown.
            _fractionLastOrder = Fraction;
            _timeRanAway = LastUpdate;
            _targetFirstNotSeen = null;
            _wingmanCheckCooldown = 0;
        }
        finally
        {
            _changingRetreatPlan = false;
        }
        _gettingAmmoCarrier = carrier;                    // carrier leg — consumed by ApplyNpcAutopilot (station leg: null)
        _isGettingAmmo = true;                            // SetGettingAmmo(true) — AFTER the plan writes (clintlib.cpp:3716)
        SendDroneChat(SalNoAmmoSound, "Out of ammo, I'm getting resupplies.");
    }

    /// <summary>P767 — the resupply-target search: nearest friendly
    /// <c>c_sabmReload</c> station or (when this hull can land on a carrier)
    /// friendly <c>c_habmCarrier</c> ship, own sector first by squared
    /// distance (common.cpp:575-578 strict-&lt;), then the established
    /// cross-cluster BFS widening over stations
    /// (<see cref="FindNearestFriendlyStationAnyCluster"/>).
    /// <para><b>Stated reduction</b>: carrier candidates are searched in the
    /// ship's OWN sector only — native's single FindTarget with
    /// <c>c_ttAnyCluster</c> widens to remote clusters for ships too
    /// (common.cpp:648-700), but the port's carrier leg has no cross-cluster
    /// BFS of its own; a cross-cluster station is found instead, which native
    /// would only pick if it were nearer by its own comparator. Never silent:
    /// documented here and in the P767 report.</para></summary>
    private (DataStationIGC? Station, Ship? Carrier) FindResupplyTarget()
    {
        if (Sector is not { } sector || SideId is not { } sideId) return (null, null);

        DataStationIGC? bestStation = null;
        Ship? bestCarrier = null;
        float bestDistanceSquared = float.MaxValue;

        foreach (var st in sector.Stations)
        {
            if (st.SideId != sideId && !IsFriendlySide(st.SideId)) continue;   // c_ttFriendly (common.cpp:269-321)
            if (Mission?.Core.StationTypes.TryGetValue(st.StationTypeId, out var type) != true ||
                !type.HasCapability(DataStationTypeIGC.SabmReload)) continue;   // c_sabmReload (common.cpp:321)
            if (st.Position is not { Length: 3 } p) continue;
            float d2 = (new Vector3(p[0], p[1], p[2]) - Position).LengthSquared();
            if (d2 < bestDistanceSquared) { bestDistanceSquared = d2; bestStation = st; bestCarrier = null; }
        }

        // The c_ttShip arm only exists when the wingman's hull can land on a
        // carrier (clintlib.cpp:3706-3709); the ability it filters ships by is
        // c_habmCarrier (common.cpp:541-551).
        if (HullType.HasCapability(DataHullTypeIGC.HabmLandOnCarrier))
        {
            foreach (var ship in sector.GetShipUpdateCandidates())
            {
                if (ship == this || ship.Dead || ship.SideId != sideId ||
                    !ship.HullType.HasCapability(DataHullTypeIGC.HabmCarrier)) continue;
                float d2 = (ship.Position - Position).LengthSquared();
                if (d2 < bestDistanceSquared) { bestDistanceSquared = d2; bestCarrier = ship; bestStation = null; }
            }
        }

        if (bestStation is not null || bestCarrier is not null) return (bestStation, bestCarrier);
        return (FindNearestFriendlyStationAnyCluster(DataStationTypeIGC.SabmReload), null);
    }

    /// <summary>Native SetRunawayCheckCooldown (shipIGC.h:1737-1739), used
    /// for the 120-second player command grace period (FedSrv.CPP:3193).</summary>
    public void SetRunawayCheckCooldown(float seconds) => _runawayCheckInterval = seconds;

    internal bool IsReadyToMine(Asteroid rock)
    {
        // P652b: this port has always mined player ships by proximity. NPC
        // pilot/plan gates model native readiness (shipIGC.cpp:1950-1967),
        // but must not become prerequisites for that existing player path.
        // Side-less fixtures use identity mining attributes, as before P652.
        if (Dead || StationId is not null || ParentShip is not null || Mission is null ||
            IsRunningAway || IsBuilding || IsRipcordActive || !rock.CanMineHe3 ||
            rock.Data.ClusterId != Sector?.Id || Ore >= EffectiveMineCapacity() ||
            rock.Data.Position is not { Length: 3 } p) return false;
        if (IsNpc && (PilotType != PilotTypeMiner || MiningAsteroidTarget != rock ||
            PlanTarget is not null || GotoWaypoint is not null)) return false;
        float radius = rock.Radius + 0.5f * HullType.Length + Allegiance.Core.Model.Sector.MiningProximityPadding;
        float distanceSquared = (Position - new Vector3(p[0], p[1], p[2])).LengthSquared();
        return (IsNpc ? distanceSquared < radius * radius : distanceSquared <= radius * radius) &&
               Velocity.LengthSquared() < 1f; // shipIGC.cpp:1957-1964, strict bounds
    }

    internal void RedirectTappedMiner()
    {
        // shipIGC.cpp:2240-2244; shipIGC.h:2280-2339.
        _departingMineAsteroid = MiningAsteroidTarget;
        MiningAsteroidTarget = null;
        MiningAsteroid = null;
        IsMining = false;
        DecideMiningOrSelling(tapped: true);
        // shipIGC.h:2327-2339: no more eligible rocks -> unload a partial bag.
        if (MiningAsteroidTarget is null && PlanTarget is null && Ore > 0f)
        {
            PlanTarget = FindNearestFriendlyStationAnyCluster(DataStationTypeIGC.SabmUnload);
            PlanCommandId = PlanTarget is null ? OrderChange.CidNone : OrderChange.CidGoto;
        }
    }

    internal void RedirectDisplacedMiner()
    {
        // shipIGC.cpp:2141-2181: the loser stops drilling and heads to a
        // station with Unload OR Land. Keep the departure-rock dodge exemption.
        var rock = MiningAsteroidTarget;
        _departingMineAsteroid = rock;
        MiningAsteroid = null;
        MiningAsteroidTarget = null;
        IsMining = false;
        var station = FindNearestFriendlyStationAnyCluster(
            DataStationTypeIGC.SabmUnload | DataStationTypeIGC.SabmLand);
        PlanTarget = station;
        PlanCommandId = station is null ? OrderChange.CidNone : OrderChange.CidGoto;
        if (station is null) { AcceptedTarget = null; AcceptedCommandId = OrderChange.CidNone; }
        else if (Ore < EffectiveMineCapacity())
            SendDroneChat(DroneComingHomeEmptySound, "Coming home empty");
    }

    // Shared with the receiver's native voice catalog. The enum starts at
    // 1001, including removed slots (~/Development/Allegiance/src/Igc/igc.h:456-464).
    private const short DroneTooMuchDamageSound = DroneChatterCue.DroneTooMuchDamageSound;
    private const short DroneComingHomeEmptySound = DroneChatterCue.DroneComingHomeEmptySound;
    private const short DroneTooCrowdedSound = DroneChatterCue.DroneTooCrowdedSound;
    private const short ConstructorRunningSound = DroneChatterCue.ConstructorRunningSound;
    private const short DroneWhereToSound = DroneChatterCue.DroneWhereToSound;
    private const short DroneWhereToLayMinefieldSound = DroneChatterCue.DroneWhereToLayMinefieldSound;
    private const short DroneWhereToLayTowerSound = DroneChatterCue.DroneWhereToLayTowerSound;
    // SIM-0110 — native has ONE shared complaint timer for every pilot-type
    // complaint (m_timeLastComplaint / m_dtTimeBetweenComplaints,
    // shipIGC.h:1723-1734,2600,2633; initial 30 s at shipIGC.cpp:25).
    private double _lastComplaint;
    private float _complaintInterval = 30f;

    /// <summary>
    /// Emit a drone/constructor chatter line to the side's team. Routes
    /// through the host's <see cref="IIgcSite.DroneChatEvent"/> seam (the
    /// C#-only, concrete-Ship analogue of native
    /// <c>GetIgcSite()->SendChat(this, CHAT_TEAM, ..., sound, text)</c>,
    /// <c>shipIGC.cpp:1895-1901,2171,2199</c>), which the server host converts
    /// into a team-chat broadcast carrying the SoundID as the wire
    /// <c>VoiceOver</c> (the same pipe P723's where-to pleas use). Default no-op
    /// — a host that has not installed a broadcaster behaves as before.
    /// </summary>
    private void SendDroneChat(short sound, string message)
    {
        if (SideId is { } side) Mission?.Site.DroneChatEvent(this, side, sound, message);
    }

    /// <summary>Whether any plan/target slot is populated — the port's stand-in
    /// for native <c>m_commandTargets[c_cmdPlan] != NULL</c> (shipIGC.cpp:2308,2351),
    /// spread across this port's per-pilot-type target slots.</summary>
    private bool HasActivePlan =>
        PlanTarget is not null || MiningAsteroidTarget is not null || LayerAsteroidTarget is not null ||
        AttackTarget is not null || DefendTarget is not null || BuilderAsteroidTarget is not null ||
        GotoWaypoint is not null || LayerBuildOrder is not null || IsBuilding || HasRepairOrder ||
        PickupTarget is not null;

    internal void ComplainMiningCrowded(double now)
    {
        // shipIGC.h:1723-1734: one shared bounded exponential backoff for every
        // complaint; chat is a host seam, not a new transport.
        if (now < _lastComplaint + _complaintInterval) return;
        _lastComplaint = now;
        if (_complaintInterval < 600f)
            _complaintInterval *= 1.5f + Rng.NextSingle(Mission?.Random ?? Random.Shared, TapeSites.ShipChatter);
        SendDroneChat(DroneTooCrowdedSound, "Miner requesting unoccupied He3 asteriod.");
    }

    /// <summary>
    /// SIM-0110 — idle NPC complaint with native backoff (shipIGC.cpp:2308-2350).
    /// Emits a pilot-specific "requesting target" line the first time an NPC
    /// has no plan and then at exponentially increasing intervals from 30 s
    /// up to 600 s, exactly like <see cref="ComplainMiningCrowded"/>.
    /// </summary>
    internal void ComplainIdle(double now)
    {
        // shipIGC.h:1723-1734 + shipIGC.cpp:2308-2330: the SAME shared
        // complaint timer as ComplainMiningCrowded; only the pilot-specific
        // line is sent here (no extra crowded line).
        if (now < _lastComplaint + _complaintInterval) return;
        _lastComplaint = now;
        if (_complaintInterval < 600f)
            _complaintInterval *= 1.5f + Rng.NextSingle(Mission?.Random ?? Random.Shared, TapeSites.ShipChatter);

        switch (PilotType)
        {
            case PilotTypeMiner:
                SendDroneChat(DroneWhereToSound, "Miner requesting He3 asteroid.");
                break;
            case PilotTypeBuilder when BuilderStationType is { } st:
                SendDroneChat(st.ConstructorNeedRockSound, "Constructor requesting asteroid.");
                break;
            case PilotTypeLayer:
                bool laysMine = LayerLaidExpendableTypeId >= 0 &&
                                Mission?.Core.MineTypes.ContainsKey(LayerLaidExpendableTypeId) == true;
                SendDroneChat(laysMine ? DroneWhereToLayMinefieldSound : DroneWhereToLayTowerSound,
                    laysMine ? "Minefield requesting location." : "Tower requesting location.");
                break;
        }
    }

    private void TryTeleportUnload()
    {
        // shipIGC.cpp:1969-1992: no speed, docking, own-side or Unload gate
        // here; only the miner's same-cluster Goto plan and 0x800 capability.
        // P1141/D-09 — the plan is the station goto itself in native (the
        // accepted order cascades into c_cmdPlan), so a COMMANDED goto to a
        // refinery must unload too. In this port a player-issued goto rides
        // GotoWaypoint (SetGoto clears the station PlanTarget, Ship.cs:6438)
        // with the station id carried on the order; accept either carrier.
        const short teleportUnload = 0x800; // c_sabmTeleportUnload, igc.h:755
        if (!IsNpc || PilotType != PilotTypeMiner || StationId is not null || Dead || Ore <= 0 ||
            Sector is not { } sector || Mission is not { } mission) return;
        short? gotoStationId = null;
        if (PlanCommandId == OrderChange.CidGoto && PlanTarget is { } plan)
        {
            if (plan.ClusterId != sector.Id) return;
            gotoStationId = plan.StationId;
        }
        else if (GotoWaypoint is { TargetStationId: { } ordered } gotoOrder && gotoOrder.ClusterId == sector.Id)
            gotoStationId = ordered;
        if (gotoStationId is not { } stationId) return;
        Station? station = null;
        foreach (var candidate in sector.StationRuntimes)
            if (candidate.StationId == stationId) { station = candidate; break; }
        if (station is null || !station.Type.HasCapability(teleportUnload)) return;
        float radius = station.Radius + 0.5f * HullType.Length + 100f;
        var p = station.Data.Position;
        if ((Position - new Vector3(p[0], p[1], p[2])).LengthSquared() >= radius * radius) return;
        Side? side = null;
        foreach (var candidate in mission.Sides)
            if (candidate.Id == SideId) { side = candidate; break; }
        if (side is null) return;
        float proceeds = Ore * EffectiveOreCreditPerUnit();
        if (mission.Site.StrategyEconomyEnabled) mission.Site.StrategyOreSoldEvent(this, Ore, (long)proceeds);
        side.Money += (long)proceeds;
        mission.Site.PaydayEvent(side, proceeds);
        Ore = 0;
        ConsoleLog.Write($"[npc] ship {Id} (side {SideId}) teleport-unloaded at refinery {stationId} from a commanded goto (shipIGC.cpp:1969-1992)");
        // Native's PickDefaultOrder replacement: drop the finished goto with the
        // plan and re-decide (the mine order survives as c_cmdAccepted).
        if (GotoWaypoint is not null) SetGoto(null);
        PlanTarget = null; PlanCommandId = OrderChange.CidNone;
        AcceptedTarget = null; AcceptedCommandId = OrderChange.CidNone;
        MiningAsteroidTarget = null;
        DecideMiningOrSelling(); // PickDefaultOrder, shipIGC.cpp:1991
    }

    /// <summary>Accept an NPC constructor build plan, retaining it for the
    /// build-distance retreat exception until arrival (shipIGC.cpp:1756-1777).</summary>
    public void SetBuilderBuild(Asteroid rock)
    {
        // P652c: IsBuilding can also be an idle reservation. Only a registered
        // effect means drilling has actually started; preserve that construction
        // on repeated orders, but release a reservation for the accepted trip.
        if (Sector is { } buildSector)
            foreach (var effect in buildSector.BuildingEffects)
                if (ReferenceEquals(effect.Builder, this)) return;
        IsBuilding = false;
        PlanTarget = null; PlanCommandId = OrderChange.CidNone;
        GotoWaypoint = null; MiningAsteroidTarget = null; LayerAsteroidTarget = null;
        LayerBuildOrder = null; AttackTarget = null; DefendTarget = null; PickupTarget = null;
        BuilderAsteroidTarget = rock;
        DronePlanChanged();
    }

    /// <summary>Refresh the native command damage/clock baseline even when an
    /// explicitly repeated order has identical targets (shipIGC.h:725-764).</summary>
    public void ResetRunawayForNewOrder() => DronePlanChanged();

    /// <summary>
    /// SIM-0101 — the port of native <c>CshipIGC::LegalCommand(CommandID, ImodelIGC*)</c>
    /// (<c>shipIGC.h:1604-1721</c>), the same rules the server's commander-order
    /// gate enforces (<c>Server.ShipCommands.cs:1725</c>). Returns
    /// <see langword="true"/> when the command/target pair is legal for this
    /// ship's pilot type. A <see langword="null"/> target (native
    /// <c>pmodel == NULL</c>) or a ship mid-build is legal only for
    /// <see cref="OrderChange.CidDoNothing"/>.
    /// </summary>
    public bool IsLegalCommand(short cid, object? target)
    {
        // shipIGC.h:1607-1617 — null target (pmodel == NULL) and the
        // buildingMask gate both reduce to "only DoNothing is legal".
        // P766 — the native builder branch additionally refuses every command
        // while DRILLING: bLegal = ((m_stateM & (drillingMaskIGC|buildingMaskIGC)) == 0)
        // && ... (shipIGC.h:1582-1586). IsBuilding is the port's buildingMask;
        // IsDrilling is the port's drillingMaskIGC latch.
        if (target is null || IsBuilding)
            return cid == OrderChange.CidDoNothing;
        if (PilotType == PilotTypeBuilder && IsDrilling)
            return cid == OrderChange.CidDoNothing;                       // shipIGC.h:1582

        // shipIGC.h:1608-1611 — the ship itself or a model from another mission
        // is not a legal target either.
        if (target is Ship self && (ReferenceEquals(self, this) || self.Mission != Mission))
            return cid == OrderChange.CidDoNothing;

        byte pt = PilotType;

        // An order chat names a station, rock or aleph through the EquipmentTarget
        // wrapper; the rules below ask what is inside it (native GetObjectType).
        if (target is EquipmentTarget wrapped) target = wrapped.Body;
        bool isStation = target is DataStationIGC or Station;

        // shipIGC.h:1621-1622 — bFriendly = same side or allied. Managed target
        // types without a side (asteroid/warp/buoy) are never "friendly".
        bool Friendly() => target switch
        {
            Ship s => IsFriendlySide(s.SideId),
            DataStationIGC st => IsFriendlySide(st.SideId),
            Station st => IsFriendlySide(st.SideId),
            Model m when EquipmentTarget.SideOf(m) is { } side => IsFriendlySide(side),
            _ => false,
        };

        switch (cid)
        {
            case OrderChange.CidNone:
                return false;                                      // shipIGC.h:1625-1629

            case OrderChange.CidDefault:
            case OrderChange.CidGoto:
                // NPCs cannot goto an enemy station; players may (shipIGC.h:1631-1636).
                if (pt >= PilotTypePlayer) return true;
                return !isStation || Friendly();

            case OrderChange.CidAttack:
                // (Wingman||Player) && !warp && !treasure && !friendly (1638-1647).
                // Attack on a station is legal; warp/treasure stand-ins are not.
                if (!(pt == PilotTypeWingman || pt >= PilotTypePlayer)) return false;
                if (target is GotoOrder or LayerBuildGoal or ResolvedWarp or Treasure) return false;
                if (Friendly()) return false;
                if (target is Ship es)
                {
                    if (es.PilotType == PilotTypeMiner) return true;   // shipIGC.h:1644
                    if (es.Sector is not null) return true;            // GetCluster() != NULL → fightable
                    return false;
                }
                return true;                                          // station/asteroid attack is legal

            case OrderChange.CidCapture:
                return pt >= PilotTypePlayer && isStation && !Friendly();  // 1649-1654

            case OrderChange.CidDefend:
                return pt == PilotTypeWingman || pt >= PilotTypePlayer;   // 1655-1659

            case OrderChange.CidPickup:
                // (Wingman||Player) && !parented && lifepod/rescue combo (1661-1678).
                if (!(pt == PilotTypeWingman || pt >= PilotTypePlayer)) return false;
                if (ParentShip is not null) return false;
                if (target is Ship ps)
                {
                    bool targetPod = ps.HullType.HasCapability(DataHullTypeIGC.HabmLifepod);
                    bool myRescue = HullType.HasCapability(DataHullTypeIGC.HabmRescue);
                    bool targetRescue = ps.HullType.HasCapability(DataHullTypeIGC.HabmRescue);
                    bool myPod = HullType.HasCapability(DataHullTypeIGC.HabmLifepod);
                    return (targetPod && myRescue) || (targetRescue && myPod);
                }
                return target is Treasure;                             // type != OT_treasure -> illegal (1672-1673)

            case OrderChange.CidRepair:
                // (Wingman||Player) && (ship||station) && friendly (1680-1686).
                if (!(pt == PilotTypeWingman || pt >= PilotTypePlayer)) return false;
                if (target is not Ship && !isStation) return false;
                return Friendly();

            case OrderChange.CidJoin:
                return target is Ship;                                 // 1688-1693

            case OrderChange.CidBuild:
                if (pt == PilotTypeLayer)
                    return target is LayerBuildGoal or Buoy or ResolvedWarp;  // native Buoy/Warp (1697-1698)
                if (pt == PilotTypeBuilder)
                {
                    if (target is not Asteroid a) return false;        // 1701
                    return BuilderStationType is { } bst && a.Data.HasCapability(bst.AabmBuild);  // 1702
                }
                return false;

            case OrderChange.CidMine:
                if (pt != PilotTypeMiner) return false;                 // 1711
                if (target is not Asteroid m) return false;             // 1712
                return m.CanMineHe3;                                    // 1713

            default:
                return false;
        }
    }

    internal void ConsumeForConstruction()
    {
        ClearLoadout();
        Ammo = 0; SetFuel(0); StateM = 0; IsBuilding = false; SetFraction(0);
    }

    /// <summary>
    /// P762 — native's builder control block (<c>shipIGC.cpp:2262-2300</c>).
    /// In the building state (<see cref="IsBuilding"/>, the port's
    /// <c>buildingMaskIGC</c> latch set by <c>StartBuildingEffect</c>) the
    /// builder stops turning and backs off with roll 1 / throttle -0.8. While
    /// DRILLING it stays locked on the rock's rotation axis while the on-track
    /// test passes (offset² &lt; 50 and distance² &lt; (r_ship+r_rock+25)²,
    /// shipIGC.cpp:2280-2296); off-track clears the drilling state — the native
    /// <c>SetStateM(0)</c> at shipIGC.cpp:2303 — and the flight plot
    /// re-approaches, which is what leaving the autopilot controls untouched
    /// does here.
    /// <para>P766: drilling is gated on the <see cref="IsDrilling"/> latch
    /// (the port's drillingMaskIGC, shipIGC.h:755-757/igc.h:819), which is SET
    /// on gotoplan COMPLETION — native shipIGC.cpp:2810-2817; the port's
    /// completion stand-in is the stopped on-track arrival with the nose ON
    /// the rock (native's charge gate, common.cpp:1302-1311) — and CLEARED on
    /// any new plan (<see cref="BuilderAsteroidTarget"/> setter), off-track,
    /// and when the building effect registers (buildingeffectigc.h:66).</para>
    /// </summary>
    internal void ApplyBuilderDrillingControls()
    {
        if (!IsNpc || PilotType != PilotTypeBuilder || StationId is not null || Dead) return;
        if (IsBuilding)
        {
            _isDrilling = false;   // building takes over (buildingeffectigc.h:66 drilling|building)
            Controls = Controls with { Yaw = 0f, Pitch = 0f, Roll = 1f, Throttle = -0.8f };
            return;
        }
        // P766 — no drilling before arrival — a builder still FLYING its
        // approach gets no drilling hold from THIS stand-in: native latches the
        // mask on gotoplan completion (shipIGC.cpp:2810-2817), which for the
        // c_oEnter build plan fires when DoApproach's charge branch runs
        // (common.cpp:1302-1311). The port's completion stand-in below is the
        // stopped on-track arrival with the nose aligned (the charge gate);
        // the flying alignment+settling is owned by the build approach's
        // on-line pivot (Ship.TryBuilderRockApproach, common.cpp:1294-1311).
        // Merge fixup: another builder's effect already claimed this rock
        // (TryStartBuilderBuild backs off). Drop the target instead of
        // latching drilling, which would refuse every later order forever.
        if (BuilderAsteroidTarget is { BuildingEffect: { } claimed } && !ReferenceEquals(claimed.Builder, this))
        {
            _isDrilling = false;
            BuilderAsteroidTarget = null;
            return;
        }
        // Native mode latches only on GotoPlan completion (shipIGC.cpp:2810-2817).
        if (Mission?.NativeGotoPlanEnabled == true && !_isDrilling) return;
        if (!_isDrilling && Velocity.LengthSquared() >= 1f) return;
        if (BuilderAsteroidTarget is not { } rock || rock.Data.Position is not { Length: 3 } rp) return;

        Vector3 dp = Position - new Vector3(rp[0], rp[1], rp[2]);
        float[] rot = rock.Data.Rotation;
        Vector3 axis = rot is { Length: >= 3 } ? new Vector3(rot[0], rot[1], rot[2]) : Vector3.Zero;
        float dot = axis.X * dp.X + axis.Y * dp.Y + axis.Z * dp.Z;
        float distance2 = dp.X * dp.X + dp.Y * dp.Y + dp.Z * dp.Z;
        float offset2 = distance2 - dot * dot;
        float radius = 0.5f * HullType.Length + rock.Radius + 25f;
        if (offset2 < 50f && distance2 < radius * radius)
        {
            // P769b — native latches drilling only on gotoplan completion, and
            // the completion's charge fires with the nose ON the centre
            // (common.cpp:1302-1311); a STOPPED but misaligned builder on the
            // line PIVOTS first (common.cpp:1312-1318). The stopped stand-in
            // therefore latches only when the nose faces the rock; otherwise
            // it turns the ship (throttle killed) — latching nose-away would
            // thrust the drill hold straight out of the band.
            if (!_isDrilling)
            {
                var facing = new Vector3(rp[0], rp[1], rp[2]) - Position;
                if (DockApproach.CosForward2(Orientation, facing) <= 0.999f * 0.999f)
                {
                    float d = facing.Length();
                    if (d > 1e-3f)
                    {
                        var dir = facing / d;
                        var forward = Orientation.GetForward();
                        var body = Orientation.TimesInverse(Vector3.CrossProduct(forward, dir));
                        if (forward * dir < 0f && body.LengthSquared() < 1e-4f)
                            body = new Vector3(0f, 1f, 0f);   // dead-behind tie-break (Ship.SteerToward)
                        Controls = Controls with
                        {
                            Yaw = Math.Clamp(AutopilotTurnGain * body.Y, -1f, 1f),
                            Pitch = Math.Clamp(AutopilotTurnGain * -body.X, -1f, 1f),
                            Roll = 0f,
                            Throttle = -1f,
                        };
                    }
                    return;
                }
            }
            _isDrilling = true;   // P766: arrival at the build approach latches drilling (shipIGC.cpp:2817)
            Controls = Controls with { Yaw = 0f, Pitch = 0f, Roll = 1f, Throttle = 0f };
        }
        else
        {
            // Off-track — native SetStateM(0) (shipIGC.cpp:2303): clear the
            // drilling bit and fall through to the flight plot's re-approach,
            // which is what leaving the autopilot controls untouched does here.
            _isDrilling = false;
        }
    }

    /// <summary>
    /// P1151 — drop an NPC constructor's accepted build target once the ordered
    /// rock is no longer a live asteroid (consumed by a station, mined out,
    /// destroyed). Native never re-routes to such a target (its model has no
    /// cluster, <c>GetCluster() == NULL</c>, <c>Igc/modelIGC.cpp:47-64</c>;
    /// <c>GotoPlan::SetControls</c> neither finds a warp nor completes,
    /// <c>Igc/common.cpp:1873-1922</c>, <c>:2319-2322</c>) and
    /// <c>TerminateModelEvent</c> is empty (<c>FedSrv/FedSrv.CPP:11630-11632</c>),
    /// so no building effect is ever created — but the native drone then keeps a
    /// dead command forever. The port matches the visible outcome (no effect, no
    /// station) AND releases the stale plan target so the constructor is not
    /// locked: the documented divergence, the same cleanup the H-18 merge fixup
    /// applies when another builder claims the rock (Ship.cs:9341-9345).
    /// </summary>
    private void ValidateBuilderTarget()
    {
        if (!IsNpc || BuilderAsteroidTarget is not { } rock || IsLiveBuildRock(rock)) return;
        BuilderAsteroidTarget = null;
        ConsoleLog.Write($"[build] ship {Id} (side {SideId}): ordered rock {rock.Data.AsteroidId} is no longer a live asteroid " +
                         $"(consumed/destroyed) — dropped the dead build plan target (native GotoPlan stalls, Igc/common.cpp:1873-1922)");
    }

    private void TryStartBuilderBuild(double now)
    {
        // P769/SIM-0109 (c) — REDUCED to the documented P652 parked-reservation
        // case (see P652ConstructorBuildTests.Arrived_constructor_starts_build_on_
        // rock_contested_by_enemy_miners). Native creates the building effect
        // ONLY from the collision of a DRILLING builder with its rock
        // (shipIGC.cpp:871-893, drill-masked at :874), and since P766 the port
        // does too: the build approach (ApplyNpcAutopilot's build branch) now
        // lines the ship up on the rock's spin axis and the drilling latch
        // (ApplyBuilderDrillingControls) pushes it into contact. So a builder
        // that is ON the drill track — the offset/inside-sphere predicate of
        // ApplyBuilderDrillingControls (shipIGC.cpp:2288-2296) — is owned by
        // that path and this substitute must NOT fire first (it runs earlier
        // in the tick and would register the effect without the collision).
        // What remains is the constructor PARKED beside its rock where the
        // drill latch can never fire: spawned at contact + 20, off-axis, often
        // with no thrust (P652) — it could never fly to the axis approach —
        // plus rocks without a usable spin axis (no approach to line up on).
        if (!IsNpc || PilotType != PilotTypeBuilder || IsRunningAway || IsBuilding || StationId is not null ||
            PlanTarget is not null || GotoWaypoint is not null || BuilderAsteroidTarget is not { } rock ||
            BuilderStationType is not { } type || Sector is not { } sector ||
            rock.Data.ClusterId != sector.Id || !sector.Mineable.Contains(rock)) return;
        // SIM-0109 (c) — the axis build approach (TryBuilderRockApproach) owns
        // EVERY phase of a build on a rock with a usable spin axis (real art
        // rocks always rotate; native asserts the axis, common.cpp:1178): the
        // approach lines the ship up on the axis, the stopped latch
        // (ApplyBuilderDrillingControls) fires and the collision registers the
        // build — this earlier-in-the-tick substitute must never pre-empt it.
        // What remains is rocks WITHOUT a usable spin axis (the P652 test rocks
        // use zero rotation — see P769BuilderCollisionBuildTests'
        // parked-reservation case): the drill latch can never fire for them, so
        // the stopped-sphere start stays as their only build path.
        if (rock.Data.Rotation is { Length: >= 3 } rot0 &&
            new Vector3(rot0[0], rot0[1], rot0[2]).LengthSquared() > 0.25f)
            return;
        var p = rock.Data.Position;
        float radius = rock.Radius + 0.5f * HullType.Length + 30f;
        if ((Position - new Vector3(p[0], p[1], p[2])).LengthSquared() >= radius * radius ||
            Velocity.LengthSquared() >= 1f) return;
        // H-18: another builder claimed this rock while we travelled — back off
        // and pick again next decision cycle rather than crashing on the
        // occupied-rock guard inside StartBuildingEffect (Sector.cs).
        if (HasBuildAt(rock)) return;
        Mission!.Site.CreateBuildingEffect(now, rock, this);
        if (rock.BuildingEffect is null) sector.StartBuildingEffect(this, rock, type, now);
        BuilderAsteroidTarget = null;
    }

    private static bool HasBuildAt(Asteroid rock)
    {
        // P1151 — the answer belongs to the ROCK's sector: a constructor's own
        // sector no longer implies the rock's (an NPC may be ordered across an
        // aleph before it flies). Native's creation gate is the asteroid's own
        // `GetBuildingEffect() == NULL` (shipIGC.cpp:881), so this is the same
        // registry read from the rock's side.
        if (rock.Sector is not { } sector) return false;
        foreach (var effect in sector.BuildingEffects)
            if (ReferenceEquals(effect.Target, rock)) return true;
        return false;
    }

    /// <summary>P1151 — whether an ordered build rock is still a live asteroid.
    /// Native's <c>GotoPlan</c> stops routing (and never completes) once its
    /// target model has no cluster — <c>GetCluster() == NULL</c> after
    /// <c>CmodelIGC::Terminate</c> (<c>Igc/modelIGC.cpp:47-64</c>), which is what
    /// a rock consumed by a station or destroyed in combat is; the port's
    /// analogue is a rock that has left its sector's mineable set.</summary>
    internal static bool IsLiveBuildRock(Asteroid rock) =>
        !rock.Dead && rock.ConstructedStation is null && rock.Sector is { } sector && sector.Mineable.Contains(rock);

    private (DataStationIGC? Station, Ship? Carrier) FindRetreatRepairDestination()
    {
        if (Sector is not { } start) return (null, null);
        var visited = new HashSet<Sector> { start };
        var frontier = new Queue<Sector>();
        frontier.Enqueue(start);
        while (frontier.TryDequeue(out var sector))
        {
            var station = FindNearestFriendlyStationIn(sector, DataStationTypeIGC.SabmRepair);
            Ship? carrier = null;
            float best = station is { } st
                ? (new Vector3(st.Position[0], st.Position[1], st.Position[2]) - Position).LengthSquared()
                : float.MaxValue;
            // Native interprets the station-ability mask for OT_ship targets:
            // c_sabmRepair/c_sabmReload → c_habmCarrier (common.cpp:541-557),
            // i.e. FindTarget's ship branch tests the HULL capability
            // c_habmCarrier (0x400). D-06 — the old port code tested the station
            // bit 0x40 on a hull, which is c_habmIsLtRipcordTarget
            // (DataHullTypeIGC.HabmIsLtRipcordTarget, igc.h), not a repair
            // carrier, so a real carrier was never found.
            if (HullType.HasCapability(DataHullTypeIGC.HabmLandOnCarrier))
                foreach (var candidate in sector.GetShipUpdateCandidates())
                {
                    if (candidate == this || !IsFriendlySide(candidate.SideId) ||
                        !candidate.HullType.HasCapability(DataHullTypeIGC.HabmCarrier)) continue;
                    float distance = (candidate.Position - Position).LengthSquared();
                    if (distance < best) { best = distance; carrier = candidate; }
                }
            if (carrier is not null) return (null, carrier);
            if (station is not null) return (station, null);
            foreach (var warp in sector.Warps)
                if (warp.Destination is { } next && visited.Add(next)) frontier.Enqueue(next);
        }
        return (null, null);
    }

    /// <summary>Native IsideIGC::AlliedSides, Igc/igc.h:4297-4305:
    /// same side or equal non-null alliance groups.</summary>
    public bool IsFriendlySide(short? other)
    {
        if (SideId is not { } side || other is null) return false;
        if (other == side) return true;
        if (Mission is not { } mission) return false;
        var group = default(sbyte?);
        foreach (var candidate in mission.Sides)
            if (candidate.Id == side) { group = candidate.AllyGroup; break; }
        if (group is null) return false;
        foreach (var candidate in mission.Sides)
            if (candidate.Id == other && candidate.AllyGroup == group) return true;
        return false;
    }

    private void UpdateDamageRetreat(double now)
    {
        // PreplotShipMove: carriers never run; building, boarded and ripcording
        // ships do not start a retreat (shipIGC.cpp:1709,1724-1726).
        if (!IsNpc || PilotType >= PilotTypePlayer || PilotType == PilotTypeCarrier ||
            ParentShip is not null || IsBuilding || StationId is not null || Dead ||
            (IsRipcordActive && !IsRunningAway)) return;
        if (now < _timeRanAway + _runawayCheckInterval) return;

        bool run;
        if (PilotType == PilotTypeBuilder || PilotType == PilotTypeLayer)
        {
            run = Fraction < _fractionLastOrder; // shipIGC.cpp:1752
            // Ordered builders/layers keep building when the target is no
            // farther away than local repair. A remote target is infinitely far.
            var buildTarget = BuilderAsteroidTarget ?? _orderBeforeRetreat?.Build;
            var layTarget = LayerBuildOrder ?? _orderBeforeRetreat?.Lay;
            short? buildCluster = buildTarget?.Data.ClusterId ?? layTarget?.ClusterId;
            Vector3? buildPosition = buildTarget is { } build
                ? new Vector3(build.Data.Position[0], build.Data.Position[1], build.Data.Position[2])
                : layTarget?.Position;
            if (run && buildCluster is not null)
            {
                var local = FindNearestFriendlyStation(DataStationTypeIGC.SabmRepair);
                if (local is null) run = false;
                else if (buildCluster == Sector?.Id && buildPosition is { } bp)
                {
                    var p = local.Value.Position;
                    run = (Position - bp).LengthSquared() >
                        (Position - new Vector3(p[0], p[1], p[2])).LengthSquared();
                }
            }
        }
        else if (PilotType == PilotTypeWingman)
        {
            bool exempt = Weapons.Any(w => w.MountId == 0 && w.ProjectileType.Power < 0) ||
                // Native exempts every accepted station target, including an
                // attack held in the model-typed command slot (shipIGC.cpp:1730-1737).
                AcceptedTarget is not null || AcceptedShipTarget is EquipmentTarget { Body: Station };
            run = !exempt && (Fraction < _fractionLastOrder || IsRunningAway) &&
                ((WingmanBehaviour & 0x20) != 0 ? Fraction < 0.6f :
                 (WingmanBehaviour & 0x10) != 0 && Fraction < 0.3f); // shipIGC.cpp:1730-1748
        }
        else
        {
            bool hullSafe = Fraction >= 0.95f ||
                (!IsRunningAway && Fraction >= _fractionLastOrder && Fraction > 0.5f);
            run = !hullSafe || (MountedShieldType() is not null && ShieldFraction < 0.75f);
        }

        if (run && !IsRunningAway)
        {
            var (station, carrier) = FindRetreatRepairDestination();
            if (station is null && carrier is null) return;
            _orderBeforeRetreat = new DroneOrder(PlanTarget, PlanCommandId, MiningAsteroidTarget,
                BuilderAsteroidTarget, LayerAsteroidTarget, GotoWaypoint, LayerBuildOrder, AttackTarget, DefendTarget, PickupTarget);
            _changingRetreatPlan = true;
            _departingMineAsteroid = MiningAsteroidTarget;
            MiningAsteroidTarget = null; MiningAsteroid = null; IsMining = false;
            BuilderAsteroidTarget = null; LayerAsteroidTarget = null; LayerBuildOrder = null;
            GotoWaypoint = null; AttackTarget = null; DefendTarget = null; PickupTarget = null;
            _retreatRepairShip = carrier;
            PlanTarget = carrier is null ? station : null;
            PlanCommandId = OrderChange.CidGoto;
            _changingRetreatPlan = false;
            _fractionLastOrder = Fraction;
            IsRunningAway = true; _timeRanAway = now; _runawayCheckInterval = 10f;
            SendDroneChat(PilotType == PilotTypeBuilder ? ConstructorRunningSound : DroneTooMuchDamageSound,
                PilotType == PilotTypeBuilder ? "Constructor heading for cover." : "Forget this. I have to go get repaired.");
        }
        else if (!run && IsRunningAway)
        {
            var previous = _orderBeforeRetreat;
            _changingRetreatPlan = true;
            PlanTarget = null; PlanCommandId = OrderChange.CidNone; GotoWaypoint = null;
            // shipIGC.cpp:1918-1930: miners that fled into another sector
            // re-decide locally rather than blindly returning to the old rock.
            if (previous is not null && !(PilotType == PilotTypeMiner &&
                (previous.Mine?.Data.ClusterId ?? previous.Station?.ClusterId ?? previous.Goto?.ClusterId) is { } oldCluster &&
                oldCluster != Sector?.Id))
            {
                PlanTarget = previous.Station; PlanCommandId = previous.Command;
                MiningAsteroidTarget = previous.Mine; BuilderAsteroidTarget = previous.Build;
                LayerAsteroidTarget = previous.Layer; GotoWaypoint = previous.Goto; LayerBuildOrder = previous.Lay;
                AttackTarget = previous.Attack; DefendTarget = previous.Defend; PickupTarget = previous.Pickup;
            }
            else if (PilotType == PilotTypeMiner) { AcceptedTarget = null; AcceptedCommandId = OrderChange.CidNone; }
            _changingRetreatPlan = false;
            IsRunningAway = false; _orderBeforeRetreat = null; _retreatRepairShip = null;
            _fractionLastOrder = Fraction; _timeRanAway = now;
        }

    }

    /// <summary>
    /// The sector-tick hook (called via <see cref="Model.Update"/> once per
    /// chunk). Runs the flight model for the elapsed <c>dt</c> —
    /// <see cref="ExecuteMove"/> — then integrates the C++-owned position step
    /// <c>Δposition = velocity·ΔT</c>, which <c>ExecuteShipMove</c> deliberately
    /// does <b>not</b> do (<c>CalculateShip</c>, <c>shipIGC.cpp:3273-3286</c>;
    /// the mission/chunk driver owns it in the reference). Integrating here is
    /// the minimal honest spot: the whole <c>Move()</c> pass lives in the
    /// out-of-scope collision block (<c>clusterIGC.cpp:338-346</c>), and without
    /// a position step a sector tick would not move a ship at all. Physics is
    /// unchanged — <c>ExecuteMove</c> is called verbatim with the same elapsed
    /// time it would receive as a standalone move, so velocity/orientation match
    /// a direct call exactly (the measured split-vs-single divergence is the
    /// mission cadence, not this wrapper).
    /// </summary>
    /// <summary>
    /// P269 — the mounted ET_Cloak@0 part (the only slot a cloak engages from:
    /// native <c>CcloakIGC::fActive() = (m_mountID == 0)</c>, cloakigc.h:66-69,
    /// and Update asserts <c>m_mountID == 0</c>, cloakigc.cpp:62). Null when none
    /// is mounted, so both the signature offset and the per-tick cloak sim no-op
    /// on a ship that never carried a cloak.
    /// </summary>
    private MountedPart? _mountedCloak =>
        _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Cloak && p.MountId == 0);

    /// <summary>
    /// P269 — the per-tick cloak state machine, the port of <c>CcloakIGC::Update</c>
    /// (<c>cloakigc.cpp:59-123</c>), driven from <see cref="OnUpdate"/> exactly
    /// where native <c>CshipIGC::Update</c> calls its mounted parts' Update.
    /// Faithful to the native sequence: activation is a held/toggled
    /// <c>cloakActiveIGC</c> state bit gated by "not docked, not boarded, not
    /// ripcording" (the SetStateM guards, shipIGC.cpp:1595-1601); while the
    /// emitter is on it drains <c>EnergyConsumption·dt</c> energy, throttling the
    /// cloak's target strength quadratically as energy runs short, and ramps the
    /// ship's visible fraction toward <c>1 − MaxCloaking</c> at <c>OnRate</c>
    /// (decloaking back at <c>OffRate</c>), deactivating fully once it ramps to
    /// zero.
    /// </summary>
    private void UpdateCloak(float dt)
    {
        var cloak = _mountedCloak;
        if (cloak is null || cloak.Type.Type is not DataPartTypeIGC.Cloak type)
        {
            // No usable cloak — if we were cloaked, restore fully visible
            // (native clears cloakActiveIGC when the cloak is unmounted,
            // shipIGC.h:1839-1840).
            if (_cloakEmitterActive)
            {
                _cloakEmitterActive = false;
                _cloakLevel = 0.0f;
                Cloaking = 1.0f;
            }
            return;
        }

        // bActive = the cloak-active control bit AND fit-to-cloak (native
        // cloakigc.cpp:80-81: (stateM & cloakActiveIGC) && mountedFraction >= 1).
        // The docked/parent/
        // ripcord gates mirror SetStateM (shipIGC.cpp:1595-1601) refusing the bit
        // while docked/boarded/ripped.
        bool bActive = cloak.MountedFraction >= 1f && (StateM & ShipControlState.CloakActive) != 0
                       && StationId is null
                       && ParentShip is null
                       && !IsRipcordActive;
        if (bActive)
            ActivateCloak(type);

        if (_cloakEmitterActive)
        {
            // maxCloaking = the cloak's ceiling while requested, 0 while decloaking.
            float maxCloaking = bActive ? type.MaxCloaking : 0.0f;

            // Energy drain (cloakigc.cpp:89-103): every active tick costs
            // EnergyConsumption·dt; a short pool throttles the cloak's target
            // strength by r² (r = available/needed) and floors the pool at 0.
            float energyNeeded = type.EnergyConsumption * dt;
            float energy = Energy;
            if (energy >= energyNeeded)
                energy -= energyNeeded;
            else
            {
                float r = energy / energyNeeded;
                maxCloaking *= r * r;
                energy = 0.0f;
            }
            Energy = energy;

            // Ramp toward the target cloak strength (cloakigc.cpp:105-116).
            if (maxCloaking > _cloakLevel)
            {
                _cloakLevel += dt * type.OnRate;
                if (_cloakLevel > maxCloaking)
                    _cloakLevel = maxCloaking;
            }
            else
            {
                _cloakLevel -= dt * type.OffRate;
                if (_cloakLevel < maxCloaking)
                    _cloakLevel = maxCloaking;
            }

            // Fully decloaked -> release the emitter (cloakigc.cpp:118-119);
            // otherwise publish the visible fraction (cloakigc.cpp:121).
            if (!bActive && _cloakLevel == 0.0f)
                DeactivateCloak();
            else
                Cloaking = 1.0f - _cloakLevel;
        }
    }

    /// <summary>P269 — engage the cloak emitter: mark it active and reset the
    /// ramp to <c>0</c> (native <c>Activate</c> also adds the cloak's signature
    /// via <c>ChangeSignature(+signature)</c>, cloakigc.h:76 — that contribution
    /// is realised lazily in <see cref="EffectiveSignature"/> rather than as a
    /// mutable base, which is observationally identical for the port's read-only
    /// signature surface). The native asserted invariant <c>GetCloaking() == 1.0</c>
    /// (cloakigc.h:80) holds here because the ramp starts from 0.</summary>
    private void ActivateCloak(DataPartTypeIGC.Cloak type)
    {
        if (_cloakEmitterActive) return;
        Mission?.Skills?.Record(SideId, ShowcaseSkill.Cloak);
        _cloakEmitterActive = true;
        _cloakLevel = 0.0f;
        Cloaking = 1.0f;
    }

    /// <summary>P269 — release the cloak emitter: restore full visibility
    /// (native <c>SetCloaking(1.0)</c>, cloakigc.h:92; the matching
    /// <c>ChangeSignature(−signature)</c>, cloakigc.h:89, drops out of
    /// <see cref="EffectiveSignature"/> when <see cref="_cloakEmitterActive"/>
    /// clears).
    /// <para>P1138 — this is also the port's <c>CcloakIGC::Deactivate</c> for a
    /// <b>mount-id change</b>: native's per-part <c>SetMountID</c> calls
    /// <c>Deactivate()</c> whenever the mount differs (cloakigc.cpp:151-159) and
    /// <c>DeletePart</c> dismounts with <c>SetMountID(c_mountNA)</c>
    /// (shipIGC.cpp:1483), so mounting, swapping, dropping, clearing or
    /// hull-changing a cloak all end the emitter. Callers that mutate the
    /// ET_Cloak mount (<see cref="MountPart"/>, <see cref="RemoveFromHome"/>,
    /// <see cref="TryRemovePart"/>, <see cref="ClearParts"/>,
    /// <see cref="ChangeHull"/>) invoke it so the ship's visibility is restored
    /// at the same instant native restores it — not one tick later.</para>
    /// </summary>
    private void DeactivateCloak()
    {
        _cloakEmitterActive = false;
        _cloakLevel = 0.0f;
        Cloaking = 1.0f;
    }

    // ── P412 afterburner runtime (the C++ CafterburnerIGC member state) ────
    // Native keeps m_power/m_fActive/m_mountedFraction on the per-mounted
    // CafterburnerIGC object (afterburnerIGC.h:172-181); this port realises at
    // most the singular ET_Afterburner@0 slot, so those members fold onto the
    // ship exactly like the cloak's do. The mounted fraction reuses the
    // MountedPart.MountedFraction float; FractionMounted is its native div-240 wire view.
    /// <summary>P412 — the mounted ET_Afterburner@0 part, the only slot an
    /// afterburner engages from (native <c>CafterburnerIGC::fActive =
    /// (m_mountID == 0)</c>, afterburnerIGC.h:67-70). Null when none mounted,
    /// so both the ExecuteMove thrust branch and the per-tick sim no-op.</summary>
    private MountedPart? _mountedAfterburner =>
        _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Afterburner && p.MountId == 0);

    /// <summary>P412 — the afterburner power ramp (<c>CafterburnerIGC::m_power</c>,
    /// clamped [0,1]); 0 = off. Driven by <see cref="UpdateAfterburner"/> and read
    /// by <see cref="ExecuteMove"/> for thrustRatio + drag.</summary>
    private float _afterburnerPower;

    /// <summary>P412 — the afterburner activation latch (<c>CafterburnerIGC::m_fActive</c>).</summary>
    private bool _afterburnerActive;

    /// <summary>P1073 — the native afterburner power the ship update exports:
    /// <c>pshipupdate-&gt;power = p ? BytePercentage(p-&gt;GetPower()) : 0</c>
    /// (<c>Igc/shipIGC.h:1137</c>), where <c>p</c> is the mounted
    /// <c>ET_Afterburner</c> part (<c>CafterburnerIGC::GetPower</c>,
    /// <c>Igc/afterburnerIGC.h:135-140</c>). 0 when no afterburner is mounted.
    /// The server has simulated this ramp since P412; the wire now reports it.</summary>
    public float AfterburnerPower => _afterburnerPower;

    /// <summary>P412 — the native <c>c_fcidMountRate</c> float-constant index
    /// (<c>Igc/igc.h:69</c>) that drives the afterburner mount-ramp rate
    /// (<c>afterburnerIGC.cpp:114</c>: <c>m_mountedFraction += dt ·
    /// GetFloatConstant(c_fcidMountRate)</c>).</summary>
    private const int AfterburnerMountRateConstantIndex = 10;

    /// <summary>P412 — read <c>FloatConstants[c_fcidMountRate]</c> as the
    /// mount-ramp rate with a 1.0 fallback (the same index/read pattern as
    /// <see cref="ReloadDebounceInterval"/>).</summary>
    private float MountRate()
    {
        const float defaultRate = 1.0f;
        if (Mission?.Core.Constants.FloatConstants is { } fc && fc.Length > AfterburnerMountRateConstantIndex)
        {
            float rate = fc[AfterburnerMountRateConstantIndex];
            return rate;
        }
        return defaultRate;
    }

    /// <summary>P412 — engage the afterburner: mark it active and reset the
    /// power ramp to 0 (native <c>CafterburnerIGC::Activate</c>,
    /// afterburnerIGC.h:72-82, which also adds the part's signature via
    /// <c>ChangeSignature(+signature)</c> — the active-emitter signature
    /// contribution is omitted here, out of P412 scope; cf. the cloak's lazy
    /// handling).</summary>
    private void ActivateAfterburner()
    {
        if (!_afterburnerActive)
        {
            Mission?.Skills?.Record(SideId, ShowcaseSkill.Booster);
            _afterburnerActive = true;
            _afterburnerPower = 0.0f;
        }
    }

    /// <summary>P412 — release the afterburner (native <c>Deactivate</c>,
    /// afterburnerIGC.h:83-93; signature contribution omitted as in Activate).</summary>
    private void DeactivateAfterburner()
    {
        if (_afterburnerActive)
        {
            _afterburnerActive = false;
            _afterburnerPower = 0.0f;
        }
    }

    /// <summary>
    /// P412 — the per-tick afterburner sim, the port of
    /// <c>CafterburnerIGC::Update</c> → <c>IncrementalUpdate(GetLastUpdate(),
    /// now, TRUE)</c> (<c>afterburnerIGC.cpp:60-63</c>, <c>103-164</c>) — the
    /// real fuel-consuming tick. Driven from <see cref="OnUpdate"/> exactly
    /// where native <c>CshipIGC::Update</c> calls its mounted parts' Update
    /// (<c>shipIGC.cpp:358-359</c>), alongside the cloak/shield sims.
    /// Sequence, faithful to native: mount-ramp gate (only the bUseFuel=true
    /// call advances the mounted fraction, afterburnerIGC.cpp:113-115);
    /// activation (button-held &amp;&amp; fuel != 0); the power ramp
    /// (<c>+dt·onRate</c> while active-and-held, <c>−dt·offRate</c> while
    /// released, clamped [0,1]); and while active with power ≠ 0 the fuel burn
    /// <c>fuelUsed = power·fuelConsumption·maxThrust·dt</c> — draining the
    /// pool or, on an overdraw, zeroing it and deactivating ("out of gas").
    /// </summary>
    private void UpdateAfterburner(float dt, bool useFuel = true)
    {
        var ab = _mountedAfterburner;
        if (ab is null || ab.Type.Type is not DataPartTypeIGC.Afterburner type)
        {
            // No usable afterburner — clear runtime state (native Terminate/
            // SetMountedFraction(≠1) → Deactivate, afterburnerIGC.h:160-165).
            if (_afterburnerActive)
            {
                _afterburnerActive = false;
                _afterburnerPower = 0.0f;
            }
            return;
        }

        // Native afterburnerIGC.cpp:111-125 advances only in the fuel pass.
        // Use the part's float so quantity edits cannot discard sub-byte progress.
        if (ab.MountedFraction < 1f)
        {
            DeactivateAfterburner(); // afterburnerIGC.h:160-165
            if (useFuel && StationId is null && ParentShip is null)
                ab.MountedFraction = Math.Min(1f, ab.MountedFraction + dt * MountRate());
            if (ab.MountedFraction < 1f) return;
            // Igc/afterburnerIGC.cpp:117-121: one owner notification at the
            // float boundary; the prediction pass neither advances nor repeats it.
            Mission?.Site.WeaponReady(this, ab.Type.Name);
            RaiseLoadoutChange(ab, LoadoutChange.Mounted);
        }

        // Activation + power ramp + fuel burn (afterburnerIGC.cpp:127-161).
        float fuel = _fuel;
        bool bActivated = (StateM & ShipControlState.AfterburnerButton) != 0 && fuel != 0.0f;
        if (bActivated)
            ActivateAfterburner();

        if (_afterburnerActive)
        {
            if (bActivated)
            {
                _afterburnerPower += dt * type.OnRate;
                if (_afterburnerPower > 1.0f) _afterburnerPower = 1.0f;
            }
            else
            {
                _afterburnerPower -= dt * type.OffRate;
                if (_afterburnerPower <= 0.0f)
                    DeactivateAfterburner();
            }

            if (_afterburnerPower != 0.0f && useFuel) // afterburnerIGC.cpp:148
            {
                float fuelUsed = _afterburnerPower * type.FuelConsumption * type.MaxThrust * dt;
                if (fuelUsed < fuel)
                    SetFuel(fuel - fuelUsed);
                else if (fuel != 0.0f)
                {
                    SetFuel(0.0f);           // out of gas (afterburnerIGC.cpp:157)
                    DeactivateAfterburner();
                }
            }
        }
    }

    /// <summary>Native shipIGC.cpp:368-408: lens-adjusted bounds damage
    /// subtracts hull fraction directly; shields and armor do not absorb it.</summary>
    private void ApplyOutOfBoundsDamage(double now, float dt)
    {
        if (Mission is not { } mission || StationId is not null || ParentShip is not null) return;
        var fc = mission.Core.Constants.FloatConstants;
        float lens = fc[0], radius = fc[1], bound = fc[2] * radius * radius;
        // Synthetic cores with no spatial constants have no universe boundary.
        if (lens <= 0f || bound <= 0f) return;
        Vector3 p = Position;
        float r2 = p.X * p.X + p.Y * p.Y + p.Z * p.Z / (lens * lens);
        if (r2 <= bound) return;
        WarningMask |= ShipWarningMask.OutOfBounds; // shipIGC.cpp:386
        float damage = dt * (r2 - bound) / (50f * bound);
        float old = _fraction;
        _fraction = Math.Max(0f, _fraction - damage);
        if (mission.HitLocations is { } hitLog && old > 0f)     // MA043 developer log; bypasses shields and ReceiveDamage
        {
            float points = Math.Min(old, damage) * EffectiveMaxHitPoints();
            hitLog.Record(this, null, now, new(HitKind.OutOfBounds, null, BlastDamage.Collision, now), default,
                shieldUp: false, points, 0f, points, killed: _fraction <= 0f);
        }
        if (_fraction > 0f)
            mission.Site.DamageShipEvent(now, this, null, BlastDamage.Collision, damage, damage, p, p * 2f); // shipIGC.cpp:398
        else if (old > 0f)
        {
            KillingHit = new(HitKind.OutOfBounds, null, BlastDamage.Collision, now);
            mission.Site.KillShipEvent(now, this, null, damage, p, p * 2f);
        }
    }

    private bool _skillFlight, _skillAutopilot;

    protected override void OnUpdate(double now, double dt)
    {
        WarningMask = ShipWarningMask.None; // shipIGC.cpp:271-273
        // P655 / H-12: native docked ships have no cluster and never run flight
        // or weapons (FedSrv/FedSrv.CPP:4857,5428,5634). The port retains Sector
        // for hangar/launch lookup, so enforce the equivalent invariant here.
        // Keep docked NPC management: stay/launch orders run in server handlers;
        // automatic drone launch remains in the host's docked-NPC pass.
        if (StationId is not null || ParentShip?.StationId is not null)
        {
            Controls = ControlData.Neutral;
            StateM = 0;
            Velocity = Vector3.Zero;
            return;
        }

        if (Mission?.NativeShipPhasesEnabled == true && (ParentShip is not null || Sector?.NativePlotStopped(this) == true)) return;

        // P788c: both player warp transitions require an accepted peer update,
        // never elapsed time alone (FedSrv/fsship.cpp:1173-1190).

        if (!_skillFlight && Velocity.LengthSquared() > 1 && Mission?.Skills is { } skills)
        {
            skills.Record(SideId, ShowcaseSkill.Flight);
            _skillFlight = true;
        }

        // P279 — the drifting Lifepod's oxygen timer. Direct port of native
        // shipIGC.cpp:361-363: `if (lifepod hull && (now > m_timeToDie))
        // KillShipEvent(now, this, NULL, 1.0f, GetPosition(), Vector::GetZero())`.
        // Re-enters the ESTABLISHED death path (BroadcastKillShip →
        // bLifepod ⇒ bKilled ⇒ KILL_SHIP + SHIP_DELETE + the P105 respawn at a
        // friendly station) — the oxygen expiry is not a new mechanism, it just
        // reuses the existing destroy+respawn the port already has. Runs before
        // the flight/weapon steps so an oxygen-dead pod doesn't also manoeuvre
        // this tick.
        //
        // The `StationId is null` conjunct is the port's "timer-cancel" for scope
        // item 4: once the pod is DOCKED at a base — by being rescued (the
        // PerformRescue path sets StationId) or as the death-respawned lifepod —
        // it is safe and oxygen no longer burns. A rescued pod's countdown is
        // thereby implicitly cancelled the instant it docks; it cannot re-fire
        // while berthed.
        if (HullType.HasCapability(DataHullTypeIGC.HabmLifepod) &&
            StationId is null &&
            LifepodTimeToDie is { } deadline &&
            now > deadline)
        {
            Console.WriteLine($"[oxygen] lifepod ship {Id} oxygen exhausted at sim-t {now:R} (deadline {deadline:R}) — KillShipEvent(launcher NULL, amount 1.0) -> destroy + respawn");
            KillingHit = new(HitKind.Oxygen, null, 0, now);
            Mission?.Site.KillShipEvent(now, this, null, 1.0f, Position, Vector3.Zero);
            // Fire-once guard: even if this death fails to relocate/dock the pod
            // (e.g. no friendly station anywhere — BroadcastKillShip's early
            // return leaves it in the sector), never re-trigger every tick. A
            // death that DID respawn the player docked the pod synchronously
            // (BroadcastKillShip → SetStation), which already cleared the clock
            // (P996); leave it cleared rather than stamping a sentinel onto a
            // berthed ship.
            if (StationId is null)
                LifepodTimeToDie = double.PositiveInfinity;
            else
                ClearLifepodDeadline();
            return;   // the pod is being destroyed/respawned this tick — stop
        }

        // P549 — decay the damage track's slots once per tick (the port of the
        // native mission's per-tick DamageTrackSet::Update). A dead ship no
        // longer ticks, but its kill credit was already resolved at death.
        _damageTrack?.Update(now);

        if (Mission?.NativeShipPhasesEnabled != true)
        {
            PreplotMoveCore(now);
            if (PlotMoveCore(now, dt)) return;
            ExecuteMove(now - dt, now);
        }
        if (Sector?.DefersMovement != true) Position += Velocity * (float)dt;
        if (TryPerformLayerLay(now)) return;

        // P461 — the per-tick energy recharge (CshipIGC::Update,
        // shipIGC.cpp:295-303), run BEFORE the mounted-parts sims below exactly
        // as native recharges before it calls its parts' Update (cloak gets
        // "first dibs on energy", then weapons — shipIGC.cpp:306-343). Adds
        // RechargeRate·dt to the pool and clamps to [0, MaxEnergy], gated on
        // "(rechargeRate > 0) || (energy != 0)" (the mmf 03/22/07 "don't let
        // energy go negative" fix). The ParentShip/StationId conjuncts are the
        // port's form of native's Update early-outs: native skips the WHOLE
        // update for a boarded ship (m_pshipParent != NULL, shipIGC.cpp:271)
        // and never sims a docked ship in a cluster, so neither recharges here.
        if (ParentShip is null && StationId is null &&
            (HullType.RechargeRate > 0.0f || Energy != 0.0f))
        {
            Energy += HullType.RechargeRate * (float)dt;
            float eMax = EffectiveMaxEnergy();   // GetMaxEnergy() (shipIGC.cpp:299-302) — GA-scaled ceiling
            if (Energy > eMax)
                Energy = eMax;
            else if (Energy < 0.0f)
                Energy = 0.0f;
        }

        // P269 — the per-tick cloak sim (CcloakIGC::Update, cloakigc.cpp:59),
        // run within the ship's Update exactly where native calls its mounted
        // parts' Update, after the movement step so the tick's controls are
        // settled. Derives activation from the CloakActive StateM bit, drains
        // energy, and ramps Cloaking (feeding EffectiveSignature → the sector's
        // cross-side detection sweep). No-op on a ship with no ET_Cloak@0 part.
        AdvanceFlightMounts((float)dt);
        UpdateCloak((float)dt);

        // Drive mounted weapons (CshipIGC::Update calls its parts' Update,
        // which for a weapon is CweaponIGC::Update → FireWeapon). Runs after the
        // movement step so the muzzle state reflects the tick's end; the weapon
        // fires only if selected, off-cooldown, and with enough energy/ammo.
        // With no weapons mounted (the flight/bot slices) this is a no-op.
        //
        // The turret-gunner prediction (the second of native's two
        // ExecuteTurretMove call sites — the carrier ship's own tick,
        // shipIGC.cpp:327-343) lives here too: for each turret weapon with a
        // gunner, advance the gunner's orientation forward over the same
        // elapsed chunk, exactly as native does inside CshipIGC::Update
        // (shipIGC.cpp:336-338: copy, ExecuteTurretMove(lastUpdate,now,&o),
        // SetOrientation). Between real ACTIVE_TURRET_UPDATE(99) snapshots
        // this keeps the turret aiming continuously rather than freezing until
        // the gunner's next network update. Only turret mounts
        // ([MaxFixedWeapons, MaxWeapons)) can have a gunner; fixed weapons
        // never do (native asserts w->GetGunner() null on that range,
        // shipIGC.cpp:322), so the loop keys off the weapon's mount index.
        // shipIGC.cpp:312-349: selected fixed gun first, then descending
        // cyclic mounts; turret mounts ascend. Preserve energy priority.
        UpdateMountedWeapons(now, dt);

        // shipIGC.cpp:347-349: weapons take energy before shield regeneration.
        UpdateShield((float)dt);

        // P226 — the per-tick missile armament leg (the lock half of native
        // CmagazineIGC::Update, magazineigc.cpp:104-176): for a mounted missile
        // launcher (ET_Magazine@0) with ammo, build/decay MissileLock toward
        // CommandTarget while loaded. Honour the held missile-fire bit
        // (missileFireIGC) using the previous lock when mount/load readiness allow — the
        // NPC/local auto-fire lever of magazineigc.cpp:111. Real PLAYER ships
        // instead trigger through the inbound FM_CS_FIRE_MISSILE(70) handler
        // (Server.HandleFireMissile), which marks early shots as duds; the 16-bit
        // wire stateM cannot carry this high-word bit (igc.h:829,2457-2465), so
        // it is never set on a player ship's wire-owned StateM here. This leg
        // runs for every ship that carries the bit in its local StateM (an NPC
        // driver or a test) and is inert otherwise — it does NOT touch the
        // wingman's weapon-only UpdateWingmanCombat combat leg.
        UpdateDispensers(now);
        UpdateMountedMissileLock((float)dt);
        if ((StateM & ShipControlState.MissileFire) != 0)
            TryFireMissile(now);

        // shipIGC.cpp:358-359 / afterburnerIGC.cpp:60-63: the second
        // incremental update advances the mount and consumes fuel.
        UpdateAfterburner((float)dt);

        ApplyOutOfBoundsDamage(now, (float)dt);

        // shipIGC.cpp:408-423. No extra dt: Sector.Cost already includes it.
        // Boarded ships do not update natively; only their cost is counted.
        if (ParentShip is null && StationId is null && !Dead &&
            PilotType >= PilotTypePlayer && Sector is { Cost: > 0f } sector &&
            Mission is { CrowdingPenaltyEnabled: true })
        {
            WarningMask |= ShipWarningMask.CrowdedSector;
            float maximum = EffectiveMaxHitPoints();
            // Native counts an installed shield even while it is mounting.
            if (_parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Shield && p.MountId == 0)?.Type.Type
                is DataPartTypeIGC.Shield shield)
                maximum += EffectiveMaxShieldStrength(shield);
            PendingHit = new(HitKind.Crowding, null, BlastDamage.Collision, now);
            ReceiveDamage(BlastDamage.Collision, sector.Cost * maximum, now, Position, Vector3.Zero, null); // shipIGC.cpp:423
        }

        if (Mission?.NativeShipPhasesEnabled != true) ValidateNpcPlan(now);

        // P652 arbitration is sector-wide, after all ships have established
        // readiness and before any ore accrues (shipIGC.cpp:2092-2203).

    }
}

/// <summary>
/// P403 — the arrival semantics of a player-issued <see cref="GotoOrder"/>,
/// mirroring native's two <c>BuoyType</c> values (<c>Wopr/.../BuoyType.cs:11-12</c>):
/// <see cref="Cluster"/> = "go to this OTHER sector" (native <c>c_buoyCluster = 1</c>,
/// deleted as soon as the ship is in the cluster), <see cref="Waypoint"/> = a point
/// inside the ship's current sector (native <c>c_buoyWaypoint = 0</c>).
/// </summary>
public enum GotoKind
{
    /// <summary>A point inside the ship's current sector (native c_buoyWaypoint).
    /// Clears on reaching <see cref="GotoOrder.Position"/> within the arrival radius.</summary>
    Waypoint = 0,

    /// <summary>"Go to this OTHER sector" (native c_buoyCluster). Clears the moment
    /// the ship is in the target sector — the v1 starmap trigger's case.</summary>
    Cluster = 1,
}

/// <summary>
/// P403 — a player-issued "goto" order: fly toward a target sector (and optionally a
/// point within it), then clear on arrival. Carried on <see cref="Ship.GotoWaypoint"/>
/// and resolved through the shared <see cref="Ship.ApplyNpcAutopilot"/> navigation path.
/// <para>P766 / SIM-0119 — <see cref="TargetStationId"/> records the station OBJECT a
/// goto was issued against (native command targets are models, not positions,
/// shipIGC.cpp:2802-2810), so goto completion can clear every command slot —
/// the accepted slot included — that names the same target, matched by object
/// identity, never by position.</para>
/// </summary>
public readonly record struct GotoOrder(GotoKind Kind, short ClusterId, Vector3 Position, short? TargetStationId = null,
    IgcObjectType? TargetType = null, short? TargetId = null);

/// <summary>
/// P361 — the outcome of a single auto-reload attempt on an empty-ammo ship
/// (<see cref="Ship.TryAutoReloadAmmo"/>), mirroring native <c>SetAmmo</c>'s two
/// notifications (<c>shipIGC.h:609-615</c>). Exposed on <c>Ship</c> so P362 (the
/// reload-status HUD) can display native's real "Reloading ammo..." vs
/// "Ammo depleted." distinction, and consumed by tests.
/// </summary>
public enum AutoReloadOutcome
{
    /// <summary>No attempt ran this call — the debounce deadline had not
    /// elapsed, so the auto-reload respected the <c>0.5/c_fcidMountRate</c>
    /// rate limit (shipIGC.h:608).</summary>
    NotAttempted,

    /// <summary>An attempt ran but the cargo hold held no ammo pack — native's
    /// "Ammo depleted." case (shipIGC.h:610-612). The ship stays at zero ammo.</summary>
    Depleted,

    /// <summary>A spare ammo pack in the cargo hold was consumed and the pool
    /// refilled — native's "Reloading ammo..." case (shipIGC.h:613-615).</summary>
    Reloaded,
}
