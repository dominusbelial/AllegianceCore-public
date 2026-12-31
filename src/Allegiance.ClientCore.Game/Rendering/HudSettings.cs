using Allegiance.ClientCore.MonoGame.Platform;
using System.Text.Json;
using System.Text.Json.Serialization;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public enum HudStyle { Classic, Modern }

/// <summary>Presentation only. A missing HUD preference on an existing profile
/// migrates to Classic; a fresh profile starts Modern. Persist the decision at boot,
/// before the intro screen can create player.json.</summary>
public sealed class HudSettings
{
    /// <summary>Canonical skin id. The persisted value; <see cref="Style"/>
    /// remains a temporary adapter for existing renderer branches.</summary>
    private string _skin = HudSkinIds.Modern;
    public string Skin
    {
        get => _skin;
        set
        {
            if (_skin == value) return;
            // Once graphics are bound, legacy Style/Skin assignments use the
            // same frame boundary as input/options. Unbound settings retain
            // their ordinary migration/editing behaviour.
            if (RequestSkinSelection is { } request) request(value);
            else _skin = value;
        }
    }

    [JsonIgnore]
    internal Action<string>? RequestSkinSelection { get; set; }
    internal void ActivateSkin(string id) => _skin = id;

    /// <summary>MA-048 — the skins this profile can choose from. The desktop client gives one with the
    /// player's own skins; everything else uses the built-in ones.</summary>
    [JsonIgnore]
    internal HudSkinCatalog Catalog { get; private set; } = HudSkinResolver.Catalog;

    /// <summary>MA-048 — the saved skin id that no installed skin has, so the default was used instead.</summary>
    [JsonIgnore]
    internal string? MissingSkin { get; private set; }

    /// <summary>The definition of the chosen skin when it is a player's own, else null.</summary>
    private HudSkinDefinition? PlayerSkin =>
        Catalog.PlayerSkins.Count > 0 && Catalog.TryGet(_skin) is { Base: not null } def ? def : null;

    /// <summary>P1041 — the Jet skin's colour variant (<c>green</c>/<c>amber</c>),
    /// persisted SEPARATELY from the skin id (P972 §2.4) so the F-key skin cycle
    /// never changes it. Unknown or missing values resolve to
    /// <see cref="JetPaletteIds.Green"/>. While <c>hud.jetSkin</c> is off the value
    /// is kept untouched (the selector is hidden, not a disabled row).</summary>
    private string _jetPalette = JetPaletteIds.Green;
    public string JetPalette
    {
        get => _jetPalette;
        set
        {
            if (_jetPalette == value) return;
            // Bound to the palette registry: use the same update/draw boundary as
            // a skin switch (the request is applied by JetPaletteSwitcher, then
            // saved by Game1's commit), never mid-pass.
            if (RequestJetPaletteSelection is { } request) request(value);
            else _jetPalette = value;
        }
    }

    [JsonIgnore]
    internal Action<string>? RequestJetPaletteSelection { get; set; }
    internal void ActivateJetPalette(string id) => _jetPalette = JetPaletteIds.Normalize(id);

    /// <summary>Legacy adapter: maps <see cref="Skin"/> to the two existing
    /// renderer instances. Unknown skin ids resolve to Modern.</summary>
    [JsonIgnore]
    public HudStyle Style
    {
        get => SkinToStyle(PlayerSkin?.Base ?? Skin);
        set => Skin = value == HudStyle.Classic ? HudSkinIds.Classic : HudSkinIds.Modern;
    }

