using Allegiance.Core.Content;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA-042 — what the game list says about a server's rulesets and content before joining, for both HUD styles. It
/// asks the same <see cref="GameTermsCheck"/> the server uses. Files are read on a worker thread and remembered, so the
/// screens can ask every frame; until the answer is there, nothing is claimed.
/// </summary>
public sealed class TermsStatus(Func<GameTerms, GameTerms>? installed = null)
{
    private const int MaxRemembered = 64;
    private readonly Func<GameTerms, GameTerms> _installed = installed ?? InstalledContent.Answer;
    private readonly Dictionary<string, (GameTerms? Has, Task? Work, bool Stale)> _known = new(StringComparer.Ordinal);

    /// <summary>The sentence to show for this game, or null when it can be joined or that is not known yet.</summary>
    public string? Problem(GameTerms? needs) =>
        needs is not null && Has(needs) is { } has ? GameTermsCheck.Refusal(needs, has) : null;

    /// <summary>"installed", "missing" or "different"; null while not known.</summary>
    public string? State(GameTerms needs, ContentPack pack)
    {
        if (Has(needs) is not { } has) return null;
        var mine = has.Content.FirstOrDefault(c => c.Kind == pack.Kind && string.Equals(c.Name, pack.Name, StringComparison.OrdinalIgnoreCase));
        return mine is null ? "missing" : mine.Sha256 == pack.Sha256 ? "installed" : "different";
    }

    /// <summary>Look at the files again at the next question: the player may have installed something meanwhile. The old
    /// answer stays until the new one is there.</summary>
    public void Refresh()
    {
        lock (_known)
            foreach (string key in _known.Keys.ToArray()) _known[key] = _known[key] with { Stale = true };
    }

    /// <summary>Waits for the answers for these games. Quick play picks a server only once.</summary>
    public async Task PrepareAsync(IEnumerable<GameTerms> all, CancellationToken cancellation = default)
    {
        foreach (var needs in all)
        {
            Task? work;
            lock (_known)
            {
                Has(needs);
                work = _known.GetValueOrDefault(Key(needs)).Work;
            }
            if (work is not null) await work.WaitAsync(cancellation).ConfigureAwait(false);
        }
    }

    private static string Key(GameTerms needs) => string.Join('\n', needs.Content.Select(c => $"{(int)c.Kind}:{c.Name}"));

    private GameTerms? Has(GameTerms needs)
    {
        if (needs.Content.Count == 0) return new() { Rulesets = KnownRulesets.All };   // nothing to look up
        string key = Key(needs);
        lock (_known)
        {
            var entry = _known.GetValueOrDefault(key);
            if ((entry.Has is null || entry.Stale) && entry.Work is null)
            {
                if (_known.Count >= MaxRemembered) _known.Clear();
                _known[key] = entry with { Stale = false, Work = Task.Run(() => Look(key, needs)) };
            }
            return entry.Has;
        }
    }

    private void Look(string key, GameTerms needs)
    {
        GameTerms? has = null;
        try { has = _installed(needs); }
        catch (Exception e) { Console.WriteLine($"[content] cannot check the installed content: {e.Message}"); }
        lock (_known) _known[key] = _known.GetValueOrDefault(key) with { Has = has ?? new() { Rulesets = KnownRulesets.All }, Work = null };
    }
}
