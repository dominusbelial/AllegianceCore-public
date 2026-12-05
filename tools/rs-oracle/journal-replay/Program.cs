// RS-H02 — CLI for the C# tick-input journal. `verify` replays the tape through
// the real admission/drain code and reports the first disagreement; `dump` prints
// the segment structure; `record` builds a synthetic P1101-shaped tape through a
// real ServerHost (no server, no socket); `bench` measures recorder off vs on.
// See tools/rs-oracle/journal/README.md.
using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Transport;
using Allegiance.Server;
using RsOracle.Journal;

if (args.Length < 2 || args[0] is "-h" or "--help")
{
    Console.WriteLine("usage: journal-replay verify|dump <tape> [--json]");
    Console.WriteLine("       journal-replay record <tape> [--decouple true|false]");
    Console.WriteLine("       journal-replay bench [--peers N] [--ticks N] [--tape <path>]");
    return 2;
}

string command = args[0];
string path = args[1];
bool json = Array.IndexOf(args, "--json") >= 0;
bool ArgBool(string name, bool fallback)
    => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] is "1" or "true" : fallback;
int ArgInt(string name, int fallback)
    => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int v)
        ? v : fallback;

if (command == "record")
{
    string output = args[1];
    bool decouple = ArgBool("--decouple", true);
    var bytes = SyntheticTape.Record(decouple);
    File.WriteAllBytes(output, bytes);
    var written = JournalFile.Parse(bytes);
    Console.WriteLine($"recorded {bytes.Length} bytes, {written.Records} records, " +
        $"{written.Arrivals.Count} arrivals, {written.Segments.Count} segments, decouple={decouple} -> {output}");
    var check = DrainReplay.Verify(written);
    Console.WriteLine(check.Ok
        ? "self-check replay OK"
        : $"self-check replay FAILED: {check.First}");
    return check.Ok ? 0 : 1;
}

if (command == "bench")
{
    int peers = ArgInt("--peers", 64);
    int ticks = ArgInt("--ticks", 200);
    string? tape = Array.IndexOf(args, "--tape") is var t and >= 0 && t + 1 < args.Length ? args[t + 1] : null;
    var row = Bench.Run(peers, ticks, tape);
    Console.WriteLine(JsonSerializer.Serialize(row, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}

JournalFile journal;
try
{
    journal = JournalFile.ReadFile(path);
}
catch (JournalFormatException e)
{
    Console.Error.WriteLine($"journal-replay: format error: {e.Message}");
    return 3;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"journal-replay: cannot read '{path}': {e.Message}");
    return 3;
}

switch (command)
{
    case "dump":
    {
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                format = journal.Header.FormatVersion,
                oracle = journal.Header.OracleSha,
                decouple = journal.Header.Decouple,
                config_digest = Convert.ToHexString(journal.Header.ConfigDigest),
                records = journal.Records,
                arrivals = journal.Arrivals.Count,
                refused = journal.Refusals.Count,
                extensions = journal.ExtensionRecords,
                truncated = journal.Truncated,
                segments = journal.Segments.Select(s => new
                {
                    tick = s.Begin.Tick,
                    snapshot = s.Begin.Snapshot,
                    budget = s.Begin.Budget,
                    fair_share = s.Begin.FairShare,
                    selected = s.Drain?.Selected.Count ?? 0,
                    lanes = s.Drain?.Lanes.Count ?? 0,
                    deferred = s.End?.Deferred ?? 0,
                    empty = s.End?.Empty ?? false,
                }),
            }));
        }
        else
        {
            Console.WriteLine($"tape v{journal.Header.FormatVersion} oracle={journal.Header.OracleSha} " +
                $"decouple={journal.Header.Decouple} digest={Convert.ToHexString(journal.Header.ConfigDigest)}");
            Console.WriteLine($"records={journal.Records} arrivals={journal.Arrivals.Count} " +
                $"refused={journal.Refusals.Count} extensions={journal.ExtensionRecords} truncated={journal.Truncated}");
            foreach (var segment in journal.Segments)
                Console.WriteLine($"  tick {segment.Begin.Tick,5} snapshot={segment.Begin.Snapshot,5} " +
                    $"budget={segment.Begin.Budget} share={segment.Begin.FairShare} " +
                    $"selected={segment.Drain?.Selected.Count ?? 0,5} lanes={segment.Drain?.Lanes.Count ?? 0,3} " +
                    $"deferred={segment.End?.Deferred ?? 0,5} empty={(segment.End?.Empty ?? false ? 1 : 0)}");
        }
        return 0;
    }
    case "verify":
    {
        var result = DrainReplay.Verify(journal);
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = result.Ok,
                first = result.First is null ? null : new
                {
                    tick = result.First.Tick,
                    field = result.First.Field,
                    expected = result.First.Expected,
                    actual = result.First.Actual,
                },
                segments = result.Segments,
                arrivals = result.ArrivalsFed,
                selected_checks = result.SelectedChecks,
                carry_checks = result.CarryChecks,
                charge_checks = result.ChargeChecks,
                refusal_checks = result.RefusalChecks,
                empty_drains = result.EmptyDrains,
                oracles_match = result.OraclesMatch,
            }));
        }
        else
        {
            Console.WriteLine($"segments={result.Segments} arrivals={result.ArrivalsFed} " +
                $"selected={result.SelectedChecks} carry={result.CarryChecks} charges={result.ChargeChecks} " +
                $"refused={result.RefusalChecks} emptyDrains={result.EmptyDrains} " +
                $"oraclesMatch={result.OraclesMatch}");
            Console.WriteLine(result.Ok ? "replay OK: selected stream, charges and carry-over match the tape"
                                        : $"replay FAILED: {result.First}");
        }
        return result.Ok ? 0 : 1;
    }
    default:
        Console.WriteLine("usage: journal-replay verify|dump <tape> [--json]");
        return 2;
}

