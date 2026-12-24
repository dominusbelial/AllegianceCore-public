using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Determinism;
using Allegiance.TestInfra;
using RsOracle.State;
using Xunit;

namespace Allegiance.Core.Tests.Determinism;

/// <summary>
/// RS-H04 — the state and output hash proof. Two fresh OS processes run the same
/// seeded, crowded 32-tick scenario plus a real join and a leave
/// (<see cref="StateHashScenario"/>, shared with the proof runner so the child and the
/// test never drift) and must produce identical <c>StateHash</c>/<c>OfferHash</c>
/// records — exact float bits, packet CRC included. Then the three sensitivity
/// controls: a single flipped float bit, a single changed offer byte and two swapped
/// equal-time events; and the recorder-off control, which must change neither the
/// published packets nor the canonical world digest.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Fast")]
[Trait("Requires", "Artwork")]
public sealed class RSH04StateHashTests
{
    // ── runner plumbing ─────────────────────────────────────────────────────

    private static string RunnerDll => Path.Combine(AppContext.BaseDirectory, "rs-oracle-state-hash-runner.dll");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string ScratchDirectory()
    {
        string dir = Path.Combine(RepoRoot(), ".scratch", "rs-h04-tests");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Run one fresh process and return its JSON digest document.</summary>
    private static JsonElement RunProcess(params string[] arguments)
    {
        string dir = ScratchDirectory();
        string tape = Path.Combine(dir, "tape-" + Guid.NewGuid().ToString("N") + ".alj");
        string output = Path.Combine(dir, "out-" + Guid.NewGuid().ToString("N") + ".json");
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = RepoRoot(),
        };
        psi.ArgumentList.Add(RunnerDll);
        psi.ArgumentList.Add("--tape");
        psi.ArgumentList.Add(tape);
        psi.ArgumentList.Add("--out");
        psi.ArgumentList.Add(output);
        foreach (string argument in arguments) psi.ArgumentList.Add(argument);
        psi.Environment["ALLEGIANCE_ARTWORK_PATH"] = TestArtRoot.Value;
        using var process = Process.Start(psi)!;
        // Read both pipes concurrently: the runner's JSON document is large, and reading
        // one stream to EOF before the other deadlocks on a full pipe buffer.
        var stderrTask = process.StandardError.ReadToEndAsync();
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        process.WaitForExit();
        string stderr = stderrTask.GetAwaiter().GetResult();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, $"runner failed ({process.ExitCode}): {stderr}");
        Assert.True(File.Exists(output), "runner wrote no JSON");
        var document = JsonDocument.Parse(File.ReadAllText(output)).RootElement.Clone();
        File.Delete(tape);
        File.Delete(output);
        Assert.False(string.IsNullOrEmpty(stdout));
        return document;
    }

    /// <summary>Run the shared scenario in this process (sensitivity controls).</summary>
    private static StateHashScenario.Result RunHere(StateHashScenario.Options options)
    {
        string tape = Path.Combine(ScratchDirectory(), "tape-" + Guid.NewGuid().ToString("N") + ".alj");
        try { return StateHashScenario.Run(options with { DrainPerTick = true }, tape); }
        finally { if (File.Exists(tape)) File.Delete(tape); }
    }

    private static string[] Records(JsonElement document) =>
        document.GetProperty("records").EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static (int Index, string Expected, string Actual) FirstDifference(
        IReadOnlyList<string> expected, IReadOnlyList<string> actual)
    {
        int count = Math.Min(expected.Count, actual.Count);
        for (int i = 0; i < count; i++)
            if (expected[i] != actual[i]) return (i, expected[i], actual[i]);
        return (count, count < expected.Count ? expected[count] : "(end)",
            count < actual.Count ? actual[count] : "(end)");
    }

    /// <summary>Parse "S &lt;tick&gt; &lt;phase&gt;/&lt;family&gt; &lt;digest&gt;" /
    /// "O &lt;tick&gt; &lt;peer&gt; &lt;phase&gt;/&lt;family&gt; &lt;digest&gt;".</summary>
    private static (string Kind, long Tick, uint Peer, string Stage) Parse(string record)
    {
        var parts = record.Split(' ');
        return parts[0] == "O"
            ? ("O", long.Parse(parts[1]), uint.Parse(parts[2]), parts[3])
            : ("S", long.Parse(parts[1]), 0, parts[2]);
    }

    // ── 1. two fresh OS processes, exact bits ───────────────────────────────

    [SkippableFact]
    public void Two_fresh_processes_produce_identical_state_offer_and_callback_hashes()
    {
        Require.Artwork();
        Assert.True(File.Exists(RunnerDll), $"proof runner not built next to the tests: {RunnerDll}");
        var first = RunProcess();
        var second = RunProcess();

        Assert.Equal(Records(first), Records(second));
        Assert.Equal(first.GetProperty("captureDigest").GetString(), second.GetProperty("captureDigest").GetString());
        Assert.Equal(first.GetProperty("worldDigest").GetString(), second.GetProperty("worldDigest").GetString());

        // Coverage: one callback record per tick, one offer record per (tick, recipient),
        // and a phase/family record set for every boundary of the tick.
        Assert.Equal(StateHashScenario.DefaultTicks, first.GetProperty("callbackRecords").GetInt32());
        Assert.Equal(StateHashScenario.DefaultTicks * StateHashScenario.Viewers,
            first.GetProperty("offerRecords").GetInt32());
        Assert.Equal(1, first.GetProperty("joinRecords").GetInt32());
        Assert.Equal(1, first.GetProperty("leaveRecords").GetInt32());
        var records = Records(first);
        Assert.Contains(records, r => Parse(r).Stage == "drain/ships");
        Assert.Contains(records, r => Parse(r).Stage == "rules/sides");
        Assert.Contains(records, r => Parse(r).Stage == "model/ordnance");
        Assert.Contains(records, r => Parse(r).Stage == "resolution/treasures");
        Assert.Contains(records, r => Parse(r).Stage == "visibility/ships");
        Assert.Contains(records, r => Parse(r).Stage == "encode/mission");
        Assert.Contains(records, r => Parse(r).Stage == "callbacks/whole");
        Assert.Contains(records, r => Parse(r).Stage == "offers/whole");
    }

    // ── 2. sensitivity: one flipped float bit ───────────────────────────────

    [SkippableFact]
    public void Flipped_ship_float_bit_names_phase_family_and_tick()
    {
        Require.Artwork();
        var baseline = RunHere(new StateHashScenario.Options());
        var perturbed = RunHere(new StateHashScenario.Options { PerturbPositionTick = 12 });

        var (index, expected, actual) = FirstDifference(baseline.HashRecords, perturbed.HashRecords);
        Assert.True(index >= 0 && expected != actual, "a one-ULP position change produced no divergent record");
        var (kind, tick, _, stage) = Parse(expected);
        Assert.Equal("S", kind);
        Assert.Equal(13, tick);                 // the tick the perturbed position then ticks in
        Assert.Equal("drain/whole", stage);     // the whole-world summary comes first ...
        var (_, nextTick, _, nextStage) = Parse(perturbed.HashRecords[index + 1]);
        Assert.Equal(13, nextTick);
        // ... and the next record names the family: ships.
        Assert.Equal("drain/ships", nextStage);
                // Every earlier record (all 32 ticks' worth is not needed: the first 12 ticks)
        // is byte-identical: the divergence is the perturbed tick and nothing before it.
        Assert.Equal(baseline.HashRecords.Take(index), perturbed.HashRecords.Take(index));
    }

    // ── 3. sensitivity: one changed offer byte ──────────────────────────────

    [SkippableFact]
    public void Changed_offer_byte_names_recipient_and_tick()
    {
        Require.Artwork();
        var baseline = RunHere(new StateHashScenario.Options());
        var perturbed = RunHere(new StateHashScenario.Options { PerturbOffer = (13, 700, 30) });

        var (index, expected, actual) = FirstDifference(baseline.HashRecords, perturbed.HashRecords);
        Assert.True(index >= 0 && expected != actual, "a changed offer byte produced no divergent record");
        var (kind, tick, peer, stage) = Parse(expected);
        Assert.Equal("O", kind);
        Assert.Equal(13, tick);
        Assert.Equal(700u, peer);               // the recipient whose packet was changed
        Assert.Equal("offers/whole", stage);
        // Exactly one record differs: no state record is affected by a digest-only byte.
        Assert.Equal(1, Enumerable.Range(0, baseline.HashRecords.Count)
            .Count(i => baseline.HashRecords[i] != perturbed.HashRecords[i]));
        Assert.Equal(baseline.CaptureDigest, perturbed.CaptureDigest);   // nothing transmitted changed
    }

    // ── 4. sensitivity: two swapped equal-time events ───────────────────────

    [SkippableFact]
    public void Swapped_equal_time_events_name_the_callback_subsystem()
    {
        Require.Artwork();
        var straight = RunHere(new StateHashScenario.Options { Tie = (12, false) });
        var reversed = RunHere(new StateHashScenario.Options { Tie = (12, true) });

        var (index, expected, actual) = FirstDifference(straight.HashRecords, reversed.HashRecords);
        Assert.True(index >= 0 && expected != actual, "a tie swap produced no divergent record");
        var (kind, tick, _, stage) = Parse(expected);
        Assert.Equal("S", kind);
        Assert.Equal(13, tick);
        Assert.Equal("callbacks/whole", stage);   // the ordered handler sequence names the subsystem
        Assert.Equal(1, Enumerable.Range(0, straight.HashRecords.Count)
            .Count(i => straight.HashRecords[i] != reversed.HashRecords[i]));
        // The identical PING frames change no authoritative state: the world is equal.
        Assert.Equal(straight.CaptureDigest, reversed.CaptureDigest);
        Assert.Equal(straight.WorldDigest, reversed.WorldDigest);
    }

    // ── 5. recorder off: one null test per hook, zero allocations ───────────

    [SkippableFact]
    public void Recorder_off_hooks_allocate_nothing()
    {
        Require.Artwork();
        using var server = new Allegiance.Server.Server { SpawnInitialMinersAtBoot = false };
        server.Boot(StateHashScenario.Config());
        Assert.Null(server.TestJournal);              // no opt-in journal -> no recorder
        Assert.Equal(0, server.TestHashHookAllocation());
    }

    // ── 6. recorder off changes nothing ─────────────────────────────────────

    [SkippableFact]
    public void Recorder_off_produces_the_same_packets_and_state()
    {
        Require.Artwork();
        var recording = RunHere(new StateHashScenario.Options());
        var quiet = RunHere(new StateHashScenario.Options { Journal = false });

        Assert.Empty(quiet.HashRecords);
        Assert.Equal(0, quiet.TapeBytes);
        // Same published bytes (packet CRC included) and the same canonical world.
        Assert.Equal(recording.CaptureDigest, quiet.CaptureDigest);
        Assert.Equal(recording.WorldDigest, quiet.WorldDigest);
    }
}
