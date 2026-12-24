using Allegiance.Core.Wire;

namespace Allegiance.Core.Content;

/// <summary>MA-042 — the rulesets this build can play. A new one is a line here; a changed one gets a higher version,
/// and both numbers may be listed when the build still plays the old one.</summary>
public static class KnownRulesets
{
    /// <summary>Zombie games (<c>games[].zombieMode</c>, P1166 to P1170). 2 added the cure (P1189): a client that only
    /// knows 1 would tell a hive pilot who is being cured to dock against an infection.</summary>
    public static readonly Ruleset Zombie = new("zombie", 2);

    /// <summary>A server from before the cure never sends anything this build does not show.</summary>
    public static readonly Ruleset ZombieBeforeCure = new("zombie", 1);

    /// <summary>Changes nothing. It exists so the handshake can be used before the first real one.</summary>
    public static readonly Ruleset Unchanged = new("modern", 0);

    public static readonly IReadOnlyList<Ruleset> All = [Zombie, ZombieBeforeCure, Unchanged];

    /// <summary>The ones a host names in <c>games[].ruleset</c>. The others follow from a setting of their own.</summary>
    public static readonly IReadOnlyList<Ruleset> Named = [Unchanged];
}

/// <summary>MA-042 — may this client play this game? One place decides, and one place finds the words: the server's
/// refusal, the game list and quick play all come here.</summary>
public static class GameTermsCheck
{
    /// <summary>Null when <paramref name="has"/> covers everything in <paramref name="needs"/>, otherwise one sentence
    /// that says what to do. <paramref name="has"/> is null for a client that sent no block (or a broken one).</summary>
    /// <remarks>The sentences avoid the word "version": <c>JoinRefusalText</c> takes it for a refused client build.</remarks>
    public static string? Refusal(GameTerms needs, GameTerms? has)
    {
        if (needs.IsEmpty) return null;
        if (has is null)
            return $"Update your game to join: this server needs {List(needs.Rulesets.Select(r => $"the {r} rules").Concat(needs.Content.Select(c => c.Label)))}, "
                + "and your game cannot tell whether it has them.";

        Ruleset? unknown = null, tooNew = null;
        (Ruleset Need, Ruleset Have)? tooOld = null;
        foreach (var need in needs.Rulesets)
        {
            if (has.Rulesets.Contains(need)) continue;
            var same = has.Rulesets.Where(r => string.Equals(r.Name, need.Name, StringComparison.Ordinal)).ToArray();
            if (same.Length == 0) unknown ??= need;
            else if (same.All(r => r.Version > need.Version)) tooNew ??= need;
            else tooOld ??= (need, same.MaxBy(r => r.Version));
        }
        // Nothing the player installs helps against an old server, so that is said first.
        if (tooNew is { } old) return $"You cannot join: this server still uses the {old} rules, which are older than your game's, and only its owner can change that.";

        // Named in the server's order: the core, then its models.
        var lacking = new List<ContentPack>();
        int missing = 0;
        foreach (var need in needs.Content)
        {
            var mine = has.Content.FirstOrDefault(c => c.Kind == need.Kind && string.Equals(c.Name, need.Name, StringComparison.OrdinalIgnoreCase));
            if (mine is not null && string.Equals(mine.Sha256, need.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
            lacking.Add(need);
            if (mine is null) missing++;
        }
        string names = List(lacking.Select(c => c.Label));
        string install = lacking.Count == 0 ? "" : missing > 0 ? $"install {names}" : $"install this server's copy of {names}";
        if (unknown is { } rule)
            return $"Update your game{(install.Length > 0 ? " and " + install : "")} to join: it does not know this server's {rule} rules.";
        if (tooOld is { } older)
            return $"Update your game{(install.Length > 0 ? " and " + install : "")} to join: this server uses the {older.Need} rules and your game has {older.Have}.";
        if (install.Length == 0) return null;
        install = char.ToUpperInvariant(install[0]) + install[1..];
        bool several = lacking.Count > 1 || lacking[0].Kind == ContentKind.Models;
        if (missing == 0) return $"{install} to join: yours {(several ? "are" : "is")} different.";
        string them = several ? "them" : "it";
        return $"{install} to join: this server uses {them} and your artwork folder does not have {(missing < lacking.Count ? "the right files" : them)}.";
    }

    private static string List(IEnumerable<string> items)
    {
        var all = items.ToArray();
        return all.Length < 2 ? string.Concat(all) : string.Join(", ", all[..^1]) + " and " + all[^1];
    }
}
