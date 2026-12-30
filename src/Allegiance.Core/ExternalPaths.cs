using System.IO;

namespace Allegiance.Core;

/// <summary>
/// The external path kind. Artwork = the <c>.igc</c>/<c>.cvh</c> corpus
/// (core/map/model files); NativeSource = the native C++ Allegiance checkout
/// used as a reference for a small number of parity tests.
/// </summary>
public enum ExternalResourceKind
{
    Artwork,
    NativeSource,
    /// <summary>The optional AllegianceCore sky pack (HD star field, nebula backdrops,
    /// deep-field galaxies, distant/giant sky objects) — a separate public repo,
    /// https://github.com/dominusbelial/AllegianceCore-sky. Optional: when absent the
    /// client simply skips those sky layers.</summary>
    SkyPack,
    /// <summary>Optional private HD texture add-on (HD-1 schema-1 manifest).</summary>
    HdPack,
    /// <summary>MA-019 — optional second look for ships: replacement <c>.mdl</c> models and textures,
    /// plus an HD pack for them in <c>hd/</c>. Never collision files or cores. RP1 — the game can install one itself.</summary>
    RemodelPack,
    /// <summary>P1191 — the optional crystal pack: a new race's core and its models, read by server, client and bots
    /// (<see cref="Content.ExpansionPack"/>). Installed by copying it to a fixed folder; no setting is needed.</summary>
    CrystalPack,
}

/// <summary>
/// Single resolver for the external paths (the artwork corpus and the native
/// source checkout) used by product code, tools and tests.
/// </summary>
/// <remarks>
/// Resolution order, per <c>docs/P597_PRIVATE_PATHS_AND_CLEAN_CLONE.md</c>:
/// <list type="number">
///   <item>the environment variable
///     (<c>ALLEGIANCE_ARTWORK_PATH</c> / <c>ALLEGIANCE_NATIVE_SRC_PATH</c>),</item>
///   <item>the gitignored <c>local.env</c> at the repo root (keys use the same
///     env-var names),</item>
///   <item>executable-relative <c>artwork/</c> or <c>sky/</c> when present; otherwise not found.
///     Callers use <see cref="Require"/> to fail with a clear, actionable
///     message, or <see cref="IsAvailable"/> to skip gracefully.</item>
/// </list>
/// </remarks>
public static class ExternalPaths
{
    public const string ArtworkEnvVar = "ALLEGIANCE_ARTWORK_PATH";
    public const string NativeSourceEnvVar = "ALLEGIANCE_NATIVE_SRC_PATH";
    public const string HdPackEnvVar = "ALLEGIANCE_HD_PACK_PATH";
    public const string SkyPackEnvVar = "ALLEGIANCE_SKY_PACK_PATH";
    public const string RemodelPackEnvVar = "ALLEGIANCE_REMODEL_PACK_PATH";
    public const string CrystalPackEnvVar = "ALLEGIANCE_CRYSTAL_PACK_PATH";
    /// <summary>Names another <c>player.json</c>; what lies beside that file moves with it.</summary>
    public const string PlayerSettingsEnvVar = "ALLEGIANCE_PLAYER_SETTINGS";

    /// <summary>Gitignored per-machine override file at the repo root
    /// (committed template: <c>local.env.example</c>). Keys are the same as the
    /// env-var names.</summary>
    public const string LocalConfigFile = "local.env";

    /// <summary>Marker file that identifies the repo root when walking up from
    /// the runtime base directory or the current working directory.</summary>
    public const string RepoMarkerFile = "AllegianceCore.slnx";

    public static string EnvVar(ExternalResourceKind kind) => kind switch
    {
        ExternalResourceKind.Artwork => ArtworkEnvVar,
        ExternalResourceKind.SkyPack => SkyPackEnvVar,
        ExternalResourceKind.HdPack => HdPackEnvVar,
        ExternalResourceKind.RemodelPack => RemodelPackEnvVar,
        ExternalResourceKind.CrystalPack => CrystalPackEnvVar,
        _ => NativeSourceEnvVar,
    };

