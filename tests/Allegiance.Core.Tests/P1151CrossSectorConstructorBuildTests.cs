using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Srv = global::Allegiance.Server.Server;
using Cfg = global::Allegiance.Server.ServerConfig;
using Gm = global::Allegiance.Server.GameConfig;
using FltBot = global::Allegiance.Bot.Bot;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1151 — native <c>CshipIGC::LegalCommand</c>'s <c>c_cidBuild</c> case
/// (<c>Igc/shipIGC.h:1695-1707</c>) tests only the pilot type, <c>OT_asteroid</c>
/// and <c>HasCapability(m_abmOrders)</c> — <b>there is no cluster test</b> — so a
/// native constructor accepts a build order at a rock in another sector
/// ("Affirmative.", <c>FedSrv/FedSrv.CPP:3252-3257</c>), travels there through its
/// command plan (<c>Igc/shipIGC.cpp:2795-2822</c>: the <c>c_cidBuild</c> plan
/// completes on arrival and latches <c>drillingMaskIGC</c>) and only then drills.
/// The port refused that order in <c>Server.ShipCommands.StartBuildIfLegal</c>
/// ("Same-sector rock guard", the P422/P425 simplification). These live-loopback
/// tests drive the REAL in-process server + bot commander and assert:
/// <list type="number">
/// <item><b>One aleph away</b> — an NPC constructor ordered at a seen, capable
/// rock in the neighbouring sector accepts the order, crosses the aleph, latches
/// drilling on arrival and raises the station (ORDER_CHANGE path and the native
/// drone-chat path, "Affirmative.").</item>
/// <item><b>Two sectors away</b> — the same order over a two-hop route
/// (Organia → Gaia → Alderan on <c>m2xspiderw.igc</c>) crosses BOTH alephs and
/// builds in the target sector.</item>
/// <item><b>Unseen rock</b> — the P1032 fog gate still refuses silently.</item>
/// <item><b>Commitment</b> — H-18 answers from the ROCK's sector: a rock another
/// constructor has committed to is refused; a rock a rival is only TRAVELLING to
/// is accepted (native's LegalCommand has no commitment test at all).</item>
/// <item><b>Rock consumed en route</b> — native behaviour: the target model has
/// no cluster, so the plan can neither route nor complete and no building effect
/// is ever created (the port also releases the dead plan target so the
/// constructor is not locked forever).</item>
/// <item><b>Player-flown Builder hull</b> — the port's same-sector rule for the
/// immediate <c>StartBuildingEffect</c> path is unchanged.</item>
/// </list>
/// Harness mirrors P157's cross-cluster live fixture (real cross-cluster warp
/// pair discovered at runtime, <c>ClearPoint</c>/<c>WarpClearance</c> placement).
/// </summary>
[Collection("LiveNetwork")]
public sealed class P1151CrossSectorConstructorBuildTests
{
    private static readonly string ArtRoot = TestArtRoot.Value;

    private static StaticCore Core()
    {
        var file = IgcReader.ParseFile(Path.Combine(ArtRoot, "PCore001.igc"));
        if (file.Wrapper != IgcWrapper.VersionAndDataSize)
            throw new InvalidDataException("PCore001.igc is not a static core");
        return StaticCore.Load(file);
    }

    private static Cfg Config(string map) => new()
    {
        ArtPath = ArtRoot,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        Games =
        [
            new Gm { Name = "P1151 Cross-Sector Constructor", Map = map, MapSeed = 1, Teams = 2, CivIds = [1, 3],
                SideNames = ["Alpha", "Bravo"], ShowMap = true },
        ],
    };

    private static LogonRequest Request(string name) => new()
    {
        CharacterName = name, ZoneTicket = [0x01, 0x02, 0x03, 0x04],
        CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 1151u, DwCookie = uint.MaxValue,
        CrcFileList = -1, SteamAuthTicket = new byte[16],
        SteamAuthTicketLength = 0, SteamID = 71500000000000151ul, DrmHash = "p1151cross",
    };

    private static int Pump(Srv server, Func<bool> done, int max)
    {
        int n = 0;
        while (!done() && n < max) { server.TickSim(); n++; Thread.Sleep(1); }
        return n;
    }