/// <summary>A P1101-shaped synthetic tape: three peers (TCP/UDP/WS), the four
/// captured frame bodies each, budget 4 / share 2 so work is carried across
/// ticks, arrivals between ticks, leaves, and an explicit empty final drain.</summary>
internal static class SyntheticTape
{
    private static readonly string[] Captured =
    [
        "10002300010000000000000000000000589BC3DF",
        "10002300020000000000000000000000A8495DA8",
        "10002300030000000000000000000000C705F833",
        "1000230004000000000000000000000048EC6047",
    ];

    internal static byte[] Record(bool decouple)
    {
        long budget = ServerHost.DrainBudgetEvents;
        int share = ServerHost.DrainFairShareEvents;
        ServerHost.DrainBudgetEvents = 4;
        ServerHost.DrainFairShareEvents = 2;
        var sink = new MemoryStream();
        var journal = new InboundJournal(sink, InboundJournal.BuildVersion,
            InboundJournal.Digest(ServerHost.JournalConfig(decouple)), decouple,
            bufferBytes: 4096, maxBytes: 1 << 20);
        var host = new ServerHost
        {
            ReceiveDecouple = decouple,
            Journal = journal,
            PeerOriginProbe = id => id.Value switch
            {
                1 => PeerOrigin.Tcp("10.0.0.1:6073"),
                2 => PeerOrigin.Udp("10.0.0.2:6073"),
                _ => PeerOrigin.Ws("fd00::3"),
            },
        };
        ITransportSite site = host;
        try
        {
            foreach (uint id in new uint[] { 3, 1, 2 })
            {
                site.OnPeerJoined(new(id), $"P{id}");
                foreach (string hex in Captured)
                {
                    byte[] body = Convert.FromHexString(hex);
                    if (id == 2) site.OnReceive(new(id), body);
                    else site.OnReceiveOwned(new(id), body);
                }
            }
            host.Drain(static _ => { });          // budget 4 / share 2 → carry-over
            site.OnReceiveOwned(new(1), Convert.FromHexString(Captured[0]));
            site.OnReceive(new(2), Convert.FromHexString(Captured[1]));
            for (int guard = 0; guard < 32 && host.Drain(static _ => { }) != 0; guard++) { }
            foreach (uint id in new uint[] { 3, 1, 2 }) site.OnPeerLeft(new(id));
            for (int guard = 0; guard < 32 && host.Drain(static _ => { }) != 0; guard++) { }
            host.Drain(static _ => { });          // the empty final drain
            journal.Flush();
            return sink.ToArray();
        }
        finally
        {
            journal.Dispose();
            ServerHost.DrainBudgetEvents = budget;
            ServerHost.DrainFairShareEvents = share;
        }
    }
}

