using System.Text.Json.Serialization;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>LA1 — how much the pictures may cost, in one choice. A port addition; <see cref="Best"/> is what a new player always had.</summary>
public enum QualityPreset { Best, High, Medium, Low, Own }

/// <summary>LA1 — the settings a preset sets. Only what was measured to cost time or memory; what is a matter of taste (sky, sun glare,
/// dust, looks) is not in here. A new one has the defaults of the settings themselves.</summary>
public sealed record QualityState
{
    private static readonly UpscalingSettings Defaults = new();

    [JsonConverter(typeof(JsonStringEnumConverter<Allegiance.ClientCore.State.EffectsDetail>))]
    public Allegiance.ClientCore.State.EffectsDetail Effects { get; init; } = Defaults.Effects;
    public bool HdTextures { get; init; } = Defaults.HdTextures;
    public int TextureMemoryMib { get; init; } = Defaults.TextureMemoryMib;
    public bool FullShipDetail { get; init; } = VisualFlags.Find(VisualFlags.ShipFullDetailKey)!.DefaultOn;
    public bool HdLighting { get; init; } = Defaults.HdPbr;
    public Antialiasing Antialiasing { get; init; } = Defaults.Antialiasing;
    [JsonConverter(typeof(JsonStringEnumConverter<UpscalingMode>))]
    public UpscalingMode Upscaling { get; init; } = Defaults.Upscaling;
    public bool DynamicResolution { get; init; } = Defaults.DynamicResolution;

    public static QualityState From(UpscalingSettings graphics, bool fullShipDetail) => new()
    {
        Effects = graphics.Effects, HdTextures = graphics.HdTextures, TextureMemoryMib = graphics.TextureMemoryMib, FullShipDetail = fullShipDetail,
        HdLighting = graphics.HdPbr, Antialiasing = graphics.Antialiasing, Upscaling = graphics.Upscaling, DynamicResolution = graphics.DynamicResolution,
    };

    /// <summary>Everything but <see cref="FullShipDetail"/>, which is one of the visual flags.</summary>
    public void CopyTo(UpscalingSettings graphics)
    {
        (graphics.Effects, graphics.HdTextures, graphics.TextureMemoryMib, graphics.HdPbr) = (Effects, HdTextures, TextureMemoryMib, HdLighting);
        (graphics.Antialiasing, graphics.Upscaling, graphics.DynamicResolution) = (Antialiasing, Upscaling, DynamicResolution);
        graphics.Normalize();
    }
}

/// <summary>LA1 — what is behind each preset. The costs are in <c>docs/reports/START_WINDOW_LA1.md</c>.</summary>
public static class QualityPresets
{
    /// <summary>The automatic limit under Best is never below this, so that no preset takes more memory than Best.</summary>
    private const int Least = TextureMemory.DefaultMib;

    /// <summary>The state behind a preset; <see cref="QualityPreset.Own"/> has none and reads as best.</summary>
    public static QualityState Of(QualityPreset preset) => preset switch
    {
        QualityPreset.High => new() { FullShipDetail = false },
        QualityPreset.Medium => new() { FullShipDetail = false, Effects = Allegiance.ClientCore.State.EffectsDetail.Low, TextureMemoryMib = Least },
        QualityPreset.Low => new() { FullShipDetail = false, Effects = Allegiance.ClientCore.State.EffectsDetail.Low, TextureMemoryMib = Least, HdTextures = false },
        _ => new(),
    };

    /// <summary>The graphics settings a preset sets; how far down to scale belongs to the player's own mix.</summary>
    public static readonly string[] Covered =
    [
        nameof(UpscalingSettings.Effects), nameof(UpscalingSettings.HdTextures), nameof(UpscalingSettings.TextureMemoryMib), nameof(UpscalingSettings.HdPbr),
        nameof(UpscalingSettings.Antialiasing), nameof(UpscalingSettings.Upscaling), nameof(UpscalingSettings.DynamicResolution),
    ];

    public static QualityPreset Which(QualityState now)
    {
        foreach (var preset in new[] { QualityPreset.Best, QualityPreset.High, QualityPreset.Medium, QualityPreset.Low })
            if (Of(preset) == now) return preset;
        return QualityPreset.Own;
    }

    public static string Name(QualityPreset preset) => preset == QualityPreset.Own ? "Your own" : preset.ToString();

    public static string Describe(QualityPreset preset) => preset switch
    {
        QualityPreset.Best => "everything as the game comes; texture memory follows your graphics card",
        QualityPreset.High => "as Best, but distant ships are simpler",
        QualityPreset.Medium => "as High, with simpler effects, sun and planets, and less texture memory",
        QualityPreset.Low => "as Medium, without detailed textures",
        _ => "settings you changed yourself; they are kept while you try the others",
    };

    /// <summary>The next one down (1) or up (-1). An own mix is offered as long as it is kept.</summary>
    public static QualityPreset Step(QualityPreset preset, int direction, bool hasOwn)
    {
        int count = hasOwn ? 5 : 4;
        return (QualityPreset)((((int)preset + Math.Sign(direction)) % count + count) % count);
    }
}
