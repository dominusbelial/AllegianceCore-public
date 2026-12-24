using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>GH1 — a position update never brings a ship back (clintlib/appmsg.cpp:727,813); an arrival does (:1160-1170).</summary>
public sealed class GH1GhostShipTests
{
    private static ServerShipUpdate Pose(short id, uint time, float x = 1) => ServerShipUpdate.FromValues(id, 0, default, time,
        new Vector3(x, 0, 0), Orientation.Identity, Vector3.Zero, [0f, 0f, 0f], 1, 1, 1, 1, 1, 0, 0);
    private static SetCluster Seat(short id = 7, short sector = 7) => new() { SectorId = sector, Ship = Pose(id, 600), Cookie = 1 };
    private static SingleShipUpdate Arrival(short id, uint time, float x = 1) =>
        new() { OtTarget = SingleShipUpdate.ArrivalTarget, OidTarget = id, Ship = Pose(id, time, x) };
    private static HeavyShipsUpdate Heavy(short id, uint time, float x = 1) => new()
    {
        TimeReference = time, PositionReference = Vector3.Zero, BpTargetHull = 255, BpTargetShield = 255,
        HeavyShipEntries = [HeavyShipUpdateEntry.From(time, Vector3.Zero, id, 0, default, time, new Vector3(x, 0, 0), Orientation.Identity,
            Vector3.Zero, [0f, 0f, 0f], 1, 1, 0)],
    };
    private static bool Shown(ClientWorld w, short id, short sector = 7) => w.Ships.TryGetValue(id, out var e) && e.CanDrawInSector(sector);

    [Fact]
    public void TF1_an_older_update_after_the_kill_leaves_the_ship_dead()
    {
        var w = new ClientWorld();
        w.Apply(Seat());
        w.Apply(Heavy(9, 700));
        Assert.True(Shown(w, 9));
        w.Apply(KillShip.FromVictim(9, IgcObjectType.Ship, 8));
        w.Apply(Heavy(9, 701));
        Assert.True(w.Ships[9].IsDead);
        Assert.False(Shown(w, 9));
    }

