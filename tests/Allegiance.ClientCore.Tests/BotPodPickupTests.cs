using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Flight;
using Allegiance.Core.Collision;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit;

namespace Allegiance.ClientCore.Tests;

public sealed class BotPodPickupTests
{
    [Theory]
    [InlineData(0, 0, 1400, true)]     // ahead
    [InlineData(500, 0, 1300, true)]   // ahead, a little to the side
    [InlineData(900, 0, 1100, false)]  // too far to the side
    [InlineData(1500, 0, 500, false)]  // far to the side
    [InlineData(300, 0, 100, true)]    // close by
    [InlineData(0, 0, -300, false)]    // missed: behind
    [InlineData(0, 0, 2500, false)]    // too far
    public void A_pilot_takes_only_a_pod_on_the_way(float x, float y, float z, bool takes) =>
        Assert.Equal(takes, BotManager.PodOnTheWay(new Vector3(x, y, z), new Vector3(0, 0, 120)));

    [Fact]
    public void A_pod_does_not_chase_a_ship_that_flies_away()
    {
        var ahead = new Vector3(0, 0, 800);
        Assert.True(BotManager.ComesCloser(ahead, new Vector3(0, 0, -120)));
        Assert.True(BotManager.ComesCloser(ahead, new Vector3(0, 0, 5)));
        Assert.False(BotManager.ComesCloser(ahead, new Vector3(0, 0, 120)));
    }

    [Fact]
    public void A_pod_and_a_rescuer_do_not_dodge_each_other()
    {
        const int rescue = 0x02, pod = 0x04;
        Assert.True(ClientAutopilotDodge.IsRescue(pod, rescue));
        Assert.True(ClientAutopilotDodge.IsRescue(rescue, pod));
        Assert.False(ClientAutopilotDodge.IsRescue(rescue, rescue));
        Assert.False(ClientAutopilotDodge.IsRescue(pod, pod));
        Assert.False(ClientAutopilotDodge.IsRescue(0, pod));
    }

    /// <summary>The world keeps the last place of a ship that was shot down. Three pods once flew to a carrier's wreck and waited at it.</summary>
    [Theory]
    [InlineData(false, false, -1, -1, true)]
    [InlineData(true, true, -1, -1, false)]     // shot down
    [InlineData(false, true, -1, -1, false)]    // gone from view
    [InlineData(false, false, 3, -1, false)]    // docked
    [InlineData(false, false, -1, 40, false)]   // aboard another ship
    public void Only_a_ship_in_flight_rescues(bool dead, bool gone, short station, short parent, bool there)
    {
        var ship = new Allegiance.ClientCore.State.ShipEntity { ShipId = 7 };
        void Set(string name, object value) => ship.GetType().GetProperty(name)!.SetValue(ship, value);
        Set("IsDead", dead); Set("IsGone", gone); Set("StationId", station); Set("ParentId", parent);
        Assert.Equal(there, BotManager.InFlight(ship));
    }

