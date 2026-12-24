using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>SI1 — the player's own scanner answers in the frame an enemy enters its range, without waiting for the
/// side's SHIP_STATUS (<c>Igc/shipIGC.h:380-389</c>, evaluated per frame at <c>WinTrek/WinTrek.cpp:7969</c>).</summary>
public class SI1OwnSightTests
{
    private const short Me = 1, Foe = 2, Mate = 3, Sector = 10;
    private double _now = 100;
    private readonly ClientWorld _world;
    private readonly Dictionary<short, DataHullTypeIGC> _hulls = new() { [1] = Hull(1), [2] = Hull(2) };

    public SI1OwnSightTests()
    {
        _world = new ClientWorld { NowSeconds = () => _now };
        _world.Apply(new ExportShip { ShipId = -1, SideId = 0 });
        _world.Apply(new SetCluster { SectorId = Sector, Ship = Pose(Me, default) });
        _world.Apply(new ExportShip { ShipId = Me, SideId = 0, HullId = 1, CharacterName = "me" });
        _world.Apply(new ExportShip { ShipId = Foe, SideId = 1, HullId = 2, CharacterName = "foe" });
    }

    private static DataHullTypeIGC Hull(short id, float signature = 1) => default(DataHullTypeIGC) with
    { HullId = id, Length = 20, ScannerRange = 1000, Signature = signature };

    private static ServerShipUpdate Pose(short id, Vector3 position, int state = 0) => ServerShipUpdate.FromValues(id, state,
        new ControlData(0, 0, 0, 0), 1, position, Orientation.Identity, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1);

    private void Fly(short id, Vector3 position, int state = 0) => _world.Apply(new HeavyShipsUpdate
    {
        TimeReference = 100, PositionReference = position, BpTargetHull = 255, BpTargetShield = 255,
        HeavyShipEntries = [HeavyShipUpdateEntry.From(100, position, id, state, new ControlData(0, 0, 0, 0), 100, position,
            Orientation.Identity, default, [0f, 0f, 0f], 1f, 1f, 0f)],
    });

    private void Status(short id, bool unknown, short sector = Sector, sbyte state = 0, short station = -1) => _world.Apply(new ShipStatusMessage
    {
        ShipId = id, HullId = 2, SectorId = sector, StationId = station, ParentId = -1, Unknown = unknown,
        State = station >= 0 ? ShipStatusMessage.StateDocked : ShipStatusMessage.StateFlying,
    });

    /// <summary>One drawn frame with the own ship at the origin, looking along -z.</summary>
    private ShipEntity Frame(double dt = 0.016, Vector3 at = default, Vector3? backward = null)
    {
        _now += dt;
        _world.UpdateOwnSight(_hulls, at, backward ?? new(0, 0, 1));
        return _world.Ships[Foe];
    }

    [Fact]
    public void Seen_in_the_first_frame_inside_range_before_any_status()
    {
        Fly(Foe, new(0, 0, -1050));
        Assert.False(Frame().Visible);                                 // reach is 1000 + 10 + 10
        Assert.Empty(_world.TakeNewContactCues());
        Fly(Foe, new(0, 0, -1000));
        var foe = Frame();
        Assert.True(foe.Visible);
        Assert.True(foe.OwnSight && !foe.SideSees);
        Assert.True(foe.CanDrawInSector(Sector));
        Assert.True(Assert.Single(_world.TakeNewContactCues()).IsEnemy);
        Assert.Equal(_now, foe.SeenSince, 6);
    }

    [Fact]
    public void An_enemy_never_spotted_is_hidden_across_the_sector()
    {
        Fly(Foe, new(0, 0, -4000));
        var foe = Frame();
        Assert.False(foe.Unknown);          // the wire said nothing yet
        Assert.False(foe.Visible);
    }

