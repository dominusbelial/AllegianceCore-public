using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Allegiance.SinglePlayer;

/// <summary>
/// P1116 (item 2) — the artwork files the embedded <c>Allegiance.Server</c> reads
/// from its filesystem artwork root (<see cref="Allegiance.Server.ServerConfig.ArtPath"/>),
/// as a single named set so the Android packer, the on-device extractor and the
/// tests agree on one list.
/// <para>
/// The server's artwork root is a directory, not an asset stream: it opens the
/// static core (<c>Server.Lifecycle.cs:820 LoadCore</c>), the map file
/// (<c>Server.Lifecycle.cs:1472-1473</c>), the standalone map/rank catalogs
/// (<c>Server.StaticMaps.cs:13</c>, <c>Server.Lifecycle.cs:856</c>) and the
/// <c>.cvh</c> collision/landing-bay/muzzle corpus (<c>Server.Lifecycle.cs:1196-1241</c>,
/// <c>HullLandingBayCache.cs:24</c>). It reads no <c>.mdl</c> texture, so the
/// client's artwork pack (P498 manifest, 206 files, 26 <c>.mdl</c>) is not the
/// server set.
/// </para>
/// </summary>
public static class ServerAssetSet
{
    /// <summary>APK asset directory the server set is packed into.</summary>
    public const string AssetDirectory = "server";

    /// <summary>Name of the version token written beside the files.</summary>
    public const string VersionFileName = "SERVER_ASSETS.version";

    /// <summary>Collision/hull corpus extension: <c>&lt;artPath&gt;/&lt;modelName&gt;.cvh</c>.</summary>
    public const string HullExtension = ".cvh";

    /// <summary>
    /// The files that are not part of the hull corpus: the static core, the two
    /// catalogs and the skirmish map <see cref="SkirmishOptions.Map"/> defaults to.
    /// </summary>
    public static readonly string[] RequiredFiles =
        ["PCore001.igc", "maps.txt", "ranks.txt", "m2xspiderw.igc"];

    /// <summary>True for a file the server opens from its artwork root.</summary>
    public static bool IsServerFile(string fileName) =>
        RequiredFiles.Contains(fileName, StringComparer.Ordinal)
        || fileName.EndsWith(HullExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The extraction version token: a SHA-256 over the sorted
    /// <c>name&lt;TAB&gt;size&lt;LF&gt;</c> lines of the packed set. A different APK
    /// (changed core/map/hull file, or a changed set) yields a different token, so
    /// an app update re-extracts instead of reusing last version's files.
    /// </summary>
    public static string Fingerprint(IEnumerable<(string Name, long Size)> files)
    {
        var lines = files
            .Select(f => f.Name + "\t" + f.Size.ToString(CultureInfo.InvariantCulture) + "\n")
            .OrderBy(l => l, StringComparer.Ordinal);
        using var sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Concat(lines)));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Same token for a directory of extracted server files.</summary>
    public static string FingerprintDirectory(string directory) =>
        Fingerprint(Directory.EnumerateFiles(directory)
            .Where(path => IsServerFile(Path.GetFileName(path)))
            .Select(path => (Path.GetFileName(path), new FileInfo(path).Length)));

    /// <summary>The required (non-hull) files missing under an extracted root.</summary>
    public static string[] MissingRequired(string root) =>
        [.. RequiredFiles.Where(name => !File.Exists(Path.Combine(root, name)))];

    /// <summary>True when a version token looks like one of ours (64 hex chars).</summary>
    public static bool IsVersionToken(string token) =>
        token.Length == 64 && token.All(char.IsAsciiHexDigitLower);
}