    /// <summary>Resolves the path for <paramref name="kind"/>, or the empty
    /// string when it is neither configured nor present on disk.</summary>
    public static string Resolve(ExternalResourceKind kind)
    {
        return Resolve(kind, AppContext.BaseDirectory, Environment.CurrentDirectory,
            Environment.GetEnvironmentVariable);
    }

    /// <summary>Explicit context for tools/tests; defaults never depend on the working directory.</summary>
    public static string Resolve(ExternalResourceKind kind, string baseDirectory,
        string currentDirectory, Func<string, string?> environment)
    {
        if (Configured(kind, baseDirectory, currentDirectory, environment) is { } named) return named;
        if (kind == ExternalResourceKind.RemodelPack) return InstalledRemodelPack(environment) ?? BundledRemodelPack(baseDirectory) ?? "";
        if (kind == ExternalResourceKind.CrystalPack)
        {
            string installed = CrystalPackFolder(environment);
            return Directory.Exists(installed) ? installed : "";
        }
        string? folder = kind switch
        {
            ExternalResourceKind.Artwork => "artwork",
            ExternalResourceKind.SkyPack => "sky",
            _ => null,
        };
        if (folder is null) return "";
        string bundled = Path.GetFullPath(Path.Combine(baseDirectory, folder));
        return Directory.Exists(bundled) ? bundled : "";
    }

    /// <summary>The path a person named, in the environment or in <c>local.env</c>; null when there is none. It wins over everything the
    /// game finds or installs by itself.</summary>
    public static string? Configured(ExternalResourceKind kind)
        => Configured(kind, AppContext.BaseDirectory, Environment.CurrentDirectory, Environment.GetEnvironmentVariable);

    private static string? Configured(ExternalResourceKind kind, string baseDirectory, string currentDirectory, Func<string, string?> environment)
        => environment(EnvVar(kind)) is { } named && !string.IsNullOrWhiteSpace(named) ? named.Trim()
            : ReadLocalConfig(EnvVar(kind), baseDirectory, currentDirectory);

    /// <summary>RP1 — where the game keeps the remodel packs it installs: <c>packs/remodel</c> beside <c>player.json</c>.</summary>
    public static string RemodelPacksFolder(Func<string, string?> environment) => PacksFolder(environment, "remodel");

