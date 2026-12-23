using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// SS1 — the pure rules behind the continuous damage-debris smoke stream on
/// <b>stations</b>: the port of native <c>CstationIGC::ReceiveDamage</c>'s
/// <c>GetThingSite()-&gt;AddDamage(position2 - position1, m_hullFraction)</c>
/// (<c>Igc/stationIGC.cpp:184-196</c>) — the exact ThingSite path ships use
/// (<c>Igc/shipIGC.cpp:1308-1311</c>) — rendered through the SAME
/// <see cref="DamageDebrisParticles"/> pool and renderer as ship smoke.
/// </summary>
/// <remarks>
/// <para><b>Native rule (cited).</b> A station that loses hull while
/// <c>m_hullFraction &gt; 0.0f</c> opens damage frames through
/// <c>AddDamage</c> (<c>stationIGC.cpp:184-196</c>); native opens vent index
/// <c>int((1 - f)·MAX_DAMAGE_FRAMES) - 1</c> bounded to −1…9 in
/// <c>ThingGeoImpl::AddDamage</c> (<c>effect/thinggeo.cpp:1358-1382</c>,
/// <c>MAX_DAMAGE_FRAMES = 10</c> at <c>thinggeo.cpp:215</c>) and closes them on
/// repair through <c>RemoveDamage</c> (<c>thinggeo.cpp:1384-1395</c>; the
/// station repair path calls it at <c>stationIGC.cpp:149-153</c>, and armor
/// regeneration raises the fraction in <c>CstationIGC::Update</c>,
/// <c>stationIGC.h:189-200</c>). <c>AddDamageParticles</c>
/// (<c>thinggeo.cpp:699-755</c>) then streams one 1.5–2.5-sized smoke puff per
/// open vent per frame while <c>m_iLastDamageIndex &gt;= 0</c>. This class
/// reproduces the vent-count gating exactly as ships do — the count comes from
/// <see cref="DamageDebrisTracker.DamageFrameCount"/>, the same level function
/// the P297 ship stream uses — so a station and a ship at the same hull
/// fraction stream from the same number of vents.
/// </para>
/// <para><b>Why a stateful record, when ships are level-only.</b> Two native
/// paths change a hull fraction WITHOUT opening vents, and native models both
/// by never calling <c>AddDamage</c>:</para>
/// <list type="bullet">
/// <item><b>Capture.</b> <c>CFSShip::CaptureStation</c> fudges the hull with
/// <c>SetFraction(GetFraction() * 0.5f)</c> (<c>FedSrv/fsship.cpp:582</c>) and
/// never calls <c>AddDamage</c>, and <c>CstationIGC::SetFraction</c> only
/// assigns <c>m_hullFraction</c> (<c>stationIGC.h:295-299</c>) — so a captured
/// base keeps its old damage record (a full-health station captured to 50%
/// hull streams nothing until it is hit again).</item>
/// <item><b>The client's station hull feed.</b> The native client applies
/// station condition with <c>station-&gt;SetFraction(...)</c> only
/// (<c>clintlib/appmsg.cpp:570-579</c>), never <c>AddDamage</c>; the port's
/// level inference (needed because the wire carries no hit events) keeps
/// venting from the fraction, so the one native case it CAN distinguish — a
/// capture, which re-sides the station on the wire
/// (<c>STATION_CAPTURE</c>, <c>appmsg.cpp:674-679</c>) — is modelled here.</item>
/// </list>
/// <para>The capture latch closes the vents at the capture and re-opens them
/// only when a later frame reports a hull fraction below the value the capture
/// itself will produce (<c>0.5 ×</c> the captured hull, <c>fsship.cpp:582</c>),
/// i.e. a genuine new hit; a full repair above
/// <see cref="DamageDebrisTracker.DamageThreshold"/> closes the record exactly
/// as <c>RemoveDamage</c> does, so a repaired-and-hit base vents again. Every
/// other case is the plain level table ships use. Repairs (fraction rising)
/// close vents through the same level function — native's <c>RemoveDamage</c>
/// lowers the index as the fraction rises.
/// </para>
/// <para><b>Documented port visual scales (native scales neither).</b> Native's
/// damage-puff size is the constant <c>random(1.5, 2.5)</c>
/// (<c>thinggeo.cpp:739</c>) — <c>m_sizeSmoke</c> belongs to the THRUST
/// particles only (<c>thinggeo.cpp:208,487,770</c>) — and its vent offset is
/// <c>vecDamagePosition · 0.33</c> (<c>thinggeo.cpp:1366</c>) applied to the
/// collision segment, whose length is a projectile's per-tick travel rather
/// than a hull-surface distance. On a ship the port reuses that 0.33 scale
/// with the real hull radius (P338); on a station (radius 5–12× a fighter's)
/// the same offset would sit deep inside the mesh and a 1.5–2.5 puff would be
/// a few pixels. SS1 therefore:</para>
/// <list type="bullet">
/// <item>places each station vent just outside the rendered station radius
/// (<see cref="VentSurfaceFraction"/> × radius — the radius is the model's
/// bounding sphere, so 1.05 puts the puff centre clear of the hull), spread over
/// the hull by <see cref="VentDirection"/>;</item>
/// <item>multiplies the puff size, ejection speed and start variance by
/// <see cref="SizeScale"/> — the single scalar the ship path already uses for
/// its own-hull size adjustment (P915, <c>ShipEffectRules.DamageSmokeScale</c>)
/// — so a large hull's smoke reads at the same screen size a fighter's does.
/// Vent count, lifetime (0.35 s), the −⅓ drag, the 4–6 ejection range and the
/// grey growth/fade are untouched: only the visual scale of one puff.</item>
/// </list>
/// </remarks>
public static class StationDamageSmoke
{
    /// <summary>The radius a puff is sized against — the same fixed stand-in the
    /// ship stream uses when a hull radius is unknown
    /// (<see cref="DamageDebrisParticles.ShipRadiusDefault"/>, 50 units). A
    /// station at this radius keeps native puff size (scale 1).</summary>
    public const float ReferenceRadius = DamageDebrisParticles.ShipRadiusDefault;

