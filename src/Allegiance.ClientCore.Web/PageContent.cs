using System.Runtime.InteropServices.JavaScript;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.Update;

namespace Allegiance.ClientCore.Web;

/// <summary>The site's packs of game files (wwwroot/content.js).</summary>
internal static partial class PageContent
{
    public static async Task OpenAsync(string pageFolder)
    {
        await JSHost.ImportAsync("content", pageFolder + "content.js");
        // What the updater leaves behind on a desktop; the game reads its version there.
        string installed = UpdateState.InstalledPath(AppContext.BaseDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
        File.WriteAllBytes(installed, UpdateManifestBuilder.Serialize(new() { Version = await Open() }));
    }

    [JSImport("open", "content")]
    private static partial Task<string> Open();

    /// <summary>The player's settings of the last visit, and a place for the changes of this one.</summary>
    [JSImport("openProfile", "content")]
    public static partial void OpenProfile(string folder);

    public static async Task<SoundPcm> DecodeMusic(string file)
    {
        using var sound = await Decode(file[(file.IndexOf("Content/", StringComparison.Ordinal) + 8)..]);
        var samples = new byte[LengthOf(sound)];
        Copy(sound, samples);
        return new SoundPcm(samples, sound.GetPropertyAsInt32("rate"), sound.GetPropertyAsInt32("channels"));
    }

    [JSImport("decode", "content")]
    private static partial Task<JSObject> Decode(string path);

    [JSImport("lengthOf", "content")]
    private static partial int LengthOf(JSObject sound);

    [JSImport("copy", "content")]
    private static partial void Copy(JSObject sound, [JSMarshalAs<JSType.MemoryView>] Span<byte> to);

    [JSImport("here", "content")]
    public static partial bool Here(string path);

    [JSImport("showNewLook", "content")]
    public static partial void ShowNewLook(int percent);

    [JSImport("letGo", "content")]
    public static partial void LetGo(string path);

    [JSImport("stage", "content")]
    public static partial Task<bool> Stage(string pack);
}
