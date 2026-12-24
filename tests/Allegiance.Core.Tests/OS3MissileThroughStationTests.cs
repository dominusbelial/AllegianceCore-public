using System.Collections.Concurrent;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using OS3MissileLab;

namespace Allegiance.Core.Tests;

/// <summary>OS3 — a round that flies into a station hits it, wherever the surface lies between two steps. A missile gains
/// speed after the step that swept its path, so it can start a step already inside; native sweeps the stretch it then flies
/// (<c>Igc/clusterIGC.cpp:239-346</c>) and has no such step. Rounds launched inside a station still pass (P125).</summary>
[Trait("Requires", "Artwork")]
public sealed class OS3MissileThroughStationTests
{
    private const short Slow = 28, Combo = 8, Fast = 32, Homing = 24;
    private static readonly Lazy<StaticCore> Core = new(() =>
        StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc"))));
    private static readonly ConcurrentDictionary<string, CvhFile?> Files = new();
    private static CvhFile? Shape(string model) => Files.GetOrAdd(model, m =>
        Path.Combine(TestArtRoot.Value, m + ".cvh") is var f && File.Exists(f) ? CvhReader.Parse(File.ReadAllText(f)) : null);
    private static DataMissileTypeIGC Missile(short id) => Core.Value.MissileTypes.Values.First(m => m.ExpendableTypeId == id);
    private static DataProjectileTypeIGC Gun => Core.Value.ProjectileTypes.Values
        .Where(p => p.BlastPower == 0 && p.Radius <= 2).OrderBy(p => MathF.Abs(p.Speed - 700)).ThenBy(p => p.ProjectileTypeId).First();
    private static readonly Vector3 Ahead = new(0, 0, -1);

    private static ShotLab Station(float radius, string model = "", bool queue = false, bool shieldsUp = false) =>
        new(Core.Value, Shape, TargetKind.Station, radius, model, queue, shieldsUp: shieldsUp);

    /// <summary>400 shots whose starts are spread evenly over the length of one step: how many should hit, and do not.</summary>
    private static (int Should, int Lost) Row(ShotLab lab, short missile, Vector3 heading, float off = 0, bool homing = false)
    {
        var type = Missile(missile);
        float step = MathF.Sqrt(type.InitialSpeed * type.InitialSpeed + 2 * type.Acceleration * 60) * (float)ShotLab.Tick;
        var target = homing ? lab.Decoy(heading * (lab.Radius * 3) + new Vector3(0, lab.Radius * .4f, 0)) : null;
        var aside = new Vector3(0, (lab.Radius + type.Radius) * off, 0);
        int should = 0, lost = 0;
        for (int i = 0; i < 400; i++)
        {
            var shot = lab.Fire(type, aside - heading * (lab.Radius + type.Radius + 60 + step * i / 400), heading, target);
            if (shot.ShouldHit) should++;
            if (shot.ShouldHit && !shot.Hit) lost++;
        }
        return (should, lost);
    }

    [SkippableTheory]
    [InlineData(Slow, 40f, "", false)]
    [InlineData(Combo, 40f, "", false)]
    [InlineData(Fast, 40f, "", false)]
    [InlineData(Homing, 40f, "", false)]
    [InlineData(Slow, 423f, "", false)]
    [InlineData(Combo, 423f, "", false)]
    [InlineData(Fast, 423f, "", false)]
    [InlineData(Homing, 423f, "", false)]
    [InlineData(Combo, 40f, "", true)]
    [InlineData(Homing, 40f, "", true)]
    [InlineData(Fast, 25f, "biosplat", false)]
    [InlineData(Fast, 423.5f, "ss27", false)]
    public void No_straight_shot_flies_through(short missile, float radius, string model, bool queue)
    {
        Require.Artwork();
        if (model.Length > 0) Assert.NotNull(Shape(model));
        Assert.Equal((400, 0), Row(Station(radius, model, queue), missile, Ahead, homing: missile == Homing));
    }

    [SkippableFact]
    public void No_shot_flies_through_at_a_shallow_angle_with_shields_up_or_in_uneven_steps()
    {
        Require.Artwork();
        Assert.Equal((400, 0), Row(Station(40), Combo, Ahead, off: .98f));
        Assert.Equal((400, 0), Row(Station(40), Combo, new Vector3(1, -2, -3).Normalize()));
        Assert.Equal((400, 0), Row(Station(40, shieldsUp: true), Combo, Ahead));
        var uneven = Station(40);
        uneven.Steps = [.05, .07, .04];
        Assert.Equal((400, 0), Row(uneven, Combo, Ahead));
    }

    [SkippableFact]
    public void A_missile_launched_just_outside_hits()
    {
        Require.Artwork();
        var lab = Station(40);
        var type = Missile(Combo);
        for (int i = 0; i < 100; i++)
            Assert.True(lab.Fire(type, -Ahead * (40 + type.Radius + 2.5f * i / 100), Ahead).Hit, $"start {i}");
    }

    [SkippableTheory]
    [InlineData((short)0)]
    [InlineData((short)1)]
    public void A_round_launched_inside_gets_out_of_an_own_or_enemy_station(short side)
    {
        Require.Artwork();
        var lab = new ShotLab(Core.Value, Shape, TargetKind.Station, 423, side: side);
        var random = new Random(7);
        Vector3 Any() => new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1).Normalize();
        foreach (short missile in new[] { Slow, Combo, Fast, Homing })
            for (int i = 0; i < 25; i++)
                Assert.False(lab.Fire(Missile(missile), Any() * (420 * random.NextSingle()), Any()).Hit);
        for (int i = 0; i < 100; i++)
            Assert.False(lab.Fire(Gun, Any() * (420 * random.NextSingle()), Any(), ShotLab.Tick * (i % 10) / 10).Hit);
    }

    [SkippableFact]
    public void A_missile_that_got_out_and_turned_back_hits()
    {
        Require.Artwork();
        // Launched outwards just under the surface; the target is on the far side of the station.
        // Launched outwards from inside, pulled back along the same line, so that some come in between two sweeps.
        var lab = Station(40);
        var type = Missile(Combo) with { Acceleration = -100 };
        for (int i = 0; i < 400; i++)
        {
            bool wasOut = false;
            lab.Note = (_, at, _, _) => wasOut |= at.Length() > 40 + type.Radius;
            var shot = lab.Fire(type, new Vector3(0, 0, 38 + 5f * i / 400), new Vector3(0, 0, 1));
            Assert.True(wasOut, $"start {i} never got out");
            Assert.True(shot.Hit, $"start {i} flew through on its way back");
        }
    }
}
