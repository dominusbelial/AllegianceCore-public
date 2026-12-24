using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.Core.Content;

/// <summary>
/// P1191 — the installed crystal pack: one folder with an expansion core, that core's models and textures, and
/// <c>pack.json</c>, which lists every file with its size and SHA-256. Server, client and bots read it through this class,
/// so they use the same bytes or none.
/// <para>A pack only ADDS files. It loads completely or not at all: one file that is missing, changed, unlisted by the
/// rules below or already in the artwork folder refuses the whole pack with one sentence.</para>
/// <para>Port addition. The nearest native thing is a mod folder, which replaces models
/// (<c>Allegiance/src/WinTrek/WinTrek.cpp:2755-2784</c>); this one cannot.</para>
/// </summary>
public sealed class ExpansionPack
{
    public const string ManifestFile = "pack.json";
    public const int Format = 1;
    public const int MaxManifestBytes = 128 * 1024;
    public const int MaxFiles = 512;
    public const long MaxFileBytes = 64L << 20;
    public const long MaxTotalBytes = 512L << 20;
    private const int MaxFileName = 64;

    private static readonly string[] Kinds = [".igc", ".cvh", ".mdl"];

    private sealed record Item(string Name, long Size, string Sha256);
    private sealed class RefusedException(string message) : Exception(message);

    private readonly string _root;
    private readonly Dictionary<string, Item> _files;
    /// <summary>Collision files stay in memory: the server may need one in the middle of a match.</summary>
    private readonly Dictionary<string, byte[]> _shapes = new(StringComparer.OrdinalIgnoreCase);

    private ExpansionPack(string root, Dictionary<string, Item> files) => (_root, _files) = (root, files);

    /// <summary>What the pack's core adds to the stock one.</summary>
    public ExpansionCore Expansion { get; private set; } = null!;
    /// <summary>The name the player reads, the same as in a server's refusal.</summary>
    public string Label => GameTermsCheck.PackLabel(Expansion.Stem);
    public IReadOnlyCollection<string> Names => [.. _files.Values.Select(f => f.Name)];

    /// <summary>The pack's own spelling of a file name, or null when the pack does not have it.</summary>
    public string? NameOf(string name) => _files.TryGetValue(name, out var item) ? item.Name : null;

    public string? PathOf(string name) => NameOf(name) is { } own ? Path.Combine(_root, own) : null;

    /// <summary>A file's bytes, checked against the manifest every time they come from the disk.</summary>
    public byte[] Read(string name)
    {
        if (!_files.TryGetValue(name, out var item)) throw new FileNotFoundException($"the crystal pack has no {name}", name);
        return _shapes.TryGetValue(item.Name, out var kept) ? kept : ReadChecked(_root, item);
    }

    // ── what is installed ────────────────────────────────────────────────────

    private static readonly ConcurrentDictionary<string, Lazy<(ExpansionPack? Pack, string? Problem)>> Known = new(StringComparer.Ordinal);

    /// <summary>The pack installed on this computer, or why it was not loaded; both null when there is none. Read once
    /// per run: the renderer cannot take up new files in the middle, so a pack counts from the next start on.</summary>
    public static (ExpansionPack? Pack, string? Problem) Installed(string artwork)
    {
        if (string.IsNullOrWhiteSpace(artwork)) return default;
        string key = string.Join('\0', Path.GetFullPath(artwork), Environment.GetEnvironmentVariable(ExternalPaths.CrystalPackEnvVar),
            Environment.GetEnvironmentVariable(ExternalPaths.PlayerSettingsEnvVar));
        return Known.GetOrAdd(key, _ => new(() =>
        {
            var found = Load(ExternalPaths.Resolve(ExternalResourceKind.CrystalPack), artwork);
            if (found.Pack is { } pack) Console.WriteLine($"[pack] {pack.Label} found: {pack._files.Count} files");
            else if (found.Problem is { } problem) Console.WriteLine($"[pack] WARNING: the crystal pack was not loaded: {problem}");
            return found;
        })).Value;
    }

    /// <summary>The full path of a core, collision file or model: the artwork folder's own, else the installed pack's.
    /// A name neither has gives the path in the artwork folder.</summary>
    public static string Locate(string artwork, string name)
    {
        string path = Path.Combine(artwork, name);
        return File.Exists(path) || !IsKind(name) ? path : Installed(artwork).Pack?.PathOf(name) ?? path;
    }

    /// <summary>Adds to a refusal why the player's own pack does not help. The reason names files, never folders.</summary>
    public static string? Explain(string? refusal, GameTerms needs) =>
        refusal is not null && needs.Content.Count > 0 && refusal.Contains("install", StringComparison.OrdinalIgnoreCase)
        && Installed(ExternalPaths.Resolve(ExternalResourceKind.Artwork)).Problem is { } problem
            ? $"{refusal} Your crystal pack was not loaded: {problem}" : refusal;

    // ── loading ──────────────────────────────────────────────────────────────

