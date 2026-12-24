using Allegiance.Core.Content;

namespace Allegiance.SinglePlayer;

/// <summary>
/// P1160b — a core a local skirmish can run on, with the races it offers. One core per process: the server, the
/// bots and the client all use the one chosen here for the whole match.
/// </summary>
public sealed class SkirmishCore
{
    private readonly ExpansionCore? _expansion;

    /// <summary>The stock game: <c>PCore001.igc</c> and its ten races.</summary>
    public static readonly SkirmishCore Stock = new(null);

    public SkirmishCore(ExpansionCore? expansion)
    {
        _expansion = expansion;
        Civilizations = expansion is null ? SkirmishOptions.Civilizations
            : [.. SkirmishOptions.Civilizations, .. expansion.NewRaces];
    }

    public bool IsStock => _expansion is null;
    public string FileName => _expansion?.FileName ?? ExpansionCore.StockFile;
    /// <summary>What the player reads: the added race, or "Standard".</summary>
    public string Name => _expansion is null ? "Standard" : string.Join(", ", _expansion.NewRaces.Select(r => r.Name));
    /// <summary>Stock races first, then the ones this core adds.</summary>
    public (int Id, string Name)[] Civilizations { get; }
    /// <summary>The first race the stock game does not have; null for the stock core.</summary>
    public int? NewRace => _expansion?.NewRaces[0].Id;

    public string? RaceName(int id) => Array.Find(Civilizations, c => c.Id == id).Name;

    /// <summary>The stock core, then every expansion core in the artwork folder, then the installed pack's (P1191).</summary>
    public static IReadOnlyList<SkirmishCore> Installed(string? artwork = null)
    {
        artwork ??= Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork);
        var expansions = ExpansionCore.Discover(artwork);
        if (ExpansionPack.Installed(artwork).Pack is { } pack) expansions = [.. expansions, pack.Expansion];
        return [Stock, .. expansions.Select(e => new SkirmishCore(e))];
    }

    /// <summary>Refuses to start an expansion whose files are not all there. The stock core keeps its own checks.</summary>
    public void RequireFiles(string artwork)
    {
        if (_expansion?.MissingFiles(artwork) is not { Length: > 0 } missing) return;
        string names = string.Join(", ", missing.Take(3)) + (missing.Length > 3 ? $" and {missing.Length - 3} more" : "");
        throw new FileNotFoundException($"{Name} is not completely installed. Missing in the artwork folder: {names}.");
    }
}
