using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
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

    private static IEnumerable<short> LastBases(Mission mission, Func<Side, int> kills) => mission.LastRestartBases().Select(b => b.Data.ClusterId);

    private static void Fell(Mission mission, short id)
    {
        var sector = mission.Sectors.First(s => s.StationRuntimes.Any(b => b.StationId == id));
        sector.RemoveStation(sector.StationRuntimes.First(b => b.StationId == id));
    }

    private static void Decided(FinalTapeKeeper keeper, Mission mission, bool last = false)
    {
        var station = mission.Sectors.SelectMany(s => s.StationRuntimes).First(b => b.StationId == Last);
        Fell(mission, Last);
        keeper.Decided(mission, new() { Kind = FinalEventKind.BaseDestroyed, Subject = Last, Sector = 10, Position = station.Center }, ExportStation.FromStation(station.Data), last);
    }

    private static void Run(FinalTapeKeeper keeper, Mission mission, double seconds)
    {
        for (double end = mission.LastUpdate + seconds; mission.LastUpdate < end;)
        {
            mission.Update(mission.LastUpdate + 0.05);
            keeper.Sample(mission, LastBases);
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
        Assert.Null(keeper.Of());

        Decided(keeper, mission);
        keeper.Exploded(new ExplosionEvent { ClusterId = 10, Type = 1 });
        keeper.Exploded(new ExplosionEvent { ClusterId = 99, Type = 1 });
        Run(keeper, mission, 12);

        var tape = keeper.Of()!;
        Assert.Equal(10, tape.Sector);
        Assert.InRange(tape.At - tape.Frames[0].At, 11.8, 12.2);
        Assert.InRange(tape.Frames[^1].At - tape.At, 6.3, 6.7);
        Assert.All(tape.Frames, f => Assert.Equal(f.At >= tape.At, f.Health is null));
        Assert.Single(tape.Frames.SelectMany(f => f.Blasts));
        Assert.Equal(tape.At, tape.Frames.First(f => f.Blasts.Length > 0).At);
    }

    [SkippableFact]
    public void The_tape_stays_when_the_map_is_built_again_and_goes_when_the_next_match_runs()
    {
        var mission = Started();
        var keeper = new FinalTapeKeeper();
        Fell(mission, Other);
        Run(keeper, mission, 1);
        Decided(keeper, mission);
        Run(keeper, mission, 1);

        keeper.Sample(P1099ObservationTests.MissionFixture(), LastBases);
        Assert.NotNull(keeper.Of());
        Run(keeper, Started(), 1);
        Assert.Null(keeper.Of());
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
        Decided(keeper, mission);
        Run(keeper, mission, 1);
        var tape = keeper.Of()!;

        tape = FinalTape.Unpack(tape.Pack());   // as over the network
        Assert.Throws<InvalidDataException>(() => FinalTape.Unpack(tape.Pack()[..^20]));
        Assert.Throws<InvalidDataException>(() => FinalTape.Unpack(new byte[300]));
        var fewer = FinalTape.Unpack(tape.Pack(7));
        Assert.True(fewer.Frames.Length < tape.Frames.Length / 4);
        Assert.Equal(tape.At, fewer.Frames.First(f => f.Health is null).At);

        var world = new ClientWorld();
        world.EnterSectorTape(tape);
        Assert.True(world.Stations.ContainsKey(Last));
        world.ApplySectorTape(tape.Sector, tape.Frames[0], 1000);
        Assert.Equal(10, world.Ships[300].SectorId);
        Assert.NotNull(world.Ships[300].Latest);
        world.ApplySectorTape(tape.Sector, tape.Frames.Last(f => f.Health is not null), 2000);
        Assert.NotEqual(10, world.Ships[300].SectorId);
        world.ApplyTapeEvent(tape.What, tape.Base);
        Assert.False(world.Stations.ContainsKey(Last));
    }

    /// <summary>In parts, in order; anything else is dropped, and a "none" is an answer too.</summary>
    [Fact]
    public void The_world_puts_the_parts_together()
    {
        var bytes = Enumerable.Range(0, 40_000).Select(i => (byte)(i * 7)).ToArray();
        FinalTapePart Part(int at) => FinalTapePart.Decode(new FinalTapePart { Subject = 5, Total = bytes.Length, Offset = at,
            Part = bytes[at..Math.Min(bytes.Length, at + FinalTapePart.MostBytes)] }.Encode());
        var world = new ClientWorld();
        world.Apply(Part(0)); world.Apply(Part(FinalTapePart.MostBytes));
        Assert.Null(world.FinalTapeAnswer);
        world.Apply(Part(2 * FinalTapePart.MostBytes));
        Assert.Equal(5, world.FinalTapeAnswer!.Value.Subject);
        Assert.Equal(bytes, world.FinalTapeAnswer.Value.Packed);

        world = new();
        world.Apply(Part(0)); world.Apply(Part(2 * FinalTapePart.MostBytes)); world.Apply(Part(FinalTapePart.MostBytes));
        Assert.Null(world.FinalTapeAnswer);
        world.Apply(FinalTapePart.Decode(new FinalTapePart { Subject = 6 }.Encode()));
        Assert.Empty(world.FinalTapeAnswer!.Value.Packed);
        Assert.Throws<ArgumentException>(() => FinalTapePart.Decode(new FinalTapePart { Subject = 5, Total = 3, Offset = 1, Part = new byte[3] }.Encode()));
    }
}
