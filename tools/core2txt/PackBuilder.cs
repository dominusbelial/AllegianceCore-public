using System.Text.Json;
using Allegiance.Core.Content;

namespace Allegiance.Tools.Core2Txt;

/// <summary>P1191: a core + a folder of models = the folder a player installs. The finished pack is read back with the
/// game's own loader, so a pack this command writes is one the game accepts.</summary>
public static class PackBuilder
{
    /// <summary>Returns the pack and the files of <paramref name="models"/> that no pack can hold and were left out.</summary>
    public static (ExpansionPack Pack, string[] Skipped) Build(string corePath, string models, string artwork, string outDir)
    {
        outDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outDir));
        if (File.Exists(outDir)) throw new ExpansionException([$"{outDir} is a file"]);
        // Only ever replace an empty folder or an earlier pack.
        if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).ToArray() is { Length: > 0 } there
            && (!File.Exists(Path.Combine(outDir, ExpansionPack.ManifestFile))
                || there.Any(f => Path.GetFileName(f) != ExpansionPack.ManifestFile && (Directory.Exists(f) || !ExpansionPack.ValidFileName(Path.GetFileName(f))))))
            throw new ExpansionException([$"{outDir} exists and is not a crystal pack"]);

        string core = Path.GetFileName(corePath);
        var files = Directory.EnumerateFiles(models).Where(f => ExpansionPack.ValidFileName(Path.GetFileName(f)) && !f.EndsWith(".igc", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToArray();
        string[] skipped = [.. Directory.EnumerateFileSystemEntries(models).Except(files).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

        string building = outDir + ".building-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(building);
        try
        {
            var listed = new List<object>();
            foreach (string file in files.Prepend(corePath))
            {
                string name = Path.GetFileName(file);
                byte[] bytes = File.ReadAllBytes(file);   // the content of a link, never the link
                File.WriteAllBytes(Path.Combine(building, name), bytes);
                listed.Add(new { name, size = bytes.LongLength, sha256 = ExpansionBuilder.Hex(bytes) });
            }
            File.WriteAllText(Path.Combine(building, ExpansionPack.ManifestFile),
                JsonSerializer.Serialize(new { format = ExpansionPack.Format, core, files = listed }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
            if (ExpansionPack.Load(building, artwork).Problem is { } problem) throw new ExpansionException([problem]);
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.Move(building, outDir);
            return (ExpansionPack.Load(outDir, artwork).Pack!, skipped);
        }
        finally { if (Directory.Exists(building)) Directory.Delete(building, true); }
    }
}