    private static Vector3 PositionOf(float[]? p) => p is { Length: 3 } ? new Vector3(p[0], p[1], p[2]) : Vector3.Zero;

    /// <summary>A position <paramref name="distance"/> units from
    /// <paramref name="anchor"/> with the best clearance to every warp of the
    /// sector (the P157 placement rule: never born inside an aleph volume).</summary>
    private static Vector3 ClearPoint(Sector sector, Vector3 anchor, float distance)
    {
        var warpPositions = sector.Warps
            .Where(w => w.Warp.Position is { Length: 3 })
            .Select(w => PositionOf(w.Warp.Position))
            .ToList();
        Vector3 best = anchor;
        float bestMin = -1f;
        for (int xi = -1; xi <= 1; xi++)
        for (int yi = -1; yi <= 1; yi++)
        for (int zi = -1; zi <= 1; zi++)
        {
            if (xi == 0 && yi == 0 && zi == 0) continue;
            var cand = anchor + new Vector3(xi, yi, zi).Normalize() * distance;
            float mn = float.MaxValue;
            foreach (var p in warpPositions) mn = MathF.Min(mn, (cand - p).Length());
            if (mn > bestMin) { bestMin = mn; best = cand; }
        }
        return best;
    }

    /// <summary>Native's crossable sphere is the scaled vortex (P238): placements
    /// must stay clear of it or the ship is dragged through an unrelated aleph.</summary>
    private static float WarpClearance(ResolvedWarp w) => Sector.WarpVisualScale * w.Warp.Radius + 425f;

    private static Vector3 WarpForward(ResolvedWarp w)
    {
        float[] f = w.Warp.Forward is { Length: 3 } v && (v[0] * v[0] + v[1] * v[1] + v[2] * v[2]) > 0f
            ? v : [1f, 0f, 0f];
        return new Vector3(f[0], f[1], f[2]).Normalize();
    }

    /// <summary>A real buildable tech-base station type (the constructor's
    /// <c>m_abmOrders</c> stand-in, <see cref="Ship.BuilderStationType"/>).</summary>
    private static DataStationTypeIGC BuildStationType(StaticCore core) => core.StationTypes.Values.First(s =>
        s.ClassId == 0 && (s.AabmBuild & DataAsteroidIGC.AabmBuildable) != 0);

    private static Asteroid Rock(short id, Vector3 position, short clusterId, short aabm, float radius = 60f) =>
        new(new DataAsteroidIGC(
            Signature: 1.0f,
            Position: [position.X, position.Y, position.Z], Up: [0f, 1f, 0f], Forward: [1f, 0f, 0f],
            Rotation: [0f, 1f, 0f, 0f], Ore: 0f, OreMax: 0f,
            AabmCapabilities: aabm, AsteroidId: id, HitPoints: 0f, Radius: (short)radius,
            ModelName: "roid.mdl", TextureName: "", IconName: "",
            ClusterId: clusterId, Name: $"P1151 rock {id}", Fraction: 0));

    private static bool IsDirectReply(ChatMessage chat) =>
        chat.ChatTarget is (int)ChatTarget.Individual or (int)ChatTarget.IndividualNoFilter;

    /// <summary>One booted 2-side server with a seated commander peer, a real
    /// Builder drone in sector A and (optionally) a real build rock in the
    /// neighbouring sector B, placed down the B-side exit warp's forward axis
    /// (the trajectory <c>ServerHost.HitWarpEvent</c> launches a crossing ship
    /// along).</summary>
    private sealed class World : IDisposable
    {
        public readonly Srv Server = new();
        public readonly FltBot Bot = new();
        public Mission Mission = null!;
        public Sector Home = null!, Remote = null!;
        public ResolvedWarp HomeWarp = null!, RemoteWarp = null!;
        public Asteroid RemoteRock = null!;
        public Ship Builder = null!, Peer = null!;
        public DataStationTypeIGC StationType;
        public short Side, BuilderDroneTypeId;
        public readonly List<(short Ship, short Rock)> Pending = [];