    public float Size { get; set; } = 1;
    public bool ColorBlindSafe { get; set; }
    /// <summary>HUD-4 — native optional round radar border (WinTrek.cpp:2715
    /// defaults false, i.e. square radar).</summary>
    public bool RoundRadar { get; set; }
    /// <summary>HUD-10 — the full-viewport translucent-red damage wash is a port
    /// extension (native flashes only the hull/shield gauge art, dialog.mdl:2403-2506).
    /// Default on to preserve existing behaviour; set false for native-only flash.</summary>
    public bool DamageWash { get; set; } = true;
    /// <summary>HUD-14 — native classic gauges carry no percentage numeral; the
    /// port's % readout is an extension gated behind this HUD option.
    /// Default OFF = native.</summary>
    public bool GaugePercentage { get; set; }
    /// <summary>HUD-11 — native <c>ChatLines</c> preference
    /// (<c>LoadPreference("ChatLines", 7)</c>, WinTrek.cpp:3317, range 1-10
    /// SetChatLines WinTrek.cpp:5262-5280). This is the CONFIGURED chat-pane
    /// height (native <c>NumChatLines</c>), not the number of lines currently
    /// shown: the vote/critical-tip banner offsets read it.</summary>
    public int ChatLines { get; set; } = 7;
    /// <summary>HUD-19 — native ShowJoystickIndicator Graphics Option,
    /// default ON in the ctor (m_bShowJoystickIndicator = true,
    /// WinTrek.cpp:2739) and loaded with
    /// LoadPreference("ShowJoystickIndicator", 1) (WinTrek.cpp:3059).
    /// Gates <see cref="HudModel.JoystickIndicatorVisible"/>.</summary>
    public bool ShowJoystickIndicator { get; set; } = true;
    /// <summary>P805 (row 470) — native ShowCenterHUD Graphics option
    /// (WinTrek.cpp:2898; LoadPreference("CenterHUD", TRUE) :3300-3301 persisted
    /// by ToggleCenterHUD :5082-5086), default true.</summary>
    public bool ShowCenterHud { get; set; } = true;
    /// <summary>P805 (row 470) — native ShowTargetHUD Graphics option
    /// (WinTrek.cpp:2899; LoadPreference("TargetHUD", TRUE) :3302-3303 persisted
    /// by ToggleTargetHUD :5090-5094), default true.</summary>
    public bool ShowTargetHud { get; set; } = true;
    /// <summary>P805 (parity row 418) — the port's 3-D-view target-selection
    /// box (P345/P376 closed rectangle) is a SUPERSET native lacks: native marks
    /// the selected target only with the targetedbmp bracket on the RADAR
    /// contact (radarimage.cpp:307-319,352) and nothing in the 3-D view.
    /// </summary>
    /// <remarks>Null = the style's default (Domingo, 2026-10-24): off in Classic
    /// (native has no 3-D selection box), on in Modern (readability extension).
    /// An explicit true/false is the player's choice in either style.</remarks>
    public bool? SelectionBracket { get; set; }
    /// <summary>Whether the 3-D selection box draws: the player's choice, else the
    /// style default.</summary>
    public bool SelectionBracketOn => SelectionBracket ?? PlayerSkin?.Defaults.SelectionBracket ?? (Style == HudStyle.Modern);
    /// <summary>P828 — the Modern-HUD radar label declutter (priority + nearest-N
    /// labels, distance fade, overlap merge) for crowded battles. A VISUAL port
    /// option: native labels every ship its radar mode allows
    /// (radarimage.cpp:747-756), which is unreadable at the 200v200 showcase's
    /// ~390 in-sector ships. It never changes WHAT the native modes allow, only
    /// how many of those labels draw and how.</summary>
    /// <remarks>Null = the style's default (Domingo, 2026-10-25): OFF in Classic
    /// (Classic stays exactly native), ON in Modern. An explicit true/false is
    /// the player's choice in either style, persisted like the other HUD options.</remarks>
    public bool? RadarDeclutter { get; set; }
    /// <summary>Whether the declutter runs: the player's choice, else the style
    /// default.</summary>
    public bool RadarDeclutterOn => RadarDeclutter ?? PlayerSkin?.Defaults.RadarDeclutter ?? (Style == HudStyle.Modern);
    /// <summary>P828 — how many ordinary (non-priority) labels per frame the
    /// declutter keeps ("the nearest N"; the priority contacts are always
    /// labelled). 0 hides every ordinary label.</summary>
    public int RadarLabelMax { get; set; } = RadarLabelDeclutter.DefaultExtraLabels;
    /// <summary>P828 — draw the per-frame contacts / labelled / merged telemetry
    /// line (off by default; a tuning aid, not gameplay information).</summary>
    public bool RadarLabelTelemetry { get; set; }
    /// <summary>P836 — the Modern-HUD density level (Full / Tactical / Combat /
    /// Cinematic / Auto), persisted in <c>hud.json</c> and set in the options
    /// UI. Classic ignores it and keeps native <c>.</c> = <c>TK_CycleRadar</c>.
    /// Default Tactical = P828's shipped Modern behaviour.</summary>
    public HudLevel Level { get; set; } = HudLevel.Tactical;
    /// <summary>DH1 — how much the director (F2) shows over its picture; the key of the HUD level changes it there.</summary>
    public DirectorHudLevel Director { get; set; } = DirectorHudLevel.Full;
    /// <summary>P836 — the RESOLVED concrete level for this frame. When
    /// <see cref="Level"/> is <see cref="HudLevel.Auto"/>, Game1 runs
    /// <see cref="HudAutoLevel"/> on the in-sector ship count and writes the
    /// resulting Full/Tactical/Combat here. Not persisted — it is recomputed
    /// from <see cref="Level"/> and the live sector every time.</summary>
    public HudLevel ActiveLevel { get; set; } = HudLevel.Tactical;
    /// <summary>P836 — the resolved concrete level, honouring Auto.</summary>
    public HudLevel EffectiveLevel => Level == HudLevel.Auto ? ActiveLevel : Level;
    /// <summary>P828/P836 — the resolved declutter plan for one renderer at HUD
    /// scale <paramref name="scale"/>. Classic and Modern both call this so the
    /// policy lives in one place. Disabled (Classic, or the player switched the
    /// declutter off) returns <see cref="RadarLabelDeclutterOptions.Off"/>, the
    /// exact native loop.</summary>
    public RadarLabelDeclutterOptions RadarLabelPlan(float scale)
    {
        if (!RadarDeclutterOn) return RadarLabelDeclutterOptions.Off;
        var preset = HudLevels.Preset(EffectiveLevel);
        // The persisted nearest-N knob is the effective cap for a capped level
        // (it defaults to P828's 12 = Tactical's suggestion); Full/Cinematic
        // ignore it because they do not use the cap.
        return RadarLabelDeclutterOptions.FromPreset(preset, scale, RadarLabelMax, RadarLabelTelemetry);
    }
    public static string DefaultPath => Environment.GetEnvironmentVariable("ALLEGIANCE_HUD_SETTINGS")
        ?? Path.Combine(IntroPreferences.DirectoryPath, "hud.json");
    /// <summary>P949 — the one-time fresh-profile keys hint has already been
    /// shown and dismissed (or the player has a keymap). Persisted here because
    /// it is a HUD presentation decision that must survive restarts, exactly
    /// like the style; the hint itself never shows again once this is true.</summary>
    public bool ControlHintSeen { get; set; }
    /// <summary>P897 remote multiplayer preference; local lessons/skirmish use TCP.</summary>
    public Discovery.ClientTransportSetting Transport { get; set; } = Discovery.ClientTransportSetting.Auto;

