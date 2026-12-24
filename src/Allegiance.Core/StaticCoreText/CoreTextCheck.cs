using System.Globalization;

namespace Allegiance.Core.StaticCoreText;

/// <summary>TC1: one reason <c>Text2Core</c> will not build a core. One line per fault, in the words of the person
/// editing the tables: the file, the line, the column title, what is there, and what a good value looks like.
/// <paramref name="File"/> is the table name without <c>.csv</c>; <paramref name="Line"/> is 1-based (0 for the whole
/// file); <paramref name="Column"/> is 0-based (-1 for the whole line).</summary>
public sealed record CoreTextFault(string File, int Line, int Column, string Id, string What, string Good);

/// <summary>
/// TC1: the check <c>Text2Core</c> runs before it writes anything. It reads every table with the same reader the game
/// uses (<see cref="StaticCoreRoundtrip.ImportBody"/>, so the cells that matter are exactly the cells the game reads),
/// but asks it to be strict about numbers: native <c>atoi</c>/<c>atof</c> stop at the first character they cannot use,
/// which is how <c>4,2</c> quietly becomes <c>4</c> and a spreadsheet's commas turn every row into one wide column.
///
/// <para>The tolerant rules stay: a line may end one column short (native's <c>std::getline</c> drops a trailing empty
/// cell, and every shipped table is written that way when its last column is empty), and the game's own read keeps
/// using <see cref="StaticCoreCache.ImportText"/> unchanged.</para>
/// </summary>
public static class CoreTextCheck
{
    /// <summary>How many faults one run shows before it says how many more there are.</summary>
    public const int Shown = 10;

    /// <summary>Every fault of a text folder, in table order, then by line.</summary>
    public static IReadOnlyList<CoreTextFault> Run(string textDir)
    {
        StaticCoreRoundtrip.RegisterCodecs();
        var problems = new CoreTextProblems(strict: true);
        try
        {
            StaticCoreRoundtrip.ImportBody(textDir, out _, runtime: true, problems);
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            // The reader only throws here for a folder that is not a core at all (no Constants.csv), which the
            // collecting load has already named as a missing table.
            if (problems.Items.Count == 0)
                return [new CoreTextFault(CoreFiles.Constants.BaseName, 0, -1, "", "the folder is not a core text folder: " + e.Message,
                    "a folder made by core2txt Core2Text, with every table in it")];
        }
        var order = CoreFiles.All.Select((f, i) => (f.BaseName, i)).ToDictionary(x => x.BaseName, x => x.i, StringComparer.OrdinalIgnoreCase);
        return problems.Items
            .OrderBy(p => order.GetValueOrDefault(p.File, CoreFiles.All.Count))
            .ThenBy(p => p.Line)
            .ThenBy(p => p.Column)
            .Select(p => new CoreTextFault(p.File, p.Line, p.Column, p.Id, p.What, p.Good))
            .ToList();
    }

    /// <summary>One fault as the person editing the table reads it:
    /// <c>Weapons.csv:5, column 'PRICE': 'cheap' is not a number the game can read. Good: a whole number, for example 100</c>.</summary>
    public static string Message(CoreTextFault fault)
    {
        string where = fault.File + ".csv" + (fault.Line > 0 ? ":" + fault.Line.ToString(CultureInfo.InvariantCulture) : "");
        return $"{where}: {Cell(fault)}{fault.What}. Good: {fault.Good}";
    }

    /// <summary>The column title when the fault is in one cell, else nothing.</summary>
    public static string Cell(CoreTextFault fault)
    {
        if (fault.Column < 0 || !CoreFiles.All.Any(f => string.Equals(f.BaseName, fault.File, StringComparison.OrdinalIgnoreCase)))
            return "";
        var titles = CoreFiles.Get(fault.File).Header.Split('\t');
        return fault.Column < titles.Length ? $"column '{titles[fault.Column]}': " : "";
    }

    /// <summary>The faults as lines, at most <paramref name="shown"/>, then <c>and N more.</c></summary>
    public static IEnumerable<string> Lines(IReadOnlyList<CoreTextFault> faults, int shown = Shown)
    {
        foreach (var fault in faults.Take(shown)) yield return Message(fault);
        if (faults.Count > shown)
            yield return $"and {faults.Count - shown} more.";
    }
}
