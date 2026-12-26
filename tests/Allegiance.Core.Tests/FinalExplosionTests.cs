using System.Reflection;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using Ls = global::Allegiance.Server.LiveSettingsConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

public partial class MissionRotationLiveTests
{
    /// <summary>The last base falls: with a wait the battle runs on and the result is fixed; without one it comes at once, as native.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(0, false)]
    [InlineData(6, false)]
    [InlineData(0, true)]
    [InlineData(6, true)]
    public void The_result_waits_for_the_last_base_to_explode(double seconds, bool conquest)
    {
        Require.Artwork();
        var config = Config();
        config.LiveSettings = new Ls { FinalExplosionSeconds = seconds };
        using var server = new Srv();
        server.Boot(config);
        using var a = new FltBot();
        using var b = new FltBot();
        var mission = server.Missions[0];
        short winner = mission.Sides[0].Id, loser = mission.Sides[1].Id;
        short aId = Seat(server, a, "FEA");
        Assert.True(server.TryJoinSide(ShipOf(server, aId), winner));
        short bId = Seat(server, b, "FEB");
        Assert.True(server.TryJoinSide(ShipOf(server, bId), loser));
        if (conquest) mission.Goals.ConquestPercentage = 100;
        mission.Stage = MissionStage.Started;
        Flush(server);
        a.ResetGameOvers(); b.ResetGameOvers();

        var bases = mission.Sectors.SelectMany(s => s.StationRuntimes).Where(s => s.SideId == loser).ToArray();
        Assert.NotEmpty(bases);
        foreach (var fallen in bases) DestroyStationForTest(mission.Sectors.First(s => s.StationRuntimes.Contains(fallen)), fallen.StationId);
        double at = server.SimNow;
        mission.NotifyStationVictory(bases[^1], ShipOf(server, aId));            // the order of Sector's own station death
        mission.Site.SideLostRestartStation(mission, loser);

        if (seconds > 0)
        {
            // A beaten pilot who dies now has no base to return to, and an agreed draw comes too late.
            var beaten = ShipOf(server, bId);
            beaten.ReceiveDamage(0, 1_000_000, server.SimNow, beaten.Position, beaten.Position, null);
            typeof(Srv).GetMethod("DeclareDraw", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(server, [mission]);
            PumpUntil(server, () => server.SimNow >= at + seconds - 0.5, 4000);
            Assert.Same(mission, server.Missions[0]);
            Assert.Equal(MissionStage.Started, mission.Stage);
            Assert.True(mission.Sides[1].Active);
            Assert.Empty(a.GameOvers);
            Assert.Empty(b.GameOvers);
        }
        PumpUntil(server, () => a.GameOvers.Count > 0 && b.GameOvers.Count > 0, 2000);
        Assert.Equal(winner, Assert.Single(a.GameOvers).SideWinner);
        Assert.Equal(winner, Assert.Single(b.GameOvers).SideWinner);
        Assert.InRange(server.SimNow - at, seconds, seconds + 3);
        Assert.NotSame(mission, server.Missions[0]);
        // Both pilots, also the one without a ship, are taken into the next match.
        PumpUntil(server, () => server.Ships.Count == 2 && server.Ships.All(s => ReferenceEquals(s.Ship.Mission, server.Missions[0])), 2000);
        Assert.Equal(2, server.Ships.Count(s => ReferenceEquals(s.Ship.Mission, server.Missions[0])));
        PumpUntil(server, () => false, 200);
        Assert.Single(a.GameOvers);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(31)]
    [InlineData(double.NaN)]
    public void A_wait_outside_0_to_30_seconds_is_refused(double seconds)
    {
        var config = Config();
        config.LiveSettings = new Ls { FinalExplosionSeconds = seconds };
        using var server = new Srv();
        Assert.ThrowsAny<Exception>(() => server.Boot(config));
    }
}
