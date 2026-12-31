using System.IO;
using System.Text;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame.Assets;

/// <summary>
/// Central access to the client's asset sources and the single place the
/// desktop artwork root (<c>$ALLEGIANCE_ARTWORK_PATH</c>, resolved by
/// <see cref="ExternalPaths"/>) is obtained — the one remaining environment
/// lookup for asset loading, so heads and loaders never scatter
/// <c>GetEnvironmentVariable</c> calls.
/// </summary>
public static class AssetSources
{
    /// <summary>The canonical artwork-root resolver (see
    /// <see cref="ExternalPaths"/>). Throws a clear, actionable error when the
    /// corpus is not configured, so a fresh clone never silently falls back to
    /// an owner's machine path.</summary>
    public static string ResolveRoot() =>
        ExternalPaths.Require(ExternalResourceKind.Artwork);

    /// <summary>The default desktop source over the resolved artwork root
    /// (lazily built). Heads that need a different source (Android in P499)
    /// pass their own <see cref="IAssetSource"/> via
    /// <c>Game1.LaunchOptions.AssetSource</c>.</summary>
    /// Lazy: the static helpers below (<see cref="ReadAllBytes"/>,
    /// <see cref="ReadAllText"/>) are used by heads with their own source
    /// (Android), where no desktop artwork root exists; resolving it in the type
    /// initializer crashed the Android head on its first helper call.
    private static readonly Lazy<DirectoryAssetSource> DirectoryArtwork = new(() => new(ResolveRoot()));

    private static readonly Lazy<ManifestAssetSource?> LazyArtworkManifest = new(() =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "artwork-manifest.txt"))
            ? new ManifestAssetSource(DirectoryArtwork.Value, ManifestAssetSource.ReadPaths(
                Path.Combine(AppContext.BaseDirectory, "artwork-manifest.txt"))) : null);

    private static readonly Lazy<IAssetSource> LazyArtwork = new(() => (IAssetSource?)ArtworkManifest ?? DirectoryArtwork.Value);

    private static readonly Lazy<IAssetSource> LazyGame = new(() =>
        WithExpansion(SkyPackRoot is { } sky ? new LayeredAssetSource(new DirectoryAssetSource(sky), Artwork) : Artwork,
            Allegiance.Core.Content.ExpansionPack.Installed(ResolveRoot()).Pack));

    /// <summary>P1191 — the crystal pack goes UNDER everything else: it only adds files, so a stock file always wins.</summary>
    public static IAssetSource WithExpansion(IAssetSource stock, Allegiance.Core.Content.ExpansionPack? pack) =>
        pack is null ? stock : new LayeredAssetSource(stock, new ExpansionPackAssetSource(pack));

    /// <summary>Player bundles enforce the reviewed manifest for every desktop
    /// artwork consumer, including default-source helpers and startup audits.</summary>
    public static ManifestAssetSource? ArtworkManifest => LazyArtworkManifest.Value;

    public static IAssetSource Artwork => LazyArtwork.Value;

    /// <summary>The optional sky-pack root (<c>ALLEGIANCE_SKY_PACK_PATH</c> or the
    /// <c>local.env</c> key of the same name), or null when not configured/present.
    /// The pack is a separate public repo:
    /// https://github.com/dominusbelial/AllegianceCore-sky.</summary>
    public static string? SkyPackRoot =>
        ExternalPaths.IsAvailable(ExternalResourceKind.SkyPack) ? ExternalPaths.Resolve(ExternalResourceKind.SkyPack) : null;

    /// <summary>The source the game reads through: the sky pack layered over the
    /// artwork (sky-pack files win; everything else falls through to the artwork),
    /// or just the artwork when no sky pack is configured — the sky renderers then
    /// skip their layers exactly as before. An installed crystal pack comes last (P1191).</summary>
    public static IAssetSource Game => LazyGame.Value;

    /// <summary>MA-019 — the optional remodel-pack root: the folder a person named (<c>ALLEGIANCE_REMODEL_PACK_PATH</c> or the
    /// <c>local.env</c> key of the same name), else the pack the game installed (RP1). Null when there is none.</summary>
    public static string? RemodelPackRoot => ExternalPaths.Configured(ExternalResourceKind.RemodelPack) is { } named
        ? Directory.Exists(named) ? named : null
        : InstalledRemodel.Value.Folder ?? BundledRemodel;

    /// <summary>The complete edition brings its ships along: the folder <c>remodel</c> beside the game. A downloaded pack wins, because it is newer
    /// or has larger textures.</summary>
    public static string? BundledRemodel => ExternalPaths.BundledRemodelPack(ContentFiles.ComesInPacks ? "/Content" : AppContext.BaseDirectory);

    /// <summary>RP1 — looked up once: a pack that is installed or removed while the game runs counts from the next start, so that no part of
    /// the game sees another pack than the rest. A pack with missing files is not used, and the second value says so.</summary>
    internal static readonly Lazy<(string? Folder, string? Problem)> InstalledRemodel = new(() =>
        new Allegiance.Update.Remodel.RemodelPackStore(ExternalPaths.RemodelPacksFolder(Environment.GetEnvironmentVariable)).Open());

    /// <summary>MA-019 — the remodelled look over <paramref name="classic"/>, or null without a remodel
    /// pack. Only the ship renderer reads it; everything else keeps reading <paramref name="classic"/>.</summary>
    public static LookAssetSource? RemodelOver(IAssetSource classic)
    {
        if (RemodelPackRoot is not { } root) return null;
        var pack = new DirectoryAssetSource(root);
        if (ContentFiles.ComesInPacks) pack.ListNow();
        return new LookAssetSource(pack, classic);
    }

    /// <summary>Reads a whole file's bytes through an <see cref="IAssetSource"/>,
    /// disposing the stream. Helper for the <c>.mdl</c>/<c>.igc</c> binary
    /// loaders.</summary>
    public static byte[] ReadAllBytes(IAssetSource assets, string relativePath)
    {
        using var s = assets.OpenRead(relativePath);
        if (s is MemoryStream ms) return ms.ToArray();
        using var buf = new MemoryStream();
        s.CopyTo(buf);
        return buf.ToArray();
    }

    /// <summary>Reads a whole file's UTF-8 text through an
    /// <see cref="IAssetSource"/>, disposing the stream. Helper for the
    /// <c>.cvh</c>/<c>.mdl</c> text parsers.</summary>
    public static string ReadAllText(IAssetSource assets, string relativePath)
    {
        using var s = assets.OpenRead(relativePath);
        using var reader = new StreamReader(s, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