    public void Normalize(HudSkinCatalog? catalog = null)
    {
        catalog ??= Catalog;
        if (!Enum.IsDefined(Transport)) Transport = Discovery.ClientTransportSetting.Auto;
        Skin = ResolveSkin(Skin, catalog, out _);
        // P1041 — normalize the persisted palette without going through the
        // boundary hook (Normalize also runs at Load/Save, before a registry binds).
        JetPaletteIds.LogFallback(_jetPalette);
        _jetPalette = JetPaletteIds.Normalize(_jetPalette);
        // P833 — widen the user Size multiplier (0.5–2.0) so the pilot can
        // compensate for very high/low density displays; the base HUD scale is
        // now density-derived (see ModernHudScale) rather than window-height.
        Size = float.IsFinite(Size) ? Math.Clamp(Size, ModernHudScale.MinSize, ModernHudScale.MaxSize) : 1;
        ChatLines = Math.Clamp(ChatLines, 1, 10);
        RadarLabelMax = Math.Clamp(RadarLabelMax, 0, RadarLabelDeclutter.MaxExtraLabelsLimit);
        // P836 — Level persists any member incl. Auto; ActiveLevel is the runtime
        // resolved concrete level and must never be Auto.
        if (!Enum.IsDefined(Level)) Level = HudLevel.Tactical;
        if (!Enum.IsDefined(Director)) Director = DirectorHudLevel.Full;
        if (!Enum.IsDefined(ActiveLevel) || ActiveLevel == HudLevel.Auto) ActiveLevel = HudLevel.Tactical;
    }

