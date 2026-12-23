using System.Collections.Generic;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// SS1 — station damage smoke. Native stations vent the same damage smoke as
/// ships: <c>CstationIGC::ReceiveDamage</c> calls
/// <c>GetThingSite()-&gt;AddDamage(position2 - position1, m_hullFraction)</c> while
/// the hull is above 0 (<c>Igc/stationIGC.cpp:184-196</c>), the ThingSite path
/// ships use (<c>Igc/shipIGC.cpp:1308-1311</c>), whose vents are
/// <c>int((1 − fraction)·10) − 1</c> bounded to −1…9
/// (<c>effect/thinggeo.cpp:1358-1382</c>, <c>MAX_DAMAGE_FRAMES</c> 10 at
/// <c>thinggeo.cpp:215</c>) and closed by <c>RemoveDamage</c> as the hull rises
/// (<c>thinggeo.cpp:1384-1395</c>; a station repair reaches it at
/// <c>stationIGC.cpp:149-153</c>). These tests pin the port's station rules to
/// that native behaviour: the same vent table as ships, repair closing the
/// stream, a capture that never opens vents (native's <c>SetFraction</c>,
/// <c>fsship.cpp:582</c> + <c>stationIGC.h:295-299</c>), a destroyed station
/// leaving no emitter, and the visual radius scale.
/// </summary>
public class SS1StationDamageSmokeTests
{
    private const short Station = 7;
    private const short Side = 3;

    [Theory]
    // Native's open damage frames for these hull fractions — the SAME table the
    // P297 ship stream uses (DamageDebrisTrackerTests), verified as equality
    // below as well as by value.
    [InlineData(1.00f, 0)]
    [InlineData(0.95f, 0)]
    [InlineData(0.85f, 1)]
    [InlineData(0.45f, 5)]
    // (1 − 0.05)·10 = 9.5 truncates to 9 in native float math
    // (thinggeo.cpp:1360) — 10 vents need a fraction of exactly 0, which is the
    // destroyed hull native never vents from (stationIGC.cpp:189-196). The brief
    // quotes 10 for 0.05; native and the ship table give 9.
    [InlineData(0.05f, 9)]
    [InlineData(0.00f, 0)]
    public void Station_vent_table_is_the_ship_table(float fraction, int expected)
    {
        Assert.Equal(expected, StationDamageSmoke.VentCount(fraction));
        Assert.Equal(DamageDebrisTracker.DamageFrameCount(fraction), StationDamageSmoke.VentCount(fraction));

        var vents = new StationDamageVents();
        Assert.Equal(expected, vents.Observe(Station, Side, fraction));
    }

    [Fact]
    public void Damage_frame_of_a_station_equals_a_ships_at_every_fraction()
    {
        for (int i = 0; i <= 240; i++)   // the wire's hull quantisation: Bp/240
        {
            float fraction = i / 240f;
            Assert.Equal(DamageDebrisTracker.DamageFrameCount(fraction),
                StationDamageSmoke.VentCount(fraction));
        }
    }

    [Fact]
    public void Accruing_damage_opens_more_vents_monotonically()
    {
        // Native opens one damage frame per 10% of hull lost; a station taking a
        // beating must never lose vents. (Hull 1.0 -> 0.05, native's frame caps.)
        var vents = new StationDamageVents();
        Assert.Equal(0, vents.Observe(Station, Side, 1.00f));
        Assert.Equal(0, vents.Observe(Station, Side, 0.95f));
        Assert.Equal(1, vents.Observe(Station, Side, 0.85f));
        Assert.Equal(5, vents.Observe(Station, Side, 0.45f));
        Assert.Equal(9, vents.Observe(Station, Side, 0.05f));
    }

