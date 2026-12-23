using System.Globalization;
using System.Text.Json;

namespace Allegiance.ClientCore.MonoGame.Rendering.Skins;

/// <summary>Validates and loads a <see cref="HudSkinDefinition"/> from JSON.
/// Validation is all-or-nothing: any problem throws <see cref="HudSkinLoadException"/>.</summary>
public static class HudSkinLoader
{
    public static HudSkinDefinition Load(Stream stream)
    {
        using var reader = new StreamReader(stream);
        return Load(reader.ReadToEnd());
    }

    public static HudSkinDefinition Load(string json)
    {
        HudSkinDefinition? def;
        try
        {
            def = JsonSerializer.Deserialize(json, HudSkinJson.Default.HudSkinDefinition);
        }
        catch (JsonException ex)
        {
            throw new HudSkinLoadException($"Invalid skin JSON: {ex.Message}", ex);
        }

        if (def is null) throw new HudSkinLoadException("Skin definition is null.");
        Validate(def);
        return def;
    }

    // ── a player's own file (MA-048) ──────────────────────────────────────
    public const string PlayerSchema = "hud-skin-1";
    public const int MaxIdLength = 32, MaxNameLength = 32, MaxVersionLength = 16;

    /// <summary>MA-048 — reads one file from the player's skins folder. Stricter than
    /// <see cref="Load(string)"/>: every field must be one a player's skin can really change, because a field
    /// that is silently ignored looks like a bug to the author. Reasons are written for the player.</summary>
    public static HudSkinDefinition LoadPlayer(string json)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 }); }
        catch (JsonException ex)
        {
            string line = ex.LineNumber is { } n ? $" (line {(n + 1).ToString(CultureInfo.InvariantCulture)})" : "";
            throw new HudSkinLoadException($"not valid JSON{line}.", ex);
        }
        using (document)
        try
        {
            var root = Fields(document.RootElement, "the file", "",
                "Schema", "Id", "Name", "Version", "Base", "Defaults", "Palette");
            if (Text(root, "Schema") != PlayerSchema)
                throw new HudSkinLoadException($"Schema must be \"{PlayerSchema}\".");
            string id = Text(root, "Id");
            if (id.Length is 0 or > MaxIdLength || !id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
                throw new HudSkinLoadException($"Id must be 1 to {MaxIdLength} characters from a-z, 0-9 and '-'.");
            string name = Text(root, "Name");
            if (name.Length > MaxNameLength || name.Trim().Length == 0 || name != name.Trim() || !name.All(c => c is >= ' ' and <= '~'))
                throw new HudSkinLoadException($"Name must be 1 to {MaxNameLength} plain letters, digits or signs, with no space at either end.");
            string version = Text(root, "Version");
            if (version.Length is 0 or > MaxVersionLength || !version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
                throw new HudSkinLoadException($"Version must be 1 to {MaxVersionLength} characters, such as \"1.0.0\".");
            string baseId = Text(root, "Base");
            if (baseId is not (HudSkinIds.Classic or HudSkinIds.Modern))
                throw new HudSkinLoadException("Base must be \"classic\" or \"modern\".");

            var def = new HudSkinDefinition(PlayerSchema, id, name, version, PlayerDefaults(root, baseId),
                PlayerPalette(root), Base: baseId);
            Validate(def);
            return def;
        }
        // A broken \u escape, in a value or in a field's name, is only found when the text is read.
        catch (InvalidOperationException ex) { throw new HudSkinLoadException("the file has a broken \\u character.", ex); }
    }

    /// <summary>A skin may not turn on the target box for its owner. Classic has no 3-D selection box: native
    /// marks the target on the radar contact only (WinTrek/radarimage.cpp:307-319,352), and the box also prints
    /// the target's hull, shield and closing speed. So the box is off, and a file that asks for it is refused.
    /// The player's own option still turns it on in any skin.</summary>
    private static HudSkinPresentationDefaults PlayerDefaults(Dictionary<string, JsonElement> root, string baseId)
    {
        bool modern = baseId == HudSkinIds.Modern, declutter = modern;
        if (root.TryGetValue("Defaults", out var element))
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty("Level", out _))
                throw new HudSkinLoadException("Defaults.Level is the player's own option; a skin cannot set it.");
            var fields = Fields(element, "Defaults", "Defaults.", "SelectionBracket", "RadarDeclutter");
            if (fields.TryGetValue("SelectionBracket", out var bracket) && Flag(bracket, "Defaults.SelectionBracket"))
                throw new HudSkinLoadException("Defaults.SelectionBracket must be false: a skin cannot turn on the box around the target.");
            if (fields.TryGetValue("RadarDeclutter", out var value)) declutter = Flag(value, "Defaults.RadarDeclutter");
            if (declutter && !modern)
                throw new HudSkinLoadException("Defaults.RadarDeclutter works only with Base \"modern\".");
        }
        return new(false, declutter, HudLevel.Tactical);
    }

    private static HudSkinPalette? PlayerPalette(Dictionary<string, JsonElement> root)
    {
        if (!root.TryGetValue("Palette", out var element)) return null;
        var fields = Fields(element, "Palette", "Palette.", "Primary", "Dim", "Hot", "Plate", "Keyline");
        string Role(string role) => Text(fields, role, "Palette.");
        return new(Role("Primary"), Role("Dim"), Role("Hot"), Role("Plate"), Role("Keyline"));
    }

    private static Dictionary<string, JsonElement> Fields(JsonElement element, string what, string prefix, params string[] known)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new HudSkinLoadException($"{what} must be a {{ }} block.");
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!known.Contains(property.Name, StringComparer.Ordinal))
                throw new HudSkinLoadException($"unknown field '{prefix}{Short(property.Name)}'.");
            if (!fields.TryAdd(property.Name, property.Value))
                throw new HudSkinLoadException($"field '{prefix}{property.Name}' is there twice.");
        }
        return fields;
    }

    private static string Text(Dictionary<string, JsonElement> fields, string name, string prefix = "")
    {
        if (!fields.TryGetValue(name, out var value)) throw new HudSkinLoadException($"{prefix}{name} is missing.");
        if (value.ValueKind != JsonValueKind.String) throw new HudSkinLoadException($"{prefix}{name} must be a text in quotes.");
        return value.GetString()!;
    }

    private static bool Flag(JsonElement value, string name) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new HudSkinLoadException($"{name} must be true or false."),
    };

    private static string Short(string text) => text.Length <= 40 ? text : text[..40] + "...";

    private static void Validate(HudSkinDefinition def)
    {
        if (string.IsNullOrWhiteSpace(def.Schema))
            throw new HudSkinLoadException("Missing schema.");
        if (string.IsNullOrWhiteSpace(def.Id))
            throw new HudSkinLoadException("Missing id.");
        if (string.IsNullOrWhiteSpace(def.Name))
            throw new HudSkinLoadException("Missing name.");
        if (string.IsNullOrWhiteSpace(def.Version))
            throw new HudSkinLoadException("Missing version.");
        if (def.Id != HudSkinIds.Normalize(def.Id))
            throw new HudSkinLoadException($"Id '{def.Id}' is not normalized (must be lowercase, no surrounding whitespace).");
        if (def.Variant is not null)
        {
            // P1041 — a palette variant shares its skin's id and must be a
            // normalized token that actually swaps a palette; anything else is a
            // malformed definition, rejected in full (P972 §2.3).
            if (def.Variant != HudSkinIds.Normalize(def.Variant))
                throw new HudSkinLoadException($"Variant '{def.Variant}' is not normalized.");
            if (def.Palette is null)
                throw new HudSkinLoadException("A palette variant must carry a palette block.");
        }
        if (def.Defaults is null)
            throw new HudSkinLoadException("Missing defaults.");
        if (!Enum.IsDefined(def.Defaults.Level))
            throw new HudSkinLoadException($"Unknown level '{(int)def.Defaults.Level}'.");
        ValidatePalette(def.Palette);
    }

    /// <summary>P1035 — the optional palette block is all-or-nothing: a definition
    /// that carries one must carry every role (an empty string is "missing"), and
    /// every role must be a <c>#RRGGBB</c> colour. A bad colour rejects the whole
    /// definition so the prior skin stays active (P972 §2.3).</summary>
    private static void ValidatePalette(HudSkinPalette? palette)
    {
        if (palette is null) return;   // Classic/Modern keep colours in code.
        ValidateRole("Primary", palette.Primary);
        ValidateRole("Dim", palette.Dim);
        ValidateRole("Hot", palette.Hot);
        ValidateRole("Plate", palette.Plate);
        ValidateRole("Keyline", palette.Keyline);

        static void ValidateRole(string role, string? value)
        {
            if (!HudSkinColor.TryParseHex(value, out _))
                throw new HudSkinLoadException($"Palette.{role} '{Short(value ?? "")}' is not a #RRGGBB colour.");
        }
    }
}
