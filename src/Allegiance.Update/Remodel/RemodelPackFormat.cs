using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Allegiance.Update.Remodel;

/// <summary>RP1 — the two packs a player can choose. The full one replaces the standard one; nobody needs both.</summary>
public enum RemodelPackKind { Standard, Full }

/// <summary>One downloaded file: its name at the address, its size and its SHA-256 (lower-case hex).</summary>
public sealed record RemodelPackFile(string Name, long Size, string Sha256);

/// <summary>One part. Every part is a complete archive of whole files (tar, Brotli), so it can be unpacked and deleted before the
/// next one is fetched. <paramref name="TarBytes"/> is the exact length of the tar inside: unpacking stops there.</summary>
public sealed record RemodelPackPart(string Name, long Size, string Sha256, long TarBytes);

/// <summary>RP1 — what a pack is and how to check it. The file list has its own file (<see cref="Index"/>), so this stays small.</summary>
public sealed record RemodelPackManifest
{
    public string Format { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string Kind { get; init; } = "";
    public long UnpackedBytes { get; init; }
    public int FileCount { get; init; }
    public RemodelPackFile Index { get; init; } = new("", 0, "");
    public IReadOnlyList<RemodelPackPart> Parts { get; init; } = [];

    [JsonIgnore] public RemodelPackKind PackKind => Kind == "full" ? RemodelPackKind.Full : RemodelPackKind.Standard;
    [JsonIgnore] public long PackedBytes => Parts.Sum(p => p.Size);
}

/// <summary>The published file: the manifest's exact text and the signature over it. One file, so the two always match.</summary>
public sealed record RemodelPackEnvelope(string Manifest, string Signature);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, NewLine = "\n")]
[JsonSerializable(typeof(RemodelPackManifest))]
[JsonSerializable(typeof(RemodelPackEnvelope))]
[JsonSerializable(typeof(RemodelInstall))]
[JsonSerializable(typeof(RemodelJob))]
internal sealed partial class RemodelPackJson : JsonSerializerContext;

/// <summary>A pack, a server or a disk that does not do what it should. The message is written for the player.</summary>
public sealed class RemodelPackException(string message, bool retry = false, bool missing = false) : Exception(message)
{
    /// <summary>Worth another try later (a broken line, a busy server).</summary>
    public bool Retry { get; } = retry;
    /// <summary>There is nothing at that address.</summary>
    public bool Missing { get; } = missing;
}

/// <summary>RP1 — the rules of the format: names, limits, signature, file list.</summary>
public static partial class RemodelPackFormat
{
    public const string Format = "allegiance-remodel-pack/1";
    /// <summary>GitHub takes files below 2 GiB (<c>packaging/package.py</c>, LIMIT).</summary>
    public const long PartLimit = 2L * 1024 * 1024 * 1024;
    public const int MaxParts = 100, MaxFiles = 100_000, MaxEnvelopeBytes = 256 * 1024, MaxIndexBytes = 32 * 1024 * 1024;
    public const long MaxUnpackedBytes = 64L * 1024 * 1024 * 1024;
    /// <summary>In front of the signed bytes. The updater signs with the same key: without this, a pack's manifest would also
    /// pass as an update that has no files, and the updater would remove the whole game.</summary>
    private static readonly byte[] SignaturePrefix = Encoding.ASCII.GetBytes("allegiance-remodel-pack\n");

