using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>LA1 — what the Controls tab shows of the game's own key page: the actions of its <see cref="KeyBindingController"/> under its
/// groups, and those that fit a search. It has no actions, names or keys of its own. No drawing.</summary>
public sealed class ControlsPage(KeyBindingController keys)
{
    /// <summary>The last section: which standard keys, and the mouse. Everything before it is a group of the key page.</summary>
    public const string OtherSection = "Layout and mouse";

    private readonly Dictionary<string, InputActionDef> _actions = keys.Map.Definitions.ToDictionary(d => d.Name);

    public KeyBindingController Keys { get; } = keys;
    public string[] Groups { get; } = [.. keys.Actions.Select(a => keys.DefinitionOf(a).Category).Distinct()];

    /// <summary>"QUEUED ORDERS (RECEIVED COMMAND)" is "Queued orders" where there is little room.</summary>
    public static string Short(string group)
    {
        int remark = group.IndexOf(" (", StringComparison.Ordinal);
        string name = remark > 0 ? group[..remark] : group;
        return name[..1] + name[1..].ToLowerInvariant();
    }

    public IEnumerable<string> ActionsOf(string group) => Keys.Actions.Where(a => _actions[a].Category == group);
    public string GroupOf(string action) => _actions[action].Category;

    public string NameOf(string action) => _actions[action].Title;

    /// <summary>The line below the page: what the name leaves out, the group, other keys, and what the settings file calls the action.</summary>
    public string Explain(string action, bool withGroup)
    {
        List<string> parts = [];
        if (Keys.ExplanationOf(action) is { Length: > 0 } more) parts.Add(more);
        if (withGroup) parts.Add("group " + Short(GroupOf(action)));
        if (Keys.Map.AlternatesOf(action) is { Count: > 0 } others) parts.Add("also on " + string.Join(", ", others.Select(o => o.Label)));
        return (parts.Count > 0 ? string.Join("; ", parts) + "; internal" : "Internal") + " name: " + action;
    }

    /// <summary>The key, or nothing.</summary>
    public string KeyOf(string action) => Keys.Map.LabelOf(action);

    /// <summary>The actions for what the player typed: those on a key of that name first, then those on it together with Ctrl, Alt or Shift,
    /// then names and explanations that have every word, then whole groups.</summary>
    public IReadOnlyList<string> Find(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return [];
        string key = Plain(text);
        string[] words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int Place(string action)
        {
            int best = 5;
            foreach (string label in Keys.Map.AlternatesOf(action).Select(a => a.Label).Prepend(KeyOf(action)))
            {
                if (label.Length == 0) continue;
                if (string.Equals(label, text, StringComparison.OrdinalIgnoreCase) || key.Length > 0 && Plain(label) == key) return 0;
                if (label.EndsWith("+ " + text, StringComparison.OrdinalIgnoreCase)) best = 1;
                else if (key.Length > 1 && Plain(label).Contains(key)) best = Math.Min(best, 2);
            }
            if (best < 5 || key.Length < 2) return best;   // one letter is a key, not a part of a name
            var one = _actions[action];
            string own = $"{one.Title} {action} {one.Description} {Keys.ExplanationOf(action)}".ToLowerInvariant();
            return words.All(own.Contains) ? 3 : words.All((own + " " + one.Category.ToLowerInvariant()).Contains) ? 4 : 5;
        }
        return [.. Keys.Actions.Select(a => (Action: a, Place: Place(a))).Where(f => f.Place < 5).OrderBy(f => f.Place).Select(f => f.Action)];
    }

    /// <summary>"Ctrl + T", "ctrl+t" and "ctrl t" are one.</summary>
    private static string Plain(string label) => label.Replace(" ", "").Replace("+", "").ToLowerInvariant();

    /// <summary>What a swap does to both, one line each, with the keys they really get.</summary>
    public (string Taken, string Swap) Conflict()
    {
        string mine = Keys.CapturingAction!, other = Keys.ConflictOwner!;
        string Now(string action) => Keys.Map.BindingOf(action) is { Key: not Microsoft.Xna.Framework.Input.Keys.None } chord ? chord.Label : "no key";
        return ($"{Keys.PendingChord?.Label} is used by \"{NameOf(other)}\".", $"\"{NameOf(mine)}\" gets {Now(other)},\n\"{NameOf(other)}\" gets {Now(mine)}.");
    }
}
