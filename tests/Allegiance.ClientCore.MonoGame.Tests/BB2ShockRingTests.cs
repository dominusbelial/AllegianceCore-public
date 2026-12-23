using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BB2 — the explosion's shock ring lies in the exploding object's plane: along its forward and right
/// (<c>WinTrek/trekigc.cpp:180-193</c>, <c>effect/explosion.cpp:160-169</c>), or (0,1,0) and (1,0,0) for a blast without
/// an object (<c>trekigc.cpp:195-210</c>). Messages arrive in the server's own order.</summary>
public sealed class BB2ShockRingTests
{
    private const short Me = 1, Them = 2, Here = 7, Elsewhere = 8;
    private static readonly SimVec At = new(120, 30, -400);
    private static readonly DataHullTypeIGC Fighter = default(DataHullTypeIGC) with
    { HullId = 1, Length = 24, HabmCapabilities = DataHullTypeIGC.HabmFighter,
        Mass = 1, MaxTurnRates = [1, 1, 1], TurnTorques = [1, 1, 1], Hardpoints = [], PmEquipment = new short[8] };

    public static TheoryData<float, float, float> Attitudes()
    {
        var all = new TheoryData<float, float, float>();
        for (int yaw = 0; yaw < 360; yaw += 45) all.Add(yaw, 0, 0);
        all.Add(0, 90, 0); all.Add(0, -60, 0); all.Add(0, 0, 90); all.Add(0, 0, 180);
        all.Add(45, 30, 20); all.Add(200, -50, 115); all.Add(300, 75, -70);
        return all;
    }

    /// <summary>A body turned by these angles: its orientation, and its forward and right worked out apart from it.</summary>
    private static (Orientation O, Vector3 Forward, Vector3 Right) Turned(float yaw, float pitch, float roll)
    {
        var turn = Matrix.CreateFromYawPitchRoll(MathHelper.ToRadians(yaw), MathHelper.ToRadians(pitch), MathHelper.ToRadians(roll));
        Vector3 forward = Vector3.TransformNormal(Vector3.Forward, turn), up = Vector3.TransformNormal(Vector3.Up, turn);
        var o = new Orientation();
        o.Set(S(forward), S(up));
        return (o, forward, Vector3.TransformNormal(Vector3.Right, turn));
    }