    [Fact]
    public void The_rear_reaches_a_quarter()
    {
        Fly(Foe, new(0, 0, 400));
        Assert.False(Frame().Visible);
        Assert.True(Frame(backward: new(0, 0, -1)).Visible);           // turn round and it is there
        _now += 1; Fly(Foe, new(0, 0, 250));
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void A_rock_in_the_way_hides_it()
    {
        Fly(Foe, new(0, 0, -900));
        _world.Apply(new ExportAsteroid { Asteroid = new(1, [0, 0, -500], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 0, 0, 0,
            20, 1000, 300, "rock", "", "ico", Sector, "Rock", 0) });
        Assert.False(Frame().Visible);
    }

    [Fact]
    public void Sight_by_the_side_stays_whatever_my_own_scanner_says()
    {
        Fly(Foe, new(0, 0, 3000));
        Status(Foe, unknown: false);                                   // a teammate or probe has it
        for (int i = 0; i < 100; i++) { Fly(Foe, new(0, 0, 3000)); Assert.True(Frame(0.05).Visible); }
        Assert.Single(_world.TakeNewContactCues());
        Status(Foe, unknown: true);
        Assert.False(Frame().Visible);
    }

    [Fact]
    public void Leaving_my_range_hides_it_after_one_sweep_and_the_edge_does_not_flicker()
    {
        Fly(Foe, new(0, 0, -1000));
        Assert.True(Frame().Visible);
        int changes = 0; bool last = true;
        for (int i = 0; i < 60; i++)                                   // on the edge, in and out every other frame
        {
            Fly(Foe, new(0, 0, i % 2 == 0 ? -1030 : -1010));
            bool now = Frame().Visible;
            if (now != last) changes++;
            last = now;
        }
        Assert.Equal(0, changes);
        Fly(Foe, new(0, 0, -1100));
        Assert.True(Frame(0.3).Visible);
        Assert.False(Frame(0.3).Visible);
        _world.TakeNewContactCues();
        Fly(Foe, new(0, 0, -1000));
        Assert.True(Frame().Visible);
        Assert.Single(_world.TakeNewContactCues());                    // a fresh contact sounds again
    }

    [Fact]
    public void A_hidden_status_never_blinks_a_ship_my_scanner_still_has()
    {
        Fly(Foe, new(0, 0, -500));
        Status(Foe, unknown: false);
        Assert.True(Frame().Visible);
        Status(Foe, unknown: true);
        Assert.True(_world.Ships[Foe].Visible);                        // between two frames
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void A_ship_lost_by_the_side_is_back_without_waiting_for_a_pose()
    {
        Fly(Foe, new(0, 0, -1100));
        Status(Foe, unknown: false); Frame();
        Status(Foe, unknown: true);
        Assert.False(Frame().Visible);
        Assert.False(_world.Ships[Foe].IsGone);
        Status(Foe, unknown: false);
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void A_cloaking_ship_and_a_ship_whose_poses_stopped_are_not_kept()
    {
        Fly(Foe, new(0, 0, -500), ShipControlState.CloakActive);
        Assert.False(Frame().Visible);
        Fly(Foe, new(0, 0, -500));
        Assert.True(Frame().Visible);
        Assert.True(Frame(1.0).Visible);
        Assert.False(Frame(1.0).Visible);
    }

    [Fact]
    public void Firing_and_the_booster_make_it_louder_and_a_side_attribute_quieter()
    {
        _world.PartTypeResolver = id => default(DataPartTypeIGC) with
        { PartId = id, Type = id == 5 ? new DataPartTypeIGC.Weapon(0, 0, 0, 0, 0, 0, 0, 0, 0) : new DataPartTypeIGC.Afterburner(0, 0, 0, 0, 0, 0), Signature = 0.5f };
        _world.Apply(new ExportShip { ShipId = Foe, SideId = 1, HullId = 2, CharacterName = "foe", Parts = [new(5, 0, 0), new(6, 0, 0)] });
        Fly(Foe, new(0, 0, -1400));
        Assert.False(Frame().Visible);
        Fly(Foe, new(0, 0, -1400), ShipControlState.OneWeapon);
        Assert.True(Frame().Visible);
        _now += 1; Fly(Foe, new(0, 0, -1400)); Assert.False(Frame().Visible);
        Fly(Foe, new(0, 0, -1400), ShipControlState.AfterburnerButton);
        Assert.True(Frame().Visible);
        _now += 1; Fly(Foe, new(0, 0, -1400)); Assert.False(Frame().Visible);
        Fly(Foe, new(0, 0, -900)); Assert.True(Frame().Visible);
        var quiet = Enumerable.Repeat(1f, GlobalAttributeSet.Count).ToArray();
        quiet[GlobalAttributeSet.Signature] = 1.5f;
        _world.Apply(new SideAttributeChange { SideId = 1, GasAttributes = quiet });
        _now += 1; Fly(Foe, new(0, 0, -900)); Assert.False(Frame().Visible);
        var far = Enumerable.Repeat(1f, GlobalAttributeSet.Count).ToArray();
        far[GlobalAttributeSet.ScanRange] = 1.5f;
        _world.Apply(new SideAttributeChange { SideId = 0, GasAttributes = far });
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void A_flag_carrier_is_seen_anywhere_in_the_sector()
    {
        Fly(Foe, new(0, 0, 6000));
        Assert.False(Frame().Visible);
        _world.Apply(new GainFlag { ShipidRecipient = Foe, SideidFlag = 0 });
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void A_destroyed_ship_stays_gone_and_a_respawned_one_is_a_new_contact()
    {
        Fly(Foe, new(0, 0, -500));
        Assert.True(Frame().Visible);
        _world.TakeNewContactCues();
        _world.Apply(new ShipDelete { ShipId = Foe, Sdr = ShipDelete.SdrKilled });
        for (int i = 0; i < 20; i++) Assert.False(Frame().Visible);
        Status(Foe, unknown: true, station: 7);                        // waits in its base
        Assert.False(Frame().Visible);
        Status(Foe, unknown: true);                                    // launched again, far away
        _world.Apply(new SingleShipUpdate                              // GH1: only the arrival revives a destroyed ship
        {
            OtTarget = SingleShipUpdate.ArrivalTarget, OidTarget = Foe, Ship = Pose(Foe, new(0, 0, -5000)),
        });
        Assert.False(Frame().Visible);
        Fly(Foe, new(0, 0, -800));
        Assert.True(Frame().Visible);
        Assert.Single(_world.TakeNewContactCues());
    }

    [Fact]
    public void Changing_sector_forgets_the_old_one()
    {
        Fly(Foe, new(0, 0, -500));
        Assert.True(Frame().Visible);
        _world.Apply(new SetCluster { SectorId = 11, Ship = Pose(Me, default) });
        Assert.False(Frame().Visible);
        Fly(Foe, new(0, 0, -500));                                     // it followed
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void A_docked_pilot_scans_nothing_and_a_gunner_scans_from_the_carrier()
    {
        Fly(Foe, new(0, 0, -500));
        _world.Apply(new ShipStatusMessage { ShipId = Me, HullId = 1, SectorId = Sector, StationId = 7, ParentId = -1, State = ShipStatusMessage.StateDocked });
        Assert.False(Frame().Visible);

        _world.Apply(new ExportShip { ShipId = Mate, SideId = 0, HullId = 1, CharacterName = "carrier" });
        Fly(Mate, new(0, 0, -4600)); Fly(Foe, new(0, 0, -5000));
        _world.Apply(new ShipStatusMessage { ShipId = Me, HullId = -1, SectorId = Sector, StationId = -1, ParentId = Mate, State = ShipStatusMessage.StateTurret });
        Assert.True(Frame().Visible);                                  // 400 m ahead of the carrier, 5000 from the origin
    }

    [Fact]
    public void Teammates_are_always_seen()
    {
        _world.Apply(new ExportShip { ShipId = Mate, SideId = 0, HullId = 1, CharacterName = "mate" });
        Fly(Mate, new(0, 0, 8000));
        Frame();
        Assert.True(_world.Ships[Mate].Visible);
    }

    [Fact]
    public void After_a_change_of_sides_the_new_teammates_are_seen_without_a_status()
    {
        Fly(Foe, new(0, 0, 8000));
        Frame();
        Status(Foe, unknown: true);
        Assert.False(Frame().Visible);
        _world.Apply(new JoinSide { ShipId = Me, SideId = 1 });
        Assert.True(Frame().Visible);
    }

    [Fact]
    public void Without_the_pass_a_bot_reads_exactly_what_it_read_before()
    {
        var world = new ClientWorld();
        world.Apply(new ExportShip { ShipId = -1, SideId = 0 });
        world.Apply(new ExportShip { ShipId = Foe, SideId = 1, HullId = 2, CharacterName = "foe" });
        Assert.True(world.Ships[Foe].Seen);
        world.Apply(new ShipStatusMessage { ShipId = Foe, SectorId = Sector, StationId = -1, ParentId = -1, Unknown = true });
        Assert.False(world.Ships[Foe].Seen);
        Assert.True(world.Ships[Foe].IsGone);
    }

    [Fact]
    public void Two_hundred_ships_cost_no_memory()
    {
        for (short i = 0; i < 200; i++)
        {
            short id = (short)(1000 + i);
            _world.Apply(new ExportShip { ShipId = id, SideId = 1, HullId = 2, CharacterName = "x" });
            Fly(id, new(i * 12 - 1200, i % 7 * 40, -i * 9));
        }
        for (short i = 0; i < 60; i++)
            _world.Apply(new ExportAsteroid { Asteroid = new(1, [i * 40 - 1200, 500, -600], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 0, 0, 0,
                (short)(20 + i), 1000, 60, "rock", "", "ico", Sector, "Rock", 0) });
        for (int i = 0; i < 20; i++) { Frame(0.001); _world.TakeNewContactCues(); }
        Assert.True(_world.OwnSightTests > 20);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) { _now += 0.001; _world.UpdateOwnSight(_hulls, default, new(0, 0, 1)); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
