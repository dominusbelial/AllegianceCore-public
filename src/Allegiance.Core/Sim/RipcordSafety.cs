using Allegiance.Core.Collision;

namespace Allegiance.Core.Sim;

/// <summary>
/// P1144 — the pure core of native <c>CshipIGC::IsSafeToRipcord</c>
/// (<c>src/Igc/shipIGC.cpp:4200-4229</c>): "may I begin a ripcord spin-up
/// without colliding with anything in my drift path?" Native computes how far
/// the ship will drift during the spin-up under the same <c>dV/dT = −kV</c> drag
/// the port's P155 <c>GotoPlan</c> doc discusses, folds it into an
/// <em>effective horizon</em> <c>tMax = 1 + s/v0</c> (<c>:4220</c> — "add a bit
/// of a fudge"), and runs <c>Dodge(this, NULL, &amp;state, false, tMax)</c>,
/// returning <c>state == 0</c> (no avoidance needed).
/// <para><b>Why it is shared.</b> P172 needed this predicate on the server sim
/// (<see cref="Ship.IsSafeToRipcord"/>); P1144 (A-02) needs the SAME predicate
/// in the <b>client</b> autopilot before it can request a ripcord — native's
/// player path runs it in the client's own IGC
/// (<c>CshipIGC::ResetWaypoint</c> → <c>IsSafeToRipcord</c>,
/// <c>shipIGC.cpp:4154-4170</c>). Both sides therefore feed their own candidate
/// snapshot into this one formula + scan, so the rule cannot drift apart.</para>
/// <para><b>Candidate universe.</b> Native's <c>Dodge</c> walks the cluster's
/// pickable models (<c>common.cpp:1726-1740</c>) and filters with
/// <c>Ignore()</c> (<c>common.cpp:1642-1690</c>); the caller keeps that filter
/// (it needs side/hull/state knowledge) and simply marks a candidate
/// <see cref="ShipDodgeLaw.Obstacle.Ignore"/>. Relative motion is
/// <c>obstacle.Velocity − velocity</c> for a moving ship and
/// <c>−velocity</c> for a static rock/station/probe (the caller passes
/// <see cref="Vector3.Zero"/> for those), exactly as native reads
/// <c>pmodel-&gt;GetVelocity()</c>.</para>
/// </summary>
public static class RipcordSafety
{
    /// <summary>
    /// The full predicate: stopped is safe outright (<c>shipIGC.cpp:4204-4206</c>),
    /// otherwise no candidate may have a closest-approach time <c>t ≤ tMax</c>
    /// (native <c>Dodge</c>'s positive-<c>tMax</c> branch, <c>common.cpp:1749</c>).
    /// </summary>
    /// <param name="position">Ship position (native <c>GetPosition()</c>).</param>
    /// <param name="velocity">Ship velocity (<c>:4205</c>).</param>
    /// <param name="radiusPlusOne"><c>GetRadius() + 1.0f</c>, the combined-radius
    /// base (<c>common.cpp:1705-1706</c>).</param>
    /// <param name="ripcordSpeed">The hull's <c>GetRipcordSpeed()</c> — used as the
    /// full spin-up duration (<c>:4208</c>), not the live countdown.</param>
    /// <param name="maxSpeed">GA-scaled <c>GetMaxSpeed()</c> (<c>:4210</c>).</param>
    /// <param name="thrust">GA-scaled <c>GetThrust()</c> (<c>:4211</c>).</param>
    /// <param name="mass"><c>GetMass()</c> (<c>:4212</c>).</param>
    /// <param name="hazards">Candidate obstacles in the ship's own cluster.</param>
    public static bool IsSafe(Vector3 position, Vector3 velocity, float radiusPlusOne,
        float ripcordSpeed, float maxSpeed, float thrust, float mass,
        ReadOnlySpan<ShipDodgeLaw.Obstacle> hazards)
    {
        float speed2 = velocity.LengthSquared();
        if (speed2 < 1.0f) return true;                   // stopped → safe (:4204-4206)

        float v0 = MathF.Sqrt(speed2);
        float k = thrust / (maxSpeed * mass);             // dV/dT = −kV (drag), :4213
        float s = k > 0 ? v0 * (1.0f - MathF.Exp(-k * ripcordSpeed)) / k : v0 * ripcordSpeed;  // drift, :4216
        float tMax = 1.0f + s / v0;                       // effective horizon (:4220)
        return !AnyHazardWithin(hazards, position, velocity, radiusPlusOne, tMax);
    }

    /// <summary>
    /// The collision scan: true iff any candidate has a closest-approach time
    /// <c>t ≤ tMax</c> — the port's concrete realisation of native
    /// <c>Dodge(...)</c>'s positive-<c>tMax</c> branch (<c>common.cpp:1749</c>).
    /// Returns on the first hit; <c>false</c> (no hazard) means safe.
    /// </summary>
    public static bool AnyHazardWithin(ReadOnlySpan<ShipDodgeLaw.Obstacle> hazards,
        Vector3 position, Vector3 velocity, float radiusPlusOne, float tMax)
    {
        foreach (var hazard in hazards)
        {
            if (hazard.Ignore) continue;
            float r = hazard.Radius + radiusPlusOne;
            Vector3 rel = hazard.Position - position;
            float d2 = rel.LengthSquared();
            float t = d2 > r * r
                ? ShipDodgeLaw.SolveForImpact(rel, hazard.Velocity - velocity, 0f, r, out _)   // :1736-1742
                : 0f;
            if (t <= tMax) return true;
        }
        return false;
    }
}
