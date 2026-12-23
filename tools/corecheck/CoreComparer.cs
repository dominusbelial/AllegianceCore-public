using static Allegiance.Tools.CoreCheck.CoreItems;

namespace Allegiance.Tools.CoreCheck;

/// <summary>One line of a comparison. <paramref name="Column"/> is empty for a whole item that was added or removed.</summary>
public sealed record Change(string Kind, string Item, string Column, string Old, string New);

/// <summary>MA-050: what changed from one core to another, matched by kind and number.</summary>
public static class CoreComparer
{
    public static List<Change> Compare(string a, string b) => Compare(Load(a), Load(b));

    internal static List<CoreItem> Load(string path)
    {
        var problems = new List<Problem>();
        var file = CoreChecker.Structure(CoreSource.Open(path).File, problems);
        return problems.Count == 0 ? Read(file)
            : throw new InvalidDataException($"run 'corecheck check' on it first: {problems[0].Item}: {problems[0].What}");
    }

    public static List<Change> Compare(List<CoreItem> a, List<CoreItem> b)
    {
        var changes = new List<Change>();
        var old = a.ToDictionary(i => (i.Kind, i.Id));
        var now = b.ToDictionary(i => (i.Kind, i.Id));
        foreach (string kind in Kinds)
        {
            foreach (var item in a.Where(i => i.Kind == kind))
            {
                if (!now.TryGetValue((kind, item.Id), out var other)) { changes.Add(new(kind, item.Title, "", "in the core", "removed")); continue; }
                // A mount that only one side has is missing there, not empty.
                foreach (string column in item.Fields.Concat(other.Fields).Select(f => f.Column).Distinct())
                {
                    string before = item.Value(column) is { } x ? Show(column, x) : "(none)";
                    string after = other.Value(column) is { } y ? Show(column, y) : "(none)";
                    if (before != after) changes.Add(new(kind, item.Title, column, before, after));
                }
            }
            foreach (var item in b.Where(i => i.Kind == kind && !old.ContainsKey((kind, i.Id))))
                changes.Add(new(kind, item.Title, "", "not in the core", "added"));
        }
        return changes;
    }
}
