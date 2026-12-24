using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.TestInfra;
using Srv = Allegiance.Server.Server;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1144 (A-02) — LIVE proof that a player's autopilot <b>auto-ripcords</b> to a
/// friendly station in another sector, the native behaviour
/// <c>CshipIGC::ResetWaypoint</c> gives an engaged player autopilot
/// (<c>src/Igc/shipIGC.cpp:4151-4172</c>: <c>bShouldUseRipcord(pclusterTarget)</c>
/// + <c>IsSafeToRipcord()</c> → <c>CClientIgcSite::RequestRipcord</c> →
/// <c>FM_C_RIPCORD_REQUEST</c>, <c>clintlib/clintlib.h:1089-1113</c>), and that
/// an <b>ineligible</b> hull never ripcords.
///
/// <para><b>Harness.</b> In-process server (XXV_simple, <c>ShowMap</c> so the
/// client knows the warp graph) + one real <see cref="ConnectionSession"/> +
/// the REAL desktop headless autopilot (<see cref="Game1"/> built the way the
/// P699/P541 live tests build it: shop catalogue from artwork, own-ship
/// prediction, real <c>FM_C_SHIP_UPDATE</c> poses). The friendly
/// <c>c_sabmRipcord</c> station is injected into the target sector on the
/// player's side — the demo map's garrisons are not ripcord-capable (P172), and
/// the same real core station type is what the P172/LiveRipcord suites inject.</para>
///
/// <para><b>Why it fails on the pre-P1144 code.</b> The client autopilot used to
/// route only through alephs: no <c>RIPCORD_REQUEST</c> was ever sent, so the
/// server never armed a countdown (<c>Ship.RipcordModel</c> stays null) and the
/// ship could only reach the 2-hop target by flying both alephs; the eligible
/// leg here asserts the ripcord teleport instead, and the ineligible leg asserts
/// the absence of any ripcord.</para>
/// </summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class P1144AutoRipcordLiveTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string ArtRoot = ExternalPaths.Resolve(ExternalResourceKind.Artwork);

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, Private)!.SetValue(target, value);

    private static Game1 CreateAutopilot(ConnectionSession session, OwnShipSimulator sim, string art, Game1.AutopilotTarget target)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        Set(game, "_session", session);
        Set(game, "_ownSim", sim);
        Set(game, "_ownShipPrediction", true);
        Set(game, "_shopCatalog", ShopCatalog.TryLoad(art)!);
        Set(game, "_assets", new DirectoryAssetSource(art));
        Set(game, "_dockBaysByStationType", new Dictionary<short, HullLandingBayGeometry?>());
        Set(game, "_autoTarget", target);
        return game;
    }

    private static ControlData AutopilotControls(Game1 game, float dt = .05f)
    {
        Set(game, "_autopilotDeltaSeconds", dt);
        var args = new object[] { ControlData.Neutral };
        Assert.True((bool)typeof(Game1).GetMethod("TryGetAutopilotControls", Private)!.Invoke(game, args)!);
        return (ControlData)args[0];
    }

    private static int AutopilotMovement(Game1 game) =>
        (int)typeof(Game1).GetField("_autopilotMovementButtons", Private)!.GetValue(game)!;

    private static ServerConfig Config() => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        SideSelectAutoSeatSeconds = 30,   // these peers never send POSITIONREQ
        Games =
        [
            // ShowMap — the client's aleph route + ripcord hop distance need the
            // known warp graph (native map discovery is P798).
            new GameConfig { Name = "P1144 Auto-Ripcord", Map = "XXV_simple.igc", MapSeed = 1, Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], ShowMap = true },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 544u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0,
        SteamID = 98400000000001144ul, DrmHash = "p1144rip",
    };

    private static StaticCore Core()
    {
        var file = IgcReader.ParseFile(Path.Combine(ArtRoot, "PCore001.igc"));
        if (file.Wrapper != IgcWrapper.VersionAndDataSize)
            throw new InvalidDataException("PCore001.igc is not a static core");
        return StaticCore.Load(file);
    }

    /// <summary>A hull the local client can ripcord in: no <c>c_habmNoRipcord</c>,
    /// a real (smallest nonzero) ripcord spin-up so the countdown is quick.</summary>
    private static DataHullTypeIGC RipcordHull(StaticCore core) =>
        core.HullTypes.Values
            .Where(h => !h.HasCapability(DataHullTypeIGC.HabmNoRipcord)
                && !h.HasCapability(DataHullTypeIGC.HabmLifepod) && h.RipcordSpeed > 0f)
            .OrderBy(h => h.RipcordSpeed).ThenBy(h => h.HullId).First();

    /// <summary>The core's own <c>c_habmNoRipcord</c> hull (structurally unable to
    /// ripcord — the P172 suite documents the default drone hull as one).</summary>
    private static DataHullTypeIGC NoRipcordHull(StaticCore core) =>
        core.HullTypes.Values.Where(h => h.HasCapability(DataHullTypeIGC.HabmNoRipcord))
            .OrderBy(h => h.HullId).First();

    /// <summary>BFS hop count over the mission's resolved warp graph, -1 when
    /// unreachable.</summary>
    private static int Hops(Mission mission, short from, short to)
    {
        if (from == to) return 0;
        var adjacency = new Dictionary<short, List<short>>();
        foreach (var w in mission.Warps)
        {
            if (w.Destination is null) continue;
            if (!adjacency.TryGetValue(w.Warp.ClusterId, out var a)) adjacency[w.Warp.ClusterId] = a = [];
            if (!a.Contains(w.Destination.Id)) a.Add(w.Destination.Id);
            if (!adjacency.TryGetValue(w.Destination.Id, out var b)) adjacency[w.Destination.Id] = b = [];
            if (!b.Contains(w.Warp.ClusterId)) b.Add(w.Warp.ClusterId);
        }
        var visited = new HashSet<short> { from };
        var queue = new Queue<(short Cluster, int Hops)>();
        queue.Enqueue((from, 0));
        while (queue.TryDequeue(out var cur))
        {
            foreach (short next in adjacency.TryGetValue(cur.Cluster, out var l) ? l : [])
            {
                if (!visited.Add(next)) continue;
                if (next == to) return cur.Hops + 1;
                queue.Enqueue((next, cur.Hops + 1));
            }
        }
        return -1;
    }

    /// <summary>A position clear of every warp's crossable volume (the P157/P158
    /// placement idiom).</summary>
    private static SimVec ClearPoint(Sector sector, SimVec anchor, float distance)
    {
        var warpPositions = sector.Warps.Where(w => w.Warp.Position is { Length: 3 })
            .Select(w => new SimVec(w.Warp.Position[0], w.Warp.Position[1], w.Warp.Position[2])).ToList();
        SimVec best = anchor;
        float bestMin = -1f;
        for (int xi = -1; xi <= 1; xi++)
        for (int yi = -1; yi <= 1; yi++)
        for (int zi = -1; zi <= 1; zi++)
        {
            if (xi == 0 && yi == 0 && zi == 0) continue;
            var cand = anchor + new SimVec(xi, yi, zi).Normalize() * distance;
            float mn = float.MaxValue;
            foreach (var p in warpPositions) mn = MathF.Min(mn, (cand - p).Length());
            if (mn > bestMin) { bestMin = mn; best = cand; }
        }
        return best;
    }

    private static float WarpClearance(ResolvedWarp w) => Sector.WarpVisualScale * w.Warp.Radius + 395f;

    /// <summary>
    /// The shared journey: boot the server, spawn the player ship with
    /// <paramref name="hull"/>, inject the friendly ripcord station two warp
    /// hops away, seat the real client, engage the real autopilot on that
    /// station, and fly/ripcord until the target sector is reached or the budget
    /// runs out. Returns the observed evidence.
    /// </summary>
    private sealed record Journey(
        bool RipcordArmed, bool ClientSawRipcord, bool ReachedTarget,
        List<short> Sectors, int Ticks, float DistanceToStation);

    private static Journey RunJourney(DataHullTypeIGC hull, string name, out Ship serverShip, out short targetSectorId)
    {
        var core = Core();
        using var server = new Srv { SpawnInitialMinersAtBoot = false };
        Ship spawned = null!;
        short anchorStationId = 8814;
        server.Boot(Config());
        var mission = server.Missions[0];
        short playerSide = mission.Sides[0].Id;

        // Start sector: one with a genuine cross-cluster warp pair (the P157/P158
        // discovery idiom), parked clear of its warps.
        Sector spawnSector = mission.Sectors.First(s =>
            s.Warps.Any(w => w.Destination is not null && !ReferenceEquals(w.Destination, s)));
        var spawnWarp = spawnSector.Warps.First(w => w.Destination is not null && !ReferenceEquals(w.Destination, spawnSector));
        var warpPos = new SimVec(spawnWarp.Warp.Position![0], spawnWarp.Warp.Position[1], spawnWarp.Warp.Position[2]);
        var spawn = ClearPoint(spawnSector, warpPos, WarpClearance(spawnWarp));

        var field = typeof(Srv).GetField("ShipSpawner", Private)!;
        field.SetValue(server, (Func<StaticCore, Mission, short, (Ship, Sector)>)((bootCore, m, shipId) =>
        {
            spawned = new Ship(shipId, hull, spawn, SimVec.Zero, Orientation.Identity) { SideId = playerSide };
            m.PlaceShip(spawned, spawnSector);
            return (spawned, spawnSector);
        }));

        // Target: a sector exactly TWO warp hops away (a real aleph journey needs
        // two transits; a ripcord lands directly).
        var candidates = mission.Sectors
            .Where(s => s.Id != spawnSector.Id)
            .Select(s => (Sector: s, Hops: Hops(mission, spawnSector.Id, s.Id)))
            .Where(x => x.Hops == 2)
            .OrderBy(x => x.Sector.Id).ToList();
        Assert.NotEmpty(candidates);
        var targetSector = candidates[0].Sector;
        targetSectorId = targetSector.Id;

        // The friendly c_sabmRipcord station anchor in the TARGET sector on the
        // player's side (native FindTarget c_ttFriendly | c_ttStation), placed
        // away from the sector's alephs so the ripper is not immediately dragged
        // back through one.
        var anchorType = core.StationTypes.Values.First(t => t.HasCapability(DataStationTypeIGC.SabmRipcord));
        var exitWarp = targetSector.Warps.First(w => w.Destination is not null);
        var exitPos = new SimVec(exitWarp.Warp.Position![0], exitWarp.Warp.Position[1], exitWarp.Warp.Position[2]);
        var anchorPos = ClearPoint(targetSector, exitPos, WarpClearance(exitWarp) + 300f);
        var data = new DataStationIGC(
            Position: [anchorPos.X, anchorPos.Y, anchorPos.Z],
            Up: [0f, 1f, 0f], Forward: [1f, 0f, 0f], Rotation: [0f, 0f, 0f, 1f],
            ClusterId: targetSector.Id, SideId: playerSide, StationId: anchorStationId,
            StationTypeId: anchorType.StationTypeId, BpHull: 240, BpShield: 240, Name: "P1144 RIPANCH");
        var anchor = new Station(data, anchorType);
        mission.PlaceStation(anchor, targetSector);
        mission.Stage = MissionStage.Started;

        // Let the live visibility sweep mark the station seen, so the joining
        // client receives its EXPORT (the join sweep gates on SeenBySide).
        for (int i = 0; i < 60 && !anchor.SeenBySide(playerSide); i++) server.TickSim();
        Assert.True(anchor.SeenBySide(playerSide), "the injected anchor station must be side-visible for the join export");

        using var session = new ConnectionSession();
        session.Connect(server.BoundPort, name);
        session.SendLogonRequest(Request(name));
        void Drain(Func<bool> done)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 10)
            {
                lock (session.Gate) if (done()) return;
                server.TickSim(); Thread.Sleep(1);
            }
            Assert.Fail($"{name}: client never received the expected wire state");
        }
        Drain(() => session.World.MyShipId is { } id && session.World.Ships.TryGetValue(id, out var own)
            && own.Latest is not null && session.World.Stations.ContainsKey(anchorStationId));
        serverShip = spawned;
        short me = session.World.MyShipId!.Value;
        Assert.Equal(spawnSector.Id, session.World.Ships[me].SectorId);
        short spawnId = spawnSector.Id;

        // The REAL desktop headless autopilot toward the station — a G-key goto
        // to a friendly station in another sector.
        var sim = new OwnShipSimulator();
        sim.Seed(serverShip.Position, serverShip.Velocity, serverShip.Orientation, serverShip.TurnRates.ToArray());
        var game = CreateAutopilot(session, sim, ArtRoot,
            new Game1.AutopilotTarget(Game1.TargetKind.Station, anchorStationId, "P1144 RIPANCH"));

        var sectors = new List<short> { spawnId };
        byte cookie;
        lock (session.Gate) cookie = session.World.Ships[me].Cookie;
        bool ripcordArmed = false, clientSawRipcord = false;
        var cadence = new ShipUpdateCadence();
        int ticks = 0;
        var wall = System.Diagnostics.Stopwatch.StartNew();
        while (ticks < 2400 && wall.Elapsed.TotalSeconds < 90)
        {
            byte sendCookie;
            bool frozen;
            lock (session.Gate)
            {
                var world = session.World;
                if (!world.Ships.TryGetValue(me, out var own)) { Thread.Sleep(1); continue; }
                var ga = world.GlobalAttributesFor(own.SideId);
                sim.SetHull(ShipDeadReckoner.HullStats.FromHull(serverShip.HullType,
                    ga.Get(GlobalAttributeSet.Thrust), ga.Get(GlobalAttributeSet.MaxSpeed),
                    ga.Get(GlobalAttributeSet.TurnRate), ga.Get(GlobalAttributeSet.TurnTorque)), 0);
                if (own.SectorId != serverShip.Sector!.Id) { Thread.Sleep(1); continue; }
                if (own.HasPendingReset || own.Cookie != cookie)
                {
                    sim.Seed(own.Latest!.Position, own.Latest.Velocity, own.Latest.Orientation, own.Latest.TurnRates);
                    world.ClearOwnShipResetFlag(me);
                    cookie = own.Cookie;
                    if (sectors[^1] != own.SectorId) sectors.Add(own.SectorId);
                }
                clientSawRipcord |= world.RipcordActive;
                sendCookie = own.Cookie;
                // Mirror Game1's MaybeSendOwnShipUpdate freeze set: never publish a
                // predicted pose while the ship is ripcording (the server owns that
                // motion and reseeds the client on the teleport).
                frozen = world.RipcordActive || serverShip.RipcordModel is not null;
            }
            var controls = AutopilotControls(game);
            sim.Step(.05f, controls, AutopilotMovement(game));
            uint stamp = (uint)(server.SimNow * 1000);
            if (!frozen && cadence.Update(server.SimNow))
                session.SendShipPose(stamp, sendCookie, ClientShipUpdate.FromPose(stamp, sim.Position, sim.Velocity,
                    sim.Orientation, AutopilotMovement(game), controls, sim.TurnRates, sim.Power));
            server.TickSim();
            ticks++;
            ripcordArmed |= serverShip.RipcordModel is not null;
            if (serverShip.Sector is { } current && sectors[^1] != current.Id) sectors.Add(current.Id);
            if (serverShip.Sector?.Id == targetSectorId) break;
            Thread.Sleep(1);
        }
        float distance = 0f;
        if (serverShip.Sector?.Id == targetSectorId)
            distance = (serverShip.Position - new SimVec(anchor.Data.Position[0], anchor.Data.Position[1], anchor.Data.Position[2])).Length();
        return new Journey(ripcordArmed, clientSawRipcord, serverShip.Sector?.Id == targetSectorId, sectors, ticks, distance);
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Ripcord_capable_player_autopilot_reaches_a_cross_sector_station_by_ripcord()
    {
        Require.Artwork();
        var hull = RipcordHull(Core());
        var journey = RunJourney(hull, "P1144-RIP", out var ship, out short targetSector);
        Console.WriteLine($"P1144 LIVE eligible: hull {hull.HullId} ripcordSpeed={hull.RipcordSpeed} " +
            $"sectors=[{string.Join(" -> ", journey.Sectors)}] ticks={journey.Ticks} " +
            $"ripcordArmed={journey.RipcordArmed} clientSawRipcord={journey.ClientSawRipcord} " +
            $"reached={journey.ReachedTarget} stationDistance={journey.DistanceToStation:F1}");

        Assert.True(journey.RipcordArmed, "the server must arm a ripcord countdown for the autopilot's request (FM_C_RIPCORD_REQUEST)");
        Assert.True(journey.ClientSawRipcord, "the client must observe its own ripcord (RIPCORD_ACTIVATE -> RipcordActive)");
        Assert.True(journey.ReachedTarget, "the autopilot must end up in the target sector");
        // The teleport lands the ripper at the anchor station: the ship must be
        // AT the station, not merely somewhere in its sector.
        Assert.True(journey.DistanceToStation < 400f,
            $"the ripcord must place the ship at the anchor station (distance {journey.DistanceToStation:F1})");
        // NOT the aleph route: the target is two warp hops away, so a flown journey
        // would have visited the intermediate sector; the ripcord teleport goes
        // straight from the spawn sector into the target.
        Assert.True(journey.Sectors.Count == 2 && journey.Sectors[1] == targetSector,
            $"a ripcord journey must be exactly [spawn -> target] with no intermediate sector; saw [{string.Join(" -> ", journey.Sectors)}]");
        Assert.False(ship.HullType.HasCapability(DataHullTypeIGC.HabmNoRipcord));
    }

    [SkippableFact]
    [Trait("Requires", "Artwork")]
    public void Ineligible_hull_never_ripcords()
    {
        Require.Artwork();
        var hull = NoRipcordHull(Core());
        var journey = RunJourney(hull, "P1144-NORIP", out var ship, out short targetSector);
        Console.WriteLine($"P1144 LIVE ineligible: hull {hull.HullId} (c_habmNoRipcord) " +
            $"sectors=[{string.Join(" -> ", journey.Sectors)}] ticks={journey.Ticks} " +
            $"ripcordArmed={journey.RipcordArmed} clientSawRipcord={journey.ClientSawRipcord} " +
            $"reached={journey.ReachedTarget}");

        Assert.True(hull.HasCapability(DataHullTypeIGC.HabmNoRipcord), "precondition: the ineligible hull must carry c_habmNoRipcord");
        Assert.False(journey.RipcordArmed, "a c_habmNoRipcord hull must never arm a ripcord");
        Assert.False(journey.ClientSawRipcord, "the client must never see a ripcord countdown for an ineligible hull");
        // The aleph route is still the fallback: the ship is not at the station
        // inside this budget (two transits + a long approach), and it must not
        // already be in the target sector.
        Assert.False(journey.ReachedTarget, "the ineligible ship must not arrive at the station (it can only fly the alephs)");
        Assert.False(journey.Sectors.Contains(targetSector), "the ineligible ship must not be in the target sector");
    }
}
