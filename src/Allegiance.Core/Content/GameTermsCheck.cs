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

    /// <summary>MA-045 — engines and guns take damage by where a shot lands (<c>docs/PART_DAMAGE_RULES.md</c>). A prototype
    /// for skirmish. A client that does not know it would fly its own ship too fast and be put back.</summary>
    public static readonly Ruleset PartDamage = new("modern", 1);

    public static readonly IReadOnlyList<Ruleset> All = [Zombie, ZombieBeforeCure, Unchanged, PartDamage];

    /// <summary>The ones a host names in <c>games[].ruleset</c>. The others follow from a setting of their own.</summary>
    public static readonly IReadOnlyList<Ruleset> Named = [Unchanged, PartDamage];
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
            return $"Update your game to join: this server needs {List(needs.Rulesets.Select(r => $"the {r} rules").Concat(Items(needs.Content).Select(i => i.Label)))}, "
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

        var lacking = Items(needs.Content).Select(i => (i.Label, i.Parts, State: State(i.Parts, has))).Where(i => i.State != Installed).ToArray();
        bool different = lacking.All(i => i.State == Different);
        string names = List(lacking.Select(i => i.Label));
        string install = lacking.Length == 0 ? "" : different ? $"install this server's copy of {names}" : $"install {names}";
        if (unknown is { } rule)
            return $"Update your game{(install.Length > 0 ? " and " + install : "")} to join: it does not know this server's {rule} rules.";
        if (tooOld is { } older)
            return $"Update your game{(install.Length > 0 ? " and " + install : "")} to join: this server uses the {older.Need} rules and your game has {older.Have}.";
        if (install.Length == 0) return null;
        install = char.ToUpperInvariant(install[0]) + install[1..];
        bool several = lacking.Length > 1;
        // A pack is a thing to get and copy, so the sentence also says where to read how.
        string how = lacking.Any(i => i.Parts.Length > 1) ? $" {HowToInstall}" : "";
        if (different) return $"{install} to join: yours {(several ? "are" : "is")} different.{how}";
        string them = several ? "them" : "it";
        string gap = lacking.All(i => i.State == Missing) ? $"you do not have {them}" : $"you do not have all of {them}";
        return $"{install} to join: this server uses {them} and {gap}.{how}";
    }

    /// <summary>P1191 — where the three steps are. The file lies beside every installed game.</summary>
    public const string HowToInstall = "README-PLAYERS.txt says how.";

    public const string Installed = "installed", Missing = "missing", Incomplete = "incomplete", Different = "different";

    internal static string PackLabel(string stem) => $"the {stem} pack";

    /// <summary>P1191 — the content as the player gets it. A core and its own models are one item, a pack; the wire keeps
    /// them apart, so that files installed by hand and an earlier build still match.</summary>
    public static IEnumerable<(string Label, ContentPack[] Parts)> Items(IReadOnlyList<ContentPack> content)
    {
        static bool Belongs(ContentPack models, ContentPack core) => models.Kind == ContentKind.Models && core.Kind == ContentKind.Core
            && string.Equals(models.Name, Path.GetFileNameWithoutExtension(core.Name), StringComparison.OrdinalIgnoreCase);
        foreach (var item in content)
        {
            if (content.Any(core => Belongs(item, core))) continue;   // said with its core
            var models = content.FirstOrDefault(m => Belongs(m, item));
            yield return models is null ? (item.Label, [item]) : (PackLabel(models.Name), [item, models]);
        }
    }

    /// <summary>How much of one item <paramref name="has"/> covers.</summary>
    public static string State(IReadOnlyList<ContentPack> parts, GameTerms has)
    {
        int missing = 0, different = 0;
        foreach (var need in parts)
        {
            var mine = has.Content.FirstOrDefault(c => c.Kind == need.Kind && string.Equals(c.Name, need.Name, StringComparison.OrdinalIgnoreCase));
            if (mine is null) missing++;
            else if (!string.Equals(mine.Sha256, need.Sha256, StringComparison.OrdinalIgnoreCase)) different++;
        }
        return missing == parts.Count ? Missing : missing > 0 ? Incomplete : different > 0 ? Different : Installed;
    }

    private static string List(IEnumerable<string> items)
    {
        var all = items.ToArray();
        return all.Length < 2 ? string.Concat(all) : string.Join(", ", all[..^1]) + " and " + all[^1];
    }
}
