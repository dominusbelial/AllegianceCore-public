using System.IO;
using Allegiance.ClientCore.MonoGame.Assets;

// The root namespace Allegiance.ClientCore.Android would shadow the Android
// namespaces below, so the platform types are referenced with an explicit
// global:: qualifier throughout this file.
using AssetManager = global::Android.Content.Res.AssetManager;
using FileNotFound = global::Java.IO.FileNotFoundException;

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P499 — the <see cref="IAssetSource"/> implementation over the APK's packed
/// Android assets (the artwork files laid into <c>Assets/artwork</c> by
/// <c>scripts/pack-android-assets.sh</c> from the shared
/// <c>packaging/artwork-manifest.txt</c> — the same list the player bundles
/// ship, P1119). The shared
/// library's loaders read relative POSIX paths (e.g. <c>bgrnd05bmp.mdl</c>,
/// <c>PCore001.igc</c>) through this, so the SAME game code that reads the
/// DesktopGL on-disk tree reads the APK's assets on a phone — no loader
/// changes. This is the Android analogue of <see cref="DirectoryAssetSource"/>.
///
/// <para>P1122 — asset names are case-blind, exactly as they were when native
/// ran on Windows: the client asks for <c>targetedbmp.mdl</c> /
/// <c>misslebmp.mdl</c> (<c>WinTrek/artwork.h</c>), the packed file is
/// <c>Targetedbmp.mdl</c> / <c>Misslebmp.mdl</c>, and an APK asset name is
/// case-sensitive. When the exact name is absent this source consults a one-time
/// lower-cased index of the packed names (<see cref="CaseBlindAssetIndex"/>): a
/// unique spelling resolves, two spellings folding together are logged and NOT
/// guessed.</para>
/// </summary>
public sealed class AndroidAssetSource : IAssetSource, IAssetNameResolver
{
    private readonly AssetManager _assets;
    private readonly string _prefix;
    private readonly Action<string> _log;
    private readonly Lazy<CaseBlindAssetIndex> _caseBlind;

    /// <summary>
    /// Wrap the app's asset manager, mapping the shared library's relative
    /// paths into the <paramref name="prefix"/> sub-tree of the APK assets
    /// (default <c>artwork</c>). POSIX '/'-separated relative paths pass
    /// through unchanged beneath the prefix, matching the manifest layout.
    /// </summary>
    /// <param name="log">Where a case ambiguity is reported (defaults to the
    /// console, like the client's other missing-art lines).</param>
    public AndroidAssetSource(AssetManager assets, string prefix = "artwork", Action<string>? log = null)
    {
        _assets = assets;
        _prefix = string.IsNullOrEmpty(prefix) ? "" : prefix.TrimEnd('/');
        _log = log ?? Console.WriteLine;
        // Built on the first case-only lookup: walking the packed tree only lists
        // directories (opening an asset would decompress it), so an exact hit never
        // pays for it.
        _caseBlind = new Lazy<CaseBlindAssetIndex>(
            () => CaseBlindAssetIndex.BuildTree(ListNames, IsDirectoryName),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private string Map(string rel) =>
        _prefix.Length == 0 ? rel : rel.Length == 0 ? _prefix : _prefix + "/" + rel;

    public bool Exists(string relativePath) => ResolveName(relativePath) is not null;

    /// <summary>The packed spelling of the asset the request resolves to (P1122),
    /// or null when nothing resolves. The match is opened to prove it is a file
    /// (a directory cannot open), so a walked directory name can never read as an
    /// existing asset.</summary>
    public string? ResolveName(string relativePath)
    {
        try
        {
            using var exact = _assets.Open(Map(relativePath));
            return relativePath;
        }
        catch (Exception ex) when (ex is Java.IO.FileNotFoundException or IOException)
        {
            string? resolved = ResolveCaseBlind(relativePath);
            if (resolved is null) return null;
            try
            {
                using var match = _assets.Open(Map(resolved));
                return resolved;
            }
            catch (Exception inner) when (inner is Java.IO.FileNotFoundException or IOException)
            {
                return null;
            }
        }
    }

    public Stream OpenRead(string relativePath)
    {
        // AssetManager.Open throws Java.IO.FileNotFoundException when missing;
        // callers treat that as a graceful missing-asset, as on desktop.
        try
        {
            return _assets.Open(Map(relativePath));
        }
        catch (Exception ex) when (ex is Java.IO.FileNotFoundException or IOException)
        {
            string? resolved = ResolveCaseBlind(relativePath);
            if (resolved is null) throw;
            return _assets.Open(Map(resolved));
        }
    }

    public IEnumerable<string> Enumerate(string directoryRelativePath)
    {
        string dir = Map(directoryRelativePath);
        if (_assets.List(dir) is null or { Length: 0 })
        {
            string? resolved = ResolveCaseBlindDirectory(directoryRelativePath);
            if (resolved is null) return Array.Empty<string>();
            dir = Map(resolved);
        }
        string[] names = _assets.List(dir) ?? Array.Empty<string>();
        // AssetManager.List returns files AND directories indistinguishably;
        // a sub-directory fails to Open, so probe to keep only files. Collect
        // first (C# forbids yield inside try/catch), then return the list.
        var files = new List<string>();
        foreach (var n in names)
        {
            string full = dir + "/" + n;
            try
            {
                using var s = _assets.Open(full);
                files.Add(n);
            }
            catch
            {
                // directory or non-openable — skip
            }
        }
        return files;
    }

    /// <summary>The unique case-only match of a file path, or null (a miss or an
    /// ambiguity, which is logged).</summary>
    private string? ResolveCaseBlind(string relativePath)
    {
        if (_caseBlind.Value.TryResolve(relativePath, out string? resolved, out string? ambiguity)) return resolved;
        if (ambiguity is not null) _log($"[assets] {ambiguity}");
        return null;
    }

    private string? ResolveCaseBlindDirectory(string relativePath)
    {
        if (_caseBlind.Value.TryResolveDirectory(relativePath, out string? resolved, out string? ambiguity)) return resolved;
        if (ambiguity is not null) _log($"[assets] {ambiguity}");
        return null;
    }

    /// <summary><see cref="CaseBlindAssetIndex.BuildTree"/>'s list callback: the
    /// APK asset manager lists files and directories alike ('' = the prefix root).</summary>
    private string[] ListNames(string relativeDirectory)
    {
        try { return _assets.List(Map(relativeDirectory)) ?? Array.Empty<string>(); }
        catch (IOException) { return Array.Empty<string>(); }
    }

    /// <summary><see cref="CaseBlindAssetIndex.BuildTree"/>'s directory predicate:
    /// the packed artwork names every file with an extension, so a listed name
    /// without a '.' is a directory (AssetManager.List returns both kinds).</summary>
    private static bool IsDirectoryName(string relativePath) =>
        !relativePath[(relativePath.LastIndexOf('/') + 1)..].Contains('.');
}
