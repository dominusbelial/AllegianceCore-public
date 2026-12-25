using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.TestInfra;

/// <summary>SM1 — a client's world on a real map, made of the messages a server sends. Also compiled into the tests.</summary>
internal sealed class SectorMapScene
{
    public const short Me = 10;
    // The six side colours of a game (gold, blue, purple, green, pink, mint).
    private static readonly (byte R, byte G, byte B)[] Colors = [(188, 160, 0), (0, 138, 217), (156, 16, 102), (50, 140, 20), (255, 145, 145), (50, 200, 125)];

    public readonly StaticCore Core;
    public readonly ShopCatalog? Catalog;
    public readonly MissionMap Map;
    public readonly ClientWorld World;
    public readonly FlightMinimapInputs Inputs = new();
    public readonly short[] Sectors;
    public readonly short Fighter, Pod, RipcordHull;
    private short _next = 100;

    public static string Art => ExternalPaths.Resolve(ExternalResourceKind.Artwork);

    public SectorMapScene(string map, int teams)
    {
        Core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(Art, "PCore001.igc")));
        Catalog = ShopCatalog.FromCore(Core);
        Map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(Art, map)));
        Sectors = [.. Map.Clusters.Select(c => c.ClusterId)];
        Pod = Core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmLifepod)).HullId;
        Fighter = Core.HullTypes.Values.First(h => !h.HasCapability((short)(DataHullTypeIGC.HabmLifepod
            | DataHullTypeIGC.HabmIsRipcordTarget | DataHullTypeIGC.HabmIsLtRipcordTarget | DataHullTypeIGC.HabmCanLtRipcord))).HullId;
        RipcordHull = Core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmIsRipcordTarget)).HullId;

        World = new ClientWorld { MissionCoreResolver = _ => Core };
        World.Apply(new MissionDef { SzIGCStaticFile = "pcore001", Stage = MissionStageMessage.StageStarted, Params = new() });
        World.Apply(new JoinedMission { ShipId = Me });
        World.Apply(new SideRoster { Sides = [.. Enumerable.Range(0, teams).Select(i => new SideRoster.SideRecord((short)i, 1, 1, "Team " + i,
            Colors[i].R / 255f, Colors[i].G / 255f, Colors[i].B / 255f))] });
        World.Apply(new PlayerInfo { ShipId = Me, ISide = 0, CharacterName = "Pilot" });
        foreach (var cluster in Map.Clusters) World.Apply(new ExportCluster { Cluster = cluster });
        var home = Map.Warps.ToDictionary(w => w.WarpId, w => w.ClusterId);
        World.Apply(new ClusterInfo
        {
            Clusters = [.. Sectors.Select(s => new ClusterInfo.ClusterEntry(s, false))],
            Warps = [.. Map.Warps.Where(w => home.ContainsKey(w.DestinationId)).Select(w => new ClusterInfo.WarpEdge(w.ClusterId, home[w.DestinationId]))],
        });
        World.Apply(new SetCluster { SectorId = Sectors[0], Ship = ServerShipUpdate.FromModel(Me,
            new Ship(Me, Core.HullTypes[Fighter], Vector3.Zero, Vector3.Zero, Orientation.Identity), 1000) });
        World.Apply(new ExportShip { ShipId = Me, HullId = Fighter, SideId = 0, CharacterName = "Pilot" });
        Status(Me, Fighter, Sectors[0]);
    }

    public void Status(short ship, short hull, short sector, byte state = ShipStatusMessage.StateFlying, bool unknown = false, short station = -1) =>
        World.Apply(new ShipStatusMessage { ShipId = ship, HullId = hull, SectorId = sector, StationId = station, ParentId = -1, State = state, Unknown = unknown });

    public short Ship(short side, short sector, short? hull = null, byte state = ShipStatusMessage.StateFlying)
    {
        short id = _next++;
        World.Apply(new ExportShip { ShipId = id, HullId = hull ?? Fighter, SideId = side, CharacterName = "S" + id });
        Status(id, hull ?? Fighter, sector, state);
        return id;
    }

    public short Station(short side, short sector, short capability)
    {
        short id = _next++;
        var type = Core.StationTypes.Values.First(t => t.HasCapability(capability));
        World.Apply(new ExportStation { Station = new([0, 0, 100], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], sector, side, id, type.StationTypeId, 255, 255, "Base " + id) });
        return id;
    }

    public void Rip(IgcObjectType kind, short id, short sector) =>
        World.Apply(new RipcordActivate { ShipidRipcord = Me, OtRipcord = (short)kind, OidRipcord = id, SidRipcord = sector });

    public void Update(long ms, SectorMapContext context = default) => Inputs.Capture(World, Catalog, Me, ms, context);

    /// <summary>A large battle: every team owns a corner, the fronts are full, and small groups are on the way.</summary>
    public void Battle(int teams, int ships, int seed = 5)
    {
        var random = new Random(seed);
        for (short side = 0; side < teams; side++)
        {
            short at = Sectors[side * Sectors.Length / teams];
            Station(side, at, DataStationTypeIGC.SabmRipcord);
            if (Sectors.Length > teams * 2) Station(side, Sectors[(side * Sectors.Length / teams + 1) % Sectors.Length], DataStationTypeIGC.SabmRestart);
        }
        // Two fronts take half of the ships.
        short front = Sectors[Sectors.Length / 3], second = Sectors[Sectors.Length * 2 / 3];
        for (int i = 0; i < ships - 1; i++)
        {
            double where = random.NextDouble();
            short sector = where < .33 ? front : where < .52 ? second : Sectors[random.Next(Sectors.Length)];
            Ship((short)(i % teams), sector, i % 37 == 0 ? RipcordHull : null);
        }
    }
}
