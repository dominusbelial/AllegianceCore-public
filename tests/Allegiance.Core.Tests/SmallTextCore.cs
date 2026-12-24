using Allegiance.Core.StaticCoreText;

namespace Allegiance.Core.Tests;

/// <summary>
/// A small complete text core, written as tables here, so a test needs no artwork. Cells are set by table, the item's
/// number, and the column title. Shared by MA-049 (<c>corecheck</c>) and TC1 (<c>Text2Core</c>'s check).
/// </summary>
internal sealed class SmallCore : IDisposable
{
    private readonly Dictionary<string, List<string[]>> _tables = CoreFiles.Names.ToDictionary(n => n, _ => new List<string[]>());
    public string Folder { get; } = Path.Combine(StaticCoreRoundtrip.ScratchRoot(), "smallcore", Guid.NewGuid().ToString("N"));

    public SmallCore()
    {
        for (int i = 0; i < 440; i++) _tables["Constants"].Add([(i < 40 ? i : (i - 40) / 20).ToString(), "1", "c"]);
        Row("Civilizations", 1, ("NAME", "Reds"), ("INITIAL STATION TYPE ID", "1"), ("POD HULL TYPE ID", "2"));
        Row("GlobalAttributes", 1, ("COPY OF NAME", "Reds"));
        Row("TypesOfStations", 1, ("NAME", "Garrison"), ("ABILITIES", "CanRestartHere"));
        Row("TypesOfStations", 2, ("NAME", "Outpost"), ("SUCCESSOR STATION TYPE ID", "1"));
        Row("StationsSFX", 1);
        Row("StationsSFX", 2);
        Row("TypesOfDrones", 1, ("NAME", "Constructor"), ("PILOT TYPE", "6"), ("HULL TYPE ID", "3"));
        Row("TypesOfDrones", 2, ("NAME", "Miner"), ("PILOT TYPE", "0"), ("HULL TYPE ID", "3"));
        foreach (var (id, name) in new[] { (1, "Scout"), (2, "Lifepod"), (3, "Drone ship") })
        {
            Row("TypesOfShips", id, ("NAME", name), ("SPEED", "100"));
            Row("Hardpoints", id);
            Row("ShipsSFX", id);
        }
        Set("TypesOfShips", 1, "PREFERRED PART TYPES", "1 -1");
        Row("TypesOfProjectiles", 1);
        Row("Weapons", 1, ("NAME", "Gat Gun"), ("PRICE", "100"));
        Row("Shields", 10, ("NAME", "Small Shield"));
        Row("Cloaks", 11, ("NAME", "Cloak"));
        Row("Afterburners", 12, ("NAME", "Booster"));
        Row("Packs", 13, ("NAME", "Ammo"), ("TYPE", "0"), ("AMOUNT", "100"));
        Row("ExpendableMissiles", 1);
        Row("Expendables", 1, ("PART ID", "20"), ("NAME", "Seeker"), ("PRICE", "50"));
        Row("Developments", 2, ("NAME", "Fast Engines"));
        Row("GlobalAttributes", 2, ("COPY OF NAME", "Fast Engines"), ("MAX SPEED", "1.1"));
        _tables["TypesOfTreasures"].Add(["1", "Crates", "1", "false", "1 Part 10"]);
    }

    public static int Column(string table, string column) => Array.IndexOf(CoreFiles.Get(table).Header.Split('\t'), column) is >= 0 and var c
        ? c : throw new ArgumentException($"{table} has no column {column}");

    public void Row(string table, int id, params (string Column, string Value)[] set)
    {
        string[] cells = CoreFiles.Get(table).Header.Split('\t').Select((c, i) => i == 0 ? id.ToString()
            : c.Contains("TECH ") || c == "STARTING TECH" ? "0"
            : c.StartsWith("COLOR") ? "1 1 1 1" : c.StartsWith("MAX TURN RATES") || c.StartsWith("TURN TORQUES") ? "1 1 1"
            : c.Contains("SUCCESSOR") || c == "EXPENDABLE TYPE ID" || c.StartsWith("PREFERRED") ? "-1"
            : c.Contains("NAME") || c is "DESCRIPTION" or "INVENTORY MODEL" or "ICON" or "HUD" ? "x"
            : c is "ABILITIES" ? "" : c == "ALLOWED ASTEROIDS" ? "CanBeRegular"
            : c is "FIXED" ? "true" : c is "DIRECTIONAL" or "ABSOLUTE" ? "false" : "1").ToArray();
        _tables[table].Add(cells);
        foreach (var (column, value) in set) cells[Column(table, column)] = value;
    }

    public void Set(string table, int id, string column, string value) =>
        _tables[table].First(r => r[0] == id.ToString())[Column(table, column)] = value;

    public List<string[]> Table(string name) => _tables[name];

    public string Write(string? name = null)
    {
        string folder = Path.Combine(Folder, name ?? "core");
        Directory.CreateDirectory(folder);
        foreach (var spec in CoreFiles.All)
            TextCoreFiles.Write(folder, spec, _tables[spec.BaseName].Select(r => string.Join('\t', r)));
        return folder;
    }

    public void Dispose() { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
}
