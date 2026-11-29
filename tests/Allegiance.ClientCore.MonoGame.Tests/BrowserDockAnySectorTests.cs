using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// The browser "Dock at home station" target (<see cref="Game1.ChooseDockTarget"/>): the nearest own or allied
/// station with c_sabmLand or c_sabmCapLand in ANY known sector, in native FindTarget's any-cluster order
/// (Igc/common.cpp:648-729): the current sector first, then the warp graph breadth-first, each remote sector
/// measured from its entry warp. Before this the button only searched the current sector.
/// </summary>
public class BrowserDockAnySectorTests
{
    private const short MySide = 1;
    private const short EnemySide = 2;
    private const short LandType = 1;     // SabmLand
    private const short CapLandType = 2;  // SabmCapLand
    private const short NoDockType = 3;   // no land bits

    private static short StationSabm(short tid) => tid switch
    {
        LandType => DataStationTypeIGC.SabmLand,
        CapLandType => DataStationTypeIGC.SabmCapLand,
        _ => 0,
    };

    private static void AddStation(ClientWorld w, short id, short side, short type, short cluster, float x) =>
        w.Apply(new ExportStation
        {
            Station = new DataStationIGC([x, 0f, 0f], Up: [0f, 1f, 0f], Forward: [0f, 0f, -1f], Rotation: [0f, 0f, 0f, 0f],
                ClusterId: cluster, SideId: side, StationId: id, StationTypeId: type, BpHull: 0, BpShield: 0,
                Name: $"station-{id}"),
        });

    private static void AddWarp(ClientWorld w, short id, short partnerId, short clusterId, float x) =>
        w.Apply(new ExportWarp
        {
            Warp = new DataWarpIGC(id, partnerId, 100, "", "", $"warp-{id}",
                [x, 0f, 0f], [0f, 0f, -1f], [0f, 0f, 0f, 1f], 1f, clusterId),
        });

    // Sectors 10 - 20 - 30 in a line; warps 1/2 join 10-20, warps 3/4 join 20-30.
    private static ClientWorld Line()
    {
        var w = new ClientWorld();
        AddWarp(w, 1, 2, 10, 0f);
        AddWarp(w, 2, 1, 20, 0f);
        AddWarp(w, 3, 4, 20, 500f);
        AddWarp(w, 4, 3, 30, 0f);
        return w;
    }

    private static AutopilotTargetResult Pick(ClientWorld w, short fromCluster) =>
        new(Game1.ChooseDockTarget(w, MySide, new SimVec(0f, 0f, 0f), StationSabm, fromCluster));

    private readonly record struct AutopilotTargetResult(Game1.AutopilotTarget? Target)
    {
        public short? StationId => Target?.Kind == Game1.TargetKind.Station ? Target?.Id : null;
    }

    [Fact]
    public void Same_sector_dock_is_chosen()
    {
        var w = Line();
        AddStation(w, 7, MySide, LandType, 10, 900f);
        AddStation(w, 8, MySide, LandType, 20, 10f);
        Assert.Equal((short)7, Pick(w, 10).StationId);
    }

    [Fact]
    public void Dock_in_another_sector_is_found_through_the_warps()
    {
        var w = Line();
        AddStation(w, 9, MySide, LandType, 30, 50f);
        Assert.Equal((short)9, Pick(w, 10).StationId);
    }

    [Fact]
    public void Nearer_sector_by_warp_hops_wins_over_a_farther_one()
    {
        var w = Line();
        AddStation(w, 8, MySide, CapLandType, 20, 9000f);
        AddStation(w, 9, MySide, LandType, 30, 1f);
        Assert.Equal((short)8, Pick(w, 10).StationId);
    }

    [Fact]
    public void Enemy_and_non_dock_stations_are_skipped()
    {
        var w = Line();
        AddStation(w, 5, EnemySide, LandType, 10, 1f);
        AddStation(w, 6, MySide, NoDockType, 20, 1f);
        AddStation(w, 9, MySide, LandType, 30, 1f);
        Assert.Equal((short)9, Pick(w, 10).StationId);
    }

    [Fact]
    public void No_reachable_dock_gives_no_target()
    {
        var w = Line();
        AddStation(w, 5, EnemySide, LandType, 30, 1f);
        Assert.Null(Pick(w, 10).Target);
    }
}
