using Allegiance.TestInfra;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>The planet of the sector the player will see next is loaded ahead: which sector that is.</summary>
[Collection("P1125")]
public sealed class NextPlanetTests
{
    private const short Here = 1, Left = 2, Right = 3;

    /// <summary>The own ship in sector 1, with an aleph 1000 to its left and one 1000 to its right; a base stands in sector 3.</summary>
    private static P1125TargetFixture Fixture()
    {
        var f = new P1125TargetFixture();
        foreach (var (id, partner, sector, x) in new (short, short, short, float)[] { (60, 61, Here, -1000), (61, 60, Left, 0), (62, 63, Here, 1000), (63, 62, Right, 0) })
            f.World.Apply(new ExportWarp { Warp = new DataWarpIGC(id, partner, 100, "", "", $"warp-{id}", [x, 0, 0], [0, 0, 1], [0, 0, 0, 0], 1, sector) });
        f.World.Apply(new ExportStation { Station = new([0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], Right, 0, 40, 1, 255, 255, "Base") });
        return f;
    }

    private static short? Next(P1125TargetFixture f, float x, short? before = null)
    {
        f.AddShip(10, 1, 0, new SimVec(x, 0, 0), default);
        return Game1.NextPlanetSector(f.World, before);
    }

    [Fact]
    public void In_flight_it_is_the_one_behind_the_nearest_aleph()
    {
        using var f = Fixture();
        Assert.Equal(Left, Next(f, -300));
        Assert.Equal(Right, Next(f, 300));
    }

    [Fact]
    public void Halfway_between_two_alephs_it_does_not_go_back_and_forth()
    {
        using var f = Fixture();
        Assert.Equal(Left, Next(f, 20, before: Left));
        Assert.Equal(Right, Next(f, -20, before: Right));
        Assert.Equal(Right, Next(f, 300, before: Left));
        Assert.Equal(Right, Next(f, 300, before: 9));   // chosen in another sector
    }

    /// <summary>The launch asked first what comes after it and dropped the planet of the sector it had just reached.</summary>
    [Fact]
    public void Just_arrived_it_stays_the_sector_reached_until_that_one_is_drawn()
    {
        using var f = Fixture();
        Assert.Equal(Here, Next(f, -300, before: Here));
        Assert.Equal(Left, Next(f, -300, before: null));
    }

    [Fact]
    public void Docked_it_is_the_sector_of_the_base()
    {
        using var f = Fixture();
        short? DockedAt(short station)
        {
            f.World.Apply(new ShipStatusMessage { ShipId = 10, SectorId = -1, StationId = station, ParentId = -1, State = ShipStatusMessage.StateDocked });
            return Game1.NextPlanetSector(f.World, Left);
        }
        Assert.Equal(Right, DockedAt(40));
        Assert.Null(DockedAt(41));   // not known yet
    }

    [Fact]
    public void Before_the_match_it_is_the_sector_of_the_first_base_of_the_side()
    {
        using var f = Fixture();
        f.World.Apply(new ExportStation { Station = new([0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], Left, 1, 3, 1, 255, 255, "Enemy base") });
        f.World.Apply(new ShipStatusMessage { ShipId = 10, SectorId = -1, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateDead });
        Assert.Equal(f.World.Stations.Where(s => s.Value.SideId == f.World.MySideId).MinBy(s => s.Key).Value.ClusterId, Game1.NextPlanetSector(f.World, null));
    }

    [Fact]
    public void A_ripcord_that_counts_down_is_where_the_ship_will_be()
    {
        using var f = Fixture();
        f.World.Apply(new RipcordActivate { ShipidRipcord = 10, SidRipcord = Right });
        Assert.Equal(Right, Next(f, -300));
        f.World.Apply(new RipcordAborted { ShipidRipcord = 10 });
        Assert.Equal(Left, Next(f, -300));
        // Asked for sector 2, but the base that answers stands in sector 3.
        f.World.Apply(new RipcordActivate { ShipidRipcord = 10, SidRipcord = Left, OtRipcord = (short)IgcObjectType.Station, OidRipcord = 40 });
        Assert.Equal(Right, Next(f, -300));
    }
}