    [Fact]
    public void Repair_closes_the_vents_as_the_hull_rises()
    {
        // Native's RemoveDamage lowers the open index as the fraction rises
        // (thinggeo.cpp:1384-1395); a repaired station stops venting entirely once
        // it is back above the 0.9 threshold (stationIGC.h:189-200 regenerates it).
        var vents = new StationDamageVents();
        Assert.Equal(5, vents.Observe(Station, Side, 0.45f));   // badly damaged
        Assert.Equal(3, vents.Observe(Station, Side, 0.65f));   // regenerating
        Assert.Equal(0, vents.Observe(Station, Side, 0.95f));   // repaired
        Assert.Equal(0, vents.Observe(Station, Side, 1.00f));   // full hull
        Assert.Equal(1, vents.Observe(Station, Side, 0.85f));   // hit again: vents reopen
    }

    [Fact]
    public void Destroyed_station_has_no_vents_and_no_emitter()
    {
        var vents = new StationDamageVents();
        var emitters = new Dictionary<short, StationDamageEmitter>();
        var drawn = new List<StationDamageSource>
        {
            new(Station, Side, SimVec.Zero, Orientation.Identity, 302.5f, 0.45f),
        };
        StationDamageEmitterGather.Fill(emitters, vents, drawn);
        Assert.Equal(5, emitters[Station].VentCount);

        // The station is destroyed: native only calls AddDamage while the hull is
        // above 0 (stationIGC.cpp:184-196), so the vents close and the emitter goes.
        drawn[0] = drawn[0] with { HullFraction = 0f };
        StationDamageEmitterGather.Fill(emitters, vents, drawn);
        Assert.Empty(emitters);

        // ... and a station gone from the drawn set (STATION_DESTROYED removes it
        // from the world table) leaves no stale emitter either.
        StationDamageEmitterGather.Fill(emitters, vents, drawn);
        StationDamageEmitterGather.Fill(emitters, vents, []);
        Assert.Empty(emitters);
    }

    [Fact]
    public void Captured_station_stops_venting_until_a_real_hit()
    {
        // Native CaptureStation halves the hull with SetFraction (fsship.cpp:582)
        // and SetFraction never calls AddDamage (stationIGC.h:295-299): a captured
        // full-health base streams nothing at 50% hull, and only a later hit opens
        // vents again.
        var vents = new StationDamageVents();
        Assert.Equal(0, vents.Observe(Station, Side, 1.00f));

        // Captured by the enemy: the wire re-sides the station (STATION_CAPTURE).
        Assert.Equal(0, vents.Observe(Station, (short)(Side + 1), 1.00f));
        // The capture's own halving arrives as 50% hull: still no vents.
        Assert.Equal(0, vents.Observe(Station, (short)(Side + 1), 0.50f));
        // A real hit drops it to 45%: the first vent opens (native AddDamage).
        Assert.Equal(5, vents.Observe(Station, (short)(Side + 1), 0.45f));
        // Repair closes them again.
        Assert.Equal(0, vents.Observe(Station, (short)(Side + 1), 1.00f));
        // A hit after the repair vents normally.
        Assert.Equal(1, vents.Observe(Station, (short)(Side + 1), 0.85f));
    }

    [Fact]
    public void Capture_of_an_already_damaged_station_latches_at_the_captured_hull()
    {
        var vents = new StationDamageVents();
        Assert.Equal(5, vents.Observe(Station, Side, 0.45f));   // damaged before capture
        Assert.Equal(0, vents.Observe(Station, (short)(Side + 1), 0.45f));   // captured
        Assert.Equal(0, vents.Observe(Station, (short)(Side + 1), 0.225f));  // capture halving
        Assert.Equal(8, vents.Observe(Station, (short)(Side + 1), 0.20f));   // new hit
    }

