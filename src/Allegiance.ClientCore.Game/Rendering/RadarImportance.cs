using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>RD1 — why a contact matters to the pilot: the bits of native's <c>maskBrackets</c> that its radar modes
/// look at, with native's values (<c>WinTrek/radarimage.cpp:32-43</c>; the command slots are <c>Igc/igc.h:848-850</c>).</summary>
[Flags]
public enum RadarReasons
{
    None = 0,
    /// <summary>The queued order's target.</summary>
    Queued = 0x01,
    /// <summary>The accepted order's target.</summary>
    Accepted = 0x02,
    /// <summary>The pilot's current target.</summary>
    Target = 0x04,
    /// <summary>It has damaged the pilot's ship in the last 40 s: it owns a damage bucket (<c>radarimage.cpp:661-673</c>).</summary>
    Threat = 0x10,
    /// <summary>It carries a side's flag (<c>radarimage.cpp:645-648</c>).</summary>
    Flag = 0x200,
    /// <summary>It carries an artifact (<c>radarimage.cpp:645-648</c>).</summary>
    Artifact = 0x400,
    /// <summary>A flag lying in space (<c>radarimage.cpp:638-641</c>).</summary>
    Highlight = 0x800,
}

/// <summary>RD1 — native's one rule for a contact that every radar mode keeps, with icon, label and stats
/// (<c>WinTrek/radarimage.cpp:704-711</c>). The mode filter (<see cref="RadarLod"/>), the label tiers
/// (<see cref="RadarLabelModel"/>), the bracket brightness and the label declutter all ask here.</summary>
public static class RadarImportance
{
    private const RadarReasons Important = RadarReasons.Target | RadarReasons.Accepted | RadarReasons.Queued
        | RadarReasons.Highlight | RadarReasons.Threat | RadarReasons.Flag | RadarReasons.Artifact;

    public static bool IsImportant(RadarReasons reasons) => (reasons & Important) != 0;

    /// <summary>Native's second list, for the full side colour: the same reasons without the queued order
    /// (<c>radarimage.cpp:1094</c>).</summary>
    public static bool IsFullBright(RadarReasons reasons) => (reasons & Important & ~RadarReasons.Queued) != 0;

    /// <summary>Native's <c>GetFlag()</c> test on anything but a treasure (<c>radarimage.cpp:645-648</c>).</summary>
    public static RadarReasons Carrying(short carriedFlagSideId) =>
        RadarOverlayRules.CarriedArtifact(carriedFlagSideId) ? RadarReasons.Artifact
        : RadarOverlayRules.CarriedFlag(carriedFlagSideId) ? RadarReasons.Flag : RadarReasons.None;

    public static RadarReasons Of(bool target, bool accepted, bool queued, bool threat, bool flag, bool artifact, bool highlight) =>
        (target ? RadarReasons.Target : 0) | (accepted ? RadarReasons.Accepted : 0) | (queued ? RadarReasons.Queued : 0)
        | (threat ? RadarReasons.Threat : 0) | (flag ? RadarReasons.Flag : 0) | (artifact ? RadarReasons.Artifact : 0)
        | (highlight ? RadarReasons.Highlight : 0);
}
