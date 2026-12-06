using System.Diagnostics;
using System.Text.Json;
using Allegiance.TestInfra;
using Xunit;

namespace Allegiance.Core.Tests.Determinism;

/// <summary>
/// RS-H05b — the config-boot differential mode: a recording boots the real
/// <c>server.json</c> (config + seed) with real clients on the real transport and writes
/// the sidecar that pins the config bytes, seed and build; a replay boots the same config
/// without a listener and injects only the taped inputs. These tests cover the mode's two
/// acceptance rules: two fresh replay processes agree over the whole tape, and a replay
/// refuses a tape whose config, seed or sidecar does not match.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class RSH05bConfigBootTests
{
    private static string RunnerDll => Path.Combine(AppContext.BaseDirectory, "rs-oracle-runner.dll");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string ConfigPath => Path.Combine(RepoRoot(), "tools", "rs-oracle", "runner", "v1", "tie.json");

    private static string Scratch(string name)
    {
        string dir = Path.Combine(RepoRoot(), ".scratch", "rs-h05b-tests", name);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private sealed record RunResult(int ExitCode, string Stdout, string Stderr);

    private static RunResult Run(params string[] arguments)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = RepoRoot(),
        };
        psi.ArgumentList.Add(RunnerDll);
        foreach (string argument in arguments) psi.ArgumentList.Add(argument);
        psi.Environment["ALLEGIANCE_ARTWORK_PATH"] = TestArtRoot.Value;
        using var process = Process.Start(psi)!;
        var stderr = process.StandardError.ReadToEndAsync();
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new RunResult(process.ExitCode, stdout, stderr.GetAwaiter().GetResult());
    }

    private static string Record(string dir, int ticks)
    {
        Assert.True(File.Exists(RunnerDll), $"replay runner not built next to the tests: {RunnerDll}");
        string tape = Path.Combine(dir, "tape.alj");
        var record = Run("record", "--config", ConfigPath, "--seed", "74001", "--script", "tie",
            "--tape", tape, "--ticks", ticks.ToString());
        Assert.True(record.ExitCode == 0 && File.Exists(tape), $"record failed: {record.Stderr}");
        Assert.Contains("RECORDED", record.Stdout);
        Assert.True(File.Exists(Path.ChangeExtension(tape, ".json")), "the config tape has no sidecar");
        return tape;
    }

    [SkippableFact]
    public void Config_boot_record_and_two_fresh_replays_agree_over_the_whole_tape()
    {
        Require.Artwork();
        string dir = Scratch("rsh05b-config");
        string tape = Record(dir, 150);
        var sidecar = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(tape, ".json"))).RootElement;
        Assert.Equal(150, sidecar.GetProperty("ticks").GetInt32());
        Assert.Equal(74001, sidecar.GetProperty("seed").GetInt32());
        Assert.Equal(64, sidecar.GetProperty("configSha256").GetString()!.Length);
        Assert.Contains("TieCollisions", sidecar.GetProperty("script").GetString());

        string work = Path.Combine(dir, "drive");
        var drive = Run("drive", "--config", ConfigPath, "--seed", "74001", "--tape", tape,
            "--workdir", work, "--checkpoint-every", "10");
        Assert.True(drive.ExitCode == 0, $"drive failed ({drive.ExitCode}): {drive.Stderr}");
        var result = JsonDocument.Parse(drive.Stdout.Trim().Split('\n')[^1]).RootElement;
        Assert.Equal(JsonValueKind.Null, result.GetProperty("divergence").ValueKind);
        Assert.Equal(150, result.GetProperty("ticksCompared").GetInt32());
        Assert.Equal(150, result.GetProperty("lastCommonTick").GetInt64());
    }

    [SkippableFact]
    public void Config_boot_replay_refuses_a_foreign_config_seed_or_missing_sidecar()
    {
        Require.Artwork();
        string dir = Scratch("rsh05b-mismatch");
        string tape = Record(dir, 25);

        // (a) the config FILE changed (same seed): the recorded SHA-256 no longer matches.
        string changed = Path.Combine(dir, "changed.json");
        File.WriteAllText(changed, File.ReadAllText(ConfigPath).Replace("\"updatesPerSecond\": 20", "\"updatesPerSecond\": 21"));
        var byConfig = Run("drive", "--config", changed, "--seed", "74001", "--tape", tape,
            "--workdir", Path.Combine(dir, "drive-config"));
        Assert.Equal(3, byConfig.ExitCode);
        Assert.Contains("CONFIG-MISMATCH", byConfig.Stderr);
        Assert.Contains("config bytes differ", byConfig.Stderr);

        // (b) the same config bytes, another seed.
        var bySeed = Run("drive", "--config", ConfigPath, "--seed", "74002", "--tape", tape,
            "--workdir", Path.Combine(dir, "drive-seed"));
        Assert.Equal(3, bySeed.ExitCode);
        Assert.Contains("CONFIG-MISMATCH", bySeed.Stderr);
        Assert.Contains("seed 74002 differs", bySeed.Stderr);

        // (c) the sidecar is gone: without it there is nothing to check the tape against.
        string sidecar = Path.ChangeExtension(tape, ".json");
        File.Delete(sidecar);
        var byMissing = Run("drive", "--config", ConfigPath, "--seed", "74001", "--tape", tape,
            "--workdir", Path.Combine(dir, "drive-sidecar"));
        Assert.Equal(3, byMissing.ExitCode);
        Assert.Contains("needs the tape sidecar", byMissing.Stderr);
    }
}
