using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1170 — what the client makes of INFECTION_UPDATE (223): the reading, the two warnings, and the
/// one line about the hive.</summary>
public sealed class P1170InfectionStateTests
{
    private const short Me = 7, Home = 0, Hive = 1;

    private static ClientWorld World()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster { Ship = P640CommandingReceiveTests.Pose(Me), SectorId = 1 });
        world.Apply(new JoinSide { ShipId = Me, SideId = Home });
        world.TakeFeedbackLines();
        Assert.Equal((Me, Home), (world.MyShipId, world.MySideId));
        return world;
    }

    private static void Infect(ClientWorld w, int level, bool holding = false, short ship = Me) => w.Apply(new InfectionUpdate
        { ShipId = ship, LevelPercent = (byte)level, HoldPercent = 50, Holding = holding, HiveSideId = Hive });
    private static void End(ClientWorld w, InfectionReason why) => w.Apply(new InfectionUpdate { ShipId = Me, Reason = why });
    private static string[] Warnings(ClientWorld w) => [.. w.TakeFeedbackLines().Select(l => { Assert.True(l.IsCritical); return l.Text; })];
    private static string? Notice(ClientWorld w, bool running = true) => w.Infection.TakeNotice(w.MySideId, running);

    [Fact]
    public void Each_threshold_warns_once_and_a_new_infection_warns_again()
    {
        var w = World();
        for (int round = 0; round < 2; round++)
        {
            Infect(w, 30);
            Assert.Empty(Warnings(w));
            Infect(w, 50, holding: true);
            Infect(w, 62, holding: true);
            Assert.Equal([InfectionState.HoldingWarning], Warnings(w));
            Infect(w, 80, holding: true);
            Infect(w, 95, holding: true);
            Assert.Equal([InfectionState.CriticalWarning], Warnings(w));
            Assert.Equal((95, 50, true), (w.Infection.Percent, w.Infection.HoldPercent, w.Infection.Holding));
            End(w, InfectionReason.Docked);
            Assert.False(w.Infection.Active);
        }
        Infect(w, 85, holding: true);                              // past both in one step: only the urgent one
        Infect(w, 86, holding: true);
        Assert.Equal([InfectionState.CriticalWarning], Warnings(w));
    }

    [Fact]
    public void An_outdated_warning_leaves_the_screen()
    {
        var w = World();
        bool[] Outdated() => [w.Infection.IsOutdated(InfectionState.HoldingWarning), w.Infection.IsOutdated(InfectionState.CriticalWarning),
            w.Infection.IsOutdated("Hull breach")];
        Infect(w, 79, holding: true);
        Assert.Equal([false, false, false], Outdated());
        Infect(w, 80, holding: true);                              // the urgent line takes the first one's place
        Assert.Equal([true, false, false], Outdated());
        End(w, InfectionReason.Docked);
        Assert.Equal([true, true, false], Outdated());
    }

    [Theory]
    [InlineData(InfectionReason.Docked, InfectionState.CuredNotice)]
    [InlineData(InfectionReason.Death, null)]
    [InlineData(InfectionReason.Faded, null)]
    [InlineData(InfectionReason.ShipChanged, null)]
    [InlineData(InfectionReason.MatchOver, null)]
    [InlineData((InfectionReason)99, null)]
    public void Every_end_clears_the_gauge_and_only_a_cure_is_announced(InfectionReason why, string? notice)
    {
        var w = World();
        Infect(w, 70, holding: true);
        End(w, why);
        Assert.False(w.Infection.Active);
        Assert.Equal(notice, Notice(w));
        Assert.Null(Notice(w));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Joining_the_hive_is_announced_once_whichever_message_comes_first(bool sideFirst)
    {
        var w = World();
        Infect(w, 100, holding: true);
        Assert.Null(Notice(w));
        if (!sideFirst) End(w, InfectionReason.Death);
        w.Apply(new JoinSide { ShipId = Me, SideId = Hive });
        if (sideFirst) End(w, InfectionReason.Death);
        Assert.Equal(InfectionState.HiveNotice, Notice(w));
        Assert.False(w.Infection.Active);
        End(w, InfectionReason.Death);
        Assert.Null(Notice(w));
    }

    [Fact]
    public void Another_side_a_cured_pilot_or_a_finished_match_is_not_the_hive()
    {
        var w = World();
        Infect(w, 100, holding: true);
        w.Apply(new JoinSide { ShipId = Me, SideId = 2 });
        Assert.Null(Notice(w));

        w = World();
        Infect(w, 60, holding: true);
        End(w, InfectionReason.Docked);
        Notice(w);
        w.Apply(new JoinSide { ShipId = Me, SideId = Hive });
        Assert.Null(Notice(w));

        w = World();
        Infect(w, 60, holding: true);
        Assert.Null(Notice(w, running: false));
        w.Apply(new JoinSide { ShipId = Me, SideId = Hive });
        Assert.Null(Notice(w));
    }

    [Fact]
    public void A_reading_for_another_ship_is_ignored_and_a_new_match_starts_clean()
    {
        var w = World();
        Infect(w, 60, holding: true, ship: 8);
        Assert.False(w.Infection.Active);
        Infect(w, 60, holding: true);
        w.BeginNextMission();
        Assert.False(w.Infection.Active);
        w = World();
        Infect(w, 60, holding: true);
        w.Reset();
        Assert.False(w.Infection.Active);
    }
}
