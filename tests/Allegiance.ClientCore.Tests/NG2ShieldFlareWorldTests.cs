using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>NG2 — SHIELD_FLARE(222) on the wire and in the client's world.</summary>
public sealed class NG2ShieldFlareWorldTests
{
    private static ServerShipUpdate Pose(short id) => ServerShipUpdate.FromValues(
        id, 0, default, 1u, Vector3.Zero, new Orientation(), Vector3.Zero, new float[3], 1f, 1f, 1f, 1f, 1f, 1f, 1f);

    private static ClientWorld World()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster { SectorId = 1, Ship = Pose(1) });
        world.Apply(new ExportShip { ShipId = 1, HullId = 7, SideId = 0 });
        return world;
    }

    [Fact]
    public void Wire_round_trips_and_rejects_bad_frames()
    {
        var bytes = new ShieldFlare { ShipId = -3, ClusterId = 9, Offset = new(1.5f, -2.25f, 300f) }.Encode();
        Assert.Equal(20, bytes.Length);
        Assert.Equal(((ushort)20, (ushort)222), (FedMessageHeader.Read(bytes).CbMsg, FedMessageHeader.Read(bytes).Fmid));
        var back = ShieldFlare.Decode(bytes);
        Assert.Equal(((short)-3, (short)9, new Vector3(1.5f, -2.25f, 300f)), (back.ShipId, back.ClusterId, back.Offset));
        Assert.Throws<ArgumentException>(() => ShieldFlare.Decode(bytes.AsSpan(0, 19)));
        Assert.Throws<ArgumentException>(() => ShieldFlare.Decode(new VictimDamaged().Encode().Concat(new byte[8]).ToArray()));
    }

    [Fact]
    public void Flare_is_kept_for_a_known_ship_with_its_hull_and_drained_once()
    {
        var world = World();
        world.Apply(new ShieldFlare { ShipId = 1, ClusterId = 1, Offset = new(0, 0, 5) });
        world.Apply(new ShieldFlare { ShipId = 2, ClusterId = 1, Offset = new(0, 0, 5) });   // never exported to us
        Assert.Equal(new ShieldFlareEntity(1, 1, 7, new(0, 0, 5)), Assert.Single(world.TakeNewShieldFlares()));
        Assert.Empty(world.TakeNewShieldFlares());
    }

    [Fact]
    public void Absorbed_gun_hit_keeps_its_sound_and_is_not_a_flare()
    {
        var world = World();
        world.Apply(new ProjectileHullHit { TargetId = 1, ClusterId = 1, AbsorbedByShield = true });
        Assert.Empty(world.TakeNewShieldFlares());
        Assert.True(Assert.Single(world.TakeHitSoundEvents()).AbsorbedByShield);
    }

    [Fact]
    public void Pending_flares_are_bounded_and_cleared_on_a_sector_change()
    {
        var world = World();
        for (int i = 0; i < 300; i++) world.Apply(new ShieldFlare { ShipId = 1, ClusterId = 1, Offset = new(i, 0, 0) });
        var kept = world.TakeNewShieldFlares();
        Assert.Equal((256, 299f), (kept.Count, kept[^1].Offset.X));
        world.Apply(new ShieldFlare { ShipId = 1, ClusterId = 1 });
        world.Apply(new SetCluster { SectorId = 2, Ship = Pose(1) });
        Assert.Empty(world.TakeNewShieldFlares());
    }
}
