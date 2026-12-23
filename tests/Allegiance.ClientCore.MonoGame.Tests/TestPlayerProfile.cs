using System.Runtime.CompilerServices;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>Keeps every test, and every program a test starts, away from the real player's files: profile,
/// graphics, HUD, keys, logs. They go to a throwaway folder, unless the caller already chose a file.</summary>
internal static class TestPlayerProfile
{
    [ModuleInitializer]
    internal static void Isolate()
    {
        string directory = Directory.CreateTempSubdirectory("allegiance-test-player-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Directory.Delete(directory, recursive: true);
        foreach (var (name, file) in new[]
        {
            ("ALLEGIANCE_PLAYER_SETTINGS", "player.json"), ("ALLEGIANCE_GRAPHICS_SETTINGS", "graphics.json"),
            ("ALLEGIANCE_HUD_SETTINGS", "hud.json"),
        })
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)))
                Environment.SetEnvironmentVariable(name, Path.Combine(directory, file));
        if (OperatingSystem.IsWindows()) return;   // its folders do not come from the environment
        // Keys, logs and everything else beside the profile. GetFolderPath ignores a folder that does not exist.
        foreach (string name in new[] { "XDG_CONFIG_HOME", "XDG_DATA_HOME" })
            Environment.SetEnvironmentVariable(name, Directory.CreateDirectory(Path.Combine(directory, name)).FullName);
    }
}
