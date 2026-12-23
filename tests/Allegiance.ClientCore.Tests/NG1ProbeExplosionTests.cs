using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>NG1 — a destroyed or expired probe explodes as <c>c_etProbe</c>
/// (<c>probeigc.cpp:242</c>) for clients that know it
/// (<c>clintlib/appmsg.cpp:1761-1773</c>).</summary>
[Collection("LiveNetwork")]
public sealed class NG1ProbeExplosionTests
{
    private static ClientWorld WorldWithProbe(bool inGame = true)
    {
        var world = new ClientWorld { NowSeconds = () => 42.0 };
        if (inGame) world.Apply(new EnterGame());
        world.Apply(new ExportProbe
        {
            Probe = new DataProbeExport(P0: new Vector3(1f, 2f, 3f), Time0: 12u, ProbeId: 7, ExportF: true, ProbetypeId: 901,
                SideId: 2, ClusterId: 3, ShipId: 5, OtTarget: -1, OidTarget: -1, CreateNow: true),
        });
        return world;
    }

    [Fact]
    public void Known_probe_explodes_once_where_it_stood()
    {
        var world = WorldWithProbe();
        world.Apply(new ProbeDestroyed { ClusterId = 3, ProbeId = 7 });
        world.Apply(new ProbeDestroyed { ClusterId = 3, ProbeId = 7 });   // a repeat has nothing left to explode
        var blast = Assert.Single(world.Explosions);
        Assert.Equal((ExplosionType.SmallShip, (short)3, new Vector3(1f, 2f, 3f)), (blast.Type, blast.ClusterId, blast.Position));
        Assert.Single(world.TakeExplosionSoundEvents());
        Assert.Empty(world.Probes);
    }

    [Theory]
    [InlineData(3, 8, true)]     // never saw that probe
    [InlineData(4, 7, true)]     // not in that sector (appmsg.cpp:1767-1769)
    [InlineData(3, 7, false)]    // not in game (appmsg.cpp:1763)
    public void Unknown_probe_does_not_explode(int cluster, int id, bool inGame)
    {
        var world = WorldWithProbe(inGame);
        world.Apply(new ProbeDestroyed { ClusterId = (short)cluster, ProbeId = (short)id });
        Assert.Empty(world.Explosions);
        Assert.Empty(world.TakeExplosionSoundEvents());
    }

    [Fact]
    public void Only_a_missiles_own_blast_is_left_to_the_missile_sound()
    {
        var world = WorldWithProbe();
        var at = new Vector3(10f, 0f, 0f);
        world.Apply(new MissileDestroyed { ClusterId = 3, MissileId = 1, Position = at });
        world.Apply(new ExplosionEvent { Type = ExplosionType.Missile, ClusterId = 3, Position = at, Scale = 5f });
        world.Apply(new ExplosionEvent { Type = ExplosionType.Missile, ClusterId = 3, Position = at, Scale = 120f });
        world.Apply(new ExplosionEvent { Type = ExplosionType.SmallShip, ClusterId = 3, Position = at, Scale = 5f });
        Assert.Equal([false, true, false], world.TakeExplosionSoundEvents().Select(e => e.BlastRound));
    }

    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData("shot")]
    [InlineData("expired")]
    public void Live_probe_explodes_in_the_owners_world(string how)
    {
        Require.Artwork();
        using var server = new Srv();
        server.ShipSpawner = (core, mission, id) =>
        {
            var hull = core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter));
            var ship = new Ship(id, hull, new Vector3(750f, 760f, 940f), Vector3.Zero, Orientation.Identity) { SideId = mission.Sides[0].Id };
            mission.PlaceShip(ship, mission.Sectors[0]);
            return (ship, mission.Sectors[0]);
        };
        server.Boot(new global::Allegiance.Server.ServerConfig
        {
            ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork), StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            SideSelectAutoSeatSeconds = 30,   // this peer never sends POSITIONREQ
            Games = [new() { Name = "NG1 probe", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] }],
        });
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;
        using var session = new ConnectionSession();
        session.Connect(server.BoundPort, "NG1PROBE");
        session.SendLogonRequest(new LogonRequest
        {
            CharacterName = "NG1PROBE", ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
            FedsrvVer = LogonRequest.MsgVer, Time = 1u, DwCookie = uint.MaxValue, CrcFileList = -1,
            SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = 99500000000000001ul, DrmHash = "ng1",
        });
        bool Pump(Func<bool> done, int max)
        {
            for (int n = 0; n < max; n++) { lock (session.Gate) if (done()) return true; server.TickSim(); Thread.Sleep(1); }
            return false;
        }
        var world = session.World;
        Assert.True(Pump(() => world.MyShipId is not null && world.InGame && world.MissionCore is not null, 4000),
            $"must be seated in the game: ship {world.MyShipId}, inGame {world.InGame}, core {world.MissionCore is not null}, {world.JoinError}");
        var owner = server.Ships.First(s => s.Ship.Id == world.MyShipId).Ship;
        var type = owner.Mission!.Core.ProbeTypes.Values.First(p => p.Radius > 0f) with { Lifespan = how == "expired" ? 1f : 600f };
        var probe = owner.DeployProbe(type, owner.Mission.LastUpdate)!;
        Assert.True(Pump(() => world.Probes.ContainsKey(probe.Id), 2000), "the owner must see its probe");
        if (how == "shot") probe.ReceiveDamage(0, 1e9f, owner.Mission.LastUpdate, probe.Position, Vector3.Zero, null);
        Assert.True(Pump(() => world.Explosions.Count > 0, 2000), "no explosion");
        Pump(() => false, 40);
        lock (session.Gate)
        {
            var blast = Assert.Single(world.Explosions);
            Assert.Equal((ExplosionType.SmallShip, probe.OwnerSector.Id, probe.Position), (blast.Type, blast.ClusterId, blast.Position));
            Assert.Equal(type.Radius, Assert.Single(world.TakeExplosionSoundEvents()).Scale);   // GetRadius(), probeigc.cpp:242
        }
    }
}
