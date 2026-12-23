using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>A test run once reset a player's antialiasing. No default path may lead to the real files.</summary>
public sealed class TestPlayerProfileTests
{
    [Fact]
    public void No_default_settings_path_is_the_real_players()
    {
        string home = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string temp = Path.GetFullPath(Path.GetTempPath());
        var paths = new List<string> { IntroPreferences.FilePath, UpscalingSettings.DefaultPath, HudSettings.DefaultPath };
        if (!OperatingSystem.IsWindows()) paths.AddRange([PlayerConfig.DirectoryPath, KeyBindingStore.ResolvePath()]);
        foreach (string path in paths)
        {
            string full = Path.GetFullPath(path);
            Assert.True(full.StartsWith(temp, StringComparison.Ordinal)
                || !full.StartsWith(Path.Combine(home, ".config"), StringComparison.Ordinal)
                && !full.StartsWith(Path.Combine(home, ".local"), StringComparison.Ordinal), full);
        }
    }
}
