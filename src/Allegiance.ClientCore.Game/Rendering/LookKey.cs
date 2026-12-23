using Allegiance.ClientCore.MonoGame.Assets;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>MA-019 — a cached model or texture: its name (any case, as on native's file system) and the
/// look it belongs to. The same name in two looks is two different things.</summary>
public readonly record struct LookKey(ShipLook Look, string Stem)
{
    public bool Equals(LookKey other) => Look == other.Look && string.Equals(Stem, other.Stem, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Look, StringComparer.OrdinalIgnoreCase.GetHashCode(Stem));
}
