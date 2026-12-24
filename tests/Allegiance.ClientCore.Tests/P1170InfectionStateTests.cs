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

    /// <summary>P1168b — a pilot who quit while infected and came back is never told to dock.</summary>
    [Fact]
    public void A_brought_back_infection_warns_without_promising_a_cure()
    {
        var w = World();
        void Carry(int level) => w.Apply(new InfectionUpdate
            { ShipId = Me, LevelPercent = (byte)level, HoldPercent = 50, Holding = true, Carried = true, HiveSideId = Hive });
        Carry(70);
        Assert.True(w.Infection.Carried);
        Assert.Equal([InfectionState.CarriedWarning], Warnings(w));
        Assert.False(w.Infection.IsOutdated(InfectionState.CarriedWarning));
        Carry(85);
        Assert.Equal([InfectionState.CarriedCriticalWarning], Warnings(w));
        Assert.True(w.Infection.IsOutdated(InfectionState.CarriedWarning));
        End(w, InfectionReason.ShipChanged);                       // docked: still theirs, so no "cured"
        Assert.Null(Notice(w));
        Assert.False(w.Infection.Carried);
        Assert.True(w.Infection.IsOutdated(InfectionState.CarriedCriticalWarning));
        Infect(w, 60, holding: true);
        Assert.Equal([InfectionState.HoldingWarning], Warnings(w));
    }

    /// <summary>P1189 — a converted pilot under a Cure Lance: the same steps, in words of their own.</summary>
    [Theory]
    [InlineData(false, InfectionState.CureHoldingWarning, InfectionState.CureCriticalWarning)]
    [InlineData(true, InfectionState.CureCarriedWarning, InfectionState.CureCarriedCriticalWarning)]
    public void A_cure_has_its_own_warnings_and_ends_with_the_pilot_at_home(bool carried, string holding, string critical)
    {
        var w = World();
        w.Apply(new JoinSide { ShipId = Me, SideId = Hive });
        void Cure(int level) => w.Apply(new InfectionUpdate { ShipId = Me, LevelPercent = (byte)level, HoldPercent = 50,
            Holding = level >= 50, Carried = carried, Cure = true, HiveSideId = Home });
        Cure(30);
        Assert.True(w.Infection is { Active: true, Cure: true });
        Assert.Empty(Warnings(w));
        Cure(60);
        Assert.Equal([holding], Warnings(w));
        Assert.False(w.Infection.IsOutdated(holding));
        Assert.True(w.Infection.IsOutdated(InfectionState.HoldingWarning) && w.Infection.IsOutdated(InfectionState.CriticalWarning));
        Cure(90);
        Assert.Equal([critical], Warnings(w));
        Assert.True(w.Infection.IsOutdated(holding) && !w.Infection.IsOutdated(critical));
        Assert.Null(Notice(w));
        End(w, InfectionReason.Docked);                            // the hive's own station stops it
        Assert.Equal(InfectionState.CureStoppedNotice, Notice(w));
        Assert.True(w.Infection.IsOutdated(critical));

        Cure(100);
        Assert.Equal([critical], Warnings(w));
        End(w, InfectionReason.Death);
        w.Apply(new JoinSide { ShipId = Me, SideId = Home });
        Assert.Equal(InfectionState.HomeNotice, Notice(w));
        Assert.Null(Notice(w));
        Assert.False(w.Infection.Active || w.Infection.Cure);
        Infect(w, 100, holding: true);                             // and infected again
        Assert.Equal([InfectionState.CriticalWarning], Warnings(w));
        End(w, InfectionReason.Death);
        w.Apply(new JoinSide { ShipId = Me, SideId = Hive });
        Assert.Equal(InfectionState.HiveNotice, Notice(w));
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
