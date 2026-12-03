using System.Diagnostics;
using System.Text.Json;
using Allegiance.TestInfra;

namespace Allegiance.Core.Tests;

/// <summary>
/// The player bundles ship exactly the artwork named in
/// <c>packaging/artwork-roots.txt</c> / <c>artwork-manifest.txt</c>, and the
/// release workflow's package step refuses to build when they are stale
/// (<c>packaging/generate-manifest.py --check</c>). Release run 39712953386 failed
/// there after the HUD/FONT work named new native art without regenerating them.
/// This runs the same check in the Fast tier, so the light gate, the mini runner
/// and <c>tools/run-ci-gate.sh</c> catch the drift at merge time. It needs the
/// artwork corpus at the commit pinned in <c>packaging/sources.json</c>, so it
/// skips on a clean clone (and on a corpus checked out at another commit).
/// </summary>
public class PackagingManifestTests
{
    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "packaging", "generate-manifest.py")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Repository packaging/generate-manifest.py not found");
    }

    private static (int ExitCode, string Output) Run(string workingDirectory, string fileName, params string[] arguments)
    {
        var start = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(60_000), $"{fileName} timed out");
        return (process.ExitCode, output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult());
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Artwork_manifest_matches_the_code_and_the_pinned_corpus()
    {
        Require.Artwork();
        var root = RepositoryRoot();
        var art = TestArtRoot.Value;
        using var sources = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "packaging", "sources.json")));
        var pin = sources.RootElement.GetProperty("artwork").GetProperty("commit").GetString()!;
        var head = Run(art, "git", "rev-parse", "HEAD");
        Skip.If(head.ExitCode != 0 || head.Output.Trim() != pin,
            $"artwork corpus at {art} is not a git checkout of the packaging pin {pin} (HEAD: {head.Output.Trim()})");

        var check = Run(root, "python3", Path.Combine(root, "packaging", "generate-manifest.py"), "--artwork", art, "--check");
        Assert.True(check.ExitCode == 0,
            "packaging manifests are stale; run `python3 packaging/generate-manifest.py --artwork <artwork>` and commit "
            + "packaging/artwork-roots.txt + artwork-manifest.txt after reviewing the diff:\n" + check.Output);
    }

    private static string[] ManifestEntries()
    {
        var path = Path.Combine(RepositoryRoot(), "packaging", "artwork-manifest.txt");
        return File.ReadAllLines(path)
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToArray();
    }

    // ── P1121: names the client builds at run time ───────────────────────────

    [Fact]
    public void The_manifest_lists_the_runtime_built_radar_icons_and_the_targeted_bracket()
    {
        // HUD-16 — native loads every radar contact's icon as the model type's
        // IGC iconName + "bmp" (WinTrek/trekigc.cpp:2731-2744, LoadRadarIcon:
        // LoadSurface(ZString(szName) + "bmp"); the port's
        // RadarIconNames.SurfaceStem is the same rule). The file name therefore
        // never appears as a literal anywhere, and the generator missed the whole
        // family: the Android head (which packs exactly this list) logged
        // "hud-16 radar icon 'dn_hiconbmp' missing — procedural fallback".
        var entries = ManifestEntries();
        Assert.Contains("dn_hiconbmp.mdl", entries);
        Assert.Contains("dn_hicsmbmp.mdl", entries);
        Assert.Contains("dn_hisctbmp.mdl", entries);
        Assert.Contains("dn_hifigadvbmp.mdl", entries);
        // The shared tech/treasure icons the cache hard-codes.
        foreach (string fixedIcon in new[] { "icontechbmp.mdl", "cashiconbmp.mdl", "iconpubmp.mdl", "flagbmp.mdl", "articonbmp.mdl" })
            Assert.Contains(fixedIcon, entries);

        // HUD-13's selected-target bracket: native's stem is 'targetedbmp'
        // (WinTrek/artwork.h:70) and the artwork tree ships 'Targetedbmp.mdl'
        // (capital T), which Windows loaded case-insensitively. The manifest
        // lists the on-disk spelling; the client tries both.
        Assert.Contains(entries, entry => string.Equals(entry, "targetedbmp.mdl", StringComparison.OrdinalIgnoreCase));

        // A family pin, not one name: every dn_hi icon the core carries is the
        // class+size art of HUD-16 (dn_hicon = fig+con, dn_hicsm = fig+scout …).
        var family = entries.Where(entry => entry.StartsWith("dn_hifig", StringComparison.Ordinal) && entry.EndsWith("bmp.mdl", StringComparison.Ordinal)).ToArray();
        Assert.True(family.Length >= 10, $"expected the dn_hifig icon family in the manifest, found {family.Length}");
    }

    // ── P1122: case-blind art names the manifest must carry ─────────────────

    [Fact]
    public void The_manifest_lists_the_packed_spelling_of_the_case_blind_art_names()
    {
        // Native Allegiance ran on Windows' case-blind file system, so its names
        // are written in any case: the client asks the asset source for
        // "misslebmp" / "stationbmp" / "targetedbmp" (WinTrek/artwork.h:70 names
        // the bracket "targetedbmp"), while the artwork tree packs the corpus
        // spelling. generate-manifest.py matches tokens case-insensitively (P1122)
        // so the closure now selects these files; the manifest keeps the on-disk
        // spelling, and the asset sources resolve the lowercase request to it.
        var entries = ManifestEntries().ToHashSet(StringComparer.Ordinal);
        foreach (string name in new[] { "Misslebmp.mdl", "Stationbmp.mdl", "Targetedbmp.mdl" })
            Assert.Contains(name, entries);

        // No two packed names fold together, so no case-only lookup is ambiguous.
        Assert.Equal(entries.Count, entries.Select(entry => entry.ToLowerInvariant()).Distinct().Count());
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_radar_icon_the_client_core_names_is_in_the_manifest()
    {
        // The client's core (PCore001.igc, the only static core it loads) carries
        // every model type's iconName; native loads iconName + "bmp" as the radar
        // surface (WinTrek/trekigc.cpp:2731-2744). Those file names appear
        // nowhere in source text, so this is the family the manifest silently
        // missed: the Android head logged "hud-16 radar icon 'dn_hiconbmp'
        // missing — procedural fallback" for 112 of them.
        Require.Artwork();
        var art = TestArtRoot.Value;
        var entries = ManifestEntries().ToHashSet(StringComparer.Ordinal);
        var core = File.ReadAllBytes(Path.Combine(art, "PCore001.igc"));
        var names = new System.Text.RegularExpressions.Regex("[A-Za-z_][A-Za-z0-9_]*");
        var tokens = names.Matches(System.Text.Encoding.Latin1.GetString(core))
            .Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
        var icons = Directory.EnumerateFiles(art, "dn_*bmp.mdl", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(art, file).Replace('\\', '/'))
            .Where(file => tokens.Contains(file[..^"bmp.mdl".Length]))
            .Order()
            .ToArray();
        Assert.True(icons.Length >= 100, $"the client core names only {icons.Length} dn_* radar icons");
        var missing = icons.Where(icon => !entries.Contains(icon)).ToArray();
        Assert.True(missing.Length == 0, "radar icons named by PCore001 and absent from packaging/artwork-manifest.txt: " + string.Join(", ", missing));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_native_surface_name_built_by_appending_bmp_resolves_in_the_manifest()
    {
        // The generator's rule: a "<stem>bmp.mdl" file is selected when the code
        // or the core names "<stem>" (native's LoadSurface(stem + "bmp") —
        // WinTrek/trekigc.cpp:2731-2744). Spot-check the builders that are
        // concatenations in code, so a regression in the alias rule shows here.
        Require.Artwork();
        var art = TestArtRoot.Value;
        var entries = ManifestEntries().ToHashSet(StringComparer.Ordinal);
        foreach (string stem in new[] { "dn_hicon", "dn_hicsm", "dn_hisct", "dn_hifigadv", "f104", "Targeted", "target" })
        {
            string file = stem + "bmp.mdl";
            if (!File.Exists(Path.Combine(art, file))) continue;
            Assert.True(entries.Contains(file), $"'{file}' is in the corpus and built as '{stem}' + \"bmp\" but is not in the manifest");
        }
    }
}