    public static string KindName(RemodelPackKind kind) => kind == RemodelPackKind.Full ? "full" : "standard";
    public static string EnvelopeName(RemodelPackKind kind) => $"remodel-pack-{KindName(kind)}.json";

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9.-]{0,99}\z")] private static partial Regex AssetName();
    [GeneratedRegex(@"\A[0-9a-f]{64}\z")] private static partial Regex Sha();
    [GeneratedRegex(@"\A[0-9]{1,6}(\.[0-9]{1,6}){1,3}\z")] private static partial Regex VersionText();
    [GeneratedRegex(@"\A[ -~]{1,60}\z")] private static partial Regex NameText();
    [GeneratedRegex(@"\A(?:[A-Za-z0-9_-]{1,80}\.(?:mdl|png|bmp|jpg|jpeg|tga)|(?:LICENSE|README)\.txt|hd/manifest\.json|(?:hd|planets)(?:/[A-Za-z0-9_-]{1,60}){1,3}\.(?:dds|png))\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PackPath();
    [GeneratedRegex(@"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsDevice();

    /// <summary>Whether a file may be in a pack: the kinds its readers know (models and pictures at the top, a licence and a read-me text, HD maps in <c>hd/</c>,
    /// planet maps in <c>planets/</c>), under a name that is the same plain file on every system. Never a way out of the folder.</summary>
    public static bool MayContain(string path)
        => PackPath().IsMatch(path) && !path.Split('/').Any(p => WindowsDevice().IsMatch(p.Split('.')[0]));

    public static byte[] Serialize(RemodelPackManifest manifest) => JsonSerializer.SerializeToUtf8Bytes(manifest, RemodelPackJson.Default.RemodelPackManifest);

    public static byte[] Sign(RemodelPackManifest manifest, string privateKeyPem)
    {
        Check(manifest);
        byte[] text = Serialize(manifest);
        return JsonSerializer.SerializeToUtf8Bytes(new RemodelPackEnvelope(Encoding.UTF8.GetString(text),
            UpdateSignature.Sign([.. SignaturePrefix, .. text], privateKeyPem)), RemodelPackJson.Default.RemodelPackEnvelope);
    }

    /// <summary>Checks the signature first, and only then reads what is inside.</summary>
    public static RemodelPackManifest Open(byte[] envelope, string publicKeyPem, RemodelPackKind? wanted = null)
    {
        try
        {
            var outer = JsonSerializer.Deserialize(envelope, RemodelPackJson.Default.RemodelPackEnvelope);
            if (outer?.Manifest is null || outer.Signature is null) throw new RemodelPackException("The pack is not signed, so it is not used.");
            byte[] text = Encoding.UTF8.GetBytes(outer.Manifest);
            if (!UpdateSignature.Verify([.. SignaturePrefix, .. text], outer.Signature, publicKeyPem))
                throw new RemodelPackException("The pack's signature is wrong, so it is not used.");
            var manifest = JsonSerializer.Deserialize(text, RemodelPackJson.Default.RemodelPackManifest) ?? throw new JsonException();
            Check(manifest);
            if (wanted is { } kind && manifest.PackKind != kind) throw new RemodelPackException("The address holds another pack than its name says.");
            return manifest;
        }
        catch (JsonException) { throw new RemodelPackException("The pack's description cannot be read."); }
    }

    private static void Check(RemodelPackManifest m)
    {
        static void Need(bool good, string what) { if (!good) throw new RemodelPackException($"The pack's description is wrong ({what})."); }
        Need(m.Format == Format, "a format this version of the game does not know");
        Need(m.Name is not null && NameText().IsMatch(m.Name), "name");
        Need(m.Version is not null && VersionText().IsMatch(m.Version), "version");
        Need(m.Kind is "standard" or "full", "kind");
        Need(m.FileCount is > 0 and <= MaxFiles, "number of files");
        Need(m.UnpackedBytes is > 0 and <= MaxUnpackedBytes, "size");
        Need(m.Index is { Name: not null, Sha256: not null, Size: > 0 and <= MaxIndexBytes } && AssetName().IsMatch(m.Index.Name) && Sha().IsMatch(m.Index.Sha256), "file list");
        Need(m.Parts is { Count: > 0 and <= MaxParts }, "number of parts");
        foreach (var part in m.Parts!)
            Need(part is { Name: not null, Sha256: not null, Size: > 0 and < PartLimit } && AssetName().IsMatch(part.Name) && Sha().IsMatch(part.Sha256)
                && part.TarBytes > 0 && part.TarBytes <= m.UnpackedBytes + 1024L * m.FileCount + 20480, "part");
        Need(m.Parts.Select(p => p.Name).Append(m.Index!.Name).Distinct().Count() == m.Parts.Count + 1, "a name twice");
    }

    /// <summary>The file list: one line per file, <c>sha256 size path</c>, in ordinal order.</summary>
    public static byte[] WriteIndex(IEnumerable<RemodelPackFile> files)
    {
        var text = new StringBuilder();
        foreach (var f in files.OrderBy(f => f.Name, StringComparer.Ordinal))
            text.Append(f.Sha256).Append(' ').Append(f.Size.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(f.Name).Append('\n');
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    /// <summary>Reads the list and holds every line against the rules and the signed totals.</summary>
    public static IReadOnlyDictionary<string, RemodelPackFile> ReadIndex(byte[] bytes, RemodelPackManifest manifest)
    {
        if (bytes.Length != manifest.Index.Size || Hash(bytes) != manifest.Index.Sha256) throw new RemodelPackException("The pack's file list is damaged.");
        var files = ParseIndex(bytes);
        if (files.Count != manifest.FileCount) throw new RemodelPackException($"The pack has {files.Count} files instead of {manifest.FileCount}.");
        long total = 0;
        foreach (var f in files.Values) total = checked(total + f.Size);
        if (total != manifest.UnpackedBytes) throw new RemodelPackException("The pack's size is not the one that was signed.");
        return files;
    }

    internal static IReadOnlyDictionary<string, RemodelPackFile> ParseIndex(byte[] bytes)
    {
        // Two names that differ in case only are one file on Windows and macOS.
        var files = new Dictionary<string, RemodelPackFile>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ');
            if (parts.Length != 3 || !Sha().IsMatch(parts[0]) || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long size)
                || size is <= 0 or > MaxUnpackedBytes) throw new RemodelPackException("The pack's file list cannot be read.");
            if (!MayContain(parts[2])) throw new RemodelPackException($"The pack has a file that does not belong in it: {Shown(parts[2])}");
            if (files.Count >= MaxFiles || !files.TryAdd(parts[2], new(parts[2], size, parts[0]))) throw new RemodelPackException($"The pack has too many files, or one twice: {Shown(parts[2])}");
        }
        return files;
    }

    /// <summary>A name from outside, made safe to show.</summary>
    internal static string Shown(string name)
    {
        name = new string(name.Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());
        return name.Length > 60 ? name[..60] + "..." : name;
    }

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
