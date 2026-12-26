using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit;

namespace Allegiance.ClientCore.Tests;

/// <summary>FS1 — what the local server keeps of the sector where a side's last base falls, and how a client's world shows it.</summary>
public sealed class FS1FinalTapeTests
{
    private const short Last = 200, Other = 201;

    private static Mission Started()
    {
        Require.Artwork();
        var mission = P1099ObservationTests.MissionFixture();   // side 0 has both bases, in sector 10
        mission.Stage = MissionStage.Started;
        mission.Update(mission.LastUpdate + 0.05);
        return mission;
    }

    private static void Fell(Mission mission, short id)
    {
        var sector = mission.Sectors.First(s => s.StationRuntimes.Any(b => b.StationId == id));
        sector.RemoveStation(sector.StationRuntimes.First(b => b.StationId == id));
    }

    private static void Run(FinalTapeKeeper keeper, Mission mission, double seconds)
    {
        for (double end = mission.LastUpdate + seconds; mission.LastUpdate < end;)
        {
            mission.Update(mission.LastUpdate + 0.05);
            keeper.Sample(mission);
        }
    }

    [SkippableFact]
    public void Only_a_base_that_fell_has_a_tape_and_it_holds_the_seconds_around_the_fall()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 2);
        Fell(mission, Other);                 // not the last one: nothing is kept of it
        Run(keeper, mission, 20);
        Assert.Null(keeper.Of(Last));

        Fell(mission, Last);
        keeper.Exploded(new ExplosionEvent { ClusterId = 10, Type = 1 });
        keeper.Exploded(new ExplosionEvent { ClusterId = 99, Type = 1 });
        Run(keeper, mission, 12);

        var tape = keeper.Of(Last)!;
        Assert.Equal(10, tape.Sector);
        Assert.InRange(tape.Fell - tape.Frames[0].At, 11.8, 12.2);
        Assert.InRange(tape.Frames[^1].At - tape.Fell, 6.3, 6.7);
        Assert.All(tape.Frames, f => Assert.Equal(f.At >= tape.Fell, f.Health is null));
        Assert.Single(tape.Frames.SelectMany(f => f.Blasts));
        Assert.Equal(tape.Fell, tape.Frames.First(f => f.Blasts.Length > 0).At);
        Assert.Null(keeper.Of(Other));
    }

    [SkippableFact]
    public void The_tape_stays_when_the_map_is_built_again_and_goes_when_the_next_match_runs()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Fell(mission, Other);
        Run(keeper, mission, 1);
        Fell(mission, Last);
        Run(keeper, mission, 1);

        keeper.Sample(P1099ObservationTests.MissionFixture());
        Assert.NotNull(keeper.Of(Last));
        Run(keeper, Started(), 1);
        Assert.Null(keeper.Of(Last));
    }

    [SkippableFact]
    public void A_world_shows_the_other_sector_with_its_ships_and_forgets_those_that_left()
    {
        var mission = Started();
        var hull = mission.Core.HullTypes.Values.First(h => !h.HasCapability(DataHullTypeIGC.HabmLifepod));
        var sector = mission.Sectors.First(s => s.Id == 10);
        var ship = new Ship(300, hull, new(300, 23, -7), new(57, -1, 9), Orientation.Identity) { SideId = 0 };
        mission.PlaceShip(ship, sector);
        Fell(mission, Other);
        var keeper = new FinalTapeKeeper();
        Run(keeper, mission, 1);
        sector.Remove(ship);
        Run(keeper, mission, 0.5);
        Fell(mission, Last);
        Run(keeper, mission, 1);
        var tape = keeper.Of(Last)!;

        var world = new ClientWorld();
        world.EnterSectorTape(tape.Sector, tape.Frames[0]);
        Assert.True(world.Stations.ContainsKey(Last));
        world.ApplySectorTape(tape.Sector, tape.Frames[0], 1000);
        Assert.Equal(10, world.Ships[300].SectorId);
        Assert.NotNull(world.Ships[300].Latest);
        world.ApplySectorTape(tape.Sector, tape.Frames.Last(f => f.Health is not null), 2000);
        Assert.NotEqual(10, world.Ships[300].SectorId);
        world.EndTapeBase(tape.Station);
        Assert.False(world.Stations.ContainsKey(Last));
    }
}
