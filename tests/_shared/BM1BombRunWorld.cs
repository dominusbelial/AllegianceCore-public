using System.Reflection;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.TestInfra;

/// <summary>BM1 — what one client of side 0 is told: a home with a shop in sector 1, an enemy base in sector 3, one aleph on the way.</summary>
internal static class BM1BombRunWorld
{
    public const short Home = 100, Enemy = 200, FarEnemy = 201;
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static readonly Lazy<StaticCore> Loaded = new(() => StaticCore.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "PCore001.igc"))));
    public static StaticCore Core => Loaded.Value;
    public static short Hull(Func<DataHullTypeIGC, bool> which) => Core.HullTypes.Values.Where(which).OrderBy(h => h.HullId).First().HullId;
    public static short Bomber => Hull(h => h.Name == "Bomber");
    public static short Pod => Hull(h => h.HasCapability(DataHullTypeIGC.HabmLifepod));
    public static short Fighter => Hull(h => h.Name == "Fighter");

    public static void Fill(ClientWorld world)
    {
        void Put(string property, object? value) => typeof(ClientWorld).GetProperty(property, Any)!.SetValue(world, value);
        Put("MissionCore", Core);
        Put("Graph", new ClusterGraph { Warps = [new(1, 2), new(2, 1), new(2, 3), new(3, 2), new(3, 4), new(4, 3)] });
        var civ = Core.Civilizations.Values.OrderBy(c => c.CivilizationId).First(c => Core.StationTypes.ContainsKey(c.InitialStationTypeId));
        Put("SideRoster", new SideRoster { Sides = [new(0, civ.CivilizationId, 9, "Iron"), new(1, civ.CivilizationId, 9, "Bios")] });
        Techs(world, all: true);
        foreach (var (id, side, sector, name) in new[] { (Home, (short)0, (short)1, "Garrison"), (Enemy, (short)1, (short)3, "Outpost Nine"), (FarEnemy, (short)1, (short)4, "Garrison") })
            world.Apply(new ExportStation { Station = new DataStationIGC([0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 0, 0, 1], sector, side, id, civ.InitialStationTypeId, 255, 255, name) });
    }

    /// <summary>With every tech the shop sells bombers; without any it does not.</summary>
    public static void Techs(ClientWorld world, bool all)
    {
        var techs = (Dictionary<short, TechTreeBitMask>)typeof(ClientWorld).GetField("_developmentTechsBySideId", Any)!.GetValue(world)!;
        techs[0] = all ? Core.ComputeRequiredTechUnion() : TechTreeBitMask.Empty;
    }

    public static void Pilot(ClientWorld world, short id, string name, short side = 0) => world.Apply(new PlayerInfo { ShipId = id, ISide = side, CharacterName = name });

    public static void Docked(ClientWorld world, short id, short hull, short station = Home, short parent = -1) =>
        world.Apply(new ShipStatusMessage { ShipId = id, HullId = hull, SectorId = -1, StationId = station, ParentId = parent, State = ShipStatusMessage.StateDocked });

    public static void Flying(ClientWorld world, short id, short hull, short sector = 1, float x = 0, float whole = 1f)
    {
        world.Apply(new ShipStatusMessage { ShipId = id, HullId = hull, SectorId = sector, StationId = -1, ParentId = -1, State = ShipStatusMessage.StateFlying });
        var ship = world.Ships[id];
        typeof(ShipEntity).GetProperty("Latest", Any)!.SetValue(ship, ServerShipUpdate.FromValues(id, 0, new ControlData(0, 0, 0, 1f), 0u, new(x, 0, 0),
            Orientation.Identity, default, new float[3], whole, 1f, 1f, 1f, 1f, 0f, 0f));
        typeof(ShipEntity).GetProperty("OwnSight", Any)!.SetValue(ship, true);
    }

    public static void Purse(ClientWorld world, short id, int money) => world.Apply(new SetMoney { ShipId = id, Money = money });

    /// <summary>What the server tells the side when a mate's accepted order changes.</summary>
    public static void Accepted(ClientWorld world, short ship, short station, short command = OrderChange.CidAttack) => world.Apply(new OrderChange
    {
        ShipID = ship, Command = OrderChange.CmdAccepted, CommandId = station < 0 ? OrderChange.CidNone : command,
        ObjectType = station < 0 ? (IgcObjectType)(-1) : IgcObjectType.Station, ObjectID = station,
    });

    public static ChatMessage Line(short sender, short leader, string leaderName, string station = "Outpost Nine") => new()
    {
        SidSender = sender, ChatTarget = (int)ChatTarget.Team, OidRecipient = 0, OtTarget = (short)IgcObjectType.Ship, OidTarget = leader, CommandID = -1,
        Message = Allegiance.Tools.McpSpawner.BombMissionBook.Line(station, leaderName),
    };
}
