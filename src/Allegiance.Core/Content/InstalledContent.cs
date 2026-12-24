using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.Core.Content;

/// <summary>MA-042 — the content in an artwork folder and in the installed pack (P1191), as hashes. The server asks what its own core is, the client
/// what it has of the things a server named.</summary>
public static class InstalledContent
{
    // A file is hashed again when its size or time changes. Few entries: only expansion cores and their models.
    private static readonly Dictionary<string, (long Length, long Ticks, string Hash)> Hashes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (string Stamp, string[] Files)?> ModelFiles = new(StringComparer.Ordinal);

    /// <summary>What a server running <paramref name="staticCore"/> needs its players to have: nothing for the stock core
    /// and for every core that is not an expansion, as before.</summary>
    public static IReadOnlyList<ContentPack> Needed(string artwork, string staticCore, StaticCore core)
    {
        string file = CoreFile(staticCore);
        if (string.Equals(file, ExpansionCore.StockFile, StringComparison.OrdinalIgnoreCase)) return [];
        if (LoadStock(artwork) is not { } stock)
        {
            Console.WriteLine($"[content] WARNING: {ExpansionCore.StockFile} is not in the artwork folder, so players are not asked whether they have {file}");
            return [];
        }
        if (ExpansionCore.Compare(file, stock, core) is not { } expansion) return [];
        // A server may load its core from outside the artwork folder.
        string folder = Path.GetDirectoryName(Path.Combine(artwork, staticCore)) ?? artwork;
        var needed = new List<ContentPack> { new(ContentKind.Core, file, HashCore(folder, file) ?? throw new InvalidDataException($"cannot read {file}")) };
        if (expansion.NewModels.Count == 0) return needed;
        if (HashFiles(artwork, Shapes(expansion)) is { } models) needed.Add(new(ContentKind.Models, expansion.Stem, models));
        else Console.WriteLine($"[content] WARNING: not every model of {file} is in the artwork folder, so players are not asked whether theirs match");
        return needed;
    }

    /// <summary>This build's rulesets, and of the content in <paramref name="needs"/> the pieces that are installed. Only
    /// names the server gave are looked at, only inside the artwork folder and the installed pack.</summary>
    public static GameTerms Answer(string artwork, GameTerms needs) => new()
    {
        Rulesets = KnownRulesets.All,
        Content = [.. needs.Content.Select(c => (Need: c, Hash: Hash(artwork, c))).Where(c => c.Hash is not null)
            .Select(c => new ContentPack(c.Need.Kind, c.Need.Name, c.Hash!))],
    };

    /// <summary>The client's own artwork folder.</summary>
    public static GameTerms Answer(GameTerms needs) => Answer(ExternalPaths.Resolve(ExternalResourceKind.Artwork), needs);

    private static string? Hash(string artwork, ContentPack need)
    {
        if (artwork.Length == 0 || !GameTerms.ValidName(need.Name)) return null;
        try
        {
            return need.Kind switch
            {
                ContentKind.Core when need.Name.EndsWith(".igc", StringComparison.OrdinalIgnoreCase) => HashCore(artwork, need.Name),
                ContentKind.Models => HashModels(artwork, need.Name),
                _ => null,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
            or InvalidOperationException or IndexOutOfRangeException or OverflowException)
        {
            Console.WriteLine($"[content] cannot read {need.Label}: {e.Message}");
            return null;
        }
    }

    /// <summary>The core as the game would load it: the binary, or its text tables when there is no binary
    /// (<see cref="StaticCoreCache.TextDirectory"/>).</summary>
    public static string? HashCore(string artwork, string file)
    {
        string path = ExpansionPack.Locate(artwork, CoreFile(file));
        if (File.Exists(path)) return HashFile(path);
        string folder = StaticCoreCache.TextDirectory(path);
        if (!File.Exists(Path.Combine(folder, "Constants.csv"))) return null;
        return HashFiles(folder, Directory.EnumerateFiles(folder).Select(p => Path.GetFileName(p)!)
            .Where(n => n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || n == ".coremeta"));
    }

    /// <summary>Is the installed core an expansion of the stock one?</summary>
    public static bool IsExpansion(string artwork, string file, StaticCore core) =>
        !string.Equals(CoreFile(file), ExpansionCore.StockFile, StringComparison.OrdinalIgnoreCase)
        && LoadStock(artwork) is { } stock && ExpansionCore.Compare(CoreFile(file), stock, core) is not null;

    private static string? HashModels(string artwork, string stem)
    {
        string path = ExpansionPack.Locate(artwork, stem + ".igc");
        if (HashCore(artwork, stem + ".igc") is not { } core || !File.Exists(Path.Combine(artwork, ExpansionCore.StockFile))) return null;
        string stamp = core + HashFile(Path.Combine(artwork, ExpansionCore.StockFile));
        string[] files;
        // Held while reading: a match with many computer pilots asks for the same core many times at once.
        lock (ModelFiles)
        {
            if (ModelFiles.TryGetValue(path, out var known) && known is { } k && k.Stamp == stamp) files = k.Files;
            else
            {
                using var lease = StaticCoreCache.Shared.Load(path, path);
                files = LoadStock(artwork) is { } stock && ExpansionCore.Compare(stem + ".igc", stock, lease.Core) is { } expansion ? Shapes(expansion) : [];
                ModelFiles[path] = (stamp, files);
            }
        }
        return files.Length == 0 ? null : HashFiles(artwork, files);
    }

    /// <summary>The same two files per model that <see cref="ExpansionCore.MissingFiles"/> asks for.</summary>
    private static string[] Shapes(ExpansionCore expansion) => [.. expansion.NewModels.SelectMany(m => new[] { m + ".mdl", m + ".cvh" })];

    private static StaticCore? LoadStock(string artwork)
    {
        string path = Path.Combine(artwork, ExpansionCore.StockFile);
        if (!File.Exists(path)) return null;
        using var lease = StaticCoreCache.Shared.Load(path, path);
        return lease.Core;
    }

    private static string CoreFile(string name)
    {
        name = Path.GetFileName(name);
        return name.EndsWith(".igc", StringComparison.OrdinalIgnoreCase) ? name : name + ".igc";
    }

    /// <summary>One hash for several files: over each lower-case name with its file's hash, in name order. Null when one is
    /// missing.</summary>
    private static string? HashFiles(string folder, IEnumerable<string> names)
    {
        var lines = new StringBuilder();
        foreach (string name in names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            string path = ExpansionPack.Locate(folder, name);
            if (!File.Exists(path)) return null;
            lines.Append(name.ToLowerInvariant()).Append('\0').Append(HashFile(path)).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToString())));
    }

    private static string HashFile(string path)
    {
        // Opened rather than asked for its length: an overlay folder may link to the original artwork.
        using var stream = File.OpenRead(path);
        long length = stream.Length, ticks = File.GetLastWriteTimeUtc(path).Ticks;
        lock (Hashes)
            if (Hashes.TryGetValue(path, out var known) && known.Length == length && known.Ticks == ticks) return known.Hash;
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        lock (Hashes) Hashes[path] = (length, ticks, hash);
        return hash;
    }
}