    /// <summary>Reads and checks the pack in <paramref name="root"/> against <paramref name="artwork"/>. Never throws.
    /// A folder without a manifest and without game files is no pack.</summary>
    public static (ExpansionPack? Pack, string? Problem) Load(string root, string artwork)
    {
        try
        {
            if (root.Length == 0 || !Directory.Exists(root)) return default;
            root = Path.GetFullPath(root);
            if (!Path.Exists(Path.Combine(root, ManifestFile)))
                return Directory.EnumerateFiles(root).Any(IsKind) ? (null, $"{ManifestFile} is missing.") : default;
            return (Check(root, artwork), null);
        }
        catch (RefusedException e) { return (null, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[pack] {e.Message}");
            return (null, "its files cannot be read.");
        }
    }

    private static ExpansionPack Check(string root, string artwork)
    {
        var (core, items) = ReadManifest(root);

        // Before any big file is opened: names, and what the artwork folder has. Without the ending, because the game
        // asks for some things by more than one: a new fig30.cvh would change a stock ship as much as a new fig30.mdl.
        var taken = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in Directory.EnumerateFileSystemEntries(artwork)) taken.TryAdd(Path.GetFileNameWithoutExtension(entry), Path.GetFileName(entry));
        foreach (var item in items.Values)
            if (taken.TryGetValue(Stem(item.Name), out string? stockFile))
                throw new RefusedException($"it brings {item.Name}, but the artwork folder already has {stockFile}. A pack may only add files.");

        var pack = new ExpansionPack(root, items);
        byte[] coreBytes = [];
        foreach (var item in items.Values)
        {
            byte[] bytes = ReadChecked(root, item);
            if (item.Name.EndsWith(".cvh", StringComparison.OrdinalIgnoreCase)) pack._shapes[item.Name] = bytes;
            else if (item.Name == core) coreBytes = bytes;
        }

        string stockPath = Path.Combine(artwork, ExpansionCore.StockFile);
        if (!File.Exists(stockPath)) throw new RefusedException($"the artwork folder has no {ExpansionCore.StockFile} to add it to.");
        using var stock = StaticCoreCache.Shared.Load(stockPath, stockPath);
        var loaded = Understood(core, () => StaticCore.Load(IgcReader.Parse(coreBytes)));
        pack.Expansion = ExpansionCore.Compare(core, stock.Core, loaded)
            ?? throw new RefusedException($"{core} does not fit {ExpansionCore.StockFile}: it must keep all of it and add a race.");
        pack.CheckModels(ExpansionCore.Models(stock.Core), taken);
        // A shot without its picture is drawn as a coloured box. Names that do not start with a letter mean "none".
        foreach (var shot in loaded.ProjectileTypes.Where(s => !stock.Core.ProjectileTypes.ContainsKey(s.Key)).OrderBy(s => s.Key).Select(s => s.Value))
            foreach (string art in new[] { (shot.TextureName ?? "").Trim() + "bmp", (shot.ModelName ?? "").Trim() })
                if (art.Length > 0 && art != "bmp" && char.IsLetter(art[0]) && pack.NameOf(art + ".mdl") is null && !taken.ContainsKey(art))
                    throw new RefusedException($"it is not complete: {GameTerms.Printable(art, MaxFileName)}.mdl, the picture of a shot, is missing.");
        return pack;
    }

