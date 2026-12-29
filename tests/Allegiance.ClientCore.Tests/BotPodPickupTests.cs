using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Flight;
using Allegiance.Core.Collision;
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

    /// <summary>A pod reaches a rescue probe of 6 m from every side; with full speed all the way some circled it for good.</summary>
    [Fact]
    public void A_pod_does_not_circle_a_rescue_probe()
    {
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
}
