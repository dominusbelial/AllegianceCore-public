using Allegiance.Core.Model;

namespace Allegiance.Core.Content;

/// <summary>
/// P1160b — an installed expansion core: a static core that keeps every object of the stock core and adds at
/// least one race a player can pick. It is recognised by its content, never by its file name.
/// <para>Port addition. Native loads whichever core the mission names
/// (<c>Allegiance/src/Igc/missionigc.cpp:2390-2431</c>) and has no notion of an expansion. The other cores in a
/// usual artwork folder are later or unrelated versions of the game; none of them passes this test, because each
/// either drops stock objects or adds no race.</para>
/// </summary>
public sealed class ExpansionCore
{
    public const string StockFile = "PCore001.igc";

    /// <summary>The mission message carries the core's name without extension in a 13-byte field
    /// (<c>Allegiance/src/_Utility/Utility.h:62-63</c>), so 12 characters is the longest usable name.</summary>
    private const int LongestStem = Wire.MissionDef.StaticFileBufSize - 1;

    /// <summary>Races from this id up are special ones the lobby never offers
    /// (<c>Allegiance/src/WinTrek/teamscreen.cpp:897-916</c>).</summary>
    private const short FirstSpecialRace = 300;

    public required string FileName { get; init; }
    /// <summary>The added races and their names, in id order. Never empty.</summary>
    public required IReadOnlyList<(int Id, string Name)> NewRaces { get; init; }
    /// <summary>Hull ids the stock core does not have.</summary>
    public required IReadOnlySet<short> NewHulls { get; init; }
    /// <summary>Part ids (guns, shields, ...) the stock core does not have.</summary>
    public required IReadOnlySet<short> NewParts { get; init; }
    /// <summary>Models that only the added hulls and stations use.</summary>
    public required IReadOnlyList<string> NewModels { get; init; }

    public string Stem => Path.GetFileNameWithoutExtension(FileName);

    /// <summary>What <paramref name="core"/> adds to <paramref name="stock"/>, or null when it is not an expansion of it.</summary>
    public static ExpansionCore? Compare(string fileName, StaticCore stock, StaticCore core)
    {
        if (Path.GetFileNameWithoutExtension(fileName).Length is 0 or > LongestStem) return null;
        static bool Keeps<T>(IReadOnlyDictionary<short, T> stock, IReadOnlyDictionary<short, T> core) => stock.Keys.All(core.ContainsKey);
        if (!Keeps(stock.Civilizations, core.Civilizations) || !Keeps(stock.HullTypes, core.HullTypes)
            || !Keeps(stock.PartTypes, core.PartTypes) || !Keeps(stock.Launchers, core.Launchers)
            || !Keeps(stock.StationTypes, core.StationTypes) || !Keeps(stock.Developments, core.Developments)
            || !Keeps(stock.DroneTypes, core.DroneTypes) || !Keeps(stock.ProjectileTypes, core.ProjectileTypes)
            || !Keeps(stock.MissileTypes, core.MissileTypes) || !Keeps(stock.MineTypes, core.MineTypes)
            || !Keeps(stock.ProbeTypes, core.ProbeTypes) || !Keeps(stock.ChaffTypes, core.ChaffTypes)
            || !Keeps(stock.TreasureSets, core.TreasureSets)) return null;
        var races = core.Civilizations.Values
            .Where(c => c.CivilizationId is >= 0 and < FirstSpecialRace && !stock.Civilizations.ContainsKey(c.CivilizationId))
            .OrderBy(c => c.CivilizationId).Select(c => ((int)c.CivilizationId, c.Name)).ToArray();
        if (races.Length == 0) return null;
        var stockModels = Models(stock);
        return new()
        {
            FileName = fileName,
            NewRaces = races,
            NewHulls = core.HullTypes.Keys.Where(id => !stock.HullTypes.ContainsKey(id)).ToHashSet(),
            NewParts = core.PartTypes.Keys.Where(id => !stock.PartTypes.ContainsKey(id)).ToHashSet(),
            NewModels = [.. Models(core).Where(m => !stockModels.Contains(m)).Order(StringComparer.Ordinal)],
        };
    }

    /// <summary>The models of a core's hulls and stations.</summary>
    internal static HashSet<string> Models(StaticCore core) => core.HullTypes.Values.Select(h => h.ModelName)
        .Concat(core.StationTypes.Values.Select(s => s.ModelName))
        .Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The expansion cores in an artwork folder, by file name. A folder without the stock core, an
    /// unreadable file and every ordinary core give nothing.</summary>
    public static IReadOnlyList<ExpansionCore> Discover(string artworkRoot)
    {
        if (string.IsNullOrWhiteSpace(artworkRoot)) return [];
        var stockFile = new FileInfo(Path.Combine(artworkRoot, StockFile));
        if (!stockFile.Exists) return [];
        var found = new List<ExpansionCore>();
        try
        {
            StaticCore? stock = null;
            long stockLength;
            // Opened rather than asked for its length: an overlay folder may link to the original artwork.
            using (var stream = stockFile.OpenRead()) stockLength = stream.Length;
            // An expansion holds all of the stock core and more, so a smaller file cannot be one.
            // This skips the maps and most old cores without opening them.
            foreach (string path in Directory.EnumerateFiles(artworkRoot, "*.igc").Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(path);
                if (name == StockFile) continue;
                try
                {
                    using (var stream = File.OpenRead(path))
                        if (stream.Length <= stockLength) continue;
                    var file = IgcReader.ParseFile(path);
                    if (file.Wrapper != IgcWrapper.VersionAndDataSize) continue;
                    stock ??= StaticCore.Load(IgcReader.ParseFile(stockFile.FullName));
                    if (Compare(name, stock, StaticCore.Load(file)) is { } expansion) found.Add(expansion);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                    or ArgumentException or InvalidOperationException or IndexOutOfRangeException or OverflowException)
                { Console.Error.WriteLine($"[expansion] skipping {name}: {ex.Message}"); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("[expansion] cannot search the artwork folder: " + ex.Message); }
        return found;
    }

    /// <summary>Files this core needs that neither the artwork folder nor the installed pack has: the core itself, and for each of its
    /// own models the shape the client draws (<c>.mdl</c>) and the one the server collides with (<c>.cvh</c>).</summary>
    public string[] MissingFiles(string artworkRoot) =>
        [.. NewModels.SelectMany(m => new[] { m + ".mdl", m + ".cvh" }).Prepend(FileName)
            .Where(name => !File.Exists(ExpansionPack.Locate(artworkRoot, name)))];
}