    /// <summary>Upper bound on the puff-size scale. The largest station types in
    /// the shipped cores are ~600-unit hulls (12× the reference). 10 caps a puff at
    /// 15–25 units at birth (growing to 3×, i.e. 45–75), about 4–7% of a 1080-unit
    /// hull — the plume reads at a normal chase-camera distance while the vent
    /// count, lifetime and the particle math stay native.</summary>
    public const float MaxSizeScale = 10f;

    /// <summary>Where a station vent sits relative to the rendered radius. The
    /// station radius IS the model's bounding sphere (<c>DataStationTypeIGC.Radius</c>,
    /// folded into the native uniform scale by
    /// <c>NativeStationResolver.ScaleForRadius</c>), and the smoke is depth-tested
    /// (<c>DepthStencilState.DepthRead</c>, P339), so a vent inside the sphere is
    /// occluded by the hull. 1.05 puts the puff centre just outside it, where the
    /// plume is visible (see the class remarks: the smoke must leave the mesh to
    /// read on a large hull).</summary>
    public const float VentSurfaceFraction = 1.05f;

    /// <summary>The hull the capture fudge produces — <c>SetFraction(GetFraction()
    /// * 0.5f)</c> (<c>FedSrv/fsship.cpp:582</c>). Used to recognise the
    /// capture's own halving as NOT a new hit.</summary>
    public const float CaptureHullFactor = 0.5f;

    /// <summary>Half a wire step of the station hull quantisation: the client
    /// stores <c>BpHullFraction / 240</c> (<c>ClientWorld.Apply(StationsUpdate)</c>,
    /// <c>appmsg.cpp:558</c>'s <c>BpHullFraction</c>), so two values that agree to
    /// within half a step are the same observed hull.</summary>
    public const float WireHullEpsilon = 0.5f / 240f;

    /// <summary>
    /// How many damage vents a station at <paramref name="hullFraction"/>
    /// streams — native's open damage-frame count for that fraction, exactly the
    /// table ships use (<see cref="DamageDebrisTracker.DamageFrameCount"/>): 0
    /// above the 0.9 threshold, 1…9 as the hull falls, 0 for a destroyed hull
    /// (native only calls <c>AddDamage</c> while <c>m_hullFraction &gt; 0</c>,
    /// <c>stationIGC.cpp:184-196</c>).
    /// </summary>
    public static int VentCount(float hullFraction) => DamageDebrisTracker.DamageFrameCount(hullFraction);

