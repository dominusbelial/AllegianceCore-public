using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace Allegiance.Core.Tests;

/// <summary>
/// P1119 — the Android head packs the SHARED artwork manifest
/// (<c>packaging/artwork-manifest.txt</c>, the list the desktop player bundles
/// ship), never a separate Android-only list. The APK drifted for two months on
/// the retired 206-file P498 recording and crashed in <c>Game1.LoadContent</c>
/// on <c>artwork/build.mdl</c>, because nothing compared the two. The first test
/// is the drift guard: it fails when the packer stops naming the shared manifest
/// or starts naming another artwork list. The second runs the packer itself on a
/// synthetic repo + artwork root, so "exactly the manifest, fail on a missing
/// file" is proven behaviour, not just a string match.
/// </summary>
public class AndroidArtworkPackTests
{
    private const string SharedManifest = "$REPO/packaging/artwork-manifest.txt";

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "packaging", "generate-manifest.py")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Repository packaging/generate-manifest.py not found");
    }

    private static string PackerScript() => File.ReadAllText(Path.Combine(RepositoryRoot(), "scripts", "pack-android-assets.sh"));

    /// <summary>The script without its '#' comments: only these lines are inputs.</summary>
    private static string PackerCode()
    {
        var lines = PackerScript().Split('\n')
            .Where(line => !line.TrimStart().StartsWith('#'));
        return string.Join('\n', lines);
    }

    [Fact]
    public void The_android_packer_reads_the_shared_artwork_manifest_and_no_other_list()
    {
        var code = PackerCode();

        // The one artwork input: the player bundles' manifest.
        Assert.Contains(SharedManifest, code);
        Assert.DoesNotContain("P498", code);
        Assert.DoesNotContain("docs/reports", code);

        // Every .txt/.json literal the script names is either that manifest, an
        // output name it only prints (Assets/connect.json ships committed), or
        // one of the two server catalogues it stages (not artwork lists).
        var literals = Regex.Matches(code, @"[A-Za-z0-9_./$\-]+\.(?:txt|json)")
            .Select(match => match.Value).Distinct().Order().ToArray();
        Assert.Equal(new[] { SharedManifest, "connect.json", "maps.txt", "ranks.txt" }, literals);

        // The shared manifest itself is real and still names the file the P1117
        // emulator run crashed on, plus the HUD gauge the log complained about.
        var manifest = File.ReadAllLines(Path.Combine(RepositoryRoot(), "packaging", "artwork-manifest.txt"));
        var entries = manifest.Where(line => line.Length > 0 && !line.StartsWith('#')).ToArray();
        Assert.True(entries.Length > 3_000, $"artwork-manifest.txt has only {entries.Length} entries");
        Assert.Contains("build.mdl", entries);
        Assert.Contains("thrustgauge2bmp.mdl", entries);
        Assert.Contains("fuelgauge2bmp.mdl", entries);

        // The packer honours the same rules the manifest needs: '#' lines are
        // not files, the corpus root comes from ALLEGIANCE_ARTWORK_PATH, and a
        // listed-but-absent file aborts the pack.
        Assert.Contains("ALLEGIANCE_ARTWORK_PATH", code);
        Assert.Contains("startswith(\"#\")", code);
        Assert.Contains("MISSING", code);
    }

    [SkippableFact]
    public void The_android_packer_stages_exactly_the_manifest_and_fails_on_a_missing_file()
    {
        string? bash = FindOnPath("bash");
        Skip.If(bash is null, "bash is not on PATH");
        Skip.If(FindOnPath("python3") is null, "python3 is not on PATH");

        var repo = Directory.CreateTempSubdirectory("p1119-pack-");
        try
        {
            Directory.CreateDirectory(Path.Combine(repo.FullName, "scripts"));
            File.WriteAllText(Path.Combine(repo.FullName, "scripts", "pack-android-assets.sh"), PackerScript());

            var assets = Path.Combine(repo.FullName, "src", "Allegiance.ClientCore.Android", "Assets");
            Directory.CreateDirectory(Path.Combine(assets, "artwork"));
            File.WriteAllText(Path.Combine(assets, "artwork", "stale.mdl"), "left by an older set");

            // The compiled-Content stage only needs somewhere to copy from.
            var content = Path.Combine(repo.FullName, "src", "Allegiance.ClientCore.MonoGame", "bin", "Debug", "net10.0", "Content");
            Directory.CreateDirectory(content);
            File.WriteAllText(Path.Combine(content, "Font.xnb"), "xnb");

            var artwork = Path.Combine(repo.FullName, "art");
            Directory.CreateDirectory(Path.Combine(artwork, "nested"));
            File.WriteAllText(Path.Combine(artwork, "AmmoGaugebmp.mdl"), "a");
            File.WriteAllText(Path.Combine(artwork, "nested", "poster.mdl"), "p");
            foreach (string name in new[] { "PCore001.igc", "maps.txt", "ranks.txt", "m2xspiderw.igc", "cap01.cvh" })
                File.WriteAllText(Path.Combine(artwork, name), name);

            // A manifest with a header, a blank line and a nested path.
            var manifest = Path.Combine(repo.FullName, "packaging", "artwork-manifest.txt");
            Directory.CreateDirectory(Path.Combine(repo.FullName, "packaging"));
            File.WriteAllText(manifest, "# header, not a file\nAmmoGaugebmp.mdl\n\nnested/poster.mdl\n");

            var (exit, output) = RunPacker(bash, repo.FullName, artwork);
            Assert.True(exit == 0, output);
            Assert.Equal(new[] { "AmmoGaugebmp.mdl", "nested/poster.mdl" }, StagedFiles(Path.Combine(assets, "artwork")));
            Assert.False(File.Exists(Path.Combine(assets, "artwork", "stale.mdl")), "a stale file from an older set stayed in the pack");
            Assert.True(File.Exists(Path.Combine(assets, "server", "PCore001.igc")));
            var version = File.ReadAllText(Path.Combine(assets, "server", "SERVER_ASSETS.version")).Trim();
            Assert.Matches("^[0-9a-f]{64}$", version);

            // One listed file absent: the pack fails and the previous tree stays.
            File.Delete(Path.Combine(artwork, "nested", "poster.mdl"));
            (exit, output) = RunPacker(bash, repo.FullName, artwork);
            Assert.NotEqual(0, exit);
            Assert.Contains("MISSING", output);
            Assert.Equal(new[] { "AmmoGaugebmp.mdl", "nested/poster.mdl" }, StagedFiles(Path.Combine(assets, "artwork")));
        }
        finally
        {
            repo.Delete(true);
        }
    }

    private static string[] StagedFiles(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Order().ToArray();

    private static (int ExitCode, string Output) RunPacker(string bash, string repo, string artworkRoot)
    {
        var start = new ProcessStartInfo(bash)
        {
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(repo, "scripts", "pack-android-assets.sh"));
        start.Environment["ALLEGIANCE_ARTWORK_PATH"] = artworkRoot;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(120_000), "pack-android-assets.sh timed out");
        return (process.ExitCode, output.GetAwaiter().GetResult() + errors.GetAwaiter().GetResult());
    }

    private static string? FindOnPath(string name)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (directory.Length == 0) continue;
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