    public static TheoryData<IFedMessage> Departures => new()
    {
        KillShip.FromVictim(9, IgcObjectType.Ship, 8),
        new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrKilled }, new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrTerminate },
        new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrLeftSector }, new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrDocked },
        new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrLoggedOff },
        new ShipStatusMessage { ShipId = 9, SectorId = 7, StationId = 3, ParentId = -1, State = ShipStatusMessage.StateDocked },
        new Allegiance.Core.Wire.LoadoutChange { SidShip = 8, HullId = 1, Parts = [], Passengers = [new PassengerData(9, 0)] },
        Seat(),
    };

    [Theory]
    [MemberData(nameof(Departures))]
    public void Nothing_but_an_arrival_undoes_a_departure(IFedMessage departure)
    {
        var w = new ClientWorld();
        w.Apply(Seat());
        w.Apply(Arrival(8, 690));
        w.Apply(Arrival(9, 700));
        w.Apply(Heavy(9, 701));
        Assert.True(Shown(w, 9));
        w.Apply(departure);
        Assert.False(Shown(w, 9));
        w.Apply(Heavy(9, 702));
        w.Apply(new LightShipsUpdate { LightShipEntries = [LightShipUpdateEntry.From(9, 0, default)], InactiveTurretShipIds = [] });
        w.Apply(new ExportShip { ShipId = 9, HullId = 3, SideId = 1, CharacterName = "docked and rearmed" });
        w.Apply(Heavy(9, 703));
        Assert.False(Shown(w, 9));

        w.Apply(Arrival(9, 710, x: 50));
        Assert.True(Shown(w, 9));
        Assert.False(w.Ships[9].IsDead);
        w.Apply(Heavy(9, 704));                          // from before the departure
        Assert.Equal(710u, w.Ships[9].LastUpdateTick);
        w.Apply(Heavy(9, 711, x: 60));
        Assert.Equal(711u, w.Ships[9].LastUpdateTick);
    }

    [Fact]
    public void A_ship_the_scanners_lose_and_find_again_needs_no_new_arrival()
    {
        var w = new ClientWorld();
        w.Apply(Seat());
        w.Apply(Arrival(9, 700));
        // Hidden: what the scanners last knew, here even in another sector.
        w.Apply(new ShipStatusMessage { ShipId = 9, SectorId = 5, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying, Unknown = true });
        w.Apply(Heavy(9, 701));
        Assert.False(Shown(w, 9));
        w.Apply(new ShipStatusMessage { ShipId = 9, SectorId = 7, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        w.Apply(Heavy(9, 702));
        Assert.True(Shown(w, 9));
    }

    [Fact]
    public void A_server_without_arrivals_still_shows_ships_that_return()
    {
        var w = new ClientWorld();
        w.Apply(Seat());
        w.Apply(Heavy(9, 700));
        w.Apply(new ShipDelete { ShipId = 9, Sdr = ShipDelete.SdrLeftSector });
        w.Apply(Heavy(9, 800));
        Assert.True(Shown(w, 9));
        w.Apply(KillShip.FromVictim(9, IgcObjectType.Ship, 8));
        w.Apply(new ExportShip { ShipId = 9, HullId = 3, SideId = 1, CharacterName = "bought a ship" });
        w.Apply(Heavy(9, 900));
        Assert.True(Shown(w, 9));
    }

    [Fact]
    public void Each_match_of_a_connection_starts_like_a_recording_of_it()
    {
        // The last position of the old match can come after its end; live play and playback must treat it alike.
        static string Next(ClientWorld w)
        {
            w.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageNotStarted });
            w.Apply(Heavy(9, 900));
            w.Apply(Seat());
            w.Apply(Arrival(8, 910));
            return string.Join(' ', w.Ships.Values.OrderBy(s => s.ShipId).Select(s => $"{s.ShipId}:{s.CanDrawInSector(7)}"));
        }
        var live = new ClientWorld();
        live.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageStarted });
        live.Apply(Seat());
        live.Apply(Arrival(9, 700));
        live.Apply(new MissionStageMessage { Stage = MissionStageMessage.StageOver });
        string after = Next(live);
        Assert.Equal(Next(new ClientWorld()), after);
        Assert.Contains("9:False", after);
    }

    [Fact]
    public void A_late_copy_of_a_kill_on_one_bots_connection_does_not_hide_the_ship_from_the_others()
    {
        var pool = new SharedBotWorlds();
        using var a = new ConnectionSession(pool); using var b = new ConnectionSession(pool);
        void Feed(ConnectionSession s, params IFedMessage[] messages) =>
            ((ITransportSite)s).OnReceive(ConnectionId.Server, FedPacket.Pack(messages.Select(m => m.Encode()).ToArray()));
        foreach (var (s, id) in new[] { (a, (short)10), (b, (short)11) })
            Feed(s, new MissionDef { DwCookie = 730 }, Seat(id), new ExportShip { ShipId = -1, SideId = 0 });
        Assert.Same(a.World.Stations, b.World.Stations);
        var kill = KillShip.FromVictim(9, IgcObjectType.Ship, 8);
        Feed(a, Arrival(9, 700)); Feed(b, Arrival(9, 700));
        Feed(a, kill, Arrival(9, 720));
        Assert.True(Shown(a.World, 9));
        Feed(b, kill, Heavy(9, 701));                    // b is behind: its own old update shows nothing
        Assert.False(Shown(b.World, 9));
        Feed(a, Heavy(9, 721));                          // a knows better
        Assert.True(Shown(b.World, 9));
    }

    [Fact]
    public void A_destroyed_missile_stays_away_until_its_id_is_fired_again()
    {
        var w = new ClientWorld();
        w.Apply(Seat());
        var update = new MissileUpdate { Records = [new() { MissileId = 40, TypeId = 1, ClusterId = 7, Position = new(5, 0, 0), Forward = new(1, 0, 0) }] };
        w.Apply(update);                                 // first seen in flight
        Assert.True(w.Missiles.ContainsKey(40));
        w.Apply(new MissileDestroyed { MissileId = 40, ClusterId = 7 });
        w.Apply(update);
        Assert.False(w.Missiles.ContainsKey(40));
        w.Apply(Seat());                                 // back in the sector: the stream may be all we get
        w.Apply(update);
        Assert.True(w.Missiles.ContainsKey(40));
    }
}