        public World(bool commanderFliesBuilder = false, bool revealRock = true)
        {
            Require.Artwork();
            var core = Core();
            StationType = BuildStationType(core);
            BuilderDroneTypeId = core.DroneTypes.First(kv => kv.Value.PilotType == Ship.PilotTypeBuilder).Key;
            var hull = commanderFliesBuilder
                ? core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmBuilder))
                : core.HullTypes.Values.OrderByDescending(h => h.ScannerRange).First();

            Server.SpawnInitialMinersAtBoot = false;
            Asteroid? rock = null;
            Ship? placed = null;
            Server.ShipSpawner = (_, m, id) =>
            {
                Mission = m;
                foreach (var sec in m.Sectors)
                {
                    var w = sec.Warps.FirstOrDefault(x => x.Destination is not null
                        && !ReferenceEquals(x.Destination, sec) && x.Partner() is not null);
                    if (w is null) continue;
                    Home = sec; HomeWarp = w; Remote = w.Destination!;
                    break;
                }
                if (Home is null) throw new InvalidOperationException("the map needs a cross-cluster warp pair");
                RemoteWarp = HomeWarp.Partner()!;
                Side = m.Sides[0].Id;

                var exit = PositionOf(RemoteWarp.Warp.Position);
                rock = Rock(7101, exit + WarpForward(RemoteWarp) * WarpClearance(RemoteWarp), Remote.Id, StationType.AabmBuild);
                m.PlaceAsteroid(rock, Remote);
                if (revealRock) rock.SideVisibility.RevealToSide(Side);   // P1032: a commander only targets a scouted rock

                // The commander's own ship, parked well clear of every aleph.
                var peer = new Ship(id, hull, ClearPoint(Home, PositionOf(HomeWarp.Warp.Position), WarpClearance(HomeWarp)),
                    Vector3.Zero, Orientation.Identity) { SideId = Side };
                m.PlaceShip(peer, Home);
                placed = peer;
                return (peer, Home);
            };

            Server.Boot(Config("XXV_simple.igc"));
            foreach (var m in Server.Missions) m.Stage = MissionStage.Started;   // bypass the ready-up lobby (P180)
            foreach (var m in Server.Missions) m.SeedStartingVisibility();

            Bot.Connect(Server.BoundPort, "p1151_cross");
            Bot.SendLogonRequest(Request("p1151_cross"));
            Pump(Server, () => Mission is not null && Bot.ShipAssignment is not null, 6000);
            Assert.NotNull(Mission);
            Assert.NotNull(Bot.ShipAssignment);
            RemoteRock = rock!;
            Peer = placed!;

