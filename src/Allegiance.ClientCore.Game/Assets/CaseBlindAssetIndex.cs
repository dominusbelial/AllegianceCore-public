using System.IO;

namespace Allegiance.ClientCore.MonoGame.Assets;

/// <summary>
/// P1122 — a one-time, lower-cased index of a source's file names, used only when
/// the exact relative path is absent. Native Allegiance ran on Windows, whose file
/// system is case-blind, so its artwork names are written in whichever case the
/// author felt like (<c>WinTrek/artwork.h</c> names <c>misslebmp</c>, the tree
/// ships <c>Misslebmp.mdl</c>); Linux and APK assets are case-sensitive, so the
/// desktop Linux build and the Android head missed those files.
///
/// <para>Rules, in order: an exact spelling wins; otherwise the lower-cased name
/// must be unique — if two on-disk spellings fold together the lookup is
/// ambiguous, is reported, and resolves to nothing rather than silently picking
/// one.</para>
/// </summary>
public sealed class CaseBlindAssetIndex
{
    private readonly Dictionary<string, string[]> _files;
    private readonly Dictionary<string, string[]> _directories;

    private CaseBlindAssetIndex(Dictionary<string, string[]> files, Dictionary<string, string[]> directories)
    {
        _files = files;
        _directories = directories;
    }

    /// <summary>Indexes an explicit name set (each a '/'-separated relative path).</summary>
    public static CaseBlindAssetIndex Build(IEnumerable<string> relativeFiles)
    {
        var files = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var directories = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string raw in relativeFiles)
        {
            string rel = Normalize(raw);
            if (rel.Length == 0) continue;
            Add(files, rel);
            for (int slash = rel.IndexOf('/'); slash > 0; slash = rel.IndexOf('/', slash + 1))
                Add(directories, rel[..slash]);
        }
        return new CaseBlindAssetIndex(Freeze(files), Freeze(directories));
    }

    /// <summary>
    /// Indexes a tree the way an Android APK asset manager exposes it:
    /// <c>AssetManager.List</c> returns files and directories indistinguishably,
    /// and listing a directory is the only cheap way to walk the pack — opening
    /// an asset would decompress it, and the artwork pack is more than a GB. The
    /// caller therefore supplies the directory predicate; the APK names files
    /// with an extension, so a name without a '.' is a directory.
    /// Both callbacks take a path relative to the source root ('' = the root).
    /// </summary>
    public static CaseBlindAssetIndex BuildTree(
        Func<string, string[]> listDirectory,
        Func<string, bool> isDirectory)
    {
        var names = new List<string>();
        Walk(string.Empty, names, listDirectory, isDirectory);
        return Build(names);
    }

    private static void Walk(
        string relativeDirectory,
        List<string> into,
        Func<string, string[]> listDirectory,
        Func<string, bool> isDirectory)
    {
        string[] entries;
        try { entries = listDirectory(relativeDirectory) ?? Array.Empty<string>(); }
        catch (Exception ex) when (ex is IOException or ArgumentException) { return; }

        foreach (string entry in entries)
        {
            string rel = relativeDirectory.Length == 0 ? entry : relativeDirectory + "/" + entry;
            bool directory;
            try { directory = isDirectory(rel); }
            catch (Exception ex) when (ex is IOException or ArgumentException) { directory = false; }
            if (directory) Walk(rel, into, listDirectory, isDirectory);
            else into.Add(rel);
        }
    }

    /// <summary>Resolves a relative FILE path: exact spelling first, then a unique
    /// case-only match. <paramref name="ambiguity"/> is set (and nothing is
    /// resolved) when two spellings fold together; null when there is simply no
    /// match.</summary>
    public bool TryResolve(string relativePath, out string? resolved, out string? ambiguity) =>
        TryResolve(_files, relativePath, "file", out resolved, out ambiguity);

    /// <summary>The same rules for a relative DIRECTORY path (used by
    /// <see cref="IAssetSource.Enumerate"/>).</summary>
    public bool TryResolveDirectory(string relativePath, out string? resolved, out string? ambiguity) =>
        TryResolve(_directories, relativePath, "directory", out resolved, out ambiguity);

    private static bool TryResolve(
        Dictionary<string, string[]> index,
        string relativePath,
        string kind,
        out string? resolved,
        out string? ambiguity)
    {
        resolved = null;
        ambiguity = null;
        string rel = Normalize(relativePath);
        if (!index.TryGetValue(rel.ToLowerInvariant(), out string[]? candidates) || candidates.Length == 0)
            return false;
        if (candidates.Length == 1)
        {
            resolved = candidates[0];
            return true;
        }
        foreach (string candidate in candidates)
        {
            if (string.Equals(candidate, rel, StringComparison.Ordinal))
            {
                resolved = candidate;
                return true;
            }
        }
        ambiguity = $"'{rel}' is ambiguous case-insensitively {kind} name: "
            + string.Join(", ", candidates) + "; not guessing (the exact name is absent)";
        return false;
    }

    private static void Add(Dictionary<string, List<string>> index, string name)
    {
        string key = name.ToLowerInvariant();
        if (!index.TryGetValue(key, out List<string>? names)) index[key] = names = new List<string>(1);
        if (!names.Contains(name, StringComparer.Ordinal)) names.Add(name);
    }

    private static Dictionary<string, string[]> Freeze(Dictionary<string, List<string>> index)
    {
        var frozen = new Dictionary<string, string[]>(index.Count, StringComparer.Ordinal);
        foreach (var pair in index)
        {
            pair.Value.Sort(StringComparer.Ordinal);   // deterministic ambiguity reports
            frozen[pair.Key] = pair.Value.ToArray();
        }
        return frozen;
    }

    private static string Normalize(string relativePath) =>
        relativePath.Replace('\\', '/').Trim('/');
}
