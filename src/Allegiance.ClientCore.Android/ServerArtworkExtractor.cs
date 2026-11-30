using System.Text;
using Allegiance.SinglePlayer;

// The root namespace Allegiance.ClientCore.Android would shadow the Android
// namespaces below, so the platform types are referenced with an explicit
// global:: qualifier, as AndroidAssetSource does.
using AssetManager = global::Android.Content.Res.AssetManager;
using FileNotFound = global::Java.IO.FileNotFoundException;

namespace Allegiance.ClientCore.Android;

/// <summary>
/// P1116 (item 2) — the embedded server reads its artwork from a FILESYSTEM path
/// (<see cref="Allegiance.Server.ServerConfig.ArtPath"/>): the static core, the
/// map, the map/rank catalogs and the <c>.cvh</c> collision corpus are opened
/// with <c>Path.Combine</c> + <c>File.Exists</c>/<c>File.ReadAllText</c>. An APK's
/// assets are not a filesystem (they are zip entries behind
/// <see cref="AssetManager"/>), so on first launch the server set packed under
/// the APK's <c>server/</c> asset directory is copied into the app's PRIVATE files
/// dir and that directory is handed to the host as the artwork root.
/// <para>
/// Why extraction and not an <c>IAssetSource</c> seam: the client's
/// <see cref="Allegiance.ClientCore.MonoGame.Assets.IAssetSource"/> is used by
/// the loaders that read artwork as streams, but the server resolves artwork with
/// plain <see cref="System.IO"/> calls in eight places (core, map, catalogs,
/// four <c>.cvh</c> caches, the provisioning root check) and validates the root
/// with <c>Directory.Exists</c>. An asset-source seam would mean threading a new
/// abstraction through the server, the collision caches and their tests; a copy
/// of ~6 MB into private storage keeps the server's code, the desktop builds and
/// every parity test byte-for-byte identical. The copy is versioned by a
/// fingerprint of the packed set, so an app update that changes the core/map/hull
/// files re-extracts instead of reusing the previous version's directory.
/// </para>
/// </summary>
public static class ServerArtworkExtractor
{
    /// <summary>App-private directory holding the extracted versions.</summary>
    public const string DirectoryName = "server-artwork";

    /// <summary>
    /// Make sure the server set packed in the APK is extracted under
    /// <paramref name="filesDir"/> and return the artwork root to hand to
    /// <c>SkirmishHost.StartAsync(artwork: …)</c>. Returns null when the APK
    /// carries no server set (a build that skipped
    /// <c>scripts/pack-android-assets.sh</c>) so the app still boots.
    /// </summary>
    public static string? Ensure(AssetManager assets, string filesDir)
    {
        string version;
        try
        {
            using var stream = assets.Open(ServerAssetSet.AssetDirectory + "/" + ServerAssetSet.VersionFileName);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            version = reader.ReadToEnd().Trim();
        }
        catch (Exception ex) when (ex is FileNotFound or IOException)
        {
            Console.WriteLine("[android] server artwork: the APK carries no server asset set "
                + "(run scripts/pack-android-assets.sh); the offline skirmish cannot start");
            return null;
        }
        if (!ServerAssetSet.IsVersionToken(version))
        {
            Console.WriteLine($"[android] server artwork: bad version token '{version}'; the offline skirmish cannot start");
            return null;
        }

        string root = Path.Combine(filesDir, DirectoryName);
        string target = Path.Combine(root, version);
        if (ServerAssetSet.MissingRequired(target).Length == 0 && File.Exists(Path.Combine(target, ServerAssetSet.VersionFileName)))
        {
            Console.WriteLine($"[android] server artwork: version {version[..12]} already extracted at {target}");
            return target;
        }

        string staging = target + ".new";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            long bytes = 0;
            int files = 0;
            foreach (string name in assets.List(ServerAssetSet.AssetDirectory) ?? [])
            {
                if (!ServerAssetSet.IsServerFile(name)) continue;
                string path = Path.Combine(staging, name);
                using (var source = assets.Open(ServerAssetSet.AssetDirectory + "/" + name))
                using (var destination = File.Create(path))
                {
                    source.CopyTo(destination);
                    bytes += destination.Length;
                }
                files++;
            }
            var missing = ServerAssetSet.MissingRequired(staging);
            if (missing.Length > 0)
            {
                Console.WriteLine($"[android] server artwork: extracted set is incomplete (missing {string.Join(", ", missing)}); offline skirmish disabled");
                Directory.Delete(staging, true);
                return null;
            }
            // The token covers every packed file's name and size: recompute it over the
            // copy so a truncated/misread asset fails here instead of inside the server.
            string extracted = ServerAssetSet.FingerprintDirectory(staging);
            if (extracted != version)
            {
                Console.WriteLine($"[android] server artwork: extracted set does not match the APK token ({extracted[..12]} != {version[..12]}); offline skirmish disabled");
                Directory.Delete(staging, true);
                return null;
            }
            File.WriteAllText(Path.Combine(staging, ServerAssetSet.VersionFileName), version);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(staging, target);
            // One version on disk: drop the previous extraction.
            foreach (string old in Directory.EnumerateDirectories(root))
                if (Path.GetFileName(old) != version)
                {
                    try { Directory.Delete(old, true); }
                    catch (IOException) { }   // a reader still holds a file; it is pruned next launch
                }
            Console.WriteLine($"[android] server artwork extracted: {files} files, {bytes} bytes, version {version[..12]} -> {target}");
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFound)
        {
            Console.WriteLine($"[android] server artwork: extraction failed ({ex.Message}); offline skirmish disabled");
            return null;
        }
    }
}
