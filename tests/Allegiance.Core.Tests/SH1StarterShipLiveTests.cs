using System;
using System.Linq;
using System.Threading;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using FltBot = global::Allegiance.Bot.Bot;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;

namespace Allegiance.Core.Tests;

/// <summary>SH1 — a joining player sits in a Scout of their own faction, one
/// their home station sells. Before SH1 every faction got hull 13, another
/// faction's Adv Scout, and the loadout screen drew that ship until the player
/// picked their own.</summary>
[Collection("LiveNetwork"), Trait("Requires", "Artwork")]
public sealed class SH1StarterShipLiveTests
{
    private static Srv Boot(short civA, short civB)
    {
        var server = new Srv();
        server.Boot(new Cfg
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork),
            StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new Gm { Name = "SH1", Map = "XXV_simple.igc", Teams = 2, CivIds = [civA, civB], SideNames = ["Alpha", "Bravo"] }],
        });
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;
        return server;
    }

    private static Sector Home(Mission m, Side side) =>
        m.Sectors.First(s => s.StationRuntimes.Any(st => st.SideId == side.Id));

    [SkippableTheory]
    [InlineData(101, 35)]
    [InlineData(1, 3)]
    [InlineData(18, 25)]
    [InlineData(5, 4)]
    [InlineData(201, 2)]
    public void Every_faction_starts_in_a_scout_its_own_station_sells(short civA, short civB)
    {
        Require.Artwork();
        using var server = Boot(civA, civB);
        var m = server.Missions.First();
        foreach (var side in m.Sides.Take(2))
        {
            var home = Home(m, side);
            var station = home.StationRuntimes.First(st => st.SideId == side.Id);
            var hull = Srv.StarterHull(m, home, side.Id);
            Assert.True(TechTreeBitMask.RequiredTechsBuyable(hull.TtbmRequired, station.Type.TtbmLocal, side.Techs),
                $"{side.Civilization.Name}: hull {hull.HullId} '{hull.Name}' is not sold at home");
            Assert.True(hull.GroupId >= 0);
            Assert.Contains("Scout", hull.Name);
            Assert.Equal(0, hull.Price);
        }
    }

    [SkippableFact]
    public void Gigacorp_and_Iron_Coalition_players_are_seated_in_their_own_scouts()
    {
        Require.Artwork();
        using var server = Boot(18, 25);
        using var bot = new FltBot();
        bot.Connect(server.BoundPort, "sh1");
        bot.SendLogonRequest(new LogonRequest
        {
            CharacterName = "sh1", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
            FedsrvVer = LogonRequest.MsgVer, Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1,
            SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 88900000000005101ul, DrmHash = "sh1",
        });
        for (int i = 0; i < 4000 && bot.ShipAssignment is null; i++) { server.TickSim(); Thread.Sleep(1); }
        Assert.NotNull(bot.ShipAssignment);
        var ship = server.Ships.Single().Ship;
        var own = server.Missions.First().Sides.First(s => s.Id == ship.SideId);
        short expected = own.Civilization.Name == "Iron Coalition" ? (short)410 : (short)210;
        Assert.Equal(expected, ship.HullType.HullId);
        Assert.NotNull(ship.StationId);
    }
}