    public static HudSettings Load(string path, bool existingPlayer) => Load(path, existingPlayer, ProfileStorage.Default);

    public static HudSettings Load(string path, bool existingPlayer, IProfileStorage? storage, HudSkinCatalog? catalog = null)
    {
        storage ??= ProfileStorage.Default;
        catalog ??= HudSkinResolver.Catalog;
        try
        {
            string text = storage.ReadAllText(path);
            using var doc = JsonDocument.Parse(text);
            string skin = MigrateSkin(doc.RootElement, existingPlayer, catalog, out string? missing);
            var settings = JsonSerializer.Deserialize(text, HudSettingsJson.Default.HudSettings) ?? new();
            settings.Catalog = catalog;
            settings.MissingSkin = missing;
            settings.Skin = skin;
            settings.Normalize();
            return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { return new() { Catalog = catalog, Skin = existingPlayer ? HudSkinIds.Classic : HudSkinIds.Modern }; }
    }

    public void Save(string path) => Save(path, ProfileStorage.Default);

    public void Save(string path, IProfileStorage? storage)
    {
        storage ??= ProfileStorage.Default;
        Normalize();
        storage.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        storage.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, HudSettingsJson.Default.HudSettings));
        storage.Move(path + ".tmp", path, true);
    }

    private static string MigrateSkin(JsonElement root, bool existingPlayer, HudSkinCatalog catalog, out string? missing)
    {
        missing = null;
        if (root.TryGetProperty("Skin", out var skinProp) && skinProp.ValueKind == JsonValueKind.String)
        {
            var raw = skinProp.GetString()!;
            var normalized = HudSkinIds.Normalize(raw);
            if (catalog.TryGet(normalized) is not null)
            {
                if (raw != normalized) LogCasingDiagnostic(raw, normalized);
                return normalized;
            }
            missing = normalized;
            return catalog.Resolve(raw).Id;
        }

        if (root.TryGetProperty("Style", out var styleProp))
        {
            string? legacy = null;
            if (styleProp.ValueKind == JsonValueKind.String)
                legacy = styleProp.GetString();
            else if (styleProp.ValueKind == JsonValueKind.Number && styleProp.TryGetInt32(out var n))
                legacy = n == 0 ? "Classic" : n == 1 ? "Modern" : null;

            if (legacy is not null && Enum.TryParse<HudStyle>(legacy, ignoreCase: true, out var style) && Enum.IsDefined(style))
                return style == HudStyle.Classic ? HudSkinIds.Classic : HudSkinIds.Modern;

            // A legacy Style field exists but is unrecognised: fall back to Modern
            // per P972 §2.4, not to the no-style existing-player fallback.
            return catalog.Resolve(legacy).Id;
        }

        // No readable style/skin field: preserve the existing-player/fresh-profile fallback.
        return existingPlayer ? HudSkinIds.Classic : HudSkinIds.Modern;
    }

    private static string ResolveSkin(string? id, HudSkinCatalog catalog, out bool known)
    {
        var normalized = HudSkinIds.Normalize(id);
        if (catalog.TryGet(normalized) is { } def)
        {
            known = true;
            return def.Id;
        }
        known = false;
        return catalog.Resolve(id).Id;
    }

    private static HudStyle SkinToStyle(string skin) =>
        skin == HudSkinIds.Classic ? HudStyle.Classic : HudStyle.Modern;

    private static bool _casingDiagnostic;
    private static void LogCasingDiagnostic(string raw, string canonical)
    {
        if (_casingDiagnostic) return;
        _casingDiagnostic = true;
        Console.WriteLine($"[hud.settings] Skin id '{raw}' normalized to '{canonical}'.");
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(HudSettings))]
internal partial class HudSettingsJson : JsonSerializerContext;
