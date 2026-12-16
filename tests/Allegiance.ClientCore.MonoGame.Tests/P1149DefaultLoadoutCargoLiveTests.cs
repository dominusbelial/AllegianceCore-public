using System;
using System.Linq;
using System.Reflection;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1149 — LIVE proof that a native default loadout (cargo hold included at the
/// negative wire mounts) is accepted by the P1148 server buy rule and launches:
/// every requested part is buyable/re-usable, the cargo lands in the ship's
/// hold, and the wallet moves by exactly the shown <see cref="ShopModel.Cost"/>.
/// </summary>
[Collection("LiveNetwork")]
public sealed class P1149DefaultLoadoutCargoLiveTests
{
    private const short LxyScout = 92;      // $500, native default fills all five cargo slots

    private static readonly string ArtRoot = ExternalPaths.Resolve(ExternalResourceKind.Artwork);

    private static Cfg Config() => new()
    {
        ArtPath = ArtRoot, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
        SideSelectAutoSeatSeconds = 30,
        Games =
        [
            new Gm { Name = "P1149 Cargo", Map = "XXV_simple.igc", Teams = 2,
                CivIds = [1, 3], SideNames = ["Alpha", "Bravo"] },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 1149u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0,
        SteamID = 98900000000001149ul, DrmHash = "p1149",
    };

    private static readonly FieldInfo ShipSpawnerField =
        typeof(Srv).GetField("ShipSpawner", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Allegiance.Server.Server.ShipSpawner field not found");

    private static int PumpUntil(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static object Wallet(Srv server, short shipId)
    {
        var dict = (System.Collections.IDictionary)typeof(Srv)
            .GetField("_peerShips", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(server)!;
        foreach (System.Collections.DictionaryEntry e in dict)
        {
            var live = e.Value!;
            var ship = (Ship)live.GetType().GetProperty("Ship")!.GetValue(live)!;
            if (ship.Id == shipId) return live.GetType().GetProperty("Wallet")!.GetValue(live)!;
        }
        throw new InvalidOperationException($"peer ship {shipId} not found");
    }

    private static int Money(Srv server, short shipId) =>
        (int)Wallet(server, shipId).GetType().GetProperty("Money")!.GetValue(Wallet(server, shipId))!;

    private static void Fund(Srv server, short shipId, int amount) =>
        Wallet(server, shipId).GetType().GetProperty("Money")!.SetValue(Wallet(server, shipId), amount);

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Default_loadout_with_cargo_buys_and_launches_and_wallet_matches_shown_cost_Live()
    {
        Require.Artwork();
        var all = new TechTreeBitMask(Enumerable.Repeat((byte)0xFF, TechTreeBitMask.ByteCount).ToArray());
        var baseCatalog = ShopCatalog.TryLoad(ArtRoot)
            ?? throw new InvalidOperationException($"PCore001.igc not loadable from {ArtRoot}");
        var catalog = baseCatalog.FilteredFor(Array.Empty<byte>(), all);

        using var server = new Srv();
        ShipSpawnerField.SetValue(server, (StaticCore core, Mission mission, short id) =>
        {
            var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First();
            var st = mission.Sectors.SelectMany(s => s.Stations).First(s => s.SideId >= 0);
            var sector = mission.Sectors.First(s => s.Stations.Contains(st));
            var ship = new Ship(id, hull, DockTestPlacement.Inside(mission, st, hull), Vector3.Zero, Orientation.Identity)
            {
                SideId = st.SideId,
            };
            mission.PlaceShip(ship, sector);
            return (ship, sector);
        });
        server.Boot(Config());
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;

        using var session = new ConnectionSession();
        session.Connect(server.BoundPort, "p1149_cargo");
        session.SendLogonRequest(Request("p1149_cargo"));

        Assert.True(PumpUntil(server, () => session.World.MyShipId is not null, 4000) < 4000, "no ship assigned");
        short myId = session.World.MyShipId!.Value;
        foreach (var s in server.Missions[0].Sides) s.DevelopmentTechs = all;
        Assert.True(PumpUntil(server, () => session.World.Ships[myId].StationId != -1, 8000) < 8000, "ship never docked");

        const int Start = 10_000;
        Fund(server, myId, Start);
        var me = session.World.Ships[myId];
        var shop = new ShopModel(catalog, me.HullId, me.Loadout ?? [], Money(server, myId),
            new ShopCustomLoadouts(), me.Cargo,
            currentHullPaid: session.World.OwnHardware.HullPaid(me.HullId),
            currentFreeParts: session.World.OwnHardware.FreeParts.ToArray());
        shop.CycleHullTo(LxyScout);

        var cargo = shop.ChosenParts.Where(p => unchecked((sbyte)p.MountId) < 0).ToArray();
        Assert.Equal(5, cargo.Length);
        Assert.Equal(new[] { -5, -4, -3, -2, -1 }, cargo.Select(p => (int)unchecked((sbyte)p.MountId)).ToArray());
        long shownCost = shop.Cost;
        Assert.Equal(500, shownCost);   // hull $500; the default cargo parts are priced 0

        var sent = shop.ChosenParts.ToArray();
        session.SendBuyLoadout(shop.EffectiveHullId, fLaunch: true, parts: sent);
        Assert.True(PumpUntil(server, () => session.World.Ships[myId].HullId == LxyScout
            && session.World.Ships[myId].StationId == -1
            && session.BuyLoadoutAcks.Any(a => a.HullId == LxyScout), 8000) < 8000,
            "the default loadout with cargo did not buy and launch");

        var ack = session.BuyLoadoutAcks.Last(a => a.HullId == LxyScout);
        Assert.True(ack.FLaunch);
        Assert.True(ack.FBoughtEverything);           // every requested part was granted/re-used

        var serverShip = server.Missions.SelectMany(m => m.Sectors).SelectMany(s => s.Models.OfType<Ship>())
            .Single(s => s.Id == myId);
        Assert.Equal(LxyScout, serverShip.HullType.HullId);
        Assert.Null(serverShip.StationId);
        Assert.Equal(5, serverShip.CargoHold.Count(p => p is not null));
        Assert.Equal(Start - shownCost, Money(server, myId));
    }
}
