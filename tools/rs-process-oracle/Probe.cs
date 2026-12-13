using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using DataStationTypeIGC = Allegiance.Core.DataStationTypeIGC;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Cfg = Allegiance.Server.ServerConfig;
using Srv = Allegiance.Server.Server;

namespace RsProcessOracle;

/// <summary>
/// Prints the booted mission's join-relevant world fixture so the Rust
/// `session::join` engine is projected from the committed synthetic core and map: the mission
/// params block, the static core's hull table, the rank/treasure/game-state
/// catalogs, and every sector's cluster record with its warps, asteroids and
/// stations (payload bytes from the shipped C# record encoders, selection flags
/// from the live per-side visibility state).
/// </summary>
internal static class Probe
{
    public static int Run(TextWriter stdout)
    {
        using var server = Program.Boot(Program.ConfigPath!);
        return Write(server, stdout);
    }
    internal static int Write(Srv server, TextWriter stdout)
    {
        var config = Allegiance.Server.ServerConfigLoader.Load(Program.ConfigPath!, []);
        var mission = server.Missions[0];
        mission.SeedStartingVisibility();

        var sides = new JsonArray();
        foreach (var side in mission.Sides)
        {
            var buckets = new JsonArray();
            foreach (var bucket in side.Buckets)
                buckets.Add(new JsonObject
                {
                    ["id"] = bucket.Id,
                    ["money"] = bucket.InvestedMoney,
                    ["timeMs"] = bucket.InvestedMilliseconds,
                });
            var development = side.DevelopmentTechs.ToBytes();
            var initial = side.InitialTechs.ToBytes();
            sides.Add(new JsonObject
            {
                ["buckets"] = buckets,
                ["developmentTechs"] = Program.Hex(development),
                ["id"] = side.Id,
                ["initialTechs"] = Program.Hex(initial),
                ["civId"] = side.Civilization.CivilizationId,
                ["name"] = side.Name,
                ["rgba"] = new JsonArray(
                    BitConverter.SingleToUInt32Bits(side.ColorR),
                    BitConverter.SingleToUInt32Bits(side.ColorG),
                    BitConverter.SingleToUInt32Bits(side.ColorB),
                    BitConverter.SingleToUInt32Bits(side.ColorA)),
            });
        }

        var maps = new JsonArray();
        foreach (var map in (StaticMapRecord[])Program.Get(server, "_staticMaps")!)
            maps.Add(new JsonObject
            {
                ["file"] = map.FileName,
                ["friendly"] = map.FriendlyName,
                ["teams"] = map.Teams,
            });

        var hulls = new JsonArray();
        foreach (var hull in mission.Core.HullTypes.Values.OrderBy(h => h.HullId))
        {
            var ship = new Ship(0, hull, Allegiance.Core.Collision.Vector3.Zero, Allegiance.Core.Collision.Vector3.Zero, Orientation.Identity);
            var envelope = new SetCluster
            {
                SectorId = 0,
                Ship = ServerShipUpdate.FromModel(0, ship, 0),
                Cookie = 0,
            }.Encode();
            hulls.Add(new JsonObject
            {
                ["id"] = hull.HullId,
                ["name"] = hull.Name,
                ["freshUpdate"] = Program.Hex(envelope.AsSpan(6, 47).ToArray()),
            });
        }

        // The embedded MissionParams block (params offsets 0..252 of MISSIONDEF).
        var paramsDef = new MissionDef
        {
            Params = (MissionParamsMsg)Program.Call(server, "ParamsOf", mission)!,
        };
        string paramsBlock = Program.Hex(paramsDef.Encode().AsSpan(4, 252).ToArray());

        var rankTable = (RankInfo)Program.Get(server, "_rankTable")!;
        var treasureSets = mission.Core.TreasureSets.Count > 0
            ? Program.Hex(TreasureSets.FromCatalog(mission.Core.TreasureSets.Values).Encode())
            : null;
        string gameState = Program.Hex(GameState.ForMission(mission).Encode());
        string clusterInfo = Program.Hex(ClusterInfo.FromSectors(mission.Sectors).Encode());

        // The port-only P759 briefing projection is Brotli JSON (the Rust crate
        // now regenerates it from the same decoded core/civ/goal facts). Keep the
        // original C# payload as the independent per-(side, cluster) reference.
        var capture = new Program.Capture();
        var briefing = new JsonArray();
        foreach (var side in mission.Sides)
        {
            foreach (var sector in mission.Sectors)
            {
                capture.Packets.Clear();
                Program.Set(server, "_testSendCapture",
                    new Action<ConnectionId, byte[]>(capture.Add));
                try
                {
                    Program.Call(server, "SendMissionBriefingInfo",
                        new ConnectionId(9000), mission, side, sector.Name);
                }
                finally
                {
                    Program.Set(server, "_testSendCapture", null);
                }
                foreach (var packet in capture.Packets)
                {
                    var messages = (JsonArray)packet["messages"]!;
                    briefing.Add(new JsonObject
                    {
                        ["sideId"] = side.Id,
                        ["cluster"] = sector.Name,
                        ["hex"] = messages[0]!["hex"]!.GetValue<string>(),
                    });
                }
            }
        }

        DataHullTypeIGC? worldSpawnHull = mission.Core.HullTypes.Values
            .Where(h => h.Name.Contains("Scout", StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.HullId)
            .Select(h => (DataHullTypeIGC?)h)
            .FirstOrDefault()
            ?? mission.Core.HullTypes.Values.OrderBy(h => h.HullId)
                .Select(h => (DataHullTypeIGC?)h).FirstOrDefault();
        var npcs = new JsonArray();
        foreach (var ship in mission.GetShips())
        {
            if (!ship.IsNpc) continue;
            var info = (PlayerInfo)Program.Call(server, "BuildPlayerInfo", ship,
                ship.SideId ?? (short)-1, null, 0, 0, 0, (short)0)!;
            npcs.Add(new JsonObject
            {
                ["hullId"] = ship.HullType.HullId,
                ["id"] = ship.Id,
                ["playerInfo"] = Program.Hex(info.Encode()),
                ["sectorId"] = ship.Sector?.Id,
                ["sideId"] = ship.SideId ?? (short)-2,
                ["stationId"] = ship.StationId ?? (short)-1,
            });
        }
        var sectors = new JsonArray();
        foreach (var sector in mission.Sectors)
        {
            var warps = new JsonArray();
            foreach (var warp in sector.Warps)
                warps.Add(new JsonObject
                {
                    ["warpId"] = warp.Warp.WarpId,
                    ["clusterId"] = warp.Warp.ClusterId,
                    ["destinationId"] = warp.Warp.DestinationId,
                    ["seen"] = Seen(warp.SeenBySide),
                    ["hex"] = Program.Hex(warp.Warp.Encode()),
                });
            var asteroids = new JsonArray();
            foreach (var asteroid in sector.Mineable)
            {
                string? effect = asteroid.BuildingEffect is { } be
                    ? Program.Hex(((ExportBuildingEffect)Program.Call(server, "BuildingEffectExport", be)!)
                        .Encode())
                    : null;
                asteroids.Add(new JsonObject
                {
                    ["asteroidId"] = asteroid.Data.AsteroidId,
                    ["clusterId"] = asteroid.Data.ClusterId,
                    ["seen"] = Seen(asteroid.SeenBySide),
                    ["hex"] = Program.Hex(asteroid.Data.Encode()),
                    ["buildingEffect"] = effect,
                });
            }
            var stations = new JsonArray();
            foreach (var station in sector.StationRuntimes)
                stations.Add(new JsonObject
                {
                    ["stationId"] = station.StationId,
                    ["typeId"] = station.Data.StationTypeId,
                    ["sideId"] = station.SideId,
                    ["clusterId"] = station.Data.ClusterId,
                    ["seen"] = Seen(station.SeenBySide),
                    ["restart"] = station.Type.HasCapability(DataStationTypeIGC.SabmRestart),
                    ["hex"] = Program.Hex(ExportStation.FromStation(station.Data).Station.Encode()),
                });
            var probes = new JsonArray();
            var mines = new JsonArray();
            foreach (var model in sector.Models)
            {
                if (model is Allegiance.Core.Sim.Probe probe)
                    probes.Add(new JsonObject { ["id"] = probe.Id, ["seen"] = Seen(probe.SeenBySide) });
                else if (model is Allegiance.Core.Sim.Mine mine)
                    mines.Add(new JsonObject { ["id"] = mine.Id });
            }
            sectors.Add(new JsonObject
            {
                ["id"] = sector.Id,
                ["name"] = sector.Name,
                ["homeSector"] = sector.Cluster.HomeSector,
                ["cluster"] = Program.Hex(sector.Cluster.Encode()),
                ["warps"] = warps,
                ["asteroids"] = asteroids,
                ["stations"] = stations,
                ["probes"] = probes,
                ["mines"] = mines,
            });
        }

        // Per-side fresh SET_CLUSTER body: EffectiveMaxEnergy reads the side's
        // GA, so a ship's energy fraction differs per side (a real spawn is
        // placed on its side before the first encode).
        var freshBySide = new JsonArray();
        if (worldSpawnHull is { } spawnHullType)
        {
            foreach (var side in mission.Sides)
            {
                var probeShip = new Ship(0, spawnHullType,
                    Allegiance.Core.Collision.Vector3.Zero, Allegiance.Core.Collision.Vector3.Zero,
                    Allegiance.Core.Sim.Orientation.Identity) { SideId = side.Id };
                mission.PlaceShip(probeShip, mission.Sectors[0]);
                var envelope = new SetCluster
                {
                    SectorId = 0,
                    Ship = ServerShipUpdate.FromModel(0, probeShip, 0),
                    Cookie = 0,
                }.Encode();
                freshBySide.Add(new JsonObject
                {
                    ["sideId"] = side.Id,
                    ["hex"] = Program.Hex(envelope.AsSpan(6, 47).ToArray()),
                });
            }
        }
        JsonNode? freshLoadout = null;
        try
        {
            var spawned = Program.Call(server, "SpawnDefaultShip", mission, unchecked((short)65000), null)!;
            var tuple = (System.Runtime.CompilerServices.ITuple)spawned;
            var ship = (Ship)tuple[0]!;
            var ack = new BuyLoadoutAck
            {
                HullId = ship.HullType.HullId,
                Parts = ship.ExportInventoryForAck(),
                FBoughtEverything = false,
                FLaunch = false,
            }.Encode();
            freshLoadout = new JsonObject
            {
                ["hullId"] = ship.HullType.HullId,
                ["hex"] = Program.Hex(ack),
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[probe] fresh loadout unavailable: {e.Message}");
        }
        var result = new JsonObject
        {
            ["briefing"] = briefing,
            ["clusterInfo"] = clusterInfo,
            ["cookie"] = mission.Cookie,
            ["freshLoadout"] = freshLoadout,
            ["freshUpdateBySide"] = freshBySide,
            ["spawnHullId"] = worldSpawnHull?.HullId,
            ["gameState"] = gameState,
            ["hulls"] = hulls,
            ["maps"] = maps,
            ["npcs"] = npcs,
            ["params"] = paramsBlock,
            ["rankInfo"] = Program.Hex(rankTable.Encode()),
            ["sectors"] = sectors,
            ["sides"] = sides,
            ["staticCore"] = System.IO.Path.GetFileNameWithoutExtension(config.StaticCore),
            ["coreVersion"] = mission.Core.Version,
            ["treasureSets"] = treasureSets,
            ["seed"] = Program.Configured ? config.BenchmarkSeed ?? 0 : 20261207,
        };
        var research = new JsonArray();
        foreach (var side in mission.Sides)
            if (Program.Call(server, "ResearchBriefingFor", mission, side) is ResearchBriefing selected)
                research.Add(System.Text.Json.JsonSerializer.SerializeToNode(selected, ResearchBriefingJsonContext.Default.ResearchBriefing));
        if (research.Count != 0) result["researchBriefings"] = research;
        stdout.Write(Program.Print(result));
        return 0;
    }

    private static JsonArray Seen(Func<short, bool> seen) =>
        new(Enumerable.Range(0, 6).Select(side => (JsonNode)seen((short)side)).ToArray());
}
