using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Determinism;
using Allegiance.Server;
using RsOracle.Journal;

namespace RsOracle.Runner;

/// <summary>
/// RS-H05 — the playback source the replay child gives <see cref="PlaybackRandom"/>.
/// It serves the recorded draws per stream in tape order, logs every served record
/// against the tick it was consumed in (the tick's RNG span) and can drop one
/// recorded draw on request, which is the controlled "skipped RNG draw" mismatch:
/// the caller then asks for ordinal N and receives N+1, so the failure names the
/// stream, site and ordinal at the exact draw.
/// </summary>
public sealed class RunnerPlayback : IDrawSource
{
    private readonly Dictionary<ushort, List<RngDrawRecord>> _byStream = new();
    private readonly Dictionary<ushort, int> _cursor = new();

    public RunnerPlayback(JournalFile tape)
    {
        foreach (var draw in tape.Draws)
        {
            if (!_byStream.TryGetValue(draw.Stream, out var list)) _byStream[draw.Stream] = list = [];
            list.Add(draw);
        }
    }

    /// <summary>The tick the current STEP is advancing; every served record is logged
    /// against it.</summary>
    public long CurrentTick { get; set; }

    /// <summary>When set, the next request for this stream drops the recorded draw at
    /// <see cref="SkipOrdinal"/> instead of serving it (a controlled mismatch).</summary>
    public ushort? SkipStream { get; set; }
    public long SkipOrdinal { get; set; } = -1;

    public List<(RngDrawRecord Record, long Tick)> Served { get; } = [];

    public int Cursor(ushort stream) => _cursor.TryGetValue(stream, out int c) ? c : 0;

    public RngDrawRecord Next(ushort stream)
    {
        if (!_byStream.TryGetValue(stream, out var list) || Cursor(stream) >= list.Count)
            throw new TapeDivergenceException(
                $"RngDraw missing at stream {stream}: the tape has {Count(stream)} draws, the caller asked for one more",
                stream, 0, Cursor(stream), "end of stream", "one more draw");
        int index = Cursor(stream);
        // A skip whose ordinal was already served can never fire; failing here keeps a
        // negative control from passing silently (the ordinal is absolute on the tape).
        if (SkipStream == stream && list[index].Ordinal > SkipOrdinal)
            throw new ArgumentException(
                $"--skip-draw ordinal {SkipOrdinal} on stream {stream} was already served before its tick " +
                $"(next recorded ordinal is {list[index].Ordinal}); the ordinal is absolute on the tape");
        if (SkipStream == stream && list[index].Ordinal == SkipOrdinal)
        {
            index++;   // the injected skip: this draw never reaches the caller
            SkipStream = null;   // one-shot
            if (index >= list.Count)
                throw new TapeDivergenceException(
                    $"RngDraw missing at stream {stream}: the skipped ordinal {SkipOrdinal} was the last recorded draw",
                    stream, list[^1].Site, SkipOrdinal, "skipped", "one more draw");
        }
        var record = list[index];
        _cursor[stream] = index + 1;
        Served.Add((record, CurrentTick));
        return record;
    }

    public int Count(ushort stream) => _byStream.TryGetValue(stream, out var list) ? list.Count : 0;
}

/// <summary>
/// RS-H05 — the playback clock (the RS-H03 <see cref="PlaybackClock"/> contract) with
/// per-tick logging, so the replay side can show the clock samples its tick consumed.
/// </summary>
public sealed class RunnerClock : IClockSource
{
    private readonly List<(byte Source, ushort Site, long Bits)> _samples;
    private readonly int[] _cursor = new int[8];

    public RunnerClock(IEnumerable<(byte Source, ushort Site, long Bits)> samples)
        => _samples = new List<(byte, ushort, long)>(samples);

    public long CurrentTick { get; set; }
    public List<(byte Source, ushort Site, long Bits, long Tick)> Served { get; } = [];

    public long Read(byte source, ushort site)
    {
        int next = _cursor[source];
        for (int i = 0; i < _samples.Count; i++)
        {
            var s = _samples[i];
            if (s.Source != source) continue;
            if (next-- == 0)
            {
                if (s.Site != site)
                    throw new TapeDivergenceException(
                        $"TimeSample mismatch: expected source {source} site {s.Site}, got site {site}",
                        TapeStreams.Cadence, site, _cursor[source], $"site {s.Site}", $"site {site}");
                _cursor[source]++;
                Served.Add((s.Source, s.Site, s.Bits, CurrentTick));
                return s.Bits;
            }
        }
        throw new TapeDivergenceException(
            $"TimeSample missing: no recorded sample for source {source} site {site}",
            TapeStreams.Cadence, site, _cursor[source], "end of tape", $"site {site}");
    }
}