    /// <summary>RP1 — the pack that <c>current.json</c> names (written by <c>Allegiance.Update.Remodel.RemodelPackStore</c>), or null. The name
    /// is only accepted in the form the game gives it, so the file cannot lead anywhere else.</summary>
    private static string? InstalledRemodelPack(Func<string, string?> environment)
    {
        try
        {
            string root = RemodelPacksFolder(environment), file = Path.Combine(root, "current.json");
            if (!File.Exists(file)) return null;
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file));
            string? name = json.RootElement.GetProperty("folder").GetString();
            if (name is null || !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A(?:standard|full)-[0-9.]{1,30}-[0-9a-f]{8}\z")) return null;
            string folder = Path.Combine(root, name);
            return Directory.Exists(folder) ? folder : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The remodel pack that came with the game (complete edition), or null.</summary>
    public static string? BundledRemodelPack(string baseDirectory)
    {
        string folder = Path.GetFullPath(Path.Combine(baseDirectory, "remodel"));
        return File.Exists(Path.Combine(folder, "hd", "manifest.json")) ? folder : null;
    }

    /// <summary>Where a player puts the crystal pack: <c>packs/crystal</c> beside <c>player.json</c>, like the
    /// <c>skins</c> folder (MA-048). Installed games may lie in a folder nobody can write to.</summary>
    public static string CrystalPackFolder(Func<string, string?> environment) => PacksFolder(environment, "crystal");

    private static string PacksFolder(Func<string, string?> environment, string pack)
    {
        string? settings = environment(PlayerSettingsEnvVar);
        string folder = string.IsNullOrWhiteSpace(settings)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AllegianceCore")
            : Path.GetDirectoryName(Path.GetFullPath(settings))!;
        return Path.Combine(folder, "packs", pack);
    }

    /// <summary>True when <paramref name="kind"/> resolves to a directory that
    /// actually exists. Used by tests to skip (rather than fail) when the
    /// external corpus is absent on a clean clone.</summary>
    public static bool IsAvailable(ExternalResourceKind kind)
    {
        var p = Resolve(kind);
        return p.Length > 0 && Directory.Exists(p);
    }

    /// <summary>Returns the resolved path, throwing a clear, actionable
    /// <see cref="ExternalResourceUnavailableException"/> when the resource is
    /// missing. Product code that needs the corpus calls this so a fresh clone
    /// fails loudly instead of silently falling back to an owner's machine
    /// path.</summary>
    public static string Require(ExternalResourceKind kind)
    {
        var p = Resolve(kind);
        if (!IsAvailable(kind))
            throw new ExternalResourceUnavailableException(DescribeMissing(kind));
        return p;
    }

    /// <summary>Human-readable explanation of what is missing and how to fix
    /// it. Shared by <see cref="Require"/> (thrown) and the test skip helper
    /// (passed as the skip reason).</summary>
    public static string DescribeMissing(ExternalResourceKind kind) =>
        $"Allegiance {(kind switch { ExternalResourceKind.Artwork => "artwork corpus", ExternalResourceKind.SkyPack => "sky pack", ExternalResourceKind.HdPack => "HD texture pack", ExternalResourceKind.RemodelPack => "remodel pack", ExternalResourceKind.CrystalPack => "crystal pack", _ => "native source" })} was not found. " +
        $"Set the {EnvVar(kind)} environment variable — or, for a local checkout, add " +
        $"'{EnvVar(kind)}=&lt;path&gt;' to the gitignored {LocalConfigFile} at the repo root " +
        $"(see {LocalConfigFile}.example) — to the directory containing it. " +
        $"The FreeAllegiance artwork corpus is cloned from https://github.com/FreeAllegiance/Artwork. " +
        $"See docs/P597_PRIVATE_PATHS_AND_CLEAN_CLONE.md.";

    /// <summary>Read a single key from the gitignored repo-root <c>local.env</c>,
    /// or null when absent. Public so sibling resolvers (e.g.
    /// <see cref="MeshyPack"/>) share the same per-machine config file.</summary>
    public static string? ReadLocalConfig(string key)
    {
        return ReadLocalConfig(key, AppContext.BaseDirectory, Environment.CurrentDirectory);
    }

    private static string? ReadLocalConfig(string key, string baseDirectory, string currentDirectory)
    {
        var root = FindRepoRoot(baseDirectory, currentDirectory);
        if (root is null) return null;
        var cfg = Path.Combine(root, LocalConfigFile);
        if (!File.Exists(cfg)) return null;
        foreach (var raw in File.ReadAllLines(cfg))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            if (line[..eq].Trim() == key)
            {
                var v = line[(eq + 1)..].Trim();
                if (v.Length > 0) return v;
            }
        }
        return null;
    }

    private static string? FindRepoRoot(string baseDirectory, string currentDirectory)
    {
        foreach (var start in new[] { baseDirectory, currentDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, RepoMarkerFile))
                    || File.Exists(Path.Combine(dir.FullName, LocalConfigFile)))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        return null;
    }
}

/// <summary>Thrown by <see cref="ExternalPaths.Require"/> when an external
/// resource (artwork corpus or native source) is not configured or present.</summary>
public sealed class ExternalResourceUnavailableException : Exception
{
    public ExternalResourceUnavailableException(string message) : base(message) { }
}
