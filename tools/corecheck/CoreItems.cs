using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.StaticCoreText;

namespace Allegiance.Tools.CoreCheck;

/// <summary>One thing in a core, with every value a core table shows for it.</summary>
public sealed record CoreItem(string Kind, int Id, string Name, int Order, List<(string Column, string Value)> Fields)
{
    public string Title => Kind == CoreItems.ConstantKind ? $"{Kind} \"{Name}\"" : $"{Kind} \"{Name}\" (number {Id})";
    public string? Value(string column) => Fields.Where(f => f.Column == column).Select(f => f.Value).FirstOrDefault();
}

/// <summary>
/// The records of a core as named items. The values come from the same codecs that write the text tables
/// (<see cref="StaticCoreRoundtrip.Lines"/>), so a column here has the title a core editor sees.
/// </summary>
public static class CoreItems
{
    public const string ConstantKind = "Constant";
    public const string Ship = "Ship", Station = "Station", Research = "Research", Drone = "Drone", Faction = "Faction",
        Shot = "Shot", Missile = "Missile", Mine = "Mine", Chaff = "Chaff", Probe = "Probe", Gun = "Gun", Shield = "Shield",
        Cloak = "Cloak", Booster = "Booster", Pack = "Pack", Launcher = "Launcher", Treasure = "Treasure set";

    /// <summary>Order of the groups in a comparison.</summary>
    public static readonly string[] Kinds =
        [Faction, Ship, Station, Research, Drone, Gun, Shot, Launcher, Missile, Mine, Probe, Chaff, Shield, Cloak, Booster, Pack, Treasure, ConstantKind];

