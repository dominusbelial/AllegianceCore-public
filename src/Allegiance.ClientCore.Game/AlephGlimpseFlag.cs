using System;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Compatibility parser for --aleph-glimpse on|off. An explicit value
/// overrides the profile and --visuals aleph.glimpse for this session only.
/// Options → Visuals can still change the live flag after startup (P1123).</summary>
public static class AlephGlimpseFlag
{
    /// <summary>P1123 default: OFF, matching the visual registry.</summary>
    public const bool DefaultOn = false;

    public static Rendering.VisualOptions Resolve(Rendering.VisualOptions? profile, string? visualSpec,
        bool? legacyOverride, out System.Collections.Generic.IReadOnlyList<string> warnings)
    {
        var options = Rendering.VisualOptions.Resolve(profile, visualSpec, out warnings);
        if (legacyOverride is { } on) options.SetToggle(Rendering.VisualFlags.AlephGlimpseKey, on);
        return options;
    }

    /// <summary>
    /// Resolve a <c>--aleph-glimpse</c> value to a bool: "on" → true, "off" →
    /// false, anything else (unrecognised or absent) → null (the caller warns
    /// and uses <see cref="DefaultOn"/>). Case-insensitive, matching every
    /// other client on/off flag.
    /// </summary>
    public static bool? Parse(string? v)
    {
        if (string.Equals(v, "on", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }
}