    /// <summary>
    /// The puff-size / ejection scale for a station of <paramref name="radius"/>
    /// world units: <c>radius / 50</c> clamped to [1, <see cref="MaxSizeScale"/>].
    /// A small station keeps native size; a large hull scales up so the smoke
    /// reads (see the class remarks for why native does not).
    /// </summary>
    public static float SizeScale(float radius)
    {
        if (!float.IsFinite(radius) || radius <= 0f) return 1f;
        return Math.Clamp(radius / ReferenceRadius, 1f, MaxSizeScale);
    }

    /// <summary>
    /// A deterministic unit direction for one station vent — the same scheme as
    /// the ship stream (<see cref="DamageDebrisParticles"/>'s private
    /// <c>VentDirection</c>: a stable hash of the object id and vent index, the
    /// port's stand-in for native's recorded per-hit damage-frame offsets,
    /// <c>thinggeo.cpp:1367-1378</c>), but computed in integer arithmetic so the
    /// hash fractions are exact.
    /// <para><b>Why stations need their own.</b> The ship version takes
    /// <c>Frac(h · 0.618f)</c> on a 32-bit hash: at that magnitude a float has no
    /// fractional bits left, so the fraction is always 0 → <c>z = −1</c>,
    /// <c>r = 0</c> and the direction is <c>(0,0,−1)</c> for EVERY ship and vent.
    /// The port's ships therefore stream all their vents from one point; SS1 does
    /// not change that (ship smoke is out of scope) and records it as a finding.
    /// A station, whose radius is 5–12× a fighter's, would put that single point
    /// inside or behind its own hull, so the station vents use the same
    /// deterministic-hash design with exact integer fractions: the vents really
    /// do spread over the hull, as native's per-hit frames do.</para>
    /// </summary>
    public static Vector3 VentDirection(short stationId, int vent)
    {
        uint h = (uint)(stationId * 2654435761u) ^ (uint)(vent * 974711u);
        h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15;
        uint h2 = h ^ 0x9e3779b9u; h2 *= 0x85ebca6bu; h2 ^= h2 >> 13;
        // 24-bit fixed-point fractions keep every vent's direction distinct.
        float z = ((h & 0xFFFFFFu) / 16777216f) * 2f - 1f;
        float a = ((h2 & 0xFFFFFFu) / 16777216f) * 2f * MathF.PI;
        float r = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
        return new Vector3(r * MathF.Cos(a), r * MathF.Sin(a), z);
    }
}

/// <summary>
/// SS1 — the per-station damage record that decides this frame's vent count:
/// the plain <see cref="StationDamageSmoke.VentCount"/> level table, plus the
/// capture latch native needs (a capture sets the hull with
/// <c>SetFraction</c> and never opens vents — see
/// <see cref="StationDamageSmoke"/>'s remarks for the cites). Pure and
/// MonoGame-free so the table, repair, capture and destroyed cases are
/// unit-testable without a device.
/// </summary>
/// <remarks>
/// One instance per client (a client-wide table keyed by station id); entries
/// are created on first sight and dropped when the station dies, so the table
/// stays bounded by the stations the client has seen.
/// </remarks>
public sealed class StationDamageVents
{
    private struct Record
    {
        public short Side;
        public bool Latched;     // captured, vents closed until a new hit
        public float Floor;      // the hull the capture itself produces
    }

    private readonly Dictionary<short, Record> _records = [];

