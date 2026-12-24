using Allegiance.ClientCore.MonoGame.Audio;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>Regression (2026-12-24): with the settings panel (Ctrl+F6) open the whole flight frame was skipped, so a missile that had
/// exploded was heard, and its ship drawn, until the panel was closed.</summary>
public sealed class SettingsPanelFlightTests
{
    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(false, false, false, false, false)]
    public void Flight_goes_on_behind_the_panel(bool flying, bool docked, bool lost, bool paused, bool runs)
        => Assert.Equal(runs, Game1.FlightRunsUnderSettings(flying, docked, lost, paused));

    [Fact]
    public void The_panel_branch_runs_the_flight_frame_with_the_keys_released()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src/Allegiance.ClientCore.Game/Game1.FlightInput.cs"));
        int at = source.IndexOf("if (UpdateGraphicsSettings(ks))", StringComparison.Ordinal);
        Assert.Contains("UpdateFlying(default, gameTime, settingsOpen: true)", source[at..source.IndexOf("return;", at, StringComparison.Ordinal)]);
    }

    [Fact]
    public void A_missile_that_ends_is_silenced_by_the_next_flight_frame()
    {
        var planner = new MissileSoundPlanner();
        planner.Plan([new MissileSoundSample(7, default, 10, false)]);
        Assert.Contains(planner.Plan([]), c => c.Action == MissileSoundAction.AmbientStop && c.MissileId == 7);
    }

    /// <summary>The lock tone and the missile warning are started by the flight frame only, so the hangar has to end them.</summary>
    [Fact]
    public void Leaving_flight_ends_both_lock_sounds()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src/Allegiance.ClientCore.Game/Game1.Audio.cs"));
        int silence = source.IndexOf("private void SilenceWorldAmbientLoops()", StringComparison.Ordinal);
        Assert.Contains("UpdateMissileWarning();", source[silence..source.IndexOf("finally", silence, StringComparison.Ordinal)]);
        int warning = source.IndexOf("private void UpdateMissileWarning()", StringComparison.Ordinal);
        Assert.Contains("if (_worldAmbientMuted || !world.MissileToneOn) snd.StopMissileTone();", source[warning..]);
        var controller = new MissileWarningController();
        controller.Plan(true, 1);
        Assert.Equal(MissileWarningAction.Disarm, controller.Plan(false, 1).Action);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir.FullName, "src/Allegiance.ClientCore.Game"))) dir = dir.Parent!;
        return dir.FullName;
    }
}