    [Fact]
    public void Emitter_carries_the_drawn_pose_zero_velocity_and_station_radius()
    {
        var vents = new StationDamageVents();
        var emitters = new Dictionary<short, StationDamageEmitter>();
        var pose = new SimVec(100f, 200f, 300f);
        StationDamageEmitterGather.Fill(emitters, vents, [
            new(Station, Side, pose, Orientation.Identity, 302.5f, 0.45f),
        ]);

        var emitter = emitters[Station];
        Assert.Equal(pose, emitter.Position);
        Assert.Equal(SimVec.Zero, emitter.Velocity);   // a station never moves
        Assert.Equal(302.5f, emitter.Radius);
        Assert.Equal(5, emitter.VentCount);
    }

    [Theory]
    [InlineData(50f, 1f)]        // the ship-puff reference: native size
    [InlineData(10f, 1f)]        // smaller than the reference: never shrink past native
    [InlineData(302.5f, 6.05f)]  // the home-station radius
    [InlineData(540f, 10f)]      // a shipyard: capped
    [InlineData(600f, 10f)]      // the largest shipped station types: still capped
    [InlineData(0f, 1f)]
    [InlineData(-5f, 1f)]
    [InlineData(float.NaN, 1f)]
    public void Size_scale_grows_with_the_station_radius_and_is_capped(float radius, float expected)
    {
        Assert.Equal(expected, StationDamageSmoke.SizeScale(radius), 5);
    }

