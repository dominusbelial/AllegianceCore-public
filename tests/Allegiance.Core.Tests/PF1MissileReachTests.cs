using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using PF1PreLockProof;

namespace Allegiance.Core.Tests;

/// <summary>PF1 — how far a missile gets when it leaves a moving ship: <see cref="MissileReach"/> against its own rules and against
/// real missiles flown by the simulation.</summary>
[Collection(nameof(PF1MissileReachTests))]
[CollectionDefinition(nameof(PF1MissileReachTests), DisableParallelization = true)]
public sealed class PF1MissileReachTests
{
    private static readonly DataMissileTypeIGC Type = default(DataMissileTypeIGC) with
        { InitialSpeed = 100, Acceleration = 20, Lifespan = 10, TurnRate = 1, Radius = 1, ReadyTime = 0.2f, ModelName = "" };

    private static MissileShot Shot(float distance, float shipSpeed = 0, Vector3 drift = default, float off = 0) => new(Type, 1f, Vector3.Zero,
        new Vector3(MathF.Sin(off), 0, -MathF.Cos(off)) * shipSpeed, new(MathF.Sin(off), 0, -MathF.Cos(off)), new(0, 0, -distance), drift, 10);

    private static float Edge(Func<float, MissileShot> shot)
    {
        var reach = new MissileReach();
        return ReachLab.Edge(d => reach.TouchTime(shot(d)) < MissileReach.Never, 50, 6000);
    }

    [Fact]
    public void The_ship_s_speed_carries_the_missile_further_by_its_whole_life()
    {
        float still = Edge(d => Shot(d)), moving = Edge(d => Shot(d, 60));
        Assert.InRange(still, MissileReach.RestingRange(Type) - 60, MissileReach.RestingRange(Type) + 30);
        Assert.InRange(moving - still, 60 * Type.Lifespan - 10, 60 * Type.Lifespan + 10);
    }

    [Fact]
    public void A_target_that_flies_away_is_reached_less_far_and_one_that_comes_closer_further()
    {
        float still = Edge(d => Shot(d, 60));
        Assert.InRange(still - Edge(d => Shot(d, 60, new(0, 0, -40))), 390, 410);
        Assert.InRange(Edge(d => Shot(d, 60, new(0, 0, 40))) - still, 390, 410);
    }

    [Fact]
    public void Flying_away_from_the_target_costs_range_and_so_does_a_nose_that_points_past_it()
    {
        var reach = new MissileReach();
        Assert.True(reach.TouchTime(Shot(1500) with { Velocity = new(0, 0, 100) }) == MissileReach.Never);
        Assert.True(Edge(d => Shot(d, 60, off: .5f)) < Edge(d => Shot(d, 60)));
        var straight = Type with { TurnRate = 0 };
        Assert.True(reach.TouchTime(Shot(500) with { Type = straight }) < MissileReach.Never);
        Assert.Equal(MissileReach.Never, reach.TouchTime(Shot(500, off: .5f) with { Type = straight }));
    }

    [Fact]
    public void Nonsense_reaches_nothing()
    {
        var reach = new MissileReach();
        Assert.Equal(MissileReach.Never, reach.TouchTime(Shot(float.NaN)));
        Assert.Equal(MissileReach.Never, reach.TouchTime(Shot(100) with { Type = default(DataMissileTypeIGC) }));
        Assert.Equal(MissileReach.Never, reach.TouchTime(Shot(100) with { Nose = default }));
    }