    private static SimVec S(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float[] F(Vector3 v) => [v.X, v.Y, v.Z];

    /// <summary>The wire packs a ship's orientation, so its axes come back a little off.</summary>
    private static void Along(Vector3 forward, Vector3 right, ExplosionEntity blast, ShockRingSource source, float tolerance = 0.01f)
    {
        Assert.Equal(source, blast.RingSource);
        var (f, r) = (PoseConverter.ToXna(blast.RingAxes.Forward), PoseConverter.ToXna(blast.RingAxes.Right));
        Assert.True(Vector3.Distance(forward, f) < tolerance && Vector3.Distance(right, r) < tolerance,
            $"expected {forward} / {right}, got {f} / {r}");
    }

    private static void IsPoint(ExplosionEntity blast, ShockRingSource source = ShockRingSource.Point) =>
        Along(new(0, 1, 0), new(1, 0, 0), blast, source, 1e-6f);

    private static ServerShipUpdate Pose(short id, Orientation o, SimVec at) =>
        ServerShipUpdate.FromModel(id, new Ship(id, Fighter, at, SimVec.Zero, o), 100);

    private static ClientWorld World(Orientation? mine = null, Orientation? theirs = null, SimVec? theirPosition = null)
    {
        var world = new ClientWorld { NowSeconds = () => 42.0, LifepodHullResolver = _ => 33 };
        world.Apply(new EnterGame());
        world.Apply(new SetCluster { SectorId = Here, Ship = Pose(Me, mine ?? Orientation.Identity, SimVec.Zero) });
        world.Apply(new ExportShip { ShipId = Me, HullId = 1, SideId = 0 });
        Appear(world, Them, theirs ?? Orientation.Identity, theirPosition ?? At);
        return world;
    }

    private static void Appear(ClientWorld world, short id, Orientation o, SimVec at)
    {
        world.Apply(new ExportShip { ShipId = id, HullId = 1, SideId = 1 });
        world.Apply(new ShipStatusMessage { ShipId = id, SectorId = Here, StationId = -1 });
        world.Apply(new HeavyShipsUpdate { TimeReference = 100, PositionReference = at,
            HeavyShipEntries = [HeavyShipUpdateEntry.From(100, at, new Ship(id, Fighter, at, SimVec.Zero, o), 100)] });
        Assert.Equal(Here, world.Ships[id].PoseSectorId);
    }

    private static ExplosionEvent Blast(int type, SimVec at, short sector = Here) =>
        new() { Type = type, ClusterId = sector, Position = at, Scale = 24 };

    private static void Die(ClientWorld world, short id, SimVec at)
    {
        world.Apply(new KillShip { ShipId = id, BDeathCredit = true });
        world.Apply(Blast(ExplosionType.SmallShip, at));
        world.Apply(new ShipDelete { ShipId = id, Sdr = ShipDelete.SdrKilled });
    }

    [Theory]
    [MemberData(nameof(Attitudes))]
    public void Ships_own_and_remote(float yaw, float pitch, float roll)
    {
        var (o, forward, right) = Turned(yaw, pitch, roll);
        foreach (short id in new[] { Me, Them })
        {
            var world = World(o, o);
            Die(world, id, At);
            var blast = Assert.Single(world.Explosions);
            Assert.Equal(id, blast.ShipId);
            Along(forward, right, blast, ShockRingSource.LastKnown);
        }
    }

    [Theory]
    [MemberData(nameof(Attitudes))]
    public void Stations_of_both_sizes(float yaw, float pitch, float roll)
    {
        var (_, forward, right) = Turned(yaw, pitch, roll);
        var up = Vector3.Cross(right, forward);
        foreach (int type in new[] { ExplosionType.SmallStation, ExplosionType.LargeStation })
        {
            var world = World();
            world.Apply(new ExportStation { Station = new DataStationIGC(F(PoseConverter.ToXna(At)), F(up), F(forward), new float[4], Here, 1, 5, 1, 240, 240, "base") });
            world.Apply(new StationDestroyed { StationId = 5 });   // already takes the station out of the world
            Assert.Empty(world.Stations);
            world.Apply(Blast(type, At));
            Along(forward, right, Assert.Single(world.Explosions), ShockRingSource.LastKnown, 1e-4f);
        }
    }

    [Theory]
    [MemberData(nameof(Attitudes))]
    public void Asteroids(float yaw, float pitch, float roll)
    {
        var (_, forward, right) = Turned(yaw, pitch, roll);
        var world = World();
        world.Apply(new ExportAsteroid { Asteroid = new DataAsteroidIGC(1, F(PoseConverter.ToXna(At)), F(Vector3.Cross(right, forward)), F(forward),
            new float[4], 0, 0, 0, 9, 100, 40, "", "", "", Here, "rock", 240) });
        world.Apply(new AsteroidDestroyed { AsteroidId = 9, ClusterId = Here, ExplodeF = true });
        Along(forward, right, Assert.Single(world.Explosions), ShockRingSource.LastKnown, 1e-4f);
    }

    [Theory]
    [InlineData(ExplosionType.Mine)]      // Igc/shipIGC.h:2024
    [InlineData(ExplosionType.Missile)]   // Igc/missileigc.cpp:531
    [InlineData(ExplosionType.BigShip)]   // an aleph bomb, Igc/clusterIGC.cpp:407
    public void A_blast_without_an_object_uses_natives_fixed_axes(int type)
    {
        var world = World(theirs: Turned(70, 20, 10).O);
        world.Apply(Blast(type, At));
        IsPoint(Assert.Single(world.Explosions));
        Die(world, Them, At);   // and a ship dying next to it afterwards does not turn it
        IsPoint(world.Explosions[0]);
        Assert.Equal(Them, world.Explosions[1].ShipId);
    }

    [Fact]
    public void A_probe_is_a_point_blast_even_while_a_ship_death_is_open()
    {
        var world = World();
        world.Apply(new ExportProbe { Probe = new DataProbeExport(P0: At, Time0: 0u, ProbeId: 3, ExportF: true, ProbetypeId: 1,
            SideId: 1, ClusterId: Here, ShipId: Them, OtTarget: -1, OidTarget: -1, CreateNow: true) });
        world.Apply(new KillShip { ShipId = Them, BDeathCredit = true });
        world.Apply(new ProbeDestroyed { ClusterId = Here, ProbeId = 3 });
        world.Apply(Blast(ExplosionType.SmallShip, At));
        IsPoint(world.Explosions[0]);
        Assert.Equal((Them, ShockRingSource.LastKnown), (world.Explosions[1].ShipId, world.Explosions[1].RingSource));
    }

    [Fact]
    public void Objects_this_client_never_saw_are_counted_as_unknown()
    {
        var world = World();
        world.Apply(new StationDestroyed { StationId = 99 });
        world.Apply(Blast(ExplosionType.LargeStation, At));
        Die(world, 55, At);
        Assert.Equal(2, world.Explosions.Count);
        Assert.All(world.Explosions, b => IsPoint(b, ShockRingSource.Unknown));
    }

    [Fact]
    public void Two_ships_dying_together_keep_their_own_axes()
    {
        var a = Turned(30, 40, 50); var b = Turned(200, -10, 80);
        var world = World(a.O, b.O);
        Die(world, Them, At); Die(world, Me, SimVec.Zero);
        Along(b.Forward, b.Right, world.Explosions[0], ShockRingSource.LastKnown);
        Along(a.Forward, a.Right, world.Explosions[1], ShockRingSource.LastKnown);
    }

    // KILL_SHIP goes to the whole mission, EJECT only to the sector (Server.Combat.cs EjectSurvivor).
    [Fact]
    public void A_pod_out_in_another_sector_does_not_turn_an_aleph_bomb()
    {
        var world = World();
        world.Apply(new ShipStatusMessage { ShipId = Them, SectorId = Elsewhere, StationId = -1 });
        world.Apply(new KillShip { ShipId = Them, BDeathCredit = false });
        world.Apply(Blast(ExplosionType.BigShip, At));
        IsPoint(Assert.Single(world.Explosions));
    }

    [Theory]
    [InlineData(50f, true)]
    [InlineData(5000f, false)]   // an aleph bomb, with some other ship removed right after
    public void A_ship_removed_without_a_kill_notice_claims_only_its_own_blast(float distance, bool claimed)
    {
        var (o, forward, right) = Turned(110, 25, -40);
        var world = World(theirs: o);
        world.Apply(Blast(ExplosionType.BigShip, At + new SimVec(distance, 0, 0)));
        world.Apply(new ShipDelete { ShipId = Them, Sdr = ShipDelete.SdrTerminate });
        var blast = Assert.Single(world.Explosions);
        if (claimed) Along(forward, right, blast, ShockRingSource.LastKnown); else IsPoint(blast);
    }

    /// <summary>The picture is what counts: the client draws ships turned further than the last message said.</summary>
    [Theory]
    [InlineData(Them, 0)] [InlineData(Them, 1)] [InlineData(Them, 3)]
    [InlineData(Me, 0)] [InlineData(Me, 1)] [InlineData(Me, 3)]
    public void The_ring_takes_the_axes_the_ship_was_last_drawn_with(short id, int framesBetween)
    {
        var (drawn, forward, right) = Turned(80, -35, 60);
        var world = World();
        var cues = new EjectBlastCues();
        long now = 1000;
        void Frame(bool alive)
        {
            cues.BeginFrame(world, Here, now += 16);
            if (!alive) return;
            // The own ship as the cockpit sees it: its hull is not drawn, but its attitude is the camera's.
            if (id == Me) cues.ObserveAxes(id, drawn); else cues.ObserveShip(id, At, SimVec.Zero, Fighter, drawn);
        }
        Frame(true); Frame(true);
        if (framesBetween == 0) Die(world, id, At);          // drawn, killed and removed before the next frame
        else
        {
            world.Apply(new KillShip { ShipId = id, BDeathCredit = true });
            for (int i = 0; i < framesBetween; i++) Frame(false);
            world.Apply(Blast(ExplosionType.SmallShip, At));
            world.Apply(new ShipDelete { ShipId = id, Sdr = ShipDelete.SdrKilled });
        }
        Frame(false);
        Along(forward, right, Assert.Single(world.Explosions), ShockRingSource.LastDrawn, 1e-4f);
        Frame(false);
        Along(forward, right, Assert.Single(world.Explosions), ShockRingSource.LastDrawn, 1e-4f);
    }

    [Fact]
    public void A_ship_that_left_the_draw_range_uses_the_servers_newer_pose()
    {
        var (o, forward, right) = Turned(150, 10, 0);
        var world = World(theirs: o);
        var cues = new EjectBlastCues();
        cues.BeginFrame(world, Here, 1000);
        cues.ObserveShip(Them, At, SimVec.Zero, Fighter, Orientation.Identity);
        cues.BeginFrame(world, Here, 1016);   // not drawn
        cues.BeginFrame(world, Here, 1032);   // not drawn
        Die(world, Them, At);
        cues.BeginFrame(world, Here, 1048);
        Along(forward, right, Assert.Single(world.Explosions), ShockRingSource.LastKnown);
    }

    [Fact]
    public void A_pod_out_blast_takes_the_old_hulls_drawn_axes()
    {
        var (o, forward, right) = Turned(250, 45, 15);
        var world = World();
        var cues = new EjectBlastCues();
        cues.BeginFrame(world, Here, 1000);
        cues.ObserveShip(Them, At, SimVec.Zero, Fighter, o);
        world.Apply(new KillShip { ShipId = Them, BDeathCredit = false });
        world.Apply(Eject.ForSurvivor(Them, At, SimVec.Zero, new(0, 0, -1)));
        cues.BeginFrame(world, Here, 1016);
        Along(forward, right, Assert.Single(cues.Explosions).Key, ShockRingSource.LastDrawn, 1e-4f);
    }

    [Fact]
    public void Everything_else_about_the_blast_is_as_the_server_sent_it()
    {
        var world = World(theirs: Turned(45, 45, 45).O);
        var sent = new ExplosionEvent { Type = ExplosionType.SmallShip, ClusterId = Here, Position = At, Velocity = new(1, 2, 3), Scale = 24 };
        world.Apply(new KillShip { ShipId = Them, BDeathCredit = true });
        world.Apply(sent);
        var blast = Assert.Single(world.Explosions);
        Assert.Equal((sent.Type, sent.ClusterId, sent.Position, sent.Velocity, 42000L),
            (blast.Type, blast.ClusterId, blast.Position, blast.Velocity, blast.ReceivedLocalMs));
        var sound = Assert.Single(world.TakeExplosionSoundEvents());
        Assert.Equal((sent.Type, sent.Position, sent.Scale), (sound.Type, sound.Position, sound.Scale));
    }

    // ── The quad, against Decal::GetVertices (engine/context.cpp:219-234) ──

    private static ExplosionEntity Lying(Vector3 forward, Vector3 right) => new()
    { Type = ExplosionType.SmallShip, RingAxes = new(S(forward), S(right)) };

    [Theory]
    [MemberData(nameof(Attitudes))]
    public void The_quad_has_natives_corners_from_every_side(float yaw, float pitch, float roll)
    {
        var (_, forward, right) = Turned(yaw, pitch, roll);
        const float scale = 35;
        foreach (var look in new[] { Vector3.Forward, Vector3.Backward, Vector3.Right, Vector3.Up, new Vector3(1, -1, 1) })
        {
            var at = Vector3.Normalize(look) * 200;
            var view = Matrix.CreateLookAt(Vector3.Zero, at, Math.Abs(look.Y) > 0.9f ? Vector3.Right : Vector3.Up);
            var quad = ShockRing.Quad(Lying(forward, right), at, scale, Color.White, view)!.Value;
            // The batcher's corners, by texture coordinate; native: v1 (0,0), v2 (1,0), v3 (1,1), v0 (0,1).
            void Corner(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 0.01f, $"{expected} / {actual}");
            Corner(at + scale * forward - scale * right, quad.CentreEye - quad.AxisA - quad.AxisB);
            Corner(at + scale * forward + scale * right, quad.CentreEye + quad.AxisA - quad.AxisB);
            Corner(at - scale * forward + scale * right, quad.CentreEye + quad.AxisA + quad.AxisB);
            Corner(at - scale * forward - scale * right, quad.CentreEye - quad.AxisA + quad.AxisB);
        }
    }

    [Fact]
    public void A_ring_whose_middle_is_behind_the_eye_is_dropped()   // engine/context.cpp:2299-2301
    {
        var view = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
        var ring = Lying(Vector3.Forward, Vector3.Right);
        Assert.Null(ShockRing.Quad(ring, new(0, -5, 10), 100, Color.White, view));
        Assert.NotNull(ShockRing.Quad(ring, new(0, -5, -10), 100, Color.White, view));
    }

    // ── The cockpit interior keeps clear of it ──

    private static readonly Matrix View = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
    private static readonly Matrix Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60), 16f / 9f, 0.5f, 10000f);

    private static CockpitFootprints Protect(Vector3 at, Vector3 a, Vector3 b)
    {
        var into = new CockpitFootprints();
        into.Begin(1920, 1080, View, Projection);
        into.AddQuad(at, a, b);
        Assert.True(into.Valid);
        return into;
    }

    [Theory]
    [MemberData(nameof(Attitudes))]
    public void The_cockpit_leaves_the_whole_ring_free(float yaw, float pitch, float roll)
    {
        var (_, forward, right) = Turned(yaw, pitch, roll);
        int seen = 0;
        foreach (float distance in new[] { 20f, 60f, 300f, 2000f })
            foreach (float scale in new[] { 5f, 70f, 1000f })
            {
                var at = new Vector3(distance * 0.2f, distance * -0.1f, -distance);
                var into = Protect(at, right * scale, forward * scale);
                for (float s = -1; s <= 1; s += 0.1f)
                    for (float t = -1; t <= 1; t += 0.1f)
                    {
                        var p = at + right * (scale * s) + forward * (scale * t);
                        if (p.Z > -0.5f) continue;
                        var clip = Vector4.Transform(new Vector4(p, 1), Projection);
                        float x = (clip.X / clip.W + 1) * 960, y = (1 - clip.Y / clip.W) * 540;
                        if (x < 0 || y < 0 || x > 1920 || y > 1080) continue;
                        seen++;
                        Assert.Equal(1f, into.CoverageAt(x, y), 3);
                    }
            }
        Assert.True(seen > 500, $"only {seen} points on the screen");
    }

    [Fact]
    public void An_edge_on_ring_costs_the_cockpit_only_a_line()
    {
        var into = Protect(new(0, 0, -100), Vector3.Right * 35, Vector3.Forward * 35);
        Assert.Equal(1f, into.CoverageAt(960, 540));
        Assert.Equal(0f, into.CoverageAt(960, 300));
        Assert.Equal(0f, into.CoverageAt(960, 780));
        Assert.Equal(0, Protect(new(0, 0, 200), Vector3.Right * 35, Vector3.Forward * 35).Count);   // behind the eye
    }
}
