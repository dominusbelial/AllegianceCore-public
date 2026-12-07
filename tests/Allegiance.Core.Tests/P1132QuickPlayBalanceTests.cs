using System.Collections.Concurrent;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1132QuickPlayBalanceTests
{
    private sealed class World : IDisposable
    {
        public readonly Srv Server = new() { SpawnInitialMinersAtBoot = false };
        private readonly ConcurrentQueue<(uint Peer, byte[] Message)> _sent = new();
        private uint _next;
        public World(bool balance = true, int capacity = 32)
        {
            Require.Artwork();
            Server.Boot(new ServerConfig
            {
                ArtPath = TestArtRoot.Value, StaticCore = "PCore001.igc", Port = 0, QuickPlayBalance = balance,
                Games = [new GameConfig { Name = "Quick play", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3],
                    SideNames = ["Alpha", "Bravo"], AutoStart = false, MaxPlayersPerTeam = capacity }],
            });
            Server._testSendCapture = (peer, packet) =>
            {
                foreach (var message in FedPacket.Unpack(packet)) _sent.Enqueue((peer.Value, message));
            };
        }
        public Ship Seat(string name, short side = -1)
        {
            var peer = new ConnectionId(++_next);
            void Send(IFedMessage message) => Server.TestProcessDatagram(peer, FedPacket.Pack([message.Encode()]));
            Send(new LogonRequest { CharacterName = name, FedsrvVer = LogonRequest.MsgVer, CrcFileList = -1, DwCookie = uint.MaxValue });
            var ack = LogonAck.Decode(_sent.Last(p => p.Peer == peer.Value && FedMessageHeader.Read(p.Message).Fmid == LogonAck.Fmid).Message);
            Assert.True(ack.FValidated, ack.CharNameOrFailureReason);
            Send(new PositionReq { SideId = side });
            for (int i = 0; i < 100 && Server.Ships.All(s => s.Ship.Id != ack.ShipID); i++) Server.TickSim();
            return Server.Ships.Single(s => s.Ship.Id == ack.ShipID).Ship;
        }
        public void Dispose() => Server.Dispose();
    }

    [SkippableFact]
    public void One_human_on_zero_seats_the_next_on_one_then_a_tie_on_zero()
    {
        using var world = new World();
        Assert.Equal((short?)0, world.Seat("First").SideId);
        Assert.Equal((short?)1, world.Seat("Second").SideId);
        Assert.Equal((short?)0, world.Seat("Third").SideId);
    }

    [SkippableFact]
    public void Fewest_humans_outranks_bot_population_and_total_breaks_a_human_tie()
    {
        using var world = new World();
        world.Seat("mcp-one", 0); world.Seat("mcp-two", 0);
        Assert.Equal((short?)1, world.Seat("First human").SideId); // 0 humans each; fewer total on 1
        Assert.Equal((short?)0, world.Seat("Second human").SideId); // fewer humans beats 2 bots
        Assert.Equal((short?)1, world.Seat("Third human").SideId); // 1 human each; fewer total on 1
    }

    [SkippableFact]
    public void Full_bot_only_side_is_excluded_even_when_it_has_fewer_humans()
    {
        using var world = new World(capacity: 2);
        world.Seat("mcp-one", 0); world.Seat("mcp-two", 0);
        world.Seat("Human", 1);
        Assert.Equal((short?)1, world.Seat("Quick joiner").SideId);
    }

    [SkippableFact]
    public void Inactive_side_is_excluded_and_explicit_picks_remain_explicit()
    {
        using var world = new World();
        Assert.Equal((short?)1, world.Seat("Explicit", 1).SideId);
        world.Server.Missions[0].Sides.Single(s => s.Id == 0).Active = false;
        Assert.Equal((short?)1, world.Seat("Any side").SideId);
    }

    [SkippableFact]
    public void Npc_ships_break_a_human_tie_without_becoming_human_pilots()
    {
        using var world = new World();
        var mission = world.Server.Missions[0];
        var sector = mission.Sectors.First(s => s.Stations.Any(station => station.SideId == 0));
        var npc = world.Server.SpawnNpcShip(mission, sector, 0, Allegiance.Core.Collision.Vector3.Zero);
        Assert.Equal(Ship.PilotTypeMiner, npc.PilotType);
        Assert.Equal((short?)1, world.Seat("First human").SideId);
        Assert.Equal((short?)0, world.Seat("Second human").SideId);
    }

    [SkippableTheory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Option_off_keeps_native_rank_selection_while_on_counts_humans(bool balance, int expected)
    {
        using var world = new World(balance);
        var ranked = world.Seat("Ranked", 0);
        world.Server.Ships.Single(s => s.Ship == ranked).PlayerScore.Rank = 20;
        world.Seat("Other one", 1); world.Seat("Other two", 1);
        Assert.Equal((short?)expected, world.Seat("Next").SideId);
    }

    [Fact]
    public void Option_is_default_off_and_source_generated_configuration_accepts_it()
    {
        Assert.False(new ServerConfig().QuickPlayBalance);
        // Source-generated production configuration actually accepts the public option.
        string path = Path.Combine(Path.GetTempPath(), "p1132-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{\"quickPlayBalance\":true}");
            Assert.True(ServerConfigLoader.Load(path, []).QuickPlayBalance);
        }
        finally { File.Delete(path); }
    }
}
