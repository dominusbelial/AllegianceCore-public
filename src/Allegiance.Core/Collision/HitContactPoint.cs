using Allegiance.Core.Sim;

namespace Allegiance.Core.Collision;

/// <summary>
/// MA043 — where on a ship a detected contact touched, in the ship's own frame. Native has no
/// counterpart: <c>CprojectileIGC::HandleCollision</c> only knows the two body centres
/// (<c>projectileIGC.cpp:174-175</c>). Used by the developer hit log only; it reads the colliders
/// the detector already solved, changes nothing and draws no random numbers.
/// </summary>
internal static class HitContactPoint
{
    // Two convex bodies that just touch: a few alternating projections settle on the shared spot.
    private const int PairIterations = 16;

    /// <summary>The point of <paramref name="ship"/>'s convex part <paramref name="part"/> that
    /// <paramref name="other"/> touched at step time <paramref name="t"/>. Without a convex part
    /// (no <c>.cvh</c>) it is the point of the bounding sphere facing the other body.</summary>
    internal static Vector3 InShipFrame(Collider ship, int part, Collider other, int otherPart, float t)
    {
        Vector3 offset = other.Position + other.Velocity * t - (ship.Position + ship.Velocity * t);
        Vector3 local = ship.Orientation.TimesInverse(offset);
        if (part < HitShape.ConvexHullMin)
        {
            float length = local.Length();
            return length <= ship.EffectiveRadius ? local : local * (ship.EffectiveRadius / length);
        }
        if (otherPart < HitShape.ConvexHullMin) return NarrowPhase.ClosestPointOnHull(ship, part, local);

        Vector3 seen = local + ship.Orientation.TimesInverse(other.GetCenter(otherPart) * other.Orientation);
        Vector3 mine = seen;
        for (int i = 0; i < PairIterations; i++)
        {
            mine = NarrowPhase.ClosestPointOnHull(ship, part, seen);
            Vector3 theirs = NarrowPhase.ClosestPointOnHull(other, otherPart,
                other.Orientation.TimesInverse(mine * ship.Orientation - offset));
            Vector3 next = ship.Orientation.TimesInverse(theirs * other.Orientation + offset);
            if ((next - seen).LengthSquared() < 1e-6f) break;
            seen = next;
        }
        return mine;
    }
}
