using System.Text;

namespace Allegiance.ClientCore.MonoGame.Rendering.Skins;

/// <summary>MA-048 — reads the player's own skins at start: the <c>*.json</c> files directly inside the
/// <c>skins</c> folder beside <c>player.json</c>. A file is data: no field names another file, sub-folders are
/// not read, and a link is refused, so nothing outside the folder is opened. One bad file never stops the
/// others. Every refusal goes to the log and to <see cref="HudSkinCatalog.Problems"/>.</summary>
public static class HudSkinFolder
{
    public const int MaxFiles = 32;
    public const int MaxBytes = 16 * 1024;

    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath))!, "skins");

    /// <summary>A catalog with the built-in skins and every valid file of <paramref name="folder"/>.
    /// The folder is optional and is never created here.</summary>
    public static HudSkinCatalog LoadCatalog(string folder)
    {
        var catalog = new HudSkinCatalog();
        string[] files;
        try
        {
            if (!Directory.Exists(folder)) return catalog;
            files = Directory.GetFiles(folder, "*.json", new EnumerationOptions
            { MatchCasing = MatchCasing.CaseInsensitive, RecurseSubdirectories = false, IgnoreInaccessible = false });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            catalog.Report("The skins folder cannot be read.");
            return catalog;
        }
        // The same files load in the same order everywhere, so "the first one wins" is predictable.
        Array.Sort(files, (a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));
        foreach (string file in files.Take(MaxFiles))
        {
            string name = Path.GetFileName(file);
            string? reason;
            try
            {
                if (Read(file, out reason) is { } json && catalog.TryAdd(json, out reason)) continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                reason = "the file cannot be read.";
            }
            catalog.Report($"{name}: {reason}");
        }
        if (files.Length > MaxFiles)
            catalog.Report($"{files.Length - MaxFiles} more file(s) not read: the limit is {MaxFiles}.");
        return catalog;
    }

    private static string? Read(string path, out string? reason)
    {
        reason = null;
        var info = new FileInfo(path);
        if (info.LinkTarget is not null) reason = "links are not followed; copy the file here.";
        // Also keeps pipes and devices, which report no length, from being opened.
        else if (info.Length == 0) reason = "the file is empty.";
        else if (info.Length > MaxBytes) reason = TooLarge;
        if (reason is not null) return null;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        // Bounded by what is read, not by what the length said.
        var bytes = new byte[MaxBytes + 1];
        int count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (count > MaxBytes) { reason = TooLarge; return null; }
        using var reader = new StreamReader(new MemoryStream(bytes, 0, count), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string TooLarge => $"the file is larger than {MaxBytes / 1024} KB.";
}
