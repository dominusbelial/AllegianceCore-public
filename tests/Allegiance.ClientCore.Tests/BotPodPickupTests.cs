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
}