/// <summary>Recorder off vs on over the same synthetic admission/drain load:
/// one owned frame per peer per tick, every lane serviced every tick.</summary>
internal static class Bench
{
    private static readonly byte[] Body = Convert.FromHexString("10002300010000000000000000000000589BC3DF");

    private readonly record struct Row(long Allocated, long AdmissionBytes, long DrainBytes,
        double Milliseconds, double AdmissionMilliseconds, double DrainMilliseconds);

    internal static object Run(int peers, int ticks, string? tapePath)
    {
        var off = Measure(peers, ticks, null);
        var sink = tapePath is null ? new MemoryStream() : null;
        var journal = new InboundJournal(
            (Stream?)sink ?? new FileStream(tapePath!, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16),
            InboundJournal.BuildVersion, InboundJournal.Digest(ServerHost.JournalConfig(false)), false);
        try
        {
            var on = Measure(peers, ticks, journal);
            return new
            {
                peers,
                ticks,
                packets = peers * ticks,
                off = Project(off, ticks, peers),
                on = new
                {
                    allocated_bytes = on.Allocated,
                    admission_bytes = on.AdmissionBytes,
                    drain_bytes = on.DrainBytes,
                    bytes_per_tick = on.Allocated / (double)ticks,
                    bytes_per_packet = on.Allocated / (double)(peers * ticks),
                    elapsed_ms = on.Milliseconds,
                    admission_ms = on.AdmissionMilliseconds,
                    drain_ms = on.DrainMilliseconds,
                    journal_bytes = journal.BytesFlushed,
                    journal_records = journal.RecordsWritten,
                    journal_bytes_per_tick = journal.BytesFlushed / (double)ticks,
                },
                environment = new
                {
                    runtime = Environment.Version.ToString(),
                    cpu_count = Environment.ProcessorCount,
                },
            };
        }
        finally
        {
            journal.Dispose();
            sink?.Dispose();
        }
    }

    private static object Project(Row row, int ticks, int peers) => new
    {
        allocated_bytes = row.Allocated,
        admission_bytes = row.AdmissionBytes,
        drain_bytes = row.DrainBytes,
        bytes_per_tick = row.Allocated / (double)ticks,
        bytes_per_packet = row.Allocated / (double)(peers * ticks),
        elapsed_ms = row.Milliseconds,
        admission_ms = row.AdmissionMilliseconds,
        drain_ms = row.DrainMilliseconds,
    };

    private static Row Measure(int peers, int ticks, InboundJournal? journal)
    {
        var host = new ServerHost { Journal = journal };
        ITransportSite site = host;
        for (uint id = 1; id <= peers; id++) site.OnPeerJoined(new(id), $"P{id}");
        host.Drain(static _ => { });

        long admission = 0, drain = 0;
        double admitMs = 0, drainMs = 0;
        var total = Stopwatch.StartNew();
        for (int tick = 0; tick < ticks; tick++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            long stamp = Stopwatch.GetTimestamp();
            for (uint id = 1; id <= peers; id++) site.OnReceiveOwned(new(id), Body);
            admitMs += Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
            admission += GC.GetAllocatedBytesForCurrentThread() - start;

            start = GC.GetAllocatedBytesForCurrentThread();
            stamp = Stopwatch.GetTimestamp();
            host.Drain(static _ => { });
            drainMs += Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
            drain += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        total.Stop();
        return new Row(admission + drain, admission, drain, total.Elapsed.TotalMilliseconds, admitMs, drainMs);
    }
}
