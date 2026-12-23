using System.Reflection;

namespace Allegiance.ClientCore.MonoGame.Rendering.Skins;

/// <summary>The installed, validated skin catalog. Built-in skins are loaded at
/// construction; a missing or invalid built-in Modern skin is a startup error.
/// A player's own skins are added through <see cref="TryAdd(string, out string?)"/>
/// (<see cref="HudSkinFolder"/>); they never replace or hide a built-in one.</summary>
public sealed class HudSkinCatalog
{
    private readonly Dictionary<string, HudSkinDefinition> _byId = new();
    // P1041 — palette variants (jet.amber) share their skin's id and live here,
    // keyed "id/variant", so they never appear in Installed or the F-key cycle.
    private readonly Dictionary<string, HudSkinDefinition> _variants = new(StringComparer.Ordinal);
    private readonly List<HudSkinDefinition> _players = [];
    private readonly List<string> _problems = [];
    private bool _unknownDiagnostic;

    public HudSkinCatalog() => LoadBuiltIns();

    public IReadOnlyCollection<HudSkinDefinition> Installed => _byId.Values;

    /// <summary>MA-048 — the player's own skins, in the order they were read.</summary>
    public IReadOnlyList<HudSkinDefinition> PlayerSkins => _players;

    /// <summary>MA-048 — what went wrong with the player's skins at start, in plain
    /// text, for the options screen. Empty when nothing did.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>MA-048 — log a problem and keep it for the options screen.</summary>
    public void Report(string problem)
    {
        problem = HudFormat.Printable(problem).Replace('\n', ' ');
        _problems.Add(problem);
        Console.WriteLine($"[hud.skin] {problem}");
    }

    public HudSkinDefinition? TryGet(string id) =>
        _byId.TryGetValue(HudSkinIds.Normalize(id), out var def) ? def : null;

    /// <summary>P1041 — the palette variant of <paramref name="id"/> named
    /// <paramref name="variant"/>, or null when the build ships none. A variant is
    /// not an installed skin: it is only reachable through the skin it colours.</summary>
    public HudSkinDefinition? TryGetVariant(string id, string variant) =>
        _variants.TryGetValue(VariantKey(HudSkinIds.Normalize(id), HudSkinIds.Normalize(variant)), out var def) ? def : null;

    private static string VariantKey(string id, string variant) => id + "/" + variant;

    /// <summary>Returns the installed skin for <paramref name="id"/>, or the
    /// built-in Modern fallback with a one-time diagnostic for unknown ids.</summary>
    public HudSkinDefinition Resolve(string? id)
    {
        var normalized = HudSkinIds.Normalize(id);
        if (_byId.TryGetValue(normalized, out var def)) return def;

        if (!_unknownDiagnostic)
        {
            Console.WriteLine($"[hud.skin] Unknown skin id '{id}'; falling back to '{HudSkinIds.Modern}'.");
            _unknownDiagnostic = true;
        }
        return _byId[HudSkinIds.Modern];
    }

    /// <summary>As <see cref="TryAdd(string, out string?)"/>, with the reason in the log.</summary>
    public bool TryAdd(string json)
    {
        if (TryAdd(json, out string? reason)) return true;
        Report($"Rejected skin: {reason}");
        return false;
    }

    /// <summary>Adds a player's own skin. Returns false, with the reason, and changes nothing when the
    /// definition is not valid or its id or name is taken: the options row shows the name, so a second skin
    /// called "Modern" would pass for the built-in one.</summary>
    public bool TryAdd(string json, out string? reason)
    {
        HudSkinDefinition def;
        try { def = HudSkinLoader.LoadPlayer(json); }
        catch (HudSkinLoadException ex) { reason = ex.Message; return false; }

        if (_byId.TryGetValue(def.Id, out var other))
            reason = other.Base is null ? $"Id '{def.Id}' belongs to a built-in skin." : $"Id '{def.Id}' is already used by another skin.";
        else if (_byId.Values.Concat(_variants.Values).FirstOrDefault(s => s.Name.Equals(def.Name, StringComparison.OrdinalIgnoreCase)) is { } same)
            reason = same.Base is null ? $"Name '{def.Name}' belongs to a built-in skin." : $"Name '{def.Name}' is already used by another skin.";
        else
        {
            _byId.Add(def.Id, def);
            _players.Add(def);
            reason = null;
            return true;
        }
        return false;
    }

    private void LoadBuiltIns()
    {
        var assembly = typeof(HudSkinCatalog).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".skin.json", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var def = HudSkinLoader.Load(stream);
            // P1041 — jet.amber is a palette VARIANT of jet, not a skin of its own.
            if (def.Variant is not null) { _variants[VariantKey(def.Id, def.Variant)] = def; continue; }
            _byId[def.Id] = def;
        }

        if (!_byId.ContainsKey(HudSkinIds.Modern))
            throw new InvalidOperationException("Built-in Modern skin is missing; cannot start with a blank HUD.");
    }
}
