using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.Flight;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>Domingo 2026-12-30: a leading bomber flew round the mouth of an aleph for eleven minutes. The real flight model, from many sides,
/// towards alephs that face every way.</summary>
public sealed class AlephEntryFlightTests(ITestOutputHelper output)
{
    private const float Radius = 100f, Step = 0.05f;

    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(24)]   // heavy bomber
    [InlineData(26)]   // heavy transport
    public void Every_bot_gets_into_the_aleph(short hullId)
    {
        Require.Artwork();
        var hull = Catalog.RepresentativeCore().HullTypes[hullId];
        var random = new Random(1);
        int flights = 0, stuck = 0, stuckBefore = 0, stuckCrowded = 0;
        double longest = 0;
        for (int n = 0; n < 1500; n++)
        {
            Vector3 Any() { Vector3 v; do v = new(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1); while (v.LengthSquared() is > 1f or < 0.01f); return v.Normalize(); }
            var facing = Any();
            var start = Any() * (150f + 700f * random.NextSingle());
            var nose = Any();
            short ship = (short)(8000 + n);
            flights++;
            var place = BotManager.EntryAimPoint(default, Radius, ship, BotManager.EntrySpreadFraction);
            var second = BotManager.InTheMouth(BotManager.EntryAimPoint(default, Radius, (short)(ship ^ 0x5A5A), 0.9f), default, facing);
            double Fly(bool now, bool crowded = false)
            {
                var facingShip = new Orientation(); facingShip.Set(nose);
                var aim = now ? BotManager.InTheMouth(place, default, facing) : place;
                var (at, velocity, rates) = (start, nose * hull.Speed, new float[3]);
                for (double t = 0; t < 60; t += Step)
                {
                    if (Touches(facing, at, 0.5f * hull.Length)) return t;
                    var goal = crowded && (int)(t / 1.5) % 2 == 1 ? second : aim;     // friends ahead: the bot changes its place again and again
                    var controls = now ? BotManager.WarpLegControls(at, facingShip, goal, default, hull.Speed, hull.MaxTurnRates[0]) : AutopilotSteering.Pursue(at, facingShip, aim);
                    ShipKinematics.Step(new(controls, 0, hull.Thrust, hull.Speed, hull.Mass, hull.SideMultiplier, hull.BackMultiplier,
                        hull.MaxTurnRates[0], hull.MaxTurnRates[1], hull.MaxTurnRates[2], hull.TurnTorques[0], hull.TurnTorques[1], hull.TurnTorques[2], 0, 0, false),
                        ref velocity, facingShip, rates, Step);
                    at += velocity * Step;
                }
                return double.PositiveInfinity;
            }
            if (double.IsInfinity(Fly(false))) stuckBefore++;
            double took = Fly(true);
            if (double.IsInfinity(Fly(true, true))) stuckCrowded++;
            if (double.IsInfinity(took)) stuck++; else longest = Math.Max(longest, took);
        }
        output.WriteLine($"{hull.Name}: {flights} flights, never in: {stuckBefore} before, {stuck} now, {stuckCrowded} now among friends; the slowest took {longest:F0} s; speed {hull.Speed}, turn {hull.MaxTurnRates[0]:F2}, length {hull.Length}");
        Assert.True(stuckBefore > 0, "the old way must show the fault");
        Assert.Equal(0, stuck);
        Assert.Equal(0, stuckCrowded);
    }

    /// <summary>Native's cone: a disc of the aleph's radius and a cone of the same height behind it.</summary>
    private static bool Touches(Vector3 facing, Vector3 at, float reach)
    {
        float behind = -(at * facing), aside = (at + facing * behind).Length();
        if (behind >= 0 && aside + behind <= Radius) return true;
        float To(float ax, float az, float bx, float bz)
        {
            float dx = bx - ax, dz = bz - az, t = Math.Clamp(((aside - ax) * dx + (behind - az) * dz) / (dx * dx + dz * dz), 0, 1);
            return MathF.Sqrt(MathF.Pow(aside - ax - t * dx, 2) + MathF.Pow(behind - az - t * dz, 2));
        }
        return Math.Min(To(0, 0, Radius, 0), To(Radius, 0, 0, Radius)) <= reach;
    }
}