    public static readonly IReadOnlyDictionary<string, string> KindOfTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Constants"] = ConstantKind, ["TypesOfStations"] = Station, ["StationsSFX"] = Station, ["TypesOfProjectiles"] = Shot,
        ["ExpendableMissiles"] = Missile, ["ExpendableMines"] = Mine, ["ExpendableChaff"] = Chaff, ["ExpendableProbes"] = Probe,
        ["Expendables"] = Launcher, ["Weapons"] = Gun, ["Shields"] = Shield, ["Cloaks"] = Cloak, ["Afterburners"] = Booster,
        ["Packs"] = Pack, ["TypesOfShips"] = Ship, ["ShipsSFX"] = Ship, ["Hardpoints"] = Ship, ["Developments"] = Research,
        ["TypesOfDrones"] = Drone, ["Civilizations"] = Faction, ["TypesOfTreasures"] = Treasure, ["GlobalAttributes"] = "Bonus line",
    };

    public static string[] Columns(string table) => CoreFiles.Get(table).Header.Split('\t');
    public static bool IsCopy(string column) => column.StartsWith("COPY OF", StringComparison.Ordinal);
    public static bool IsTech(string column) => column.StartsWith("TECH ", StringComparison.Ordinal)
        || column.StartsWith("STARTING TECH", StringComparison.Ordinal);

    public static CoreTable NoNames { get; } = new();

    public static string KindOf(IgcObjectType type, ReadOnlySpan<byte> payload) => type switch
    {
        IgcObjectType.HullType => Ship,
        IgcObjectType.StationType => Station,
        IgcObjectType.Development => Research,
        IgcObjectType.DroneType => Drone,
        IgcObjectType.Civilization => Faction,
        IgcObjectType.ProjectileType => Shot,
        IgcObjectType.MissileType => Missile,
        IgcObjectType.MineType => Mine,
        IgcObjectType.ChaffType => Chaff,
        IgcObjectType.ProbeType => Probe,
        IgcObjectType.TreasureSet => Treasure,
        IgcObjectType.PartType when payload.Length == DataLauncherTypeIGC.Size => Launcher,
        IgcObjectType.PartType when payload.Length >= DataPartTypeIGC.Size => (EquipmentType)Bin.I16(payload, 376) switch
        {
            EquipmentType.Weapon => Gun, EquipmentType.Shield => Shield, EquipmentType.Cloak => Cloak,
            EquipmentType.Afterburner => Booster, EquipmentType.Pack => Pack, _ => "Part",
        },
        _ => "Record",
    };

    /// <summary>The names of native's damage and armour numbers (ConstantsDamageComment, missionigc.cpp:4246-4299).
    /// Native's Constants.csv comment passes the two numbers in the wrong order (missionigc.cpp:5419 against 4246);
    /// the first column is the damage type (missionigc.cpp:632, missionigc.h:155), so this one is right.</summary>
    public static string DamagePair(int damage, int defense) =>
        $"{CoreTable.ConstantsDamageComment(-1, damage)} against {CoreTable.ConstantsDamageComment(defense, -1)}";

    /// <summary>All items of a file whose records have already been checked for type, size and double numbers.</summary>
    public static List<CoreItem> Read(IgcFile file)
    {
        var items = new List<CoreItem>();
        var byRecord = new Dictionary<int, CoreItem>();
        var catalog = CoreCatalog.Build(file);
        int order = 0;
        foreach (var r in file.Records)
        {
            var b = file.Body.Span.Slice(r.PayloadOffset, r.Size);
            order++;
            if (r.Type == IgcObjectType.Constants) continue;
            int id = TypeCodecRegistry.RecordId(r.Type, b);
            string kind = KindOf(r.Type, b), name = r.Type switch
            {
                IgcObjectType.Civilization => Bin.Str(b, 8, 25),
                IgcObjectType.TreasureSet => Bin.Str(b, 0, 25),
                IgcObjectType.ProjectileType => ShotName(catalog, (short)id),
                IgcObjectType.MissileType or IgcObjectType.MineType or IgcObjectType.ChaffType or IgcObjectType.ProbeType
                    => Bin.Str(b, 99, 25),
                IgcObjectType.PartType when kind == Launcher
                    => catalog.LauncherDefs.TryGetValue(Bin.I16(b, 8), out var d) ? d.Name : "",
                _ => Bin.Str(b, 35, 25),
            };
            byRecord[r.PayloadOffset] = new(kind, id, name, order, []);
            items.Add(byRecord[r.PayloadOffset]);
        }

        int constant = 0;
        foreach (var (record, table, line) in StaticCoreRoundtrip.Lines(file, NoNames))
        {
            string[] cells = line.Split('\t'), columns = Columns(table);
            if (record.Type == IgcObjectType.Constants)
            {
                int n = constant++ - CoreTable.CFcidMax;
                items.Add(new(ConstantKind, constant - 1, n < 0
                    ? $"{constant - 1}: {CoreTable.ConstantsGlobalComment(constant - 1).Trim()}"
                    : DamagePair(n / CoreTable.CDefidMax, n % CoreTable.CDefidMax), 0, [("VALUE", cells[1])]));
                continue;
            }
            var item = byRecord[record.PayloadOffset];
            string prefix = table switch
            {
                "Hardpoints" => $"MOUNT {item.Fields.Count(f => f.Column.EndsWith(" FRAME NAME", StringComparison.Ordinal)) + 1} ",
                "ShipsSFX" or "StationsSFX" => "SOUND ",
                "GlobalAttributes" => "BONUS ",
                _ => "",
            };
            for (int i = 0; i < cells.Length; i++)
            {
                if (IsCopy(columns[i])) continue;
                if (table == "Expendables" ? i is 1 or >= 6 : i == 0) continue; // the number itself, or the expendable's own data
                item.Fields.Add((prefix + columns[i], cells[i]));
            }
        }

        foreach (var item in items)
        {
            // Text leaves out the bonuses of a research that has none.
            if (item.Kind == Research && item.Value("BONUS MAX SPEED") is null)
                foreach (string c in Columns("GlobalAttributes").Skip(2)) item.Fields.Add(("BONUS " + c, "1"));
            // The price, name and tech of a launcher are stored with what it launches.
            if (item.Kind is Missile or Mine or Chaff or Probe && catalog.LauncherDefs.TryGetValue((short)item.Id, out var d))
            {
                string[] c = Columns("Expendables");
                string[] v = [CoreTable.FormatInt(d.Price), CoreTable.FormatUInt(d.TimeToBuild), d.ModelName, d.IconName, d.Name,
                    d.Description, CoreTable.FormatInt((sbyte)d.GroupId), CoreTable.MaskToString(d.TtbmRequired), CoreTable.MaskToString(d.TtbmEffects)];
                for (int i = 0; i < v.Length; i++) item.Fields.Add((c[i + 6] is "MODEL NAME" or "ICON NAME" ? "LAUNCHER " + c[i + 6] : c[i + 6], v[i]));
            }
        }
        return items;
    }

    /// <summary>A shot has no name of its own; use what fires it.</summary>
    private static string ShotName(CoreCatalog catalog, short id)
    {
        var names = catalog.Weapons.Concat(catalog.Probes).Where(x => x.ProjectileTypeId == id).Select(x => x.Name).Distinct().ToList();
        return names.Count switch { 0 => "not used", 1 => names[0], _ => $"{names[0]} and {names.Count - 1} more" };
    }

    /// <summary>A stored value as a person writes it: a tech mask becomes its tech numbers.</summary>
    public static string Show(string column, string value)
    {
        if (value.Trim().Length == 0) return "(empty)";
        if (!IsTech(column)) return value.Trim();
        var bits = new bool[CoreTable.CTtbMax];
        return CoreTable.FromString(value, bits) ? Techs(bits) : value;
    }

    public static string Techs(IReadOnlyList<bool> bits)
    {
        var on = Enumerable.Range(0, bits.Count).Where(i => bits[i]).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        return on.Count switch { 0 => "no tech", 1 => "tech " + on[0], _ => "techs " + string.Join(", ", on) };
    }

    public static string Techs(byte[] mask)
    {
        var bits = new bool[CoreTable.CTtbMax];
        CoreTable.FromBytes(mask, bits);
        return Techs(bits);
    }
}
