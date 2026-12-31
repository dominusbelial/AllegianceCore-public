using System.Security.Cryptography;
using System.Text.Json;

namespace Allegiance.Core;

/// <summary>Optional atlas (schemas 2/3) or legacy model (schema 1) catalogue.
/// Metadata only at startup; native hashes and maps are checked on demand.</summary>
public sealed class HdPack
{
    public static readonly string[] MapNames = ["basecolor", "normal", "metallic", "roughness", "emission"];
    private readonly string _root;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, string), Material?> _resolved = new();
    // HD-6 — optional per-atlas material tuning ({"materialTuning": {stem:{Param:value}}})
    // so hull plating can differ from rubber/glass/glow without regenerating textures.
    private readonly Dictionary<string, Dictionary<string, float>> _tuning = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string> _log;
    private int _schema;
    private bool _ready;
    private sealed record Entry(string Model, string Texture, string TextureHash, string ModelHash, bool Accepted, bool DamageAlpha,
        IReadOnlyDictionary<string, (int Width, int Height, int Bc)>? Sizes);
    /// <param name="DamageAlpha">DW1 — alpha is data, not opacity: the edge-wear mask in
    /// <c>basecolor</c>, the panel-seam mask in <c>emission</c> (manifest <c>damageAlpha</c>, schema 3).</param>
    /// <param name="Sizes">BR1 — a page's pack (manifest <c>ready</c>) names the size of every map, because its files come later. They were
    /// checked when the pack was made.</param>
    public sealed record Material(string Model, string Directory, bool Compressed = false, bool DamageAlpha = false,
        IReadOnlyDictionary<string, (int Width, int Height, int Bc)>? Sizes = null)
    {
        // Directory identifies the material in both schemas. Atlas materials are
        // shared across every model using that texture, including different kinds.
        public string Key => Directory;
        public string MapPath(string name) => Path.Combine(Directory, name + (Compressed ? ".dds" : ".png"));
    }

    public HdPack(string? root = null, Action<string>? log = null)
    {
        _root = root ?? ExternalPaths.Resolve(ExternalResourceKind.HdPack);
        _log = log ?? (message => Console.WriteLine("[hd] " + message));
        try
        {
            if (string.IsNullOrWhiteSpace(_root) || !File.Exists(Path.Combine(_root, "manifest.json")))
            {
                _log("optional texture pack absent; using native materials");
                return;
            }
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "manifest.json")));
            var manifest = doc.RootElement;
            _schema = manifest.GetProperty("schema").GetInt32();
            if (_schema is not (1 or 2 or 3)) throw new InvalidDataException("unsupported manifest schema");
            _ready = _schema == 3 && manifest.TryGetProperty("ready", out var ready) && ready.ValueKind == JsonValueKind.True;
            foreach (var model in manifest.GetProperty(_schema >= 2 ? "textures" : "models").EnumerateObject())
            {
                if (!SafeStem(model.Name)) continue;
                try
                {
                    var native = model.Value.GetProperty("native");
                    string texture = _schema >= 2 ? model.Name : native.GetProperty("Texture").GetString() ?? "";
                    if (!SafeStem(texture)) continue;
                    bool accepted = true;
                    // HD-1's job ledger records review rejection. Never activate a
                    // rejected/incomplete generated pilot just because its files exist.
                    if (_schema == 1 && manifest.TryGetProperty("jobs", out var jobs) &&
                        jobs.TryGetProperty(model.Name + ":multiview", out var job))
                        accepted = job.TryGetProperty("complete", out var complete) && complete.ValueKind == JsonValueKind.True &&
                            job.TryGetProperty("metrics", out var metrics) && metrics.TryGetProperty("accepted", out var review) &&
                            review.ValueKind == JsonValueKind.True;
                    _entries[model.Name] = new(model.Name, texture, native.GetProperty("TextureSha256").GetString() ?? "",
                        _schema >= 2 ? "" : native.GetProperty("ModelSha256").GetString() ?? "", accepted,
                        _schema == 3 && model.Value.TryGetProperty("damageAlpha", out var masks) && masks.ValueKind == JsonValueKind.True,
                        !_ready ? null : model.Value.GetProperty("maps").EnumerateObject().ToDictionary(m => m.Name, m => (m.Value[0].GetInt32(), m.Value[1].GetInt32(), m.Value[2].GetInt32())));
                }
                catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException) { }
            }
            // HD-6 — optional per-atlas material tuning section (harmless if absent).
            if (manifest.TryGetProperty("materialTuning", out var tuning))
            {
                foreach (var entry in tuning.EnumerateObject())
                {
                    if (!SafeStem(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object) continue;
                    var map = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in entry.Value.EnumerateObject())
                    {
                        if (p.Value.TryGetSingle(out var val)) map[p.Name] = val;
                    }
                    if (map.Count > 0) _tuning[entry.Name] = map;
                }
            }
            _log($"catalogue loaded ({_entries.Count} materials, schema {_schema}); maps load on demand");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            _entries.Clear();
            _log($"texture pack unavailable ({e.Message}); using native materials");
        }
    }

    /// <summary>Whether the pack lists maps for this texture (schema 1: for this model), usable or not.</summary>
    public bool Lists(string model, string texture) => _entries.ContainsKey(_schema >= 2 ? texture : model);

    /// <summary>MA-020 — a map file of any material in a compressed pack, to learn its format; null when there is none.</summary>
    public string? AnyCompressedMap(string name) => _schema != 3 ? null : _entries.Values
        .Select(e => Path.Combine(_root, "textures", e.Model, name + ".dds")).FirstOrDefault(File.Exists);

    /// <summary>BR1 — the format of that map in a pack that names it, else null: then the file tells.</summary>
    public int? FormatOf(string name) => _entries.Values.FirstOrDefault(e => e.Sizes is not null)?.Sizes![name].Bc;

    /// <summary>True when <see cref="Resolve"/> has an answer that needs no file access:
    /// already verified, or not in the pack at all.</summary>
    public bool TryGetResolved(string model, string? texture, out Material? material)
    {
        material = null;
        if (texture is null || !_entries.ContainsKey(_schema >= 2 ? texture : model)) return true;
        lock (_resolved) return _resolved.TryGetValue(ResolvedKey(model, texture), out material);
    }

    /// <summary>Use the native material from now on (the check itself failed unexpectedly).</summary>
    public void Reject(string model, string texture)
    {
        lock (_resolved) _resolved[ResolvedKey(model, texture)] = null;
    }

    private (string, string) ResolvedKey(string model, string texture)
        => (_schema >= 2 ? "" : model.ToLowerInvariant(), texture.ToLowerInvariant());

    /// <summary>Verify the native atlas; legacy model entries also verify geometry,
    /// texture overrides and review status. A stale, rejected, incomplete or missing
    /// entry returns null. Reads use the platform's native asset source. Safe from any thread
    /// when <paramref name="openNative"/> is.</summary>
    public Material? Resolve(string model, string? texture, Func<string, Stream> openNative)
    {
        if (texture is null) return null;
        if (TryGetResolved(model, texture, out var cached)) return cached;
        var entry = _entries[_schema >= 2 ? texture : model];
        Material? material = null;
        try
        {
            if (!entry.Accepted) throw new InvalidDataException("review rejected or incomplete");
            if (!string.Equals(texture, entry.Texture, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("native texture override differs");
            if (!_ready) Verify(texture, entry.TextureHash);
            if (_schema == 1) Verify(model, entry.ModelHash);
            string directory = Path.Combine(_root, _schema >= 2 ? "textures" : "models", entry.Model);
            if (MapNames.Any(name => !File.Exists(Path.Combine(directory, name + (_schema == 3 ? ".dds" : ".png")))))
                throw new InvalidDataException("incomplete map set");
            material = new(entry.Model, directory, _schema == 3, entry.DamageAlpha, entry.Sizes);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _log($"'{model}' ignored ({e.Message}); using native material");
        }
        lock (_resolved) _resolved[ResolvedKey(model, texture)] = material;
        return material;

        void Verify(string stem, string expected)
        {
            using var stream = openNative(stem + ".mdl");
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("native SHA256 mismatch: " + stem);
        }
    }

    /// <summary>HD-6 — optional per-atlas material tuning for <paramref name="stem"/>
    /// from the manifest's "materialTuning" section (case-insensitive param → value),
    /// or null when the manifest specifies none. The renderer maps these onto
    /// <c>MaterialTuning</c> (defaults when null).</summary>
    public IReadOnlyDictionary<string, float>? TuningFor(string stem)
        => stem is null || !_tuning.TryGetValue(stem, out var map) ? null : map;

    private static bool SafeStem(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
}