            // The real constructor: side 0, PilotType == c_ptBuilder, configured
            // station type, standing by for a commander (FedSrv.CPP:11358-11366).
            Builder = Server.SpawnNpcShip(Mission, Home, Side,
                ClearPoint(Home, PositionOf(HomeWarp.Warp.Position), WarpClearance(HomeWarp) + 300f), BuilderDroneTypeId);
            Assert.Equal(Ship.PilotTypeBuilder, Builder.PilotType);
            Assert.True(Builder.IsNpc);
            Builder.BuilderStationType = StationType;
            Builder.WaitsForBuildOrder = true;
        }

        public void Order(short asteroidId) =>
            Bot.SendOrderChange(Builder.Id, OrderChange.CidBuild, OrderChange.CmdAccepted, IgcObjectType.Asteroid, asteroidId);

        public void ChatOrder(short asteroidId) =>
            Bot.SendChat("", ChatTarget.Individual, oidRecipient: Builder.Id, commandId: OrderChange.CidBuild,
                otTarget: (short)IgcObjectType.Asteroid, oidTarget: asteroidId);

        public void Dispose()
        {
            Bot.Dispose();
            Server.Dispose();
        }
    }

    /// <summary>⭐ Order path — a constructor ordered at a seen, capable rock ONE
    /// aleph away accepts, crosses the aleph, latches drilling on arrival at the
    /// rock's approach, registers the effect in the ROCK's sector and the station
    /// is actually built there.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Npc_constructor_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds()
    {
        Require.Artwork();
        using var w = new World();
        Assert.NotEqual(w.Home.Id, w.RemoteRock.Data.ClusterId);
        Assert.True(w.RemoteRock.SeenBySide(w.Side));
        w.Bot.ResetChatReceived();

        w.Order(w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 40);
        Assert.Same(w.RemoteRock, w.Builder.BuilderAsteroidTarget);   // accepted: travel before drilling
        Assert.Empty(w.Home.BuildingEffects);
        Assert.Empty(w.Remote.BuildingEffects);
        Assert.DoesNotContain(w.Bot.Chats, IsDirectReply);            // the order path has no native reply

        int transit = Pump(w.Server, () => w.Builder.Sector?.Id == w.Remote.Id, 40000);
        Assert.True(w.Builder.Sector?.Id == w.Remote.Id,
            $"constructor never crossed into sector {w.Remote.Name}/{w.Remote.Id} (ticks {transit}, still in " +
            $"{w.Builder.Sector?.Name}/{w.Builder.Sector?.Id})");
        Console.WriteLine($"P1151-1HOP: constructor {w.Builder.Id} crossed {w.Home.Name}→{w.Remote.Name} at tick {transit}");

        int buildStart = Pump(w.Server, () => w.Remote.BuildingEffects.Count > 0, 40000);
        var effect = Assert.Single(w.Remote.BuildingEffects);
        Assert.Same(w.RemoteRock, effect.Target);
        Assert.Same(w.Builder, effect.Builder);
        Assert.Equal(w.StationType.StationTypeId, effect.StationType.StationTypeId);
        Assert.Empty(w.Home.BuildingEffects);
        Console.WriteLine($"P1151-1HOP: drilling started at tick {buildStart} in {w.Remote.Name}");

        int done = Pump(w.Server, () => w.Remote.BuildingEffects.Count == 0, 4000);
        Assert.True(done < 4000, "the ordered build must complete");
        Assert.DoesNotContain(w.RemoteRock, w.Remote.Mineable);
        var station = Assert.Single(w.Remote.StationRuntimes,
            s => s.SideId == w.Side && s.Type.StationTypeId == w.StationType.StationTypeId);
        Assert.Equal(w.Remote.Id, station.Data.ClusterId);
        Console.WriteLine($"P1151-1HOP: station {station.StationId} '{station.Data.Name}' built at the ordered rock in {w.Remote.Name}");
    }

    /// <summary>⭐ Drone-chat path — the native commander order
    /// (<c>CommandToDrone</c>, a <c>CHAT_INDIVIDUAL</c> carrying
    /// <c>c_cidBuild</c>) over the same cross-aleph distance: "Affirmative.",
    /// travel, drilling, station.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Npc_constructor_chat_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds()
    {
        Require.Artwork();
        using var w = new World();
        w.Bot.ResetChatReceived();

        w.ChatOrder(w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 40);
        Assert.Same(w.RemoteRock, w.Builder.BuilderAsteroidTarget);
        Assert.Equal("Affirmative.", Assert.Single(w.Bot.Chats, IsDirectReply).Message);

        int transit = Pump(w.Server, () => w.Builder.Sector?.Id == w.Remote.Id, 40000);
        Assert.True(w.Builder.Sector?.Id == w.Remote.Id,
            $"chat-ordered constructor never crossed into sector {w.Remote.Id} (ticks {transit})");

        Pump(w.Server, () => w.Remote.BuildingEffects.Count > 0, 40000);
        var effect = Assert.Single(w.Remote.BuildingEffects);
        Assert.Same(w.RemoteRock, effect.Target);
        Assert.Same(w.Builder, effect.Builder);
        Assert.Empty(w.Home.BuildingEffects);

        int done = Pump(w.Server, () => w.Remote.BuildingEffects.Count == 0, 4000);
        Assert.True(done < 4000, "the chat-ordered build must complete");
        Assert.Single(w.Remote.StationRuntimes, s => s.SideId == w.Side);
        Console.WriteLine($"P1151-1HOP-CHAT: constructor {w.Builder.Id} built in {w.Remote.Name} from a drone-chat order");
    }

    /// <summary>⭐ Two sectors away — native's plan crosses both alephs
    /// (<c>GotoPlan::SetControls</c> re-paths at every cluster change,
    /// <c>Igc/common.cpp:1844-1922</c>) and the constructor builds in the target
    /// sector at the far end.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Npc_constructor_ordered_two_sectors_away_crosses_both_alephs_and_builds()
    {
        Require.Artwork();
        using var server = new Srv();
        server.SpawnInitialMinersAtBoot = false;
        var core = Core();
        var stationType = BuildStationType(core);
        var builderType = core.DroneTypes.First(kv => kv.Value.PilotType == Ship.PilotTypeBuilder).Key;
        Mission? mission = null;
        Sector? plato = null, omega = null;
        Asteroid? rock = null;
        short side = 0;

        server.ShipSpawner = (_, m, id) =>
        {
            mission = m;
            plato = m.Sectors.First(s => s.Id == 1060);   // start (side 1 home in the debug arena)
            omega = m.Sectors.First(s => s.Id == 1053);   // two hops away (Plato → Alderan → Omega)
            side = m.Sides[0].Id;
            var entry = omega.Warps.First(w => w.Partner() is not null && !ReferenceEquals(w.Destination, omega));
            var pos = PositionOf(entry.Warp.Position) + WarpForward(entry) * WarpClearance(entry);
            rock = Rock(7102, pos, omega.Id, stationType.AabmBuild);
            m.PlaceAsteroid(rock, omega);
            rock.SideVisibility.RevealToSide(side);
            var hull = m.Core.HullTypes.Values.OrderByDescending(h => h.ScannerRange).First();
            var homeWarp = plato.Warps.First(w => w.Destination is not null);
            var peer = new Ship(id, hull, ClearPoint(plato, PositionOf(homeWarp.Warp.Position), WarpClearance(homeWarp)),
                Vector3.Zero, Orientation.Identity) { SideId = side };
            m.PlaceShip(peer, plato);
            return (peer, plato);
        };

        server.Boot(Config("m2xspiderw.igc"));
        foreach (var m in server.Missions) m.Stage = MissionStage.Started;   // bypass the ready-up lobby (P180)
        foreach (var m in server.Missions) m.SeedStartingVisibility();
        using var bot = new FltBot();
        bot.Connect(server.BoundPort, "p1151_twohop");
        bot.SendLogonRequest(Request("p1151_twohop"));
        Pump(server, () => mission is not null && bot.ShipAssignment is not null, 6000);
        Assert.NotNull(mission);
        var m2 = mission!;
        var start = m2.Sectors.First(s => s.Id == plato!.Id);
        Assert.NotEqual(plato!.Id, omega!.Id);
        // Sanity: Plato → Omega really is two hops (the first warp leads elsewhere).
        var first = start.FindPathToward(m2.Sectors.First(s => s.Id == omega!.Id));
        Assert.NotNull(first);
        Assert.NotEqual(omega!.Id, first!.Destination!.Id);

        var builder = server.SpawnNpcShip(m2, start, side,
            ClearPoint(start, PositionOf(plato!.Warps.First(w => w.Destination is not null).Warp.Position), WarpClearance(plato!.Warps.First(w => w.Destination is not null)) + 300f),
            builderType);
        builder.BuilderStationType = stationType;
        builder.WaitsForBuildOrder = true;

        bot.SendOrderChange(builder.Id, OrderChange.CidBuild, OrderChange.CmdAccepted, IgcObjectType.Asteroid, rock!.Data.AsteroidId);
        Pump(server, () => false, 40);
        Assert.Same(rock, builder.BuilderAsteroidTarget);

        int hop1 = Pump(server, () => builder.Sector is { } s && s.Id != start.Id, 60000);
        Assert.True(hop1 < 60000, $"constructor never left {start.Name}/{start.Id}");
        var afterFirst = builder.Sector!;
        int hop2 = Pump(server, () => builder.Sector?.Id == omega!.Id, 60000);
        Assert.True(builder.Sector?.Id == omega!.Id,
            $"constructor never crossed the second aleph into {omega!.Name}/{omega!.Id} " +
            $"(ticks {hop2}, in {builder.Sector?.Name}/{builder.Sector?.Id}, first hop {afterFirst.Name})");
        Console.WriteLine($"P1151-2HOP: {start.Name}→{afterFirst.Name}→{builder.Sector!.Name} at ticks {hop1}+{hop2}");

        Pump(server, () => omega!.BuildingEffects.Count > 0, 60000);
        var effect = Assert.Single(omega!.BuildingEffects);
        Assert.Same(builder, effect.Builder);
        Assert.Same(rock, effect.Target);
        int done = Pump(server, () => omega!.BuildingEffects.Count == 0, 4000);
        Assert.True(done < 4000, "the two-hop build must complete");
        Assert.Contains(omega!.StationRuntimes, s => s.SideId == side && s.Type.StationTypeId == stationType.StationTypeId);
        Console.WriteLine($"P1151-2HOP: station built in {omega!.Name} by a constructor ordered two sectors away");
    }

    /// <summary>P1032 regression — an UNSEEN rock in another sector is still
    /// refused silently (no chat, no travel objective, no effect).</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Unseen_rock_in_another_sector_is_still_refused_silently()
    {
        Require.Artwork();
        using var w = new World(revealRock: false);
        Assert.False(w.RemoteRock.SeenBySide(w.Side));
        w.Bot.ResetChatReceived();

        w.Order(w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 60);

        Assert.Null(w.Builder.BuilderAsteroidTarget);
        Assert.DoesNotContain(w.Bot.Chats, IsDirectReply);
        Assert.Empty(w.Home.BuildingEffects);
        Assert.Empty(w.Remote.BuildingEffects);
        Assert.Equal(w.Home.Id, w.Builder.Sector?.Id);
    }

    /// <summary>H-18 — the single-commitment answer now comes from the ROCK's
    /// sector: a rock another constructor has actually committed to (in its own
    /// sector, one aleph away) is refused silently; a rock a rival is only
    /// TRAVELLING to is accepted, exactly as native (its <c>c_cidBuild</c> case
    /// has no commitment test, shipIGC.h:1695-1707; only the arrival collision
    /// checks <c>GetBuildingEffect() == NULL</c>, shipIGC.cpp:881).</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Committed_rock_in_another_sector_is_refused_but_a_rival_in_transit_is_allowed()
    {
        Require.Artwork();
        using var w = new World();
        var rival = w.Server.SpawnNpcShip(w.Mission, w.Remote, w.Side,
            PositionOf(w.RemoteWarp.Warp.Position) + WarpForward(w.RemoteWarp) * (WarpClearance(w.RemoteWarp) + 200f),
            w.BuilderDroneTypeId);
        rival.BuilderStationType = w.StationType;
        rival.WaitsForBuildOrder = true;

        // (a) A rival constructor is already travelling to the rock — native
        // allows a second order at the same rock (no commitment rule).
        rival.BuilderAsteroidTarget = w.RemoteRock;
        Assert.Empty(w.Remote.BuildingEffects);
        w.Bot.ResetChatReceived();
        w.Order(w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 40);
        Assert.Same(w.RemoteRock, w.Builder.BuilderAsteroidTarget);
        Assert.Empty(w.Remote.BuildingEffects);

        // (b) The rival actually commits (a registered effect in the rock's own
        // sector) — H-18 refuses the second constructor, silently.
        var effect = w.Remote.StartBuildingEffect(rival, w.RemoteRock, w.StationType, w.Server.SimNow);
        rival.BuilderAsteroidTarget = null;
        w.Builder.BuilderAsteroidTarget = null;        // clear the accepted target for a clean observation
        w.Bot.ResetChatReceived();
        w.Order(w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 40);
        Assert.Null(w.Builder.BuilderAsteroidTarget);
        Assert.DoesNotContain(w.Bot.Chats, IsDirectReply);
        Assert.Same(effect, Assert.Single(w.Remote.BuildingEffects));
        Assert.Empty(w.Home.BuildingEffects);
    }

    /// <summary>⭐ Rock consumed by an enemy station while the constructor is en
    /// route — native behaviour: the ordered model has no cluster, so
    /// <c>GotoPlan</c> neither routes nor completes (<c>Igc/common.cpp:1873-1922</c>,
    /// <c>:2319-2322</c>) and no building effect is ever created
    /// (<c>shipIGC.cpp:881</c> gates on <c>GetBuildingEffect() == NULL</c> and the
    /// asteroid is gone). The port releases the dead plan target so the
    /// constructor is not locked forever.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Rock_consumed_by_an_enemy_station_while_en_route_never_builds()
    {
        Require.Artwork();
        using var w = new World();
        w.Bot.ResetChatReceived();
        w.Order(w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 40);
        Assert.Same(w.RemoteRock, w.Builder.BuilderAsteroidTarget);

        var enemySide = w.Mission.Sides.Single(s => s.Id != w.Side);
        var enemyStation = w.Remote.BuildStation(w.RemoteRock, enemySide, w.StationType, w.Server.SimNow,
            new bool[w.Mission.Sides.Count]);
        Assert.Same(enemyStation, w.RemoteRock.ConstructedStation);
        Assert.DoesNotContain(w.RemoteRock, w.Remote.Mineable);

        Pump(w.Server, () => w.Builder.BuilderAsteroidTarget is null, 4000);
        Assert.Null(w.Builder.BuilderAsteroidTarget);   // released, not left drilling empty space
        Pump(w.Server, () => false, 400);
        Assert.Empty(w.Home.BuildingEffects);
        Assert.Empty(w.Remote.BuildingEffects);
        Assert.Equal(w.Remote.Id, enemyStation.Data.ClusterId);
        Assert.DoesNotContain(w.Remote.StationRuntimes, s => s.SideId == w.Side);
        Console.WriteLine($"P1151-CONSUMED: rock {w.RemoteRock.Data.AsteroidId} consumed by station {enemyStation.StationId} — " +
            $"no SIDE-{w.Side} building effect, constructor released its dead target");
    }

    /// <summary>Player-flown Builder hull — item 3: the port's immediate
    /// <c>StartBuildingEffect</c> path keeps its same-sector rule (a player can
    /// only build where they are), so a rock in another sector stays a silent
    /// no-op exactly as before this task.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Player_flown_builder_hull_at_a_rock_in_another_sector_is_refused()
    {
        Require.Artwork();
        using var w = new World(commanderFliesBuilder: true);
        var self = w.Peer;
        Assert.False(self.IsNpc);
        Assert.True(self.HullType.HasCapability(DataHullTypeIGC.HabmBuilder));
        self.BuilderStationType = w.StationType;
        w.Bot.ResetChatReceived();

        w.Bot.SendOrderChange(self.Id, OrderChange.CidBuild, OrderChange.CmdAccepted,
            IgcObjectType.Asteroid, w.RemoteRock.Data.AsteroidId);
        Pump(w.Server, () => false, 120);

        Assert.Empty(w.Home.BuildingEffects);
        Assert.Empty(w.Remote.BuildingEffects);
        Assert.DoesNotContain(w.Bot.Chats, IsDirectReply);
        Assert.Equal(w.Home.Id, self.Sector?.Id);

        // The same-sector rule the player keeps is still the immediate effect path:
        // a rock in the player's OWN sector registers construction at once.
        var near = Rock(7103, new Vector3(900f, 900f, 900f), w.Home.Id, w.StationType.AabmBuild);
        w.Mission.PlaceAsteroid(near, w.Home);
        near.SideVisibility.RevealToSide(w.Side);
        w.Bot.SendOrderChange(self.Id, OrderChange.CidBuild, OrderChange.CmdAccepted,
            IgcObjectType.Asteroid, near.Data.AsteroidId);
        Pump(w.Server, () => w.Home.BuildingEffects.Count > 0, 400);
        var effect = Assert.Single(w.Home.BuildingEffects);
        Assert.Same(near, effect.Target);
        Assert.Same(self, effect.Builder);
        Console.WriteLine("P1151-PLAYER: cross-sector rock refused; same-sector rock starts construction immediately (port path kept)");
    }
}