    /// <summary>
    /// Record one frame's observation of a station and return the vents it
    /// streams: 0 for a healthy hull, 0 for a dead/destroyed hull (native gates
    /// <c>AddDamage</c> on <c>m_hullFraction &gt; 0</c>, <c>stationIGC.cpp:184-196</c>),
    /// 0 while a capture's closed record is in force, otherwise
    /// <see cref="StationDamageSmoke.VentCount"/> — identical to the ship table.
    /// <paramref name="sideId"/> is the station's wire side: a change means the
    /// station was captured (<c>STATION_CAPTURE</c>, <c>clintlib/appmsg.cpp:674-679</c>).
    /// </summary>
    public int Observe(short stationId, short sideId, float hullFraction)
    {
        if (!float.IsFinite(hullFraction) || hullFraction <= 0f)
        {
            // No intact hull left to vent from (native only vents while the hull
            // is above zero); forget the record with the station.
            _records.Remove(stationId);
            return 0;
        }

        float hull = hullFraction > 1f ? 1f : hullFraction;

        if (!_records.TryGetValue(stationId, out var record))
        {
            _records[stationId] = new Record { Side = sideId };
            return StationDamageSmoke.VentCount(hull);
        }

        if (record.Side != sideId)
        {
            // Capture: native re-sides the station and sets the hull through
            // SetFraction (fsship.cpp:582, stationIGC.h:295-299) without ever
            // calling AddDamage, so the new owner's base streams nothing until a
            // real hit lowers the hull below what the capture itself produced.
            _records[stationId] = new Record
            {
                Side = sideId,
                Latched = true,
                Floor = StationDamageSmoke.CaptureHullFactor * hull,
            };
            return 0;
        }

        if (record.Latched)
        {
            if (hull >= DamageDebrisTracker.DamageThreshold)
            {
                // Repaired above native's threshold: RemoveDamage closed the
                // record (thinggeo.cpp:1384-1395), so a later hit opens vents again.
                record.Latched = false;
                _records[stationId] = record;
                return 0;
            }
            if (hull >= record.Floor - StationDamageSmoke.WireHullEpsilon)
                return 0;   // still the capture's own halving, not a new hit
            record.Latched = false;
            _records[stationId] = record;
        }

        return StationDamageSmoke.VentCount(hull);
    }

    /// <summary>Drop a station's record (destroyed, or no longer observed).</summary>
    public void Forget(short stationId) => _records.Remove(stationId);

    /// <summary>Drop every record — a new mission reuses station ids, so a stale
    /// side would otherwise read as a capture on the first frame of the match.</summary>
    public void Reset() => _records.Clear();
}

/// <summary>
/// SS1 — one station the frame actually draws: the inputs its damage emitter is
/// derived from (the drawn pose, the rendered radius and the live hull
/// fraction). A station the colour pass does not draw is never listed, so its
/// smoke cannot outlive the hull on screen.
/// </summary>
public readonly record struct StationDamageSource(
    short StationId, short SideId, Vector3 Position, Orientation Orientation, float Radius, float HullFraction);

/// <summary>SS1 — one frame's station damage emitter: the station's drawn pose, a
/// zero velocity (a station is stationary, native's <c>m_vecPosition</c> never
/// moves and <c>AddDamageParticles</c> inherits <c>vecFrameVelocity</c>), the
/// native vent count and the rendered radius that sizes the plume.</summary>
public readonly record struct StationDamageEmitter(
    Vector3 Position, Vector3 Velocity, Orientation Orientation, int VentCount, float Radius);

/// <summary>
/// SS1 — the pure per-frame gather for station damage smoke: turns the stations
/// the colour pass draws into this frame's emitters. Rebuilt from scratch every
/// frame, so a destroyed station (dropped from the world table, or a zero hull),
/// a captured one (see <see cref="StationDamageVents"/>) and one the camera no
/// longer draws all stop venting on the very next frame.
/// </summary>
public static class StationDamageEmitterGather
{
    /// <summary>
    /// Refill <paramref name="emitters"/> (keyed by station id) from
    /// <paramref name="drawn"/>. A station with no open vent contributes no
    /// emitter, so the entry of a station that stopped venting is removed.
    /// </summary>
    public static void Fill(Dictionary<short, StationDamageEmitter> emitters,
        StationDamageVents vents, IEnumerable<StationDamageSource> drawn)
    {
        emitters.Clear();
        foreach (var station in drawn)
        {
            int count = vents.Observe(station.StationId, station.SideId, station.HullFraction);
            if (count > 0)
                emitters[station.StationId] = new StationDamageEmitter(
                    station.Position, Vector3.Zero, station.Orientation, count, station.Radius);
        }
    }
}
