using System.Reflection;
using System.Runtime.ExceptionServices;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1148 — server BUY_LOADOUT parity against native
/// <c>CshipIGC::PurchaseShipLoadout</c> (<c>Igc/shipIGC.h:989-1112</c>) and
/// <c>FedSrv/FedSrv.CPP:6151-6293</c>:
/// <list type="bullet">
/// <item>an unsellable part the ship already carries is moved onto the new
/// ship as the same instance and armed (<c>shipIGC.h:1044-1056</c>);</item>
/// <item>a re-used launcher keeps its own rounds and is topped up from the
/// other old same-type instances (<c>shipIGC.h:1057-1090</c>), with the
/// overflow leftover following the classification of native's sign defect at
/// <c>:1075</c>;</item>
/// <item>the buy only launches when everything was bought
/// (<c>FedSrv.CPP:6247</c>); and</item>
/// <item>every bought / re-used part arrives armed (<c>:1039-1040</c>,
/// <c>:1052</c>).</item>
/// </list>
/// The passenger-leave rule (<c>FedSrv.CPP:6212-6245</c>) and arming of fresh
/// buys are already pinned by P1017LoadoutBuyServerTests; this fixture covers
/// the P1148 gaps.
/// </summary>
[Trait("Requires", "Artwork")]
public sealed class P1148LoadoutBuyParityTests
{
    private sealed class World : IDisposable
    {
        public readonly Srv Server = new();
        public readonly ServerHost Host = new();
        public readonly Mission Mission;
        public readonly Sector Sector;
        public readonly DataStationIGC Station;
        public readonly Ship Buyer;
        public readonly ConnectionId Conn = new(1);
        public readonly List<byte[]> Output = [];
        public readonly DataHullTypeIGC Wide;     // 2 fixed + 4 turrets: mounts 2..5
        public PlayerWallet Wallet => Server.Ships.Single(l => l.Ship == Buyer).Wallet;
        private readonly List<(ConnectionId, Ship, Sector)> _peers = [];

