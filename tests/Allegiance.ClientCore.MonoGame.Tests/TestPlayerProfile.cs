using System.Runtime.CompilerServices;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>Keeps every test away from the real player profile: code that saves IntroPreferences without a
/// path writes to a throwaway file, unless the caller already chose one.</summary>
internal static class TestPlayerProfile
{
    [ModuleInitializer]
    internal static void Isolate()
    {
        const string name = "ALLEGIANCE_PLAYER_SETTINGS";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name))) return;
        string directory = Directory.CreateTempSubdirectory("allegiance-test-player-").FullName;
        Environment.SetEnvironmentVariable(name, Path.Combine(directory, "player.json"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Directory.Delete(directory, recursive: true);
    }
}