    [Fact]
    public void Station_vents_sit_on_the_hull_surface_and_ships_keep_native_033()
    {
        // SS1 places a station's vent at VentSurfaceFraction × radius instead of
        // native's 0.33 damage-position scale (thinggeo.cpp:1369): native's 0.33
        // acts on a collision-segment length, which would bury a large station's
        // smoke inside the mesh. Ships keep the default, unchanged.
        const float radius = 300f;
        var ship = new DamageDebrisParticles();
        var station = new DamageDebrisParticles();
        var shipDefault = new DamageDebrisParticles();
        var fixedRandom = new FixedRandom();
        Func<short, int, SimVec> direction = StationDamageSmoke.VentDirection;

        ship.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, radius, Station, 1, 0.016f, fixedRandom,
            1f, DamageDebrisParticles.PositionScale);
        station.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, radius, Station, 1, 0.016f, fixedRandom,
            1f, StationDamageSmoke.VentSurfaceFraction, direction);
        shipDefault.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, radius, Station, 1, 0.016f, fixedRandom,
            1f, DamageDebrisParticles.PositionScale);

        var nativePuff = ship.Enumerate().First();
        var surfacePuff = station.Enumerate().First();
        var explicitPuff = shipDefault.Enumerate().First();

        // The explicit native scale is byte-identical to the default (ships unchanged).
        Assert.Equal(nativePuff.Position, explicitPuff.Position);

        // Both vents use the station direction here, so the offset difference is
        // exactly locDir · radius · (surface − 0.33).
        var expected = new DamageDebrisParticles();
        expected.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, radius, Station, 1, 0.016f, fixedRandom,
            1f, DamageDebrisParticles.PositionScale, direction);
        var sameDirectionNative = expected.Enumerate().First();
        var delta = surfacePuff.Position - sameDirectionNative.Position;
        Assert.Equal(radius * (StationDamageSmoke.VentSurfaceFraction - DamageDebrisParticles.PositionScale),
            delta.Length(), 2);
        Assert.True(surfacePuff.Position.Length() > sameDirectionNative.Position.Length(),
            "the station vent must sit further out than native's damage-position scale");
    }

    [Fact]
    public void Station_vent_directions_spread_over_the_hull()
    {
        // The station vents must genuinely differ per vent (native records a real
        // hit position per damage frame, thinggeo.cpp:1367-1378). For a station
        // the port's deterministic hash is computed in integer arithmetic, so the
        // 10 possible vents are 10 distinct unit directions instead of the single
        // collapsed direction the ship hash yields.
        var seen = new List<SimVec>();
        for (int vent = 0; vent < DamageDebrisTracker.MaxDamageFrames; vent++)
        {
            var dir = StationDamageSmoke.VentDirection(Station, vent);
            Assert.Equal(1f, dir.Length(), 4);
            Assert.DoesNotContain(seen, d => (d - dir).Length() < 1e-3f);
            seen.Add(dir);
        }
        Assert.Equal(DamageDebrisTracker.MaxDamageFrames, seen.Count);

        // ... and they are not all on one side: both hemispheres carry vents.
        Assert.Contains(seen, d => d.Z > 0.25f);
        Assert.Contains(seen, d => d.Z < -0.25f);
    }

    [Fact]
    public void Size_scale_changes_the_puff_and_never_the_vent_count_or_lifetime()
    {
        // The station plume grows with the hull exactly as P915's own-hull scale
        // does: puff size and ejection scale, native vent count and 0.35 s
        // lifetime do not (thinggeo.cpp:739,751).
        var native = new DamageDebrisParticles();
        var scaled = new DamageDebrisParticles();
        var fixedRandom = new FixedRandom();
        float scale = StationDamageSmoke.SizeScale(302.5f);

        native.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, 302.5f, Station, 4, 0.016f, fixedRandom, 1f,
            StationDamageSmoke.VentSurfaceFraction);
        scaled.Emit(SimVec.Zero, SimVec.Zero, Orientation.Identity, 302.5f, Station, 4, 0.016f, fixedRandom, scale,
            StationDamageSmoke.VentSurfaceFraction);

        Assert.Equal(4, native.ActiveCount);
        Assert.Equal(native.ActiveCount, scaled.ActiveCount);
        var a = native.Enumerate().First();
        var b = scaled.Enumerate().First();
        Assert.Equal(a.Size * scale, b.Size, 4);
        Assert.Equal(a.RemainingFrac, b.RemainingFrac);

        native.Update(DamageDebrisParticles.DurationSeconds);
        scaled.Update(DamageDebrisParticles.DurationSeconds);
        Assert.Equal(0, native.ActiveCount);
        Assert.Equal(0, scaled.ActiveCount);
    }

    [Fact]
    public void Station_emitter_is_independent_of_the_station_art()
    {
        // SS1 must not depend on the HD pack: the gather is keyed by station id and
        // fed by the drawn pose/radius/hull only — the colour pass entry carries the
        // id whether the station's native .mdl resolves or the procedural fallback
        // (null model stem) draws it.
        var station = new DataStationIGC(
            Position: new[] { 10f, 20f, 30f }, Up: new[] { 0f, 1f, 0f }, Forward: new[] { 0f, 0f, -1f },
            Rotation: new[] { 0f, 0f, 0f, 1f }, ClusterId: 4, SideId: Side, StationId: Station,
            StationTypeId: 501, BpHull: 0, BpShield: 0, Name: "st7");

        var art = StationSceneGather.ColourPass([new(Station, station)], 4, _ => 302.5f, _ => ("ss24a", "base"))
            .Single();
        var artless = StationSceneGather.ColourPass([new(Station, station)], 4, _ => 302.5f, _ => (null, null))
            .Single();

        Assert.Equal(Station, art.StationId);
        Assert.Equal(Station, artless.StationId);
        Assert.Null(artless.ModelStem);

        var vents = new StationDamageVents();
        var emitters = new Dictionary<short, StationDamageEmitter>();
        StationDamageEmitterGather.Fill(emitters, vents, [
            new(artless.StationId, artless.SideId, artless.Pos, artless.Ori, artless.Radius, 0.45f),
        ]);
        Assert.Equal(5, emitters[Station].VentCount);
    }

    /// <summary>Deterministic <see cref="ITrailRandom"/>: a fixed interpolation and
    /// a fixed unit direction, so two emits of the same vent differ only by the
    /// placement scale under test.</summary>
    private sealed class FixedRandom : ITrailRandom
    {
        public float T = 0.5f;
        public SimVec Dir = new(1f, 0f, 0f);
        public float Range(float min, float max) => min + T * (max - min);
        public SimVec Direction() => Dir;
    }
}
