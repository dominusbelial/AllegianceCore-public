using System.IO;

namespace Allegiance.ClientCore.MonoGame.Assets;

/// <summary>
/// The DesktopGL <see cref="IAssetSource"/>: reads the native Artwork tree from
/// a filesystem directory. Preserves today's exact on-disk behaviour for the
/// desktop client (see <see cref="AssetSources.ResolveRoot"/> for the
/// <c>ALLEGIANCE_ARTWORK_PATH</c> default + fallback), plus P1122's case-blind
/// fall-back: when the exact name is absent the one-time lower-cased index
/// (<see cref="CaseBlindAssetIndex"/>) resolves a unique spelling of it, because
/// native ran on Windows' case-blind file system and its names are written in
/// any case (<c>misslebmp</c> in <c>WinTrek/artwork.h</c> vs
/// <c>Misslebmp.mdl</c> in the tree).
/// </summary>
public sealed class DirectoryAssetSource : IAssetSource, IAssetNameResolver
{
    private readonly string _root;
    private readonly Action<string> _log;
    private readonly Lazy<CaseBlindAssetIndex> _caseBlind;

    /// <param name="root">The absolute directory to serve as the logical asset
    /// root (e.g. the resolved Artwork path).</param>
    /// <param name="log">Where a case ambiguity is reported (defaults to the
    /// console, like the client's other missing-art lines).</param>
    public DirectoryAssetSource(string root, Action<string>? log = null)
    {
        _root = Path.GetFullPath(root);
        _log = log ?? Console.WriteLine;
        _caseBlind = new Lazy<CaseBlindAssetIndex>(
            () => CaseBlindAssetIndex.Build(EnumerateTree()),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The absolute filesystem root this source serves.</summary>
    public string Root => _root;

    public bool Exists(string relativePath)
    {
        if (!ContentFiles.ComesInPacks) return OnDisk(relativePath);
        // BR1 — a page's files never change, and asking its file system is slow: 2 ms of every picture in a battle.
        if (!_known.TryGetValue(relativePath, out bool there)) _known[relativePath] = there = OnDisk(relativePath);
        return there;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _known = new();

    private bool OnDisk(string relativePath) =>
        File.Exists(ToAbsolute(relativePath)) || ResolveCaseBlind(relativePath) is not null;

    public Stream OpenRead(string relativePath)
    {
        string abs = ToAbsolute(relativePath);
        if (File.Exists(abs)) return File.OpenRead(abs);
        // A case-only match opens the real spelling; a miss opens the requested
        // path, so the caller still gets FileNotFoundException as before.
        string? resolved = ResolveCaseBlind(relativePath);
        return File.OpenRead(resolved is null ? abs : ToAbsolute(resolved));
    }

    public IEnumerable<string> Enumerate(string directoryRelativePath)
    {
        string abs = ToAbsolute(directoryRelativePath);
        if (!Directory.Exists(abs))
        {
            string? resolved = ResolveCaseBlindDirectory(directoryRelativePath);
            if (resolved is null) yield break;
            abs = ToAbsolute(resolved);
        }
        foreach (var f in Directory.EnumerateFiles(abs))
            yield return ToRelative(f);
    }

    /// <summary>The on-disk spelling of the file the request resolves to (P1122),
    /// so callers that report a path get the real name, not the requested casing.</summary>
    public string? ResolveName(string relativePath) =>
        File.Exists(ToAbsolute(relativePath)) ? relativePath : ResolveCaseBlind(relativePath);

    /// <summary>The unique case-only match of a file path, or null (a miss or an
    /// ambiguity, which is logged).</summary>
    private string? ResolveCaseBlind(string relativePath)
    {
        if (_caseBlind.Value.TryResolve(relativePath, out string? resolved, out string? ambiguity)) return resolved;
        if (ambiguity is not null) _log($"[assets] {ambiguity}");
        return null;
    }

    /// <summary>BR1 — lists the folder now, while a page still loads, and not in the middle of a flight.</summary>
    public void ListNow() => _ = _caseBlind.Value;

    private string? ResolveCaseBlindDirectory(string relativePath)
    {
        if (_caseBlind.Value.TryResolveDirectory(relativePath, out string? resolved, out string? ambiguity)) return resolved;
        if (ambiguity is not null) _log($"[assets] {ambiguity}");
        return null;
    }

    /// <summary>Every file under the root, relative, '/'-separated (the index is
    /// built lazily, only on the first case-only lookup).</summary>
    private IEnumerable<string> EnumerateTree()
    {
        if (!Directory.Exists(_root)) return Array.Empty<string>();
        return Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
            .Select(ToRelative)
            .ToArray();
    }

    private string ToAbsolute(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
            throw new ArgumentException("relative path must not be empty", nameof(relativePath));
        string rel = relativePath.Replace('/', Path.DirectorySeparatorChar);
        string abs = Path.GetFullPath(Path.Combine(_root, rel));
        // Defence in depth: never let a relative path escape the root.
        if (!abs.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !string.Equals(abs, _root, StringComparison.Ordinal))
            throw new ArgumentException($"relative path escapes the asset root: {relativePath}", nameof(relativePath));
        return abs;
    }

    private string ToRelative(string absolutePath) =>
        Path.GetRelativePath(_root, absolutePath).Replace(Path.DirectorySeparatorChar, '/');
}
