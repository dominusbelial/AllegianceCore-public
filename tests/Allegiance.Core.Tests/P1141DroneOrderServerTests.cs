using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1141 — drone-order parity, the server command path (root cause, D-02, D-04,
/// D-07, D-08, D-10, D-15). Every test drives the REAL production dispatcher
/// (<c>TestProcessDatagram</c>) with the bytes a remote peer would send — the
/// same harness shape as P1032's constructor-oracle world — so the assertions
/// are about what the server does with a real CHATMESSAGE / ORDER_CHANGE, not
/// about a private helper.
/// </summary>
[Trait("Requires", "Artwork")]
[Collection("LiveNetwork")]
public sealed class P1141DroneOrderServerTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private sealed class World : IDisposable
    {
        public readonly Srv Server = new();
        public readonly ServerHost Host = new();
        public readonly ServerConfig Config = new()
        {
            StaticCore = "PCore001.igc",
            Games = [new GameConfig { MaxTeamImbalance = 0x7fff, MinimumPlayersPerTeam = 1 }, new GameConfig()],
        };
        public readonly Mission Mission;
        public readonly StaticCore Core;
        public readonly Sector Home, Remote;
        public readonly Ship Commander, Mate, Enemy;
        public readonly Asteroid HomeRock, RemoteRock, DecoyRock;
        public readonly DataStationTypeIGC StationType;
        public readonly List<(ConnectionId Peer, byte[] Msg)> Sent = [];
        public readonly ConnectionId A = new(1), B = new(2), D = new(3), C = new(4);

        public World()
        {
            Require.Artwork();
            Core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "PCore001.igc")));
            var map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(TestArtRoot.Value, "XXV_simple.igc")));
            Mission = Mission.Assemble(Core, map, [new SideSpec(0, "Alpha", 1), new SideSpec(1, "Bravo", 3)], Host);
            Mission.Stage = MissionStage.Started;
            Host.Transport = new TcpTransport(Host);
            typeof(TcpTransport).GetField("_isHost", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(Host.Transport, true);
            Set("_host", Host);
            Set("_config", Config);
            Set("_missions", new List<Mission> { Mission });
            Home = Mission.Sectors[0];
            Remote = Mission.Sectors[1];
            StationType = Core.StationTypes.Values.First(s =>
                s.ClassId == 0 && (s.AabmBuild & DataAsteroidIGC.AabmBuildable) != 0);

            HomeRock = new Asteroid(MkAsteroid(7101, new Vector3(300f, 0f, 0f), (short)Home.Id, (short)(DataAsteroidIGC.AabmMineHe3 | StationType.AabmBuild)));
            RemoteRock = new Asteroid(MkAsteroid(7102, new Vector3(300f, 0f, 0f), (short)Remote.Id, (short)(DataAsteroidIGC.AabmMineHe3 | StationType.AabmBuild)));
            DecoyRock = new Asteroid(MkAsteroid(7104, new Vector3(40000f, 2000f, 0f), (short)Home.Id, StationType.AabmBuild));
            Mission.PlaceAsteroid(HomeRock, Home);
            Mission.PlaceAsteroid(RemoteRock, Remote);
            Mission.PlaceAsteroid(DecoyRock, Home);

            var hull = Core.HullTypes.Values.OrderByDescending(h => h.ScannerRange).First();
            Commander = Place(100, 0, Home, hull);
            Mate = Place(101, 0, Home, hull);
            Enemy = Place(103, 1, Remote, hull);
            Mission.MissionOwnerSideId = 0;
            Mission.Sides[0].LeaderShipId = Commander.Id;
            Mission.Sides[1].LeaderShipId = Enemy.Id;

            Server.TestSeedPeers([(A, Commander, Home), (B, Mate, Home), (C, Enemy, Remote)]);
            Server._testSendCapture = (c, p) => Sent.AddRange(FedPacket.Unpack(p).Select(m => (c, m)));
            Set("_simNow", 10d);
        }

        private Ship Place(short id, short side, Sector sector, DataHullTypeIGC hull)
        {
            var ship = new Ship(id, hull, new Vector3(5000f + id, 5000f, 5000f), Vector3.Zero, Orientation.Identity) { SideId = side };
            Mission.PlaceShip(ship, sector);
            ship.InitClock(10);
            return ship;
        }

        public void Set(string field, object value) =>
            typeof(Srv).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(Server, value);

        public void Route(ConnectionId from, IFedMessage message) =>
            Server.TestProcessDatagram(from, FedPacket.Pack([message.Encode()]));

        public void ResetCapture() => Sent.Clear();

        public List<ChatMessage> ChatsTo(ConnectionId peer) => Sent
            .Where(s => s.Peer == peer && FedMessageHeader.Read(s.Msg).Fmid == ChatMessage.Fmid)
            .Select(s => ChatMessage.Decode(s.Msg))
            .ToList();

        public ChatMessage Chat(Ship commandee, short cid, IgcObjectType ot, short oid,
            ChatTarget target = ChatTarget.Individual, short recipient = -1) => new()
        {
            ChatTarget = (int)target,
            OidRecipient = recipient >= 0 ? recipient : commandee.Id,
            CommandID = cid,
            OtTarget = (short)ot,
            OidTarget = oid,
            Message = "",
        };

        public Side EnemySide => Mission.Sides.Single(s => s.Id == 1);

        public Ship Drone(byte pilotType, short side = 0, Sector? sector = null) =>
            Server.SpawnNpcShip(Mission, sector ?? Home, side, new Vector3(700f, 0f, 0f),
                Core.DroneTypes.First(kv => kv.Value.PilotType == pilotType).Key);

        public Asteroid MineRock() => HomeRock;

        /// <summary>A ship on a specific hull (capability-driven tests: carriers,
        /// land-on-carrier fighters, scanners).</summary>
        public Ship ShipAt(short id, short side, DataHullTypeIGC hull, Vector3 position, byte pilotType)
        {
            var ship = new Ship(id, hull, position, Vector3.Zero, Orientation.Identity)
            { SideId = side, IsNpc = true, PilotType = pilotType };
            Mission.PlaceShip(ship, Home);
            ship.InitClock(10);
            return ship;
        }

        public void Dispose()
        {
            Host.Transport!.Shutdown();
            Server.Dispose();
        }

        private static DataAsteroidIGC MkAsteroid(short id, Vector3 pos, short sectorId, short caps) =>
            new(1, [pos.X, pos.Y, pos.Z], [0, 1, 0], [1, 0, 0], [0, 0, 0, 1], 1000, 1000, caps,
                id, 1000, 60, "roid.mdl", "", "", sectorId, $"rock {id}", 0);
    }

    // ── Root cause + D-02 ────────────────────────────────────────────────────

    /// <summary>⭐ Root cause — native <c>CommandToDrone</c> writes
    /// <c>SetCommand(c_cmdAccepted, pmodel, cid)</c> for EVERY accepted order
    /// (FedSrv.CPP:3281-3283), which cascades current+plan (shipIGC.h:770-773)
    /// and re-translates the plan (ResetWaypoint). The port only did that in
    /// training, so a multiplayer drone kept a stale accepted slot AND its old
    /// execution goal: here the pre-existing GotoWaypoint must not survive the
    /// new mine order (D-02).</summary>
    [SkippableFact]
    public void Multiplayer_mine_order_fills_the_accepted_slot_and_drops_the_old_goto()
    {
        using var w = new World();
        var miner = w.Drone(Ship.PilotTypeMiner);
        miner.SetGoto(new GotoOrder(GotoKind.Waypoint, w.Home.Id, new Vector3(900f, 0f, 0f)));
        Assert.NotNull(miner.GotoWaypoint);                          // standing order: fly to a waypoint

        w.Route(w.A, w.Chat(miner, OrderChange.CidMine, IgcObjectType.Asteroid, w.HomeRock.Data.AsteroidId));

        Assert.Equal(OrderChange.CidMine, miner.AcceptedShipCommandId);
        Assert.NotNull(miner.AcceptedShipTarget);                    // the native accepted slot is filled
        Assert.Equal(OrderChange.CidMine, miner.CurrentCommandId);   // ... and cascaded into current
        Assert.Equal(IgcObjectType.Asteroid, miner.AcceptedShipWireType);
        Assert.Equal(w.HomeRock.Data.AsteroidId, miner.AcceptedShipWireId);
        Assert.Null(miner.GotoWaypoint);                             // D-02: the old goto did not survive
        Assert.Same(w.HomeRock, miner.MiningAsteroidTarget);
        Assert.Equal("Affirmative.", Assert.Single(w.ChatsTo(w.A)).Message);
        Console.WriteLine($"P1141-RC: miner {miner.Id} accepted cidMine on rock {w.HomeRock.Data.AsteroidId}, old goto dropped");
    }

    /// <summary>D-02 — a defend order replaces the execution goal the same way
    /// (the plan translation clears every other NPC goal slot).</summary>
    [SkippableFact]
    public void Multiplayer_defend_order_drops_the_old_goto()
    {
        using var w = new World();
        var wing = w.Drone(Ship.PilotTypeWingman);
        var charge = w.Commander;
        wing.SetGoto(new GotoOrder(GotoKind.Waypoint, w.Home.Id, new Vector3(900f, 0f, 0f)));

        w.Route(w.A, w.Chat(wing, OrderChange.CidDefend, IgcObjectType.Ship, charge.Id));

        Assert.Equal(OrderChange.CidDefend, wing.AcceptedShipCommandId);
        Assert.Same(charge, wing.AcceptedShipTarget);
        Assert.Null(wing.GotoWaypoint);
        Assert.Same(charge, wing.DefendTarget);
        Console.WriteLine($"P1141-D02: wingman {wing.Id} defend order cleared the old goto and named charge {charge.Id}");
    }

    // ── D-04: attack orders on a station target ─────────────────────────────

    /// <summary>D-04 — native <c>c_cidAttack</c> takes any model target, stations
    /// included (shipIGC.h:1638-1647 excludes only warp/treasure/friendly; the
    /// plan translation attacks OT_station models, shipIGC.cpp:2463-2678). The
    /// old port armed only ship targets, so a legal station order was dropped
    /// with "no matching port sim arm".</summary>
    [SkippableFact]
    public void Multiplayer_attack_order_on_an_enemy_station_arms_the_plan()
    {
        using var w = new World();
        var wing = w.Drone(Ship.PilotTypeWingman);
        var data = DataStationIGC.Decode(new byte[DataStationIGC.Size]) with
        {
            StationId = 31000, StationTypeId = w.StationType.StationTypeId, ClusterId = w.Home.Id,
            SideId = 1, Position = [500, 0, 0], Name = "Enemy outpost",
        };
        var station = new Station(data, w.StationType);
        w.Mission.PlaceStation(station, w.Home);

        w.Route(w.A, w.Chat(wing, OrderChange.CidAttack, IgcObjectType.Station, station.StationId));

        var target = Assert.IsType<EquipmentTarget>(wing.CommandTarget);
        Assert.Same(station, target.Body);
        Assert.Equal(OrderChange.CidAttack, wing.AcceptedShipCommandId);
        Assert.Equal("Affirmative.", Assert.Single(w.ChatsTo(w.A)).Message);
        Console.WriteLine($"P1141-D04: wingman {wing.Id} armed an attack on enemy station {station.StationId}");
    }

    // ── D-07: the recipient's own LegalCommand gates a queued group order ────

    /// <summary>D-07 — native runs the RECEIVING ship's <c>LegalCommand</c> before
    /// it queues an order chat (WinTrek/trekigc.cpp:4862-4864). A real player can
    /// never execute <c>c_cidMine</c> (LegalCommand Mine is Miner-only,
    /// shipIGC.h:1711), so the group order must not be queued on the teammate.
    /// The legal attack order on the enemy ship still queues (control).</summary>
    [SkippableFact]
    public void Group_mine_order_is_not_queued_on_a_player_recipient()
    {
        using var w = new World();
        w.Route(w.A, w.Chat(w.Mate, OrderChange.CidMine, IgcObjectType.Asteroid, w.HomeRock.Data.AsteroidId,
            ChatTarget.Group));
        Assert.Equal(OrderChange.CidNone, w.Mate.QueuedCommandId);

        w.Route(w.A, w.Chat(w.Mate, OrderChange.CidAttack, IgcObjectType.Ship, w.Enemy.Id, ChatTarget.Group));
        Assert.Equal(OrderChange.CidAttack, w.Mate.QueuedCommandId);
        Console.WriteLine($"P1141-D07: group cidMine refused for player ship {w.Mate.Id}; group cidAttack queued");
    }

    // ── D-08: the tower/probe lay offset ─────────────────────────────────────

    /// <summary>D-08 — native's OT_warp layer-build case scatters a PROBE/tower
    /// by <c>rMajor = projectile lifespan × speed × 0.8</c> (else scanner range
    /// × 0.7) plus a random 0..0.1, in a randomly pitched/yawed direction
    /// (shipIGC.cpp:4076-4098). The old port used offset 0 for every non-mine
    /// expendable, putting the tower exactly on the aleph (only the P591b
    /// transit clearance). P591b clearance is kept: the offset starts beyond
    /// warp radius + ship radius.</summary>
    [SkippableFact]
    public void Layer_build_at_a_warp_offsets_a_probe_by_the_native_rMajor()
    {
        using var w = new World();
        var layer = w.Drone(Ship.PilotTypeLayer);
        // A PROBE expendable, not a mine: the lay offset must come from the probe
        // branch (the mine branch would mask the rule under test).
        var probeType = w.Core.ProbeTypes.Values.OrderByDescending(p => p.ScannerRange)
            .First(p => !w.Core.MineTypes.ContainsKey(p.ExpendableTypeId));
        Assert.False(w.Core.MineTypes.ContainsKey(probeType.ExpendableTypeId));
        layer.LayerLaidExpendableTypeId = probeType.ExpendableTypeId;
        var warp = w.Home.Warps.First(x => x.Warp.Position is { Length: 3 });
        var warpPos = new Vector3(warp.Warp.Position[0], warp.Warp.Position[1], warp.Warp.Position[2]);
        float transit = warp.Warp.Radius + 0.5f * layer.HullType.Length;

        w.Route(w.A, w.Chat(layer, OrderChange.CidBuild, IgcObjectType.Warp, warp.Warp.WarpId));

        Assert.NotNull(layer.LayerBuildOrder);
        float offset = (layer.LayerBuildOrder!.Position - warpPos).Length();
        Assert.True(offset >= transit, $"the P591b transit clearance must hold (offset {offset:0.0} >= {transit:0.0})");
        Assert.True(offset > transit + 0.5f,
            $"a tower must be offset beyond the transit clearance (offset {offset:0.0}, transit {transit:0.0})");
        Console.WriteLine($"P1141-D08: layer {layer.Id} lay point {offset:0.0} u from warp {warp.Warp.WarpId} (transit clearance {transit:0.0} u, probe {probeType.ExpendableTypeId})");
    }

    // ── D-10: the carrier goto accepted slot survives to the landing retask ──

    /// <summary>D-10 — native's <c>LandOnCarrierEvent</c> tail converts a
    /// "Goto this carrier" accepted order into Defend (FedSrv.CPP:13020-13028),
    /// which needs the accepted slot to hold (carrier, cidGoto) in MULTIPLAYER.
    /// The old port never wrote that slot outside training, so the retask's
    /// <c>acceptedGotoCarrier</c> test never matched and the ship flew back into
    /// the bay. Here the order is a real command chat; the retask is invoked as
    /// the landing path invokes it.</summary>
    [SkippableFact]
    public void Carrier_goto_order_is_in_the_accepted_slot_and_retasks_to_defend()
    {
        using var w = new World();
        var carrierHull = w.Core.HullTypes.Values.FirstOrDefault(h => h.HasCapability(DataHullTypeIGC.HabmCarrier));
        Assert.True(carrierHull.HasCapability(DataHullTypeIGC.HabmCarrier), "the corpus has a c_habmCarrier hull");
        var landerHull = w.Core.HullTypes.Values.FirstOrDefault(h => h.HasCapability(DataHullTypeIGC.HabmLandOnCarrier));
        Assert.True(landerHull.HasCapability(DataHullTypeIGC.HabmLandOnCarrier), "the corpus has a c_habmLandOnCarrier hull");
        var carrier = w.ShipAt(6001, 0, carrierHull, new Vector3(800f, 0f, 0f), Ship.PilotTypeCarrier);
        var lander = w.ShipAt(6002, 0, landerHull, new Vector3(700f, 0f, 0f), Ship.PilotTypeWingman);

        w.Route(w.A, w.Chat(lander, OrderChange.CidGoto, IgcObjectType.Ship, carrier.Id));

        Assert.Same(carrier, lander.AcceptedShipTarget);
        Assert.Equal(OrderChange.CidGoto, lander.AcceptedShipCommandId);

        typeof(Srv).GetMethod("RetaskAutopilotAfterRelaunch", Hidden | BindingFlags.Static)!
            .Invoke(null, [lander, carrier]);

        Assert.Equal(OrderChange.CidDefend, lander.AcceptedShipCommandId);
        Assert.Same(carrier, lander.AcceptedShipTarget);
        Assert.Same(carrier, lander.DefendTarget);
        Console.WriteLine($"P1141-D10: lander {lander.Id} accepted Goto(carrier {carrier.Id}) survived and re-tasked to Defend");
    }

    // ── D-15: the chat-path decoy at a replaced rock ─────────────────────────

    /// <summary>D-15 — the Imago decoy guard compares the ORDER's own
    /// <c>otTarget == OT_asteroid</c> (FedSrv.CPP:3213) after
    /// <c>GetModel</c> returned NULL. The old port reset ot/oid to -1 when the
    /// model did not resolve, so the chat-path decoy could never fire (the P1032
    /// doc credited the order path's decoy to both). A builder chat order at a
    /// rock an enemy station consumed must reply "Affirmative." and fly there.</summary>
    [SkippableFact]
    public void Chat_build_order_at_a_replaced_rock_takes_the_native_decoy()
    {
        using var w = new World();
        var builder = w.Drone(Ship.PilotTypeBuilder);
        builder.BuilderStationType = w.StationType;
        builder.WaitsForBuildOrder = true;
        var station = w.Home.BuildStation(w.DecoyRock, w.EnemySide, w.StationType, 10d, new bool[w.Mission.Sides.Count]);
        Assert.False(station.SeenBySide(0), "precondition: the replacement station is unseen by side 0");
        Assert.DoesNotContain(w.DecoyRock, w.Home.Mineable);

        w.Route(w.A, w.Chat(builder, OrderChange.CidBuild, IgcObjectType.Asteroid, w.DecoyRock.Data.AsteroidId));

        Assert.Equal("Affirmative.", Assert.Single(w.ChatsTo(w.A)).Message);
        Assert.NotNull(builder.GotoWaypoint);
        Assert.Equal(w.Home.Id, builder.GotoWaypoint!.Value.ClusterId);
        Assert.Equal(station.Center.X, builder.GotoWaypoint.Value.Position.X, 1f);
        Assert.Null(builder.BuilderAsteroidTarget);
        Console.WriteLine($"P1141-D15: chat build order at replaced rock {w.DecoyRock.Data.AsteroidId} → Affirmative + decoy goto at station {station.StationId}");
    }
}