        public World()
        {
            Require.Artwork();
            var root = TestArtRoot.Value;
            var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));
            var map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(root, "XXV_simple.igc")));
            Mission = Mission.Assemble(core, map, [new SideSpec(0, "Alpha", 1), new SideSpec(1, "Bravo", 3)], Host);
            Mission.Stage = MissionStage.Started;
            Host.Transport = new TcpTransport(Host);
            typeof(TcpTransport).GetField("_isHost", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Host.Transport, true);
            Field("_host", Host);
            Field("_config", new ServerConfig());
            Field("_missions", new List<Mission> { Mission });
            Sector = Mission.Sectors.First(s => s.Stations.Any(st => st.SideId == 0));
            Station = Sector.Stations.First(st => st.SideId == 0);

            var hulls = (Dictionary<short, DataHullTypeIGC>)core.HullTypes;
            var real = core.HullTypes.Values.First(h => h.GroupId >= 0 && h.MaxFixedWeapons == 2 && h.MaxWeapons == 6);
            Wide = hulls[real.HullId] = real with { Price = 500, TtbmRequired = new byte[50], SuccessorHullId = -1 };

            Buyer = new Ship(100, Wide, new Vector3(100, 0, 0), Vector3.Zero, Orientation.Identity) { SideId = 0, StationId = Station.StationId };
            Mission.PlaceShip(Buyer, Sector);
            _peers.Add((Conn, Buyer, Sector));
            Server.TestSeedPeers(_peers);
            Server._testSendCapture = (conn, packet) => { if (conn == Conn) Output.AddRange(FedPacket.Unpack(packet).Select(m => m.ToArray())); };
            Host.LoadoutChange = (ship, part, change) => Call("BroadcastLoadoutChange", ship, part, change);
        }

        private void Field(string name, object value) => typeof(Srv).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(Server, value);
        public object? Call(string name, params object?[] args)
        {
            try { return typeof(Srv).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Server, args); }
            catch (TargetInvocationException e) { ExceptionDispatchInfo.Capture(e.InnerException!).Throw(); throw; }
        }

        public BuyLoadoutAck Buy(short hullId, bool fLaunch, params ExpandedPartData[] parts)
        {
            Output.Clear();
            Call("ProcessDatagram", Conn, FedPacket.Pack([new BuyLoadoutRequest { HullId = hullId, FLaunch = fLaunch, Parts = parts }.Encode()]));
            return BuyLoadoutAck.Decode(Output.Last(m => FedMessageHeader.Read(m).Fmid == BuyLoadoutAck.Fmid));
        }

        /// <summary>A real weapon record that mounts anywhere, with a price.</summary>
        public DataPartTypeIGC Gun(int price = 25, bool sellable = true)
        {
            var gun = Mission.Core.PartTypes.Values.First(p => p.EquipmentType == EquipmentType.Weapon)
                with { Price = price, PartMask = 0, TtbmRequired = sellable ? new byte[50] : Enumerable.Repeat((byte)0xFF, 50).ToArray(), SuccessorPartId = -1 };
            ((Dictionary<short, DataPartTypeIGC>)Mission.Core.PartTypes)[gun.PartId] = gun;
            var st = Mission.Core.StationTypes[Station.StationTypeId];
            Assert.Equal(sellable, TechTreeBitMask.RequiredTechsBuyable(gun.TtbmRequired, st.TtbmLocal, Mission.Sides[0].Techs));
            return gun;
        }

        public void Dispose() => Host.Transport!.Shutdown();
    }

    private static byte Mount(int mount) => unchecked((byte)(sbyte)mount);

    // ── 1. part re-use ───────────────────────────────────────────────────────

    [SkippableFact]
    public void Unsellable_carried_part_is_reused_as_the_same_instance_and_armed()
    {
        using var w = new World();
        var gun = w.Gun(25, sellable: false);
        w.Buyer.ClearLoadout();
        var oldPart = w.Buyer.MountPart(gun, 1, 2, 0);
        Assert.NotNull(oldPart);
        w.Wallet.Money = 0;   // net cost of keeping the paid part is zero

        // Native moves the old instance (shipIGC.h:1049-1052), arms it, and does
        // not call SetAmount for a non-launcher: the old amount (1) survives and
        // the requested amount/fraction are not used.
        var ack = w.Buy(w.Wide.HullId, fLaunch: false, new ExpandedPartData(gun.PartId, 20, 2, 0));

        var mounted = w.Buyer.Parts.Single(p => p.PartId == gun.PartId);
        Assert.Same(oldPart, mounted);
        Assert.Equal((short)1, mounted.Amount);
        Assert.Equal((byte)2, mounted.MountId);
        Assert.Equal(1f, mounted.MountedFraction);                  // Arm(), weaponIGC.h:149-153
        Assert.True(mounted.FreeSpawn == false);
        Assert.True(ack.FBoughtEverything);
        Assert.False(ack.FLaunch);
        Assert.Equal(0, w.Wallet.Money);                            // new minus old: no debit
        var ackPart = Assert.Single(ack.Parts, p => p.PartId == gun.PartId);
        Assert.Equal((short)1, ackPart.Amount);
        Assert.Equal(ExpandedPartData.FullyMounted, ackPart.FractionMounted);
    }

    [SkippableFact]
    public void Reused_unsellable_part_lets_the_ship_launch()
    {
        using var w = new World();
        var gun = w.Gun(25, sellable: false);
        w.Buyer.ClearLoadout();
        var oldPart = w.Buyer.MountPart(gun, 1, 0, 0);
        Assert.NotNull(oldPart);
        w.Wallet.Money = 0;

        var ack = w.Buy(w.Wide.HullId, fLaunch: true, new ExpandedPartData(gun.PartId, 1, 0, 255));

        Assert.True(ack.FBoughtEverything);
        Assert.True(ack.FLaunch);
        Assert.Null(w.Buyer.StationId);
        Assert.Same(oldPart, w.Buyer.Parts.Single(p => p.PartId == gun.PartId));
        Assert.Equal(1f, w.Buyer.Parts.Single(p => p.PartId == gun.PartId).MountedFraction);
        Assert.Equal(0, w.Wallet.Money);
    }

    [SkippableFact]
    public void Reused_launcher_is_topped_up_and_the_native_intent_leftover_is_positive()
    {
        using var w = new World();
        var core = w.Mission.Core;
        // Make room for 12+ rounds on the fixture hull.
        var hull = w.Wide with { CapacityMagazine = 600, CapacityDispenser = 600, CapacityChaffLauncher = 600 };
        ((Dictionary<short, DataHullTypeIGC>)core.HullTypes)[hull.HullId] = hull;
        w.Buyer.ChangeHull(hull);

        var launcher = core.Launchers.Keys
            .Select(id => core.TryBuildExpendableLauncher(id, out var pt) ? pt : (DataPartTypeIGC?)null)
            .Where(pt => pt is { EquipmentType: EquipmentType.Magazine } q
                && hull.CanMountPart(q, 0)
                && Ship.ClampPartAmount(hull, core, q, short.MaxValue) >= 12)
            .Select(pt => pt!.Value)
            .First();
        launcher = launcher with
        {
            Price = 10, PartMask = 0, TtbmRequired = Enumerable.Repeat((byte)0xFF, 50).ToArray(),
            SuccessorPartId = -1,
        };
        ((Dictionary<short, DataPartTypeIGC>)core.PartTypes)[launcher.PartId] = launcher;
        var st = core.StationTypes[w.Station.StationTypeId];
        Assert.False(TechTreeBitMask.RequiredTechsBuyable(launcher.TtbmRequired, st.TtbmLocal, w.Mission.Sides[0].Techs));

        w.Buyer.ClearLoadout();
        var old0 = w.Buyer.MountPart(launcher, 4, 0, ExpandedPartData.FullyMounted);
        Assert.NotNull(old0);
        Assert.NotNull(w.Buyer.MountPart(launcher, 4, Mount(-1), ExpandedPartData.FullyMounted));
        Assert.NotNull(w.Buyer.MountPart(launcher, 4, Mount(-2), ExpandedPartData.FullyMounted));
        var oldCargo0 = w.Buyer.CargoHold[0]!;   // 4 rounds, fully scavenged into the mount-0 launcher
        var oldCargo1 = w.Buyer.CargoHold[1]!;   // 4 rounds: 3 are scavenged, 1... see leftover below
        w.Wallet.Money = 0;

        // Two requested instances of the same unsellable launcher:
        //  - mount 0, max 9: old0 (4) + oldCargo0 (4) = 8; oldCargo1 brings it to
        //    12 > 9, so oldCargo1 keeps the correctly-signed leftover 12-9 = 3
        //    (native shipIGC.h:1072-1077 intends newAmmo - maxAmmo; the native
        //    source prints maxAmmo - newAmmo, a bug);
        //  - cargo -1, max 5: re-uses that leftover instance with 3 rounds.
        var ack = w.Buy(w.Wide.HullId, fLaunch: false,
            new ExpandedPartData(launcher.PartId, 9, 0, 0),
            new ExpandedPartData(launcher.PartId, 5, Mount(-1), 0));

        Assert.True(ack.FBoughtEverything);
        Assert.False(ack.FLaunch);
        var first = w.Buyer.Parts.Single(p => p.PartId == launcher.PartId && p.MountId == 0);
        Assert.Same(old0, first);
        Assert.Equal((short)9, first.Amount);
        Assert.Equal(1f, first.MountedFraction);
        var second = w.Buyer.CargoHold[0]!;
        Assert.Same(oldCargo1, second);            // the leftover old instance was moved, not cloned
        Assert.Equal((short)3, second.Amount);     // positive leftover: 4 + 4 + 4 - 9
        Assert.Equal(3, oldCargo1.Amount);         // pinned on the old instance too
        Assert.Equal(1f, second.MountedFraction);
        Assert.All(w.Buyer.Parts, p => Assert.True(p.Amount >= 0));
        Assert.All(w.Buyer.CargoHold, p => Assert.True(p is null || p.Amount >= 0));
        Assert.Equal(0, w.Wallet.Money);           // 12 old rounds worth 120 -> 12 new rounds worth 120
    }

    // ── 2. launch only when everything was bought ────────────────────────────

    [SkippableFact]
    public void Unsellable_part_not_carried_is_absent_but_the_buy_is_complete_and_launches_as_native()
    {
        // Native shipIGC.h:1044-1094: the salvage loop finds no old instance and
        // nothing clears bComplete (only the outer else at :1097 does), so
        // FedSrv.CPP:6247 launches the ship without the part. Domingo ruling
        // 2026-12-16: match native.
        using var w = new World();
        var gun = w.Gun(25, sellable: false);
        w.Buyer.ClearLoadout();
        w.Wallet.Money = 1_000;

        var ack = w.Buy(w.Wide.HullId, fLaunch: true, new ExpandedPartData(gun.PartId, 1, 0, 255));

        Assert.True(ack.FBoughtEverything);
        Assert.True(ack.FLaunch);
        Assert.Null(w.Buyer.StationId);                             // launched
        Assert.Empty(w.Buyer.Parts);                                // the part is not on the ship
        Assert.Empty(ack.Parts);                                    // real resulting loadout
        Assert.Equal(1_000, w.Wallet.Money);                        // nothing bought, nothing charged
    }

    [SkippableFact]
    public void Everything_bought_with_fLaunch_launches()
    {
        using var w = new World();
        var gun = w.Gun(25, sellable: true);
        w.Buyer.ClearLoadout();
        w.Wallet.Money = 1_000;

        var ack = w.Buy(w.Wide.HullId, fLaunch: true, new ExpandedPartData(gun.PartId, 1, 0, 0));

        Assert.True(ack.FBoughtEverything);
        Assert.True(ack.FLaunch);
        Assert.Null(w.Buyer.StationId);
        var mounted = Assert.Single(w.Buyer.Parts);
        Assert.Equal(gun.PartId, mounted.PartId);
        Assert.Equal(1f, mounted.MountedFraction);
        Assert.Equal(975, w.Wallet.Money);
        var ackPart = Assert.Single(ack.Parts);
        Assert.Equal(ExpandedPartData.FullyMounted, ackPart.FractionMounted);
    }
}
