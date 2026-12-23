using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.StaticCoreText;
using static Allegiance.Tools.CoreCheck.CoreItems;

namespace Allegiance.Tools.CoreCheck;

/// <summary>
/// Compares what the tables say with what the game took from them, by writing the loaded core back as text. Every cell that comes
/// back different was misread, cut off or ignored without a word: a number too big for its field, a name too long, an unknown
/// ability or tech name, a line that belongs to nothing. One comparison finds them all, so no reader rule is copied here.
/// </summary>
internal static class TextEcho
{
    private static readonly string[] AbilityColumns = ["ABILITIES", "ALLOWED ASTEROIDS"];

    public static void Check(string folder, IgcFile loaded, List<CoreItem> items, CoreTextProblems refused, List<Problem> problems)
    {
        void Say(string item, string what, string good) => problems.Add(new(CoreChecker.Ignored, item, what, good));

        var known = CoreFiles.Names.Concat(["BitsOfTechs", "BitsOfParts"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(folder, "*.csv").Order(StringComparer.Ordinal))
            if (!known.Contains(Path.GetFileNameWithoutExtension(path)))
                Say(Path.GetFileName(path), "the game never reads a file with this name", "one of the names core2txt writes, or remove the file");

        var names = new CoreTable();
        names.LoadTechBitsList(Path.Combine(folder, "BitsOfTechs.csv"));
        names.LoadPartsBitsList(Path.Combine(folder, "BitsOfParts.csv"));
        var written = StaticCoreRoundtrip.Lines(loaded, names).ToLookup(l => l.File, l => l.Line.Split('\t'), StringComparer.OrdinalIgnoreCase);
        var text = TextCoreFiles.Load(folder, CoreFiles.Names);
        var skipped = refused.Items.Select(p => (p.File, p.Line, p.Column)).ToHashSet();

        foreach (string table in CoreFiles.Names.Where(text.Has))
        {
            string[] columns = Columns(table);
            string titles = File.ReadLines(Path.Combine(folder, table + ".csv"), System.Text.Encoding.Latin1).FirstOrDefault() ?? "";
            string[] own = titles.TrimEnd('\r').Split('\t');
            for (int c = 0; c < Math.Max(own.Length, columns.Length); c++)
                if ((c < own.Length ? own[c].Trim() : "") != (c < columns.Length ? columns[c].Trim() : ""))
                {
                    Say($"{table}.csv line 1", c >= columns.Length ? $"there is an unknown column '{own[c]}'"
                            : $"column {c + 1} is called '{(c < own.Length ? own[c] : "")}', but the game always reads it as {columns[c]}",
                        c >= columns.Length ? "remove the column; the game has no such value" : "do not add, remove or move columns");
                    break; // one moved column changes every title after it
                }

            var output = new Dictionary<string, string[]>();
            var count = new Dictionary<string, int>();
            int position = 0;
            foreach (string[] cells in written[table]) output[Key(table, cells, position++, count)] = cells;
            count.Clear();
            var rows = text.Rows(table);
            for (int i = 0; i < rows.Count; i++)
            {
                string[] cells = rows[i];
                if (cells.Length == 0 || skipped.Contains((table, i + 2, -1))) continue;
                string kind = KindOfTable[table];
                int id = (short)CoreTable.ParseInt(cells[table == "Expendables" && cells.Length > 1 ? 1 : 0]);
                string where = $"{table}.csv line {i + 2}";
                var item = items.FirstOrDefault(x => x.Kind == kind && x.Id == id);
                // A launcher whose own data was not read has no name in the loaded core.
                if (item is { Name.Length: 0 } && table == "Expendables") item = item with { Name = cells.ElementAtOrDefault(10) ?? "" };
                if (item is not null && kind != ConstantKind) where = $"{item.Title}, {where}";
                if (!output.Remove(Key(table, cells, i, count), out var got))
                {
                    if (table == "GlobalAttributes" && cells.Skip(2).All(v => CoreTable.ParseFloat(v) == 1f)
                        && loaded.Records.Any(r => r.Type == IgcObjectType.Development && Row(r) == (id, cells.ElementAtOrDefault(1)))) continue; // a research without a bonus
                    if (items.Count(x => x.Kind == kind && x.Id == id) > 0 && table is not ("Hardpoints" or "ShipsSFX" or "StationsSFX")) continue; // reported as a double number
                    Say(where, table switch
                    {
                        "GlobalAttributes" => $"no research or faction has number {id} and the name '{cells.ElementAtOrDefault(1)}', so the bonus is lost",
                        "Hardpoints" when item is not null => $"the ship has only {item.Value("MAX WEAPONS")} mounts, so this one is lost",
                        "ShipsSFX" or "StationsSFX" when item is not null => "there is already a line of sounds for it",
                        "Hardpoints" or "ShipsSFX" => $"there is no ship {id}",
                        "StationsSFX" => $"there is no station {id}",
                        _ => "the game does not use this line",
                    }, table switch
                    {
                        "GlobalAttributes" => "the same number and name as in Developments.csv or Civilizations.csv",
                        "Hardpoints" when item is not null => "as many Hardpoints lines as MAX WEAPONS",
                        _ => "a line for something that exists, or no line",
                    });
                    continue;
                }
                var unread = new List<string>();
                for (int c = 0; c < columns.Length; c++)
                {
                    string column = columns[c], mine = c < cells.Length ? cells[c] : "", game = c < got.Length ? got[c] : "";
                    if (IsCopy(column) || column == "COMMENT" || skipped.Contains((table, i + 2, c))) continue;
                    if (table == "ExpendableMines" && c == 13) continue; // written, never read: missionigc.cpp:1265
                    if (Same(names, table, column, mine, game)) continue;
                    if (table == "Expendables" && c >= 6) { unread.Add(column); continue; }
                    string[] unknown = [];
                    if (AbilityColumns.Contains(column)) unknown = CoreTable.Tokens(mine).Except(CoreTable.Tokens(game)).ToArray();
                    else if (IsTech(column) && mine.Length > 0 && !char.IsAsciiDigit(mine[0]))
                        unknown = CoreTable.Tokens(mine).Where(t => names.TechBitFromToken(t) == CoreTable.NA).ToArray();
                    if (unknown.Length > 0)
                    {
                        Say(where, $"{column} has '{string.Join(" ", unknown)}', which the game does not know and leaves out",
                            IsTech(column) ? "a name from BitsOfTechs.csv, or the number core2txt writes" : "an ability spelled as core2txt writes it");
                        continue;
                    }
                    Say(where, $"{column} says '{Short(column, mine)}', but the game uses '{Short(column, game)}'",
                        IsTech(column) || column.StartsWith("ALLOWED", StringComparison.Ordinal) || column == "PART MASK"
                            ? "only names and numbers the game knows, spelled as core2txt writes them"
                        : long.TryParse(mine, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n) && n is < short.MinValue or > byte.MaxValue
                            ? "a smaller number; this field cannot hold it"
                        : game.Length > 0 && mine.StartsWith(game, StringComparison.Ordinal) && !char.IsAsciiDigit(game[^1])
                            ? $"at most {game.Length} letters" : $"a value written like '{Short(column, game)}'");
                }
                // codecs/ExpendableCodecs.cs LauncherDef stops at the first line of another launcher. Native skips that line and
                // goes on (the break at missionigc.cpp:759 leaves only the loop over its columns).
                // With no such missile there is nothing to read them into; that is already an error.
                if (unread.Count > 0 && items.Any(x => x.Kind is Missile or Mine or Chaff or Probe && x.Id == (short)CoreTable.ParseInt(cells[0])))
                    Say(where, $"this game does not read {string.Join(", ", unread)} from this line, so your value there does nothing",
                        "this is a fault in the game, not in your core. It reads them only from the first launcher in the file, so moving the line to the top helps for one launcher");
            }
            foreach (var (_, cells) in output)
                if (table == "Hardpoints" && items.FirstOrDefault(x => x.Kind == Ship && x.Id == CoreTable.ParseInt(cells[0])) is { } ship)
                    Say(ship.Title, $"MAX WEAPONS is {ship.Value("MAX WEAPONS")}, but Hardpoints.csv has fewer lines for it, so a mount is empty", "one Hardpoints line for every mount");
                else if (table == "GlobalAttributes" && !IsResearch(cells))
                    Say($"{Faction} \"{cells[1]}\" (number {cells[0]})", "it has no line in GlobalAttributes.csv, so all its factors are 0", "a line with 1 in every column");
        }

        bool IsResearch(string[] cells) => items.Any(i => i.Kind == Research && i.Id == CoreTable.ParseInt(cells[0]) && i.Name == cells[1]);
        (int, string?) Row(IgcRecord r)
        {
            var b = loaded.Body.Span.Slice(r.PayloadOffset, r.Size);
            return (TypeCodecRegistry.RecordId(r.Type, b), Bin.Str(b, 35, 25));
        }
    }

    private static string Key(string table, string[] cells, int position, Dictionary<string, int> count)
    {
        if (table == "Constants")
            return position < CoreTable.CFcidMax ? "g" + CoreTable.ParseInt(cells[0])
                : $"{CoreTable.ParseInt(cells[0])},{(position - CoreTable.CFcidMax) % CoreTable.CDefidMax}";
        string key = ((short)CoreTable.ParseInt(cells[table == "Expendables" && cells.Length > 1 ? 1 : 0])).ToString(CultureInfo.InvariantCulture);
        if (table == "GlobalAttributes") key += " " + cells.ElementAtOrDefault(1);
        int n = count[key] = count.GetValueOrDefault(key) + 1;
        return $"{key}#{n}";
    }

    private static bool Same(CoreTable names, string table, string column, string mine, string game)
    {
        mine = mine.Trim();
        game = game.Trim();
        if (mine == game) return true;
        if (IsTech(column)) return TechSame(names, mine, game);
        if (AbilityColumns.Contains(column))
        {
            // One station ability has two names (CoreTable.StationAbilities).
            var a = CoreTable.Tokens(table == "TypesOfStations" ? mine.Replace("CanBoard", "CanOffloadMinerals") : mine).ToHashSet();
            return a.SetEquals(CoreTable.Tokens(game));
        }
        if (game is "true" or "false") return mine is "0" or "1" ? CoreTable.ParseBool(mine) == (game == "true") : string.Equals(mine, game, StringComparison.OrdinalIgnoreCase);
        if (game.Contains(" (", StringComparison.Ordinal) && column.Contains("ID", StringComparison.Ordinal) || column == "DAMAGE TYPE")
            return NumberSame(mine.Split(' ')[0], game.Split(' ')[0]);
        // The list of preferred parts ends at -1; nothing after it is looked at (hullTypeIGC.cpp:36).
        if (column == "PREFERRED PART TYPES" && UntilEnd(mine).SequenceEqual(UntilEnd(game))) return true;
        var x = CoreTable.Tokens(mine).ToList();
        var y = CoreTable.Tokens(game).ToList();
        return x.Count == y.Count && x.Zip(y).All(p => p.First == p.Second || NumberSame(p.First, p.Second));
    }

    private static IEnumerable<string> UntilEnd(string parts) => CoreTable.Tokens(parts).TakeWhile(t => t != "-1");

    private static bool NumberSame(string a, string b) =>
        float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
        && float.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out float y) && x == y;

    private static bool TechSame(CoreTable names, string mine, string game)
    {
        if (mine.Length == 0) return false;
        if (mine != "0" && char.IsAsciiDigit(mine[0]) ? mine.Length % 2 != 0 || mine.Length > 100 || !mine.All(char.IsAsciiHexDigit)
            : mine != "0" && CoreTable.Tokens(mine).Any(t => names.TechBitFromToken(t) == CoreTable.NA)) return false;
        bool[] a = new bool[CoreTable.CTtbMax], b = new bool[CoreTable.CTtbMax];
        names.TechsListToBits(mine, a);
        names.TechsListToBits(game, b);
        return a.AsSpan().SequenceEqual(b);
    }

    private static string Short(string column, string value)
    {
        if (value.Length >= 50 && value.All(char.IsAsciiHexDigit)) value = CoreItems.Show(column, value);
        return value.Length > 60 ? value[..57] + "..." : value;
    }
}
