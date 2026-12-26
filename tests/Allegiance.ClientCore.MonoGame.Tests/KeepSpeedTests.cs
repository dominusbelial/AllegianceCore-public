using Allegiance.ClientCore.MonoGame;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>Domingo 2026-12-26: the bomber stopped in the battle when the autopilot ended, and a filmed ship stopped in the F8 and F9 cameras.</summary>
public sealed class KeepSpeedTests
{
    [Fact]
    public void The_ship_keeps_the_speed_the_autopilot_flew()
    {
        Assert.Equal(1f, Game1.ThrottleAfterAutopilot(-1f, 1f, training: false));
        Assert.Equal(-1f, Game1.ThrottleAfterAutopilot(1f, -1f, training: false));   // it had stopped at its goal
        Assert.Equal(0.3f, Game1.ThrottleAfterAutopilot(0.3f, null, training: false));   // the pilot moved the throttle
        Assert.Equal(-1f, Game1.ThrottleAfterAutopilot(-1f, 1f, training: true));
    }

    [Fact]
    public void Only_a_free_camera_lets_the_ship_fly_on()
    {
        Assert.Equal(1f, Game1.UnattendedControls(freeCamera: true, settingsOpen: false, 1f).Throttle);
        Assert.Equal(-1f, Game1.UnattendedControls(freeCamera: true, settingsOpen: true, 1f).Throttle);
        Assert.Equal(-1f, Game1.UnattendedControls(freeCamera: false, settingsOpen: false, 1f).Throttle);
        Assert.Equal(0f, Game1.UnattendedControls(freeCamera: true, settingsOpen: false, 1f).Yaw);
    }
}
