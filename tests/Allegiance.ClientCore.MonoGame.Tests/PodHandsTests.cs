using Allegiance.ClientCore.MonoGame.Flight;

namespace Allegiance.ClientCore.MonoGame.Tests;

public class PodHandsTests
{
    [Fact]
    public void Held_controls_belong_to_the_lost_ship_until_all_are_let_go()
    {
        PodHands hands = default;
        Assert.False(hands.StillThere(true, 0));   // no loss: the controls are the pilot's
        hands.Ejected(1000);
        Assert.True(hands.StillThere(true, 1016));
        Assert.True(hands.StillThere(false, 1500));   // let go at once: the first second is still covered
        Assert.True(hands.StillThere(true, 9000));    // held for a long time
        Assert.False(hands.StillThere(false, 9016));
        Assert.False(hands.StillThere(true, 9032));   // a new press takes the pod over
    }
}