    private void CheckModels(HashSet<string> stockModels, Dictionary<string, string> artwork)
    {
        var models = Expansion.NewModels.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Names)
            // The stock core may name a model that the artwork lacks. Adding it would change the stock game.
            if (stockModels.Contains(Stem(name)) || IsShape(name) && !models.Contains(Stem(name)))
                throw new RefusedException($"{name} does not belong to a ship or station that it adds.");
        string[] missing = [.. models.SelectMany(m => new[] { m + ".mdl", m + ".cvh" }).Where(f => NameOf(f) is null).Order(StringComparer.Ordinal)];
        if (missing.Length > 0)
            throw new RefusedException($"it is not complete: {string.Join(", ", missing.Take(3))}{(missing.Length > 3 ? $" and {missing.Length - 3} more" : "")} missing.");
        foreach (string model in models)
        {
            Understood(model + ".cvh", () => CvhReader.Parse(Encoding.UTF8.GetString(Read(model + ".cvh"))));
            var mesh = Understood(model + ".mdl", () => MdlFile.Parse(Read(model + ".mdl")));
            if (mesh.Meshes.Count == 0) throw new RefusedException($"{model}.mdl holds no shape.");
            foreach (string texture in mesh.Meshes.Concat(mesh.LodLevels.SelectMany(l => l.Meshes)).Select(m => m.TextureStem).OfType<string>().Distinct())
                if (NameOf(texture + ".mdl") is null && !artwork.ContainsKey(texture))
                    throw new RefusedException($"it is not complete: {GameTerms.Printable(texture, MaxFileName)}.mdl, the texture of {model}.mdl, is missing.");
        }
    }

    private static T Understood<T>(string file, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is not (RefusedException or OutOfMemoryException))   // whatever a broken file does to its reader
        {
            Console.WriteLine($"[pack] {file}: {GameTerms.Printable(e.Message)}");
            throw new RefusedException($"{file} is damaged.");
        }
    }

    // ── the manifest ─────────────────────────────────────────────────────────

    private static (string Core, Dictionary<string, Item> Files) ReadManifest(string root)
    {
        byte[] json = ReadFile(root, ManifestFile, MaxManifestBytes);
        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = 4, AllowDuplicateProperties = false });
            var top = document.RootElement;
            if (top.ValueKind != JsonValueKind.Object) throw Unreadable();
            if (!top.TryGetProperty("format", out var format) || !format.TryGetInt32(out int number)) throw Unreadable();
            if (number != Format) throw new RefusedException("it was made for another version of the game.");
            Only(top, "format", "core", "files");
            string core = top.GetProperty("core").GetString() ?? "";
            var list = top.GetProperty("files");
            if (list.GetArrayLength() is 0 or > MaxFiles) throw new RefusedException($"{ManifestFile} must list 1 to {MaxFiles} files.");
            var files = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in list.EnumerateArray())
            {
                Only(entry, "name", "size", "sha256");
                var item = new Item(entry.GetProperty("name").GetString() ?? "", entry.GetProperty("size").GetInt64(), entry.GetProperty("sha256").GetString() ?? "");
                if (!ValidFileName(item.Name))
                    throw new RefusedException($"\"{GameTerms.Printable(item.Name, MaxFileName)}\" is not a file name a pack may use.");
                if (item.Size is <= 0 or > MaxFileBytes) throw new RefusedException($"{item.Name} has a size that is not allowed.");
                if (item.Sha256.Length != 64 || !item.Sha256.All(char.IsAsciiHexDigit)) throw Unreadable();
                if (!files.TryAdd(item.Name, item)) throw new RefusedException($"{ManifestFile} lists {item.Name} twice.");
                total += item.Size;
            }
            if (total > MaxTotalBytes) throw new RefusedException($"it is larger than {MaxTotalBytes >> 20} MB.");
            string[] cores = [.. files.Keys.Where(n => n.EndsWith(".igc", StringComparison.OrdinalIgnoreCase))];
            if (cores.Length != 1 || cores[0] != core) throw new RefusedException("it must hold exactly one core, the one it names.");
            return (core, files);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { throw Unreadable(); }

        static RefusedException Unreadable() => new($"{ManifestFile} is damaged.");
        // A field this build does not know may matter: say so instead of loading half of what was meant.
        static void Only(JsonElement element, params string[] known)
        {
            foreach (var property in element.EnumerateObject())
                if (!known.Contains(property.Name)) throw Unreadable();
        }
    }

    /// <summary>One name directly inside the pack folder: letters, digits, dash and underscore, then one of the three
    /// endings. That leaves no way to write a path, a drive, a stream or a hidden file.</summary>
    public static bool ValidFileName(string name) =>
        // Cut by length: Path.GetFileNameWithoutExtension would drop a folder in front, and "../x.mdl" would pass.
        name.Length <= MaxFileName && IsKind(name) && name[..^4] is { Length: > 0 } stem
        && stem.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') && !IsWindowsDevice(stem);

    private static bool IsWindowsDevice(string stem) => stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL"
        || stem.Length == 4 && char.IsAsciiDigit(stem[3]) && stem[..3].ToUpperInvariant() is "COM" or "LPT";

    private static bool IsKind(string name) => Kinds.Any(k => name.EndsWith(k, StringComparison.OrdinalIgnoreCase));
    private static bool IsShape(string name) => name.EndsWith(".cvh", StringComparison.OrdinalIgnoreCase);
    private static string Stem(string name) => Path.GetFileNameWithoutExtension(name);

    // ── the disk ─────────────────────────────────────────────────────────────

    private static byte[] ReadChecked(string root, Item item)
    {
        byte[] bytes = ReadFile(root, item.Name, item.Size);
        if (bytes.Length != item.Size || !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), item.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new RefusedException($"{item.Name} is not the file {ManifestFile} describes. Copy the pack again.");
        return bytes;
    }

    /// <summary>At most <paramref name="limit"/> bytes of an ordinary file. A link is refused, because it can point
    /// anywhere; so is an empty file, which is also what a pipe or device looks like and would block the reader.</summary>
    private static byte[] ReadFile(string root, string name, long limit)
    {
        var file = new FileInfo(Path.Combine(root, name));
        if (file.LinkTarget is not null || file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new RefusedException($"{name} is a link. A pack must hold the files themselves.");
        if (!file.Exists) throw new RefusedException($"it is not complete: {name} is missing.");
        if (file.Length == 0 || file.Length > limit) throw new RefusedException(name == ManifestFile
            ? $"{name} is empty or too large." : $"{name} is not the file {ManifestFile} describes. Copy the pack again.");
        byte[] bytes = new byte[file.Length];
        using var stream = file.OpenRead();
        return bytes[..stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
    }
}
