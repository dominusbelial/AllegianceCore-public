using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.TestInfra;
using RsOracle.Journal;
using Xunit;

namespace Allegiance.Core.Tests.Determinism;

/// <summary>
/// RS-H05 — the differential replay driver proof. One record run writes the tape;
/// two fresh OS processes then replay it and are stepped one logical tick at a time.
/// The tests cover: C#↔C# no divergence for 500 ticks with joins/leaves; the three
/// controlled mismatches (skipped RNG draw, flipped float bit, changed offer byte)
/// each localized to the expected tick/stage/field; the late-ready and lost-HTTP
/// tapes reproducing identically; and prefix reduction shrinking a seeded divergence
/// while still reproducing it.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Requires", "Artwork")]
public sealed class RSH05ReplayTests
{
    private static string RunnerDll => Path.Combine(AppContext.BaseDirectory, "rs-oracle-runner.dll");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string Scratch(string name)
    {
        string dir = Path.Combine(RepoRoot(), ".scratch", "rs-h05-tests", name);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string ManifestText(int ticks) =>
        $"{{\"seed\":24301,\"ships\":16,\"viewers\":4,\"ticks\":{ticks},\"map\":\"XXV_simple.igc\",\"teams\":2}}";

    private sealed record RunResult(int ExitCode, string Stdout, string Stderr);

    /// <summary>Run the runner with the artwork root in the environment, from the repo root.</summary>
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

    /// <summary>Record a tape of <paramref name="ticks"/> ticks in <paramref name="dir"/>.</summary>
    private static string Record(string dir, int ticks)
    {
        Assert.True(File.Exists(RunnerDll), $"replay runner not built next to the tests: {RunnerDll}");
        string manifest = Path.Combine(dir, "manifest.json");
        string tape = Path.Combine(dir, "tape.alj");
        File.WriteAllText(manifest, ManifestText(ticks));
        var record = Run("record", "--manifest", manifest, "--tape", tape);
        Assert.True(record.ExitCode == 0 && File.Exists(tape), $"record failed: {record.Stderr}");
        Assert.Contains("RECORDED", record.Stdout);
        return tape;
    }

    private static JsonElement Drive(string dir, string tape, int ticks, params string[] extra)
    {
        string manifest = Path.Combine(dir, "manifest.json");
        string work = Path.Combine(dir, "drive");
        Directory.CreateDirectory(work);
        return DriveWith(manifest, tape, work, extra);
    }

    private static JsonElement DriveWith(string manifest, string tape, string work, params string[] extra)
    {
        Directory.CreateDirectory(work);
        var args = new List<string> { "drive", "--manifest", manifest, "--tape", tape, "--workdir", work, "--checkpoint-every", "10" };
        args.AddRange(extra);
        var drive = Run([.. args]);
        Assert.True(drive.ExitCode == 0, $"drive failed ({drive.ExitCode}): {drive.Stderr}");
        return JsonDocument.Parse(drive.Stdout.Trim().Split('\n')[^1]).RootElement.Clone();
    }

    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Two_fresh_processes_match_for_500_ticks_with_joins_and_leaves()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-500");
        string tape = Record(dir, 500);

        // The tape carries the inputs the driver replays: a mid-run join and leave,
        // the console commands, the lost HTTP reply, the cancellation, the timer
        // fires and the late predecode-ready.
        var journal = JournalFile.ReadFile(tape);
        Assert.Equal(1, journal.Arrivals.Count(a => a.Kind == 1));
        Assert.Equal(1, journal.Arrivals.Count(a => a.Kind == 2));
        Assert.Equal(2, journal.Consoles.Count);
        Assert.Equal(500, journal.Timers.Count);
        Assert.Single(journal.LateReady);
        Assert.Contains(journal.Http, h => h.Outcome == 1);   // lost reply
        Assert.Contains(journal.Http, h => h.Outcome == 2);   // cancelled request

        var result = Drive(dir, tape, 500);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("divergence").ValueKind);
        Assert.Equal(500, result.GetProperty("ticksCompared").GetInt32());
        Assert.Equal(500, result.GetProperty("lastCommonTick").GetInt64());
    }

    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Flipped_float_bit_names_tick_stage_and_field()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-flip");
        string tape = Record(dir, 20);
        var result = Drive(dir, tape, 20, "--flip-pose", "10");

        var divergence = result.GetProperty("divergence");
        Assert.NotEqual(JsonValueKind.Null, divergence.ValueKind);
        Assert.Equal(10, divergence.GetProperty("tick").GetInt64());
        Assert.StartsWith("state[", divergence.GetProperty("component").GetString());
        Assert.Equal("drain/whole", divergence.GetProperty("stage").GetString());

        string diff = File.ReadAllText(Path.Combine(dir, "drive", "diff.txt"));
        Assert.Contains("ship.position", diff);
        // Exactly one labelled canonical span differs between the two sides: the pose
        // of the perturbed ship. (The dump is taken at stop time, after the tick, so
        // the one-ULP flip has propagated through that tick's movement; the field is
        // still the only one that differs.)
        string dumpDir = Path.Combine(dir, "drive");
        var leftDump = File.ReadAllLines(Path.Combine(dumpDir, "A-t10-s16.dump")).Where(l => !l.StartsWith('#')).ToArray();
        var rightDump = File.ReadAllLines(Path.Combine(dumpDir, "B-t10-s16.dump")).Where(l => !l.StartsWith('#')).ToArray();
        Assert.Equal(leftDump.Length, rightDump.Length);
        int differing = 0;
        string differingSpan = "";
        for (int i = 0; i < leftDump.Length; i++)
            if (leftDump[i] != rightDump[i]) { differing++; differingSpan = leftDump[i].Split('\t')[0]; }
        Assert.Equal(1, differing);
        Assert.Equal("ship.position", differingSpan);

    }

    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Changed_offer_byte_names_recipient_tick_offset_and_fmid()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-offer");
        string tape = Record(dir, 20);
        var result = Drive(dir, tape, 20, "--perturb-offer", "10:700:30");

        var divergence = result.GetProperty("divergence");
        Assert.NotEqual(JsonValueKind.Null, divergence.ValueKind);
        Assert.Equal(10, divergence.GetProperty("tick").GetInt64());
        Assert.Equal(700u, divergence.GetProperty("peer").GetUInt32());
        Assert.StartsWith("offers[", divergence.GetProperty("component").GetString());

        var artifact = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "drive", "divergence.json"))).RootElement;
        Assert.Equal(30, artifact.GetProperty("offset").GetInt32());
        int fmid = artifact.GetProperty("fmid").GetInt32();
        Assert.True(fmid > 0, "the offer drill-down must decode the message id at the differing byte");
        Assert.Contains("FMID " + fmid, File.ReadAllText(Path.Combine(dir, "drive", "diff.txt")));
    }

    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Skipped_draw_fails_at_its_caller_tick_stream_site_and_ordinal()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-skip");
        string tape = Record(dir, 20);
        var result = Drive(dir, tape, 20, "--skip-draw", "10:1:9");

        var divergence = result.GetProperty("divergence");
        Assert.NotEqual(JsonValueKind.Null, divergence.ValueKind);
        Assert.Equal(10, divergence.GetProperty("tick").GetInt64());
        Assert.Equal("rng.draw", divergence.GetProperty("component").GetString());
        Assert.Equal(1, divergence.GetProperty("rngStream").GetInt32());
        Assert.Equal(15, divergence.GetProperty("rngSite").GetInt32());   // TapeSites.ShipChatter
        Assert.Equal(9, divergence.GetProperty("rngOrdinal").GetInt64());
    }

    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Late_ready_and_lost_http_tape_reproduces_identically()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-externals");
        string tape = Record(dir, 40);

        var journal = JournalFile.ReadFile(tape);
        var late = Assert.Single(journal.LateReady);
        Assert.Equal(25uL, late.Tick);
        Assert.Equal(703u, late.Peer);
        Assert.Contains(journal.Http, h => h.Outcome == 1 && h.Tick == 10);
        Assert.Contains(journal.Http, h => h.Outcome == 2 && h.Tick == 30);

        var result = Drive(dir, tape, 40);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("divergence").ValueKind);
        Assert.Equal(40, result.GetProperty("ticksCompared").GetInt32());
    }

    /// <summary>Recorder/seams off: the RS-H05 seams are inert, allocate nothing and
    /// change no packet/state path (the RS-H04 on/off pattern).</summary>
    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Seams_off_allocate_nothing()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
        server.Boot(new Allegiance.Server.ServerConfig
        {
            ArtPath = Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.Artwork),
            StaticCore = "PCore001.igc",
            Port = 0,
            UpdatesPerSecond = 20,
            BenchmarkSeed = 24301,
            Games =
            [
                new()
                {
                    Name = "RS-H05 seams",
                    Map = "XXV_simple.igc",
                    Teams = 2,
                    CivIds = [1, 3],
                    CivSeed = 24301,
                    SideNames = ["Alpha", "Bravo"],
                },
            ],
        });
        Assert.Null(server.TestJournal);                 // no opt-in recorder
        Assert.False(server.TestSkipDrain);              // selected-only is off
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++)
            {
                server.TestWriteWriterProgress(1, 2, 3, false);
                server.TestWriteCompletionBarrier(1);
                server.TestWriteTimerFire(1, 2);
                server.TestWriteCancellation(1, 1);
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
    }

    /// <summary>Bisect: a divergence past the last checkpoint interval is narrowed by
    /// replaying a fresh pair from boot to each midpoint.</summary>
    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Bisect_replays_from_boot_and_confirms_the_first_divergent_tick()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-bisect");
        string tape = Record(dir, 30);
        var result = Drive(dir, tape, 30, "--flip-pose", "25");
        var divergence = result.GetProperty("divergence");
        Assert.Equal(25, divergence.GetProperty("tick").GetInt64());
        Assert.Contains("bisect confirmed first divergent tick 25", divergence.GetProperty("message").GetString());
    }

    /// <summary>Item 3 — the other side of the drain: the recorded selection is applied
    /// directly (no queue, no scheduler) and only the simulated state/offers are
    /// compared, so a sim divergence cannot hide behind admission.</summary>
    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Selected_event_only_replay_isolates_the_simulation()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-selected");
        string tape = Record(dir, 30);
        var result = Drive(dir, tape, 30, "--selected-only");
        Assert.Equal(JsonValueKind.Null, result.GetProperty("divergence").ValueKind);
        Assert.Equal(30, result.GetProperty("ticksCompared").GetInt32());
    }

    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Prefix_reduction_shrinks_a_seeded_divergence_and_it_still_reproduces()
    {
        Require.Artwork();
        string dir = Scratch("rs-h05-reduce");
        string tape = Record(dir, 20);
        string work = Path.Combine(dir, "reduce");
        Directory.CreateDirectory(work);
        var reduction = Run("reduce", "--manifest", Path.Combine(dir, "manifest.json"), "--tape", tape,
            "--workdir", work, "--perturb-offer", "10:700:30");
        Assert.True(reduction.ExitCode == 0, $"reduce failed: {reduction.Stderr}");
        var json = JsonDocument.Parse(reduction.Stdout.Trim().Split('\n')[^1]).RootElement;
        int before = json.GetProperty("recordsBefore").GetInt32();
        int after = json.GetProperty("recordsAfter").GetInt32();
        Assert.True(after < before, $"prefix reduction removed no records ({before} -> {after})");
        Assert.True(json.GetProperty("droppedConsoles").GetArrayLength() > 0);
        Assert.True(json.GetProperty("truncated").GetBoolean());

        // The minimized tape still reproduces the same offer divergence at the same tick.
        string minimized = json.GetProperty("tape").GetString()!;
        Assert.True(File.Exists(minimized));
        string minManifest = Path.Combine(work, "manifest.min.json");
        Assert.True(File.Exists(minManifest), "the reduction truncated the manifest but wrote no manifest.min.json");
        var again = DriveWith(minManifest, minimized, Path.Combine(dir, "drive-min"), "--perturb-offer", "10:700:30");
        var divergence = again.GetProperty("divergence");
        Assert.Equal(10, divergence.GetProperty("tick").GetInt64());
        Assert.Equal(700u, divergence.GetProperty("peer").GetUInt32());
    }
}
