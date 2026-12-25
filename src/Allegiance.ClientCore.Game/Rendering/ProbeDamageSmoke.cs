using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>NL1 — the smoke of a damaged probe. Native sends a probe through the same calls as a ship: a hit opens vents
/// (<c>Igc/probeigc.h:143</c>, <c>AddDamage</c> <c>effect/thinggeo.cpp:1358-1382</c>), a repair closes them
/// (<c>probeigc.h:107</c>, <c>RemoveDamage</c> <c>thinggeo.cpp:1384-1395</c>), and <c>AddDamageParticles</c>
/// (<c>thinggeo.cpp:699-755</c>) draws the puffs. So the thresholds, the puffs and the pool are the ships' own.</summary>
public static class ProbeDamageSmoke
{
    private static readonly Orientation Upright = Orientation.Identity;

    /// <summary>Emit one frame's puffs. A probe with more than 90 % of its hull has no open vent.</summary>
    /// <returns>The number of open vents.</returns>
    public static int Emit(DamageDebrisParticles pool, short probeId, Vector3 position, float radius, float hullFraction, float dt, ITrailRandom random, float distance = 0f)
    {
        int vents = DamageDebrisTracker.DamageFrameCount(hullFraction);
        if (vents > 0) pool.Emit(position, Vector3.Zero, Upright, radius, probeId, vents, dt, random, distance: distance);
        return vents;
    }
}
