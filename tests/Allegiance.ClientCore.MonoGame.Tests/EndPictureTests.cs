using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class EndPictureTests
{
    [Fact]
    public void The_last_picture_stays_until_the_replay_and_fades_into_it()
    {
        Assert.True(EndPicture.Holds(replayComes: true, age: 5));
        Assert.True(EndPicture.Holds(replayComes: false, age: 0.02));
        Assert.False(EndPicture.Holds(replayComes: false, age: 1));      // the ship is simply gone
        Assert.True(EndPicture.WaitsForResult(0.1));
        Assert.False(EndPicture.WaitsForResult(1));                       // the match goes on after all
        Assert.Equal(1f, EndPicture.FadeLeft(0));
        Assert.InRange(EndPicture.FadeLeft(EndPicture.Fade / 2), 0.49f, 0.51f);
        Assert.Equal(0f, EndPicture.FadeLeft(3));
        Assert.Equal(1f, EndPicture.Zoom(0));
        Assert.InRange(EndPicture.Zoom(100), 1f, 1.1f);
    }
}