/// <summary>RS-H05 — one scripted directory reply.</summary>
public readonly record struct ScriptedReply(byte Outcome, ushort Status, string Body)
{
    public static ScriptedReply Ok(string body) => new(0, 200, body);
    public static ScriptedReply Lost => new(1, 0, "");
    public static ScriptedReply Cancelled => new(2, 0, "");
}

/// <summary>
/// RS-H05 — the recording directory handler: a real <see cref="LobbyHeartbeat"/>
/// talks to it through an injected <see cref="HttpClient"/>, and every exchange it
/// makes (request bytes, reply bytes, or the loss/cancellation) is written to the
/// journal. The script is the deterministic external input: ordinal 0 ok, 1 lost
/// reply, 2 ok (the retry), 3 cancelled, then ok refreshes.
/// </summary>
internal sealed class RecordingDirectoryHandler(InboundJournal journal, Func<int, ScriptedReply> script)
    : HttpMessageHandler
{
    private int _ordinal;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[] requestBytes = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        byte method = request.Method == HttpMethod.Get ? InboundJournal.HttpGet
            : request.Method == HttpMethod.Post ? InboundJournal.HttpPost : InboundJournal.HttpDelete;
        string path = request.RequestUri?.PathAndQuery ?? "/";
        var reply = script(_ordinal++);
        byte[] responseBytes = Encoding.UTF8.GetBytes(reply.Body);
        journal.HttpExchange(method, path, requestBytes, reply.Outcome, reply.Status, responseBytes);
        if (reply.Outcome == InboundJournal.HttpLost)
            throw new HttpRequestException("RS-H05 scripted lost reply");
        if (reply.Outcome == InboundJournal.HttpCancelled)
            throw new TaskCanceledException("RS-H05 scripted cancellation");
        return new HttpResponseMessage((HttpStatusCode)reply.Status)
        {
            Content = new ByteArrayContent(responseBytes),
        };
    }
}

/// <summary>
/// RS-H05 — the replay directory handler: serves the recorded exchanges in ordinal
/// order (a lost reply throws exactly where the recording did, a cancellation the
/// same), verifies the request bytes are the recorded ones, and journals the
/// replayed exchange so both sides' external traces can be compared.
/// </summary>
internal sealed class TapeDirectoryHandler(IReadOnlyList<HttpRecord> records, InboundJournal journal)
    : HttpMessageHandler
{
    private int _cursor;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[] requestBytes = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        byte method = request.Method == HttpMethod.Get ? InboundJournal.HttpGet
            : request.Method == HttpMethod.Post ? InboundJournal.HttpPost : InboundJournal.HttpDelete;
        string path = request.RequestUri?.PathAndQuery ?? "/";
        if (_cursor >= records.Count)
            throw new InvalidOperationException($"HTTP exchange #{_cursor}: the tape has {records.Count} exchanges");
        var record = records[_cursor++];
        if (record.Method != method || record.Path != path)
            throw new InvalidOperationException(
                $"HTTP exchange #{record.Ordinal}: method/path {method} {path} != recorded {record.Method} {record.Path}");
        byte[] actualSha = SHA256.HashData(requestBytes);
        if (!actualSha.AsSpan().SequenceEqual(record.RequestSha))
            throw new InvalidOperationException(
                $"HTTP exchange #{record.Ordinal}: request bytes differ from the recorded request ({path})");
        journal.HttpExchange(method, path, requestBytes, record.Outcome, record.Status, record.Response);
        if (record.Outcome == InboundJournal.HttpLost)
            throw new HttpRequestException("RS-H05 replayed lost reply");
        if (record.Outcome == InboundJournal.HttpCancelled)
            throw new TaskCanceledException("RS-H05 replayed cancellation");
        return new HttpResponseMessage((HttpStatusCode)record.Status)
        {
            Content = new ByteArrayContent(record.Response),
        };
    }
}

/// <summary>RS-H05 — a settable clock for the heartbeat's cadence (one second per
/// simulated tick), so the timer/publish decisions are deterministic.</summary>
public sealed class FakeClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}
