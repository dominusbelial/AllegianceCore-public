using System.Text.Json;
using System.Text.Json.Serialization;
using Allegiance.ClientCore.MonoGame.Platform;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>WinTrek.cpp:10433-10437: toggle and persist ShowGrid.
/// JSON beside the keymap replaces the native registry preference. Native loads it
/// with default FALSE (<c>LoadPreference("ShowGrid", FALSE)</c>, WinTrek.cpp:3308-3309):
/// a missing or unreadable file means the grid is off outside command view.</summary>
public static class CommandGridPreference
{
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(KeyBindingStore.ResolvePath()) ?? ".", "console-settings.json");
    public static bool Load(string path) => Load(path, ProfileStorage.Default);
    public static bool Load(string path, IProfileStorage storage)
    {
        try { return storage.Exists(path) && JsonSerializer.Deserialize(storage.ReadAllText(path), CommandGridSettingsJson.Default.Settings)?.ShowGrid == true; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }
    public static void Save(string path, bool visible) => Save(path, visible, ProfileStorage.Default);
    public static void Save(string path, bool visible, IProfileStorage storage)
    {
        try
        {
            storage.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            storage.WriteAllText(path, JsonSerializer.Serialize(new Settings(visible), CommandGridSettingsJson.Default.Settings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.WriteLine($"[console] could not save ShowGrid: {ex.Message}"); }
    }
    public sealed record Settings(bool ShowGrid);
}

[JsonSerializable(typeof(CommandGridPreference.Settings))]
internal partial class CommandGridSettingsJson : JsonSerializerContext;
