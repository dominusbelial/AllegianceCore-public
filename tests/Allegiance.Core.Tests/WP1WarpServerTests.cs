using System.Reflection;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.TestInfra;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>WP1 — a real server moves the warps of a map file at the start of every game, and everything that
/// flies through them uses the new places.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class WP1WarpServerTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string SpiderWeb = "m2xspiderw.igc";
    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static MissionMap File(string map) => MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, map)));

    private static ServerConfig Config(int? seed, string map = SpiderWeb) => new()
    {
        ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0,
        LiveSettings = new() { AutoNextMatch = new() { Enabled = true, IntermissionSeconds = 1 } },
        Games = [new GameConfig { Name = "WP1", Map = map, MapSeed = seed, Teams = 2, CivIds = [25, 3], SideNames = ["Alpha", "Bravo"] }],
    };

    private static Allegiance.Server.Server Boot(ServerConfig config)
    {
        var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
        server.Boot(config);
        return server;
    }

    private static float[] Places(Mission m) => [.. m.Warps.OrderBy(w => w.Warp.WarpId).SelectMany(w => w.Warp.Position)];
    private static float[] Rocks(Mission m) =>
        [.. m.Sectors.SelectMany(s => s.Mineable).OrderBy(r => r.Data.AsteroidId).SelectMany(r => r.Data.Position)];
    private static Vector3 At(ResolvedWarp w) => new(w.Warp.Position[0], w.Warp.Position[1], w.Warp.Position[2]);
    private static Vector3 Facing(ResolvedWarp w) => new(w.Warp.Forward[0], w.Warp.Forward[1], w.Warp.Forward[2]);

    [SkippableFact]
    public void One_seed_gives_one_layout_and_another_seed_another()
    {
        Require.Artwork();
        using var a = Boot(Config(7)); using var again = Boot(Config(7)); using var b = Boot(Config(8));
        Assert.Equal(Places(a.Missions[0]), Places(again.Missions[0]));
        Assert.Equal(Rocks(a.Missions[0]), Rocks(again.Missions[0]));
        Assert.NotEqual(Places(a.Missions[0]), Places(b.Missions[0]));
        float[] file = [.. File(SpiderWeb).Warps.OrderBy(w => w.WarpId).SelectMany(w => w.Position)];
        Assert.NotEqual(file, Places(a.Missions[0]));
    }

    [SkippableTheory]
    [InlineData(null)]
    [InlineData(7)]
    public void Next_match_on_the_same_map_has_new_places_unless_the_seed_is_set(int? seed)
    {
        Require.Artwork();
        using var server = Boot(Config(seed));
        var seen = new List<float[]>();
        for (int match = 0; match < 3; match++)
        {
            var mission = server.Missions[0];
            seen.Add(Places(mission));
            mission.Stage = MissionStage.Started;
            typeof(Allegiance.Server.Server).GetMethod("DeclareGameOver", Private)!.Invoke(server, [mission, (short)0, "WP1"]);
            Assert.NotSame(mission, server.Missions[0]);
        }
        Assert.Equal(seed is null ? 3 : 1, seen.Select(p => string.Join(",", p)).Distinct().Count());
    }

    /// <summary>training/trainingmission.cpp:781-782 loads the file without GenerateMission.</summary>
    [SkippableFact]
    public void A_lesson_keeps_the_places_of_its_file()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false, LocalTraining = true };
        server.Boot(Config(7));
        Assert.Equal(File(SpiderWeb).Warps.OrderBy(w => w.WarpId).SelectMany(w => w.Position), Places(server.Missions[0]));
    }

    /// <summary>Every warp of the map: in through the moved mouth, out at the partner's moved mouth, away from it
    /// along its facing (FedSrv/fsship.cpp:90-132).</summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_ship_enters_and_leaves_every_moved_warp(int seed)
    {
        using var w = Spider(seed);
        var ship = w.Seat(1, "PILOT", 0);
        w.Mission.Stage = MissionStage.Started;
        // Some of the map's own rocks lie at a mouth and push the ship aside, as in native (MOVING_WARPS_WP1.md counts them).
        foreach (var sector in w.Mission.Sectors)
            foreach (var rock in sector.Mineable.ToArray()) sector.RemoveAsteroid(rock);
        int crossed = 0;
        foreach (var warp in w.Mission.Warps.Where(x => x.Partner() is not null))
        {
            var from = w.Mission.Sectors.Single(s => s.Warps.Contains(warp));
            var partner = warp.Partner()!;
            var into = Facing(warp).Normalize();     // the cone lies behind the disc; ships come from the front
            w.Launch(ship, from, At(warp) + into * 60f);
            ship.PlayerWarpState = WarpState.Ready;   // the client answered the last crossing, and its two seconds are over
            ship.LastWarpTime = double.NegativeInfinity;
            for (int i = 0; i < 40 && ship.Sector == from; i++) { ship.Velocity = into * -100f; w.Tick(); }
            Assert.True(warp.Destination == ship.Sector, $"after {crossed} crossings: warp {warp.Warp.WarpId} from {from.Id} to {warp.Destination?.Id}, ship in {ship.Sector?.Id} at {ship.Position}, warp at {At(warp)} facing {into}, dead {ship.Dead}, docked {ship.StationId}");
            var away = ship.Position - At(partner);
            Assert.InRange(away.Length(), 0f, 60f);
            Assert.True(ship.Velocity.Normalize() * Facing(partner).Normalize() > 0.9f, $"left warp {partner.Warp.WarpId} along {ship.Velocity}");
            crossed++;
        }
        Assert.True(crossed > 20, $"{crossed} warps");
    }

    /// <summary>The map's own rocks stay while the warps move, so now and then one lies on the straight way into a warp.
    /// Real drones of the server find their way around it.</summary>
    [SkippableTheory]
    [InlineData(SpiderWeb, 24)]
    [InlineData("racemap.igc", 4)]
    public void Drones_get_through_warps_with_a_rock_in_the_way(string map, int seeds)
    {
        var times = new Dictionary<bool, List<double>> { [true] = [], [false] = [] };
        var lost = new List<string>();
        for (int seed = 1; seed <= seeds; seed++)
        {
            using var w = Spider(seed, map);
            w.Mission.Stage = MissionStage.Started;
            w.Mission.SeedStartingVisibility();
            var layer = w.Mission.Core.DroneTypes.Values.First(d => d.PilotType == Ship.PilotTypeLayer).DroneTypeId;
            var mine = w.Mission.Core.MineTypes.Values.First(m => m.MineRadius > 0f && m.Power > 0f);
            var runs = new List<(Ship Ship, ResolvedWarp Warp, bool Blocked)>();
            foreach (var warp in w.Mission.Warps.Where(x => x.Partner() is not null))
            {
                var sector = w.Mission.Sectors.Single(s => s.Warps.Contains(warp));
                var front = Facing(warp).Normalize();
                bool Hits(float from, float reach) => sector.Mineable.Any(r =>
                {
                    var rock = new Vector3(r.Data.Position[0], r.Data.Position[1], r.Data.Position[2]) - At(warp);
                    float along = Math.Clamp(rock * front, 0f, from);
                    return (rock - front * along).Length() < r.Radius + reach;
                });
                if (Hits(0f, 0f)) continue;                                   // the mouth itself is in the rock: nobody passes, in native neither
                bool blocked = Hits(1000f, 0f);
                if (!blocked && runs.Count(r => !r.Blocked) >= 3) continue;    // a few free ones to compare with
                var start = At(warp) + front * 2000f;
                if (sector.Mineable.Any(r => (new Vector3(r.Data.Position[0], r.Data.Position[1], r.Data.Position[2]) - start).Length() < r.Radius + 60f)) continue;
                var ship = w.Server.SpawnNpcShip(w.Mission, sector, 1, start, layer);
                ship.LayerLaidExpendableTypeId = mine.ExpendableTypeId;
                ship.SetLayerBuild(new Ship.LayerBuildGoal(warp.Destination!.Id, new Vector3(0f, 0f, 3000f), 100f));
                runs.Add((ship, warp, blocked));
            }
            var left = runs.ToDictionary(r => r.Ship, r => r);
            for (int tick = 1; tick <= 20 * 120 && left.Count > 0; tick++)
            {
                w.Tick();
                foreach (var (ship, run) in left.ToArray())
                    if (ship.Sector == run.Warp.Destination) { times[run.Blocked].Add(tick / 20.0); left.Remove(ship); }
            }
            lost.AddRange(left.Values.Select(r => $"seed {seed} warp {r.Warp.Warp.WarpId} blocked {r.Blocked} dead {r.Ship.Dead} in {r.Ship.Sector?.Id} {(r.Ship.Position - At(r.Warp)).Length():0} away"));
        }
        string found = $"{map}: blocked {times[true].Count} through, slowest {times[true].DefaultIfEmpty().Max():0} s, median {Median(times[true]):0} s; free {times[false].Count}, slowest {times[false].DefaultIfEmpty().Max():0} s, median {Median(times[false]):0} s; not through: {string.Join("; ", lost)}";
        output.WriteLine(found);
        Assert.True(times[true].Count >= 5, found);
        Assert.True(lost.Count == 0, found);
    }

    private static double Median(List<double> values) => values.Count == 0 ? 0 : values.Order().ElementAt(values.Count / 2);

    private static World Spider(int seed, string map = SpiderWeb) => new(null, configure: c =>
    {
        c.Games[0].Map = map;
        c.Games[0].MapSeed = seed;
        c.Games[0].ShowMap = true;      // a drone only takes a way its side has seen
    });
}
