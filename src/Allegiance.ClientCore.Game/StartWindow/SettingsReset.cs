using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>LA1 — "Back to default settings": what the start window and its Advanced tab offer. Who the player is, what they did, and what
/// they collected stays. A new preference is reset unless it is listed here.</summary>
public static class SettingsReset
{
    /// <summary>In <c>player.json</c>: the pilot, servers, progress, recordings, packs, and switches that are offered elsewhere.</summary>
    public static readonly string[] KeptPreferences =
    [
        nameof(IntroPreferences.Server), nameof(IntroPreferences.Port), nameof(IntroPreferences.Pilot), nameof(IntroPreferences.Lobby), nameof(IntroPreferences.Benchmark),
        nameof(IntroPreferences.Recent), nameof(IntroPreferences.Skirmish), nameof(IntroPreferences.Host), nameof(IntroPreferences.QuickSkirmishSize), nameof(IntroPreferences.Challenges),
        nameof(IntroPreferences.ShowStartupTrainingSuggestion), nameof(IntroPreferences.FinishedTraining), nameof(IntroPreferences.PilotDescription),
        nameof(IntroPreferences.LookPacks), nameof(IntroPreferences.RemodelOfferDismissed), nameof(IntroPreferences.RecordMatches), nameof(IntroPreferences.RecordingLimitMb),
        nameof(IntroPreferences.PerfPanelShown), nameof(IntroPreferences.ChatFilterPlayersOnly),
        nameof(IntroPreferences.ShipLook),   // the look sets it when a pack is there
    ];

    /// <summary>In <c>hud.json</c>: not offered by the start window.</summary>
    public static readonly string[] KeptHud =
    [
        nameof(HudSettings.DamageWash), nameof(HudSettings.GaugePercentage), nameof(HudSettings.ChatLines), nameof(HudSettings.SelectionBracket),
        nameof(HudSettings.ControlHintSeen), nameof(HudSettings.ActiveLevel), nameof(HudSettings.Skin),   // the look brings its skin
    ];

    /// <summary>Said by name on the first page, or without meaning for the game: no "own settings" because of them.</summary>
    private static readonly string[] SaidElsewhere =
    [
        nameof(IntroPreferences.Window), nameof(IntroPreferences.SkipStartWindow), nameof(IntroPreferences.LauncherTheme), nameof(IntroPreferences.OwnQuality), nameof(IntroPreferences.OwnLook),
        nameof(IntroPreferences.OtherLook), nameof(IntroPreferences.ClassicEffects), nameof(IntroPreferences.NewEffects), nameof(IntroPreferences.NewSoundMix), nameof(IntroPreferences.Visuals), nameof(IntroPreferences.VrHeadset),
    ];

    private static IEnumerable<PropertyInfo> Saved(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p is { CanRead: true, CanWrite: true } && p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always });

    public static void Reset<T>(T settings, IReadOnlyCollection<string> kept) where T : new()
    {
        var plain = new T();
        foreach (var property in Saved(typeof(T)))
            if (!kept.Contains(property.Name)) property.SetValue(settings, property.GetValue(plain));
    }

    private static bool Differs<T>(T settings, IReadOnlyCollection<string> except) where T : new()
    {
        var plain = new T();
        return Saved(typeof(T)).Any(p => !except.Contains(p.Name) && JsonSerializer.Serialize(p.GetValue(settings), p.PropertyType) != JsonSerializer.Serialize(p.GetValue(plain), p.PropertyType));
    }

    /// <summary>Whether something besides look, quality and window is not as it came.</summary>
    public static bool HasOwn(IntroPreferences prefs, HudSettings hud, UpscalingSettings graphics)
        => Differs(prefs, [.. KeptPreferences, .. SaidElsewhere]) || Differs(hud, KeptHud)
            || VisualFlags.Definitions.Any(f => !WholeLooks.Covers(f.Key) && f.Key != VisualFlags.ShipFullDetailKey && !SameFlag(f, prefs.Visuals ?? new(), new()))
            || Differs(graphics, [nameof(UpscalingSettings.Sky), .. QualityPresets.Covered]) || graphics.Sky == "black";   // it fits every look, so no look tells

    private static bool SameFlag(VisualFlag flag, VisualOptions a, VisualOptions b) => flag.Kind switch
    {
        VisualFlagKind.Toggle => a.IsOn(flag.Key) == b.IsOn(flag.Key), VisualFlagKind.Range => a.Value(flag.Key) == b.Value(flag.Key), _ => a.Choice(flag.Key) == b.Choice(flag.Key),
    };
}
