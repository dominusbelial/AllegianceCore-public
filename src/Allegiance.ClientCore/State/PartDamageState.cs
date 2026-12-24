using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

/// <summary>MA-045 — the damaged parts of the ship we fly in, as the server reports them (<see cref="PartDamageUpdate"/>, 225).
/// Whole in every game without the <c>modern-1</c> rules. The client never estimates it. Read under the session gate.</summary>
public sealed class PartDamageState
{
    private short _ship = -1;

    /// <summary>0 whole to <see cref="PartDamageRules.EngineSteps"/>.</summary>
    public int EngineStep { get; private set; }
    /// <summary>The gun mount that does not fire, or -1.</summary>
    public int OfflineMount { get; private set; } = -1;

    /// <summary>What is left of the engines of <paramref name="ship"/>: the number the server flies it with.</summary>
    public float EngineShare(short ship) => ship == _ship ? PartDamageRules.EngineShare(EngineStep) : 1f;

    /// <summary>The parts of <paramref name="ship"/> whose guns fire: all but the ones on the offline mount.</summary>
    public IEnumerable<ExpandedPartData> Firing(short ship, IReadOnlyList<ExpandedPartData> loadout)
        => ship == _ship && OfflineMount >= 0 ? loadout.Where(p => p.MountId != OfflineMount) : loadout;

    internal void Apply(PartDamageUpdate m) => (_ship, EngineStep, OfflineMount) = (m.ShipId, m.EngineStep, m.OfflineMount);
    internal void Reset() => (_ship, EngineStep, OfflineMount) = (-1, 0, -1);
}
