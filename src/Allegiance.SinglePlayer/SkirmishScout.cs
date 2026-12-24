using Allegiance.Core;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.SinglePlayer;

/// <summary>SS2 — which hull counts as a scout. Native has no scout flag (its capability bits are Igc/igc.h:726-741), so
/// the player's start goes by the same rule the bots use for their own scouts, with every race and every core.</summary>
public static class SkirmishScout
{
    public static bool Is(DataHullTypeIGC hull) => Showcase.ClassifyHull(hull) == Showcase.HullRole.Scout;
}
