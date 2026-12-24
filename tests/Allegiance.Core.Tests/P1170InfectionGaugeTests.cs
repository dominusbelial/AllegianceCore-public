using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using World = Allegiance.Core.Tests.P1166InfectionMeterTests.World;

namespace Allegiance.Core.Tests;

/// <summary>P1170 — INFECTION_UPDATE (223): its bytes, and whom the server tells what, and when.</summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1170InfectionGaugeTests
{
    private static List<InfectionUpdate> Told(World w, int conn) => [.. w.SentTo(conn, InfectionUpdate.Fmid).Select(m => InfectionUpdate.Decode(m))];

    [Fact]
    public void Message_is_twelve_bytes_and_survives_the_round_trip()
    {
        var bytes = new InfectionUpdate { ShipId = -3, LevelPercent = 62, HoldPercent = 50, HiveSideId = 1, Holding = true }.Encode();
        Assert.Equal("0C00DF00FDFF3E3201000100", Convert.ToHexString(bytes));
        var back = InfectionUpdate.Decode(bytes);
        Assert.Equal(((short)-3, (byte)62, (byte)50, (short)1, true, InfectionReason.Infected),
            (back.ShipId, back.LevelPercent, back.HoldPercent, back.HiveSideId, back.Holding, back.Reason));
        bytes = new InfectionUpdate { ShipId = -3, LevelPercent = 62, HoldPercent = 50, HiveSideId = 1, Holding = true, Carried = true }.Encode();
        Assert.Equal("0C00DF00FDFF3E3201000300", Convert.ToHexString(bytes));          // P1168b: a second flag, no new bytes
        Assert.True(InfectionUpdate.Decode(bytes) is { Holding: true, Carried: true });
        Assert.False(back.Carried);
        bytes = new InfectionUpdate { ShipId = -3, LevelPercent = 62, HoldPercent = 50, HiveSideId = 0, Holding = true, Cure = true }.Encode();
        Assert.Equal("0C00DF00FDFF3E3200000500", Convert.ToHexString(bytes));          // P1189: a third one
        Assert.True(InfectionUpdate.Decode(bytes) is { Holding: true, Carried: false, Cure: true });
        Assert.False(back.Cure);
        Assert.Throws<ArgumentException>(() => InfectionUpdate.Decode(bytes.AsSpan(0, 11)));
        Assert.Throws<ArgumentException>(() => InfectionUpdate.Decode(new ShieldFlare().Encode().AsSpan(0, 12)));
        Assert.Equal("INFECTION_UPDATE", FedMessageCatalog.Name(InfectionUpdate.Fmid));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.001, 1)]
    [InlineData(0.49999, 50)]
    [InlineData(0.496, 49)]
    [InlineData(0.99999, 99)]
    [InlineData(1, 100)]
    public void Percent_is_never_zero_while_infected_and_a_hundred_only_when_full(double level, int percent) =>
        Assert.Equal(percent, InfectionUpdate.Percent(level));

    [SkippableFact]
    public void Only_the_infected_pilot_is_told_and_at_most_five_times_a_second()
    {
        using var w = new World(World.On);
        var (human, hive, _) = w.Fight();
        Assert.Empty(Told(w, 1));
        for (int i = 0; i < 20; i++) { w.Hit(human, hive, 0.01f); w.Tick(); }   // one second, changing every tick
        var told = Told(w, 1);
        Assert.InRange(told.Count, 5, 6);
        Assert.Equal(2, told[0].LevelPercent);                    // at once, not after a wait
        Assert.True(told.Zip(told.Skip(1)).All(p => p.First.LevelPercent < p.Second.LevelPercent));
        Assert.All(told, m => Assert.Equal((human.Id, (byte)50, (short)1, InfectionReason.Infected), (m.ShipId, m.HoldPercent, m.HiveSideId, m.Reason)));
        Assert.Empty(Told(w, 2));
        Assert.Empty(Told(w, 3));

        w.Hit(human, hive, 0.1f);
        w.Tick(10);
        var last = Told(w, 1)[^1];
        Assert.Equal((60, true), (last.LevelPercent, last.Holding));
        int count = Told(w, 1).Count;
        w.Tick(200);                                              // it holds: nothing new to say
        Assert.Equal(count, Told(w, 1).Count);
    }

    [SkippableFact]
    public void Fading_is_reported_down_to_nothing()
    {
        using var w = new World(new ZombieModeConfig { Enabled = true, FadeDelaySeconds = 0.5, FadeSeconds = 5 });
        var (human, hive, _) = w.Fight();
        w.Hit(human, hive, 0.1f);
        w.Tick(60);
        var told = Told(w, 1);
        Assert.Equal((0, InfectionReason.Faded), (told[^1].LevelPercent, told[^1].Reason));
        Assert.Single(told, m => m.Reason != InfectionReason.Infected);
        Assert.InRange(told.Count, 4, 9);
        Assert.All(told, m => Assert.False(m.Holding));
    }

    [SkippableFact]
    public void Cure_death_another_hull_and_the_end_of_the_match_each_say_why()
    {
        using var w = new World(World.On);
        var (human, hive, _) = w.Fight();
        var sector = human.Sector!;
        InfectionReason Ends(Action how)
        {
            w.Hit(human, hive, 0.3f);
            w.Tick(5);
            Assert.Equal(InfectionReason.Infected, Told(w, 1)[^1].Reason);
            int before = Told(w, 1).Count;
            how();
            w.Tick(3);
            var end = Assert.Single(Told(w, 1).Skip(before));
            Assert.Equal((0, (short)-1, false), (end.LevelPercent, end.HiveSideId, end.Holding));
            return end.Reason;
        }
        var home = w.Mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId == 0);
        Assert.Equal(InfectionReason.Docked, Ends(() => w.Mission.Site.DockWithStationEvent(human, new DockStation(home))));
        w.Launch(human, sector, new Vector3(4000, 3000, 3000));
        Assert.Equal(InfectionReason.Death, Ends(() => w.Hit(human, hive, 5f, part: (short)(w.Lance + 1))));
        w.Launch(human, sector, new Vector3(4000, 3000, 3000));
        Assert.Equal(InfectionReason.ShipChanged, Ends(() =>
            human.ChangeHull(w.Mission.Core.HullTypes.Values.First(h => h.HullId != human.HullType.HullId))));
        w.Launch(human, sector, new Vector3(4000, 3000, 3000));
        Assert.Equal(InfectionReason.MatchOver, Ends(() =>
            typeof(Allegiance.Server.Server).GetMethod("DeclareGameOver", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(w.Server, [w.Mission, (short)1, "test"])));
    }

    [SkippableFact]
    public void A_full_meter_is_told_before_the_side_change_and_ends_as_a_death()
    {
        using var w = new World(World.On);
        var (human, hive, _) = w.Fight();
        w.Hit(human, hive, 0.6f);
        w.Tick();
        w.Tick();
        Assert.Single(w.Full);
        // A death, never a cure, although P1168 docks the pilot in the same tick.
        Assert.Equal([InfectionReason.Infected, InfectionReason.Death], Told(w, 1).Select(m => m.Reason));
        var full = Told(w, 1)[0];
        Assert.Equal((100, (short)1), (full.LevelPercent, full.HiveSideId));
        var order = w.Wire.Where(p => p.Conn == 1).SelectMany(p => FedPacket.Unpack(Convert.FromHexString(p.Hex)))
            .Select(m => (FedMessageHeader.Read(m).Fmid, Bytes: m)).ToList();
        int told = order.FindIndex(m => m.Fmid == InfectionUpdate.Fmid);
        int joined = order.FindIndex(m => m.Fmid == JoinSide.Fmid && JoinSide.Decode(m.Bytes) is { SideId: 1 } j && j.ShipId == human.Id);
        Assert.True(told >= 0 && joined > told, $"told at {told}, joined at {joined}");
    }

    [SkippableFact]
    public void Nothing_is_sent_with_the_flag_off()
    {
        using var w = new World(new ZombieModeConfig());
        var (human, hive, _) = w.Fight();
        w.Hit(human, hive, 0.4f);
        w.Tick(40);
        for (int conn = 1; conn <= 3; conn++) Assert.Empty(Told(w, conn));
    }
}
