using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>CS1 — when the client says "cloak disengaged" and that a drone was lost, and who hears it: <c>Igc/shipIGC.cpp:1595-1615</c>,
/// <c>WinTrek/trekigc.cpp:4975-4983</c> and <c>clintlib/appmsg.cpp:2857-2897</c>. Also which constructions of a sector can hum.</summary>
public sealed class CS1SoundEventTests
{
    private const short Me = 7, Carrier = 8;
    private uint _time = 1;

    private ServerShipUpdate Pose(short ship, bool cloaked, int more = 0) => ServerShipUpdate.FromValues(
        ship, stateM: (cloaked ? ShipControlState.CloakActive : 0) | more, new ControlData(0f, 0f, 0f, 0f), time: ++_time,
        Vector3.Zero, Orientation.Identity, Vector3.Zero, turnRates: [0f, 0f, 0f],
        hullFrac: 1f, shieldFrac: 1f, ammoFrac: 1f, fuelFrac: 1f, energyFrac: 1f, oreFrac: 0f, power: 1f);

    private ClientWorld Flying(bool cloaked)
    {
        var w = new ClientWorld();
        w.Apply(new SetCluster { SectorId = 1, Ship = Pose(Me, cloaked), Cookie = 1 });
        w.Apply(new PlayerInfo { ShipId = Me, ISide = 0, CharacterName = "me", DtidDrone = PlayerInfo.NA, PilotType = PlayerInfo.PilotTypePlayer });
        Drain(w);
        return w;
    }

    private static ClientSoundEventKind[] Drain(ClientWorld w)
    {
        w.UpdateOwnStatusAlarms();
        return w.TakeSoundEvents().Select(e => e.Kind).ToArray();
    }

    private void Fly(ClientWorld w, bool cloaked, int more = 0) => w.Apply(new SingleShipUpdate { OidTarget = Me, Ship = Pose(Me, cloaked, more) });

    // ── cloak ───────────────────────────────────────────────────────────

    [Fact]
    public void A_cloak_that_goes_off_is_said_once_for_each_time()
    {
        var w = Flying(true);
        Fly(w, false);
        Assert.Equal([ClientSoundEventKind.CloakDisengaged], Drain(w));
        for (int frame = 0; frame < 100; frame++) { Fly(w, false); Assert.Empty(Drain(w)); }
        Fly(w, true);
        Assert.Equal([ClientSoundEventKind.CloakEngaged], Drain(w));
        Fly(w, false);
        Assert.Equal([ClientSoundEventKind.CloakDisengaged], Drain(w));
    }

    [Fact]
    public void A_ship_that_never_cloaked_says_nothing()
    {
        var w = Flying(false);
        Fly(w, false);
        Assert.Empty(Drain(w));
    }

    [Theory]
    [InlineData("dock")] [InlineData("die")] [InlineData("hull")]
    public void A_cloak_that_ends_with_the_flight_says_nothing(string how)
    {
        var w = Flying(true);
        if (how == "dock") w.Apply(new ShipStatusMessage { ShipId = Me, HullId = 0, SectorId = 1, StationId = 4, ParentId = -1 });
        else if (how == "die") w.Apply(new KillShip { ShipId = Me, IdCredit = -1, BDeathCredit = true });
        else w.Apply(new ShipStatusMessage { ShipId = Me, HullId = 33, SectorId = 1, StationId = -1, ParentId = -1 });
        Fly(w, false);
        Assert.DoesNotContain(ClientSoundEventKind.CloakDisengaged, Drain(w));
        // Back in space with no cloak on: still nothing.
        w.Apply(new ShipStatusMessage { ShipId = Me, HullId = 33, SectorId = 1, StationId = -1, ParentId = -1 });
        Fly(w, false);
        Assert.DoesNotContain(ClientSoundEventKind.CloakDisengaged, Drain(w));
    }