    /// <summary>A pod reaches a rescue probe of 6 m from every side; with full speed all the way some circled it for good.</summary>
    [SkippableFact, Trait("Requires", "Artwork")]
    public void A_pod_does_not_circle_a_rescue_probe()
    {
        Require.Artwork();
        var pod = Catalog.RepresentativeCore().HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmLifepod) && h.Speed == 60);
        var random = new Random(5);
        Vector3 Any() => new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f).Normalize();
        for (int i = 0; i < 200; i++)
        {
            var look = new Orientation();
            var nose = Any();
            look.Set(nose, MathF.Abs(nose.Y) > .9f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
            var ship = new Ship(1, pod, Any() * (float)(100 + 1900 * random.NextDouble()), Any() * 60, look);
            var seen = new Queue<(Vector3 At, Orientation Facing, Vector3 Velocity)>();     // the bot sees it 100 ms late
            bool touched = false;
            for (double t = 0; t < 60 && !touched; t += .05)
            {
                seen.Enqueue((ship.Position, ship.Orientation, ship.Velocity));
                if (seen.Count > 3) seen.Dequeue();
                var (at, facing, velocity) = seen.Peek();
                ship.Controls = BotManager.FlyIntoIt(at, facing, velocity, Vector3.Zero);
                var before = ship.Position;
                ship.ExecuteMove(t, t + .05);
                var step = ship.Velocity * .05f;
                ship.Position = before + step;
                float along = step.LengthSquared() > 0 ? Math.Clamp(-(before * step) / step.LengthSquared(), 0, 1) : 0;
                touched = (before + step * along).Length() <= 6 + pod.Length * .5f;
            }
            Assert.True(touched, $"pod {i} is still {ship.Position.Length():F0} m away");
        }
    }

    /// <summary>Pilot and pod come together in one pass from the usual distances, without circling (Domingo 2026-12-29).</summary>
    [SkippableTheory, Trait("Requires", "Artwork")]
    [InlineData(34)]     // scout
    [InlineData(291)]    // corvette
    [InlineData(222)]    // bomber
    public void A_pilot_takes_a_pod_aboard_in_one_pass(short hullId)
    {
        Require.Artwork();
        var hulls = Catalog.RepresentativeCore().HullTypes;
        var podHull = hulls.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmLifepod) && h.Speed == 60);
        var hull = hulls[hullId];
        var random = new Random(11);
        float R() => (float)random.NextDouble();
        Vector3 Any() => new Vector3(R() - .5f, R() - .5f, R() - .5f).Normalize();
        int onePass = 0, inTime = 0;
        const int tries = 100;
        for (int n = 0; n < tries; n++)
        {
            Ship Make(DataHullTypeIGC type, Vector3 at, Vector3 nose)
            {
                var look = new Orientation();
                look.Set(nose, MathF.Abs(nose.Y) > .9f ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
                return new Ship(1, type, at, nose * type.Speed, look);
            }
            Vector3 to;
            do to = Any(); while (to.Z < .866f);
            float start = 400 + 1100 * R(), nearest = start;
            Ship pilot = Make(hull, Vector3.Zero, new Vector3(0, 0, 1)), pod = Make(podHull, to * start, Any());
            float reach = hull.Length * .25f + podHull.Length * .5f;
            var seen = new Queue<(BotManager.ShipState Pilot, BotManager.ShipState Pod)>();    // both see it 100 ms late
            bool passed = false;
            for (double t = 0; t < BotManager.PickupTime(start, hull.Speed); t += .05)
            {
                seen.Enqueue((new(pilot.Position, pilot.Orientation, pilot.Velocity), new(pod.Position, pod.Orientation, pod.Velocity)));
                if (seen.Count > 3) seen.Dequeue();
                var (a, b) = seen.Peek();
                pilot.Controls = BotManager.FlyToMeet(a, b, hull.Speed, hull.MaxTurnRates[0]);
                pod.Controls = BotManager.FlyToMeet(b, a, podHull.Speed, podHull.MaxTurnRates[0]);
                var (pilotAt, podAt) = (pilot.Position, pod.Position);
                pilot.ExecuteMove(t, t + .05); pod.ExecuteMove(t, t + .05);
                pilot.Position = pilotAt + pilot.Velocity * .05f; pod.Position = podAt + pod.Velocity * .05f;
                float d = (pod.Position - pilot.Position).Length();
                if (d <= reach) { inTime++; if (!passed) onePass++; break; }
                if (d < nearest) nearest = d; else if (d > nearest + 40 && nearest < 300) passed = true;
            }
        }
        Assert.True(onePass >= 95, $"hull {hullId}: {onePass} of {tries} in one pass, {inTime} in time");
    }

    [Fact]
    public void A_pod_turns_only_to_a_ship_whose_line_it_can_reach()
    {
        Assert.True(BotManager.PassesWithinReach(new Vector3(100, 0, 600), new Vector3(0, 0, -80), 60));     // passes 100 m beside
        Assert.False(BotManager.PassesWithinReach(new Vector3(400, 0, 300), new Vector3(0, 0, -80), 60));    // gone before the pod is there
        Assert.False(BotManager.PassesWithinReach(new Vector3(0, 0, 300), new Vector3(0, 0, 80), 60));       // flies away
        Assert.True(BotManager.PassesWithinReach(new Vector3(300, 0, 0), new Vector3(0, 0, 5), 60));         // stands still
    }
}