    [Fact]
    public void Asking_allocates_nothing()
    {
        var reach = new MissileReach();
        var shot = Shot(1900, 60);
        for (int i = 0; i < 1000; i++) reach.TouchTime(shot);
        long bytes;
        using (new NoGcAllocationWindow())
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) reach.TouchTime(shot);
            bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Assert.Equal(0, bytes);
    }

    private static readonly Lazy<(StaticCore Core, Func<string, CvhFile?> Shape)> Game = new(() =>
    {
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var shapes = new Dictionary<string, CvhFile?>();
        return (StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc"))), model =>
        {
            if (!shapes.TryGetValue(model, out var shape))
                shapes[model] = shape = model.Length > 0 && File.Exists(Path.Combine(art, model + ".cvh")) ? CvhReader.Parse(File.ReadAllText(Path.Combine(art, model + ".cvh"))) : null;
            return shape;
        });
    });

    private static float Speed(string hull) => Game.Value.Core.HullTypes.Values.First(h => h.Name == hull).Speed;
    private static DataMissileTypeIGC Missile(short id) => Game.Value.Core.MissileTypes.Values.First(m => m.ExpendableTypeId == id);

    // LRM Anti-Base, SRM Anti-Base 1, XRM Anti-Base 1 against a Garrison; Seeker, Hunter, Dumbfire against a ship that flies away.
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(78, true)]
    [InlineData(39, true)]
    [InlineData(74, true)]
    [InlineData(35, false)]
    [InlineData(37, false)]
    [InlineData(32, false)]
    public void Real_missiles_hit_just_inside_the_computed_reach_and_miss_just_outside(short id, bool atBase)
    {
        Require.Artwork();
        var (core, shape) = Game.Value;
        var lab = new ReachLab(core, shape);
        var garrison = core.StationTypes.Values.First(s => s.ModelName == "ss27");
        var fighter = core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name == "Fighter" && shape(h.ModelName) is not null);
        foreach (float throttle in new[] { 0f, .5f, 1f })
        {
            float speed = throttle * Speed(atBase ? "Bomber" : "Fighter");
            var run = new ReachLab.Run(Missile(id), new(0, 0, -speed), new(0, 0, -1), atBase ? garrison : null, atBase ? null : fighter,
                atBase ? default : new(0, 0, -30));
            float edge = ReachLab.Edge(d => lab.Touch(run, d) < MissileReach.Never, 50, 6000);
            Assert.True(edge > 400);
            foreach (int seed in new[] { 1, 2, 3 })
            {
                Assert.True(lab.Hits(run, edge * .97f, seed), $"{id} at {speed}: {edge * .97f} should be hit");
                Assert.False(lab.Hits(run, edge * 1.07f, seed), $"{id} at {speed}: {edge * 1.07f} should be missed");
            }
        }
    }

    // Seeker, Hunter and Dumbfire against a probe, which stands still.
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(35)]
    [InlineData(37)]
    [InlineData(32)]
    public void Real_missiles_hit_a_probe_just_inside_the_computed_reach_and_miss_it_just_outside(short id)
    {
        Require.Artwork();
        var (core, shape) = Game.Value;
        var lab = new ReachLab(core, shape);
        var probe = core.ProbeTypes.Values.OrderBy(p => p.ExpendableTypeId).First(p => p.Radius > 0);
        foreach (float throttle in new[] { 0f, 1f })
        {
            var run = new ReachLab.Run(Missile(id), new(0, 0, -throttle * Speed("Fighter")), new(0, 0, -1), null, null, default, probe);
            float edge = ReachLab.Edge(d => lab.Touch(run, d) < MissileReach.Never, 50, 6000);
            Assert.True(edge > 400);
            foreach (int seed in new[] { 1, 2, 3 })
            {
                Assert.True(lab.Hits(run, edge * .97f, seed), $"{id}: {edge * .97f} should be hit");
                Assert.False(lab.Hits(run, edge * 1.07f, seed), $"{id}: {edge * 1.07f} should be missed");
            }
        }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_resting_range_is_the_one_the_lock_uses()
    {
        Require.Artwork();
        var (core, _) = Game.Value;
        short civ = core.Civilizations.Keys.Min();
        var cluster = new DataClusterIGC(0, [0, 1, 0], 0, 0, 0, 0, 0, 0, "lab", "", "", 0, 0, 0, true, true);
        foreach (short id in new short[] { 35, 78 })
        {
            float range = MissileReach.RestingRange(Missile(id));
            foreach (float factor in new[] { .999f, 1.001f })
            {
                var mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []), [new SideSpec(0, "A", civ), new SideSpec(1, "B", civ)], new Quiet());
                mission.Stage = MissionStage.Started;
                var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First();
                var me = new Ship(1, hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 0 };
                var enemy = new Ship(2, hull, me.Orientation.GetForward() * (range * factor), Vector3.Zero, Orientation.Identity) { SideId = 1 };
                mission.PlaceShip(me, mission.Sectors[0]);
                mission.PlaceShip(enemy, mission.Sectors[0]);
                me.CommandTarget = enemy;
                me.UpdateMissileLock(Missile(id), .1f);
                Assert.Equal(factor < 1, me.MissileLock > 0);
            }
        }
    }

    private sealed class Quiet : IIgcSite;
}