    [Fact]
    public void A_gunner_hears_the_ship_they_sit_on_and_nobody_elses()
    {
        var w = Flying(false);
        foreach (short id in new short[] { Carrier, 9 })
        {
            w.Apply(new PlayerInfo { ShipId = id, ISide = 0, CharacterName = "p" + id, DtidDrone = PlayerInfo.NA, PilotType = PlayerInfo.PilotTypePlayer });
            w.Apply(new ShipStatusMessage { ShipId = id, HullId = 5, SectorId = 1, StationId = -1, ParentId = -1 });
            w.Apply(new SingleShipUpdate { OidTarget = id, Ship = Pose(id, true) });
        }
        // Another ship of the sector uncloaks: not ours.
        Drain(w);
        w.Apply(new SingleShipUpdate { OidTarget = 9, Ship = Pose(9, false) });
        Assert.DoesNotContain(ClientSoundEventKind.CloakDisengaged, Drain(w));
        w.Apply(new ShipStatusMessage { ShipId = Me, HullId = 0, SectorId = 1, StationId = -1, ParentId = Carrier });
        Assert.DoesNotContain(ClientSoundEventKind.CloakDisengaged, Drain(w));
        w.Apply(new SingleShipUpdate { OidTarget = Carrier, Ship = Pose(Carrier, false) });
        Assert.Equal([ClientSoundEventKind.CloakDisengaged], Drain(w).Where(k => k is ClientSoundEventKind.CloakDisengaged or ClientSoundEventKind.CloakEngaged));
    }

    // ── a drone lost ────────────────────────────────────────────────────

    [Theory]
    [InlineData(Ship.PilotTypeMiner, ClientSoundEventKind.MinerLost)]
    [InlineData(Ship.PilotTypeCarrier, ClientSoundEventKind.CarrierLost)]
    [InlineData(Ship.PilotTypeBuilder, ClientSoundEventKind.ConstructorLost)]
    [InlineData(Ship.PilotTypeLayer, ClientSoundEventKind.DroneLost)]
    [InlineData(Ship.PilotTypeWingman, ClientSoundEventKind.DroneLost)]
    public void Our_own_drone_is_said_once_with_its_name(byte pilot, ClientSoundEventKind kind)
    {
        var w = Flying(false);
        w.Apply(new PlayerInfo { ShipId = 40, ISide = 0, CharacterName = "Outpost 40", DtidDrone = 3, PilotType = pilot });
        Drain(w);
        w.Apply(new KillShip { ShipId = 40, IdCredit = -1, BDeathCredit = true });
        var ev = Assert.Single(w.TakeSoundEvents());
        Assert.Equal((kind, (short)40, "Outpost 40"), (ev.Kind, ev.Id, ev.Name));
        Assert.Empty(Drain(w));
    }

    [Fact]
    public void An_enemys_drone_and_a_pilot_are_not_said()
    {
        var w = Flying(false);
        w.Apply(new PlayerInfo { ShipId = 41, ISide = 1, CharacterName = "Miner 41", DtidDrone = 3, PilotType = Ship.PilotTypeMiner });
        w.Apply(new PlayerInfo { ShipId = 42, ISide = 0, CharacterName = "friend", DtidDrone = PlayerInfo.NA, PilotType = PlayerInfo.PilotTypePlayer });
        Drain(w);
        foreach (short id in new short[] { 41, 42, 99 }) w.Apply(new KillShip { ShipId = id, IdCredit = -1, BDeathCredit = true });
        Assert.DoesNotContain(w.TakeSoundEvents(), e => e.Kind is >= ClientSoundEventKind.MinerLost and <= ClientSoundEventKind.DroneLost);
    }

    // ── construction ────────────────────────────────────────────────────

    [Fact]
    public void The_constructions_of_a_sector_are_gathered_without_garbage()
    {
        var w = new ClientWorld();
        for (short i = 0; i < 12; i++)
            w.Apply(new ExportBuildingEffect { Effect = new(0, 50, 100, new Vector3(0, 0, 100), Vector3.Zero, (short)(i < 10 ? 1 : 2), i, 1, 1, 1, 1) });
        var into = new List<BuildingEffectEntity>(32);
        w.GatherBuildingEffects(1, into);
        Assert.Equal(10, into.Count);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 200; frame++) { into.Clear(); w.GatherBuildingEffects(1, into); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        w.Apply(new BuildingEffectDestroyed { AsteroidId = 0 });
        into.Clear(); w.GatherBuildingEffects(1, into);
        Assert.Equal(9, into.Count);
    }
}
