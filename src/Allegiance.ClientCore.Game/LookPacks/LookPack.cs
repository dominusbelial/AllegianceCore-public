using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Allegiance.ClientCore.MonoGame.LookPacks;

/// <summary>MA-047 — one file of a pack as it was when the folder was read. It is only opened again while it is still that file.</summary>
public sealed record LookPackFile(string Name, string Path, long Length, DateTime Written)
{
    public string Stem => System.IO.Path.GetFileNameWithoutExtension(Name);
    public string Kind => System.IO.Path.GetExtension(Name).ToLowerInvariant();
    public bool IsSound => Kind is ".wav" or ".ogg";

    public byte[] Read()
    {
        var info = new FileInfo(Path);
        if (!info.Exists || info.LinkTarget is not null || info.Length != Length || info.LastWriteTimeUtc != Written)
            throw new IOException($"'{Name}' changed after it was checked");
        using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytes = new byte[Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}

/// <summary>MA-047 — a look pack: a folder with a <c>pack.json</c> (name, version, author, licence) and models, textures and
/// sounds directly beside it, as in native's art folder. The list says what is allowed, so anything unknown is refused, and one
/// refused file refuses the pack: a player who sees it "On" gets all of it. Reading a pack opens only the manifest;
/// <see cref="LookPackCheck"/> looks into the files.
/// Native replaces art by folder too (<c>Allegiance/src/WinTrek/WinTrek.cpp:2755-2784</c>), without a list or a check.</summary>
public sealed partial class LookPack
{
    public const string ManifestName = "pack.json";
    public const int MaxPacks = 64, MaxFiles = 2000, MaxManifestBytes = 16 * 1024, MaxFieldLength = 60;
    public const long MaxFileBytes = 64L << 20, MaxBytes = 1L << 30;
    private static readonly string[] Allowed = [".mdl", ".png", ".wav", ".ogg"];

    private static long _lastSerial;
    /// <summary>Another number for every reading of a folder, so that files read afresh are never taken for the old ones.</summary>
    internal long Serial { get; } = Interlocked.Increment(ref _lastSerial);
    /// <summary>The folder's name. It is what <c>player.json</c> remembers.</summary>
    public required string Id { get; init; }
    public string Name { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string Author { get; private set; } = "";
    public string Licence { get; private set; } = "";
    public IReadOnlyList<LookPackFile> Files { get; private set; } = [];
    /// <summary>Why the pack is refused, in one sentence, or null.</summary>
    public string? Problem { get; private set; }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\.[A-Za-z0-9]{1,8}\z")]
    private static partial Regex PlainName();

    /// <summary>A bare file name: no folder, no "..", no second dot. Every name in the artwork is one.</summary>
    public static bool IsPlainName(string name) => PlainName().IsMatch(name);

    /// <summary>Every folder inside <paramref name="folder"/>, by name. The folder is optional and is never created here.</summary>
    public static IReadOnlyList<LookPack> ReadAll(string folder, Action<string>? log = null)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            var packs = new DirectoryInfo(folder).GetDirectories().OrderBy(d => d.Name, StringComparer.Ordinal).ToArray();
            if (packs.Length > MaxPacks) log?.Invoke($"[packs] only the first {MaxPacks} of {packs.Length} look packs are read");
            return packs.Take(MaxPacks).Select(Read).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.Invoke("[packs] the look-packs folder cannot be read");
            return [];
        }
    }

    public static LookPack Read(DirectoryInfo folder)
    {
        var pack = new LookPack { Id = folder.Name, Name = Shown(folder.Name) };
        try { pack.Problem = pack.ReadManifest(folder) ?? pack.ReadFiles(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { pack.Problem = "The folder cannot be read."; }
        return pack;
    }

    private string? ReadManifest(DirectoryInfo folder)
    {
        if (folder.LinkTarget is not null) return "The folder is a link; copy the pack itself here.";
        var file = new FileInfo(Path.Combine(folder.FullName, ManifestName));
        if (!file.Exists) return $"It has no {ManifestName}.";
        if (file.LinkTarget is not null) return $"{ManifestName} is a link.";
        if (file.Length is 0 or > MaxManifestBytes) return $"{ManifestName} is empty or larger than {MaxManifestBytes / 1024} KB.";
        var bytes = new byte[MaxManifestBytes + 1];
        int count;
        using (var stream = file.OpenRead()) count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (count > MaxManifestBytes) return $"{ManifestName} is larger than {MaxManifestBytes / 1024} KB.";
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            // The reader skips a byte order mark, the parser does not.
            using var reader = new StreamReader(new MemoryStream(bytes, 0, count), new UTF8Encoding(false, true));
            using var json = JsonDocument.Parse(reader.ReadToEnd(), new() { MaxDepth = 4 });
            if (json.RootElement.ValueKind != JsonValueKind.Object) return $"{ManifestName} is not a list of fields.";
            foreach (var field in json.RootElement.EnumerateObject())
            {
                string name = field.Name == "license" ? "licence" : field.Name;
                if (name is not ("name" or "version" or "author" or "licence")) return $"{ManifestName} has an unknown field '{Shown(name)}'.";
                if (field.Value.ValueKind != JsonValueKind.String) return $"'{name}' in {ManifestName} is not a text in quotes.";
                string value = field.Value.GetString()!.Trim();
                if (value.Length is 0 or > MaxFieldLength || value.Any(char.IsControl))
                    return $"'{name}' in {ManifestName} must have 1 to {MaxFieldLength} characters on one line.";
                if (!fields.TryAdd(name, value)) return $"{ManifestName} has '{name}' twice.";
            }
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or InvalidOperationException) { return $"{ManifestName} is not valid JSON."; }
        foreach (string name in new[] { "name", "version", "author", "licence" })
            if (!fields.ContainsKey(name)) return $"{ManifestName} has no '{name}'.";
        (Name, Version, Author, Licence) = (Shown(fields["name"]), Shown(fields["version"]), Shown(fields["author"]), Shown(fields["licence"]));
        return null;
    }

    private string? ReadFiles(DirectoryInfo folder)
    {
        var entries = folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
            .Take(MaxFiles + 2).OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
        if (entries.Length > MaxFiles + 1) return $"It has more than {MaxFiles} files.";
        var files = new List<LookPackFile>();
        var taken = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in entries)
        {
            string shown = Shown(entry.Name);
            if (entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) return $"'{shown}' is a link; a pack holds its own files only.";
            if (entry is not FileInfo file) return $"'{shown}' is a folder; all files go directly beside {ManifestName}.";
            if (entry.Name == ManifestName) continue;
            string kind = Path.GetExtension(entry.Name).ToLowerInvariant();
            if (!Allowed.Contains(kind)) return $"'{shown}' is not a model, texture or sound (.mdl, .png, .wav, .ogg).";
            if (!IsPlainName(entry.Name)) return $"'{shown}' is not a plain file name (letters, digits, - and _).";
            // Pipes and devices report no length, and are never opened.
            if (file.Length == 0) return $"'{shown}' is empty.";
            if (file.Length > MaxFileBytes) return $"'{shown}' is larger than {MaxFileBytes >> 20} MB.";
            if ((total += file.Length) > MaxBytes) return $"It is larger than {MaxBytes >> 20} MB.";
            var item = new LookPackFile(entry.Name, file.FullName, file.Length, file.LastWriteTimeUtc);
            // Native names have no case, and a sound has one name whatever its format.
            string key = item.IsSound ? item.Stem + ".sound" : item.Name;
            if (!taken.TryAdd(key, entry.Name)) return $"'{Shown(taken[key])}' and '{shown}' are the same thing twice.";
            files.Add(item);
        }
        if (files.Count == 0) return "It has no model, texture or sound.";
        Files = files;
        return null;
    }

    /// <summary>Text from a pack as the game's fonts can draw it: they have ASCII only.</summary>
    internal static string Shown(string text)
    {
        string plain = string.Concat(text.Select(c => c is >= ' ' and <= '~' ? c : '?'));
        return plain.Length > MaxFieldLength ? plain[..(MaxFieldLength - 3)] + "..." : plain;
    }
}
