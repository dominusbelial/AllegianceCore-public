using System.Security.Cryptography;

namespace Allegiance.Server;

/// <summary>
/// RS-H05 — the injected-external half of the tick journal (format v3). A
/// differential replay must feed a second process exactly the inputs the first
/// process saw that do <b>not</b> come from the wire: the directory's HTTP
/// replies, console commands, the writer's send progress and completion
/// barrier, timer fires, cancellation outcomes and a predecode-ready that
/// arrives after the tick boundary. Those are recorded here, on the same
/// opt-in switch and in the same file as the arrivals and the state hashes, so
/// one tape is the complete input (plan §4, "Tick journal").
/// </summary>
/// <remarks>
/// <para><b>Off costs one null test.</b> Every writer is reached through
/// <c>ServerHost.Journal?</c> or <c>Server.Tape?</c>; with no journal the call
/// is skipped before any argument work and nothing is allocated.</para>
/// <para><b>Ordinals.</b> Each external kind carries a per-kind ordinal so a
/// replay serves the recorded events in the exact order they happened and
/// refuses an extra or missing one. The model is the RS-H03 draw ordinal.</para>
/// <para>AOT safe: hand-written little-endian writers only.</para>
/// </remarks>
internal sealed partial class InboundJournal
{
    /// <summary>HTTP verbs/operations carried in an <c>HttpExchange</c> record.</summary>
    internal const byte HttpGet = 0;
    internal const byte HttpPost = 1;
    internal const byte HttpDelete = 2;

    /// <summary>The outcome half of an <c>HttpExchange</c>.</summary>
    internal const byte HttpOk = 0;         // server answered; status/resp are valid
    internal const byte HttpLost = 1;       // the reply was lost (network error, no answer)
    internal const byte HttpCancelled = 2;  // the request was cancelled/timed out

    /// <summary>Cancellation sources carried in a <c>Cancellation</c> record.</summary>
    internal const ushort CancelHttpRequest = 1;
    internal const ushort CancelConsoleReader = 2;

    /// <summary>RS-H05 — test-only tap on complete records: receives (kind, payload)
    /// for every record written after it is installed, so the differential host can
    /// build its per-tick digest without re-reading the file. Null costs one field
    /// test per record; nothing is allocated.</summary>
    internal Action<ushort, ReadOnlySpan<byte>>? TestRecordTap;

    private long _consoleOrdinal;
    private long _httpOrdinal;
    private long _writerOrdinal;
    private long _barrierOrdinal;
    private long _timerOrdinal;
    private long _cancelOrdinal;

    /// <summary>The segment the next external record is attributed to (the drain
    /// segment in progress; externals applied before tick T's drain carry T-1).</summary>
    internal long CurrentSegment => Interlocked.Read(ref _segment);

    /// <summary>RS-H05 — a receive whose predecode completed after the drain
    /// boundary that saw it: recorded at the segment where readiness landed, so a
    /// replay can defer the same frame by the same tick. Consumed by the drain's
    /// readiness gate (<c>ServerHost.cs</c> <c>pending.ReadySequence &gt; readyThrough</c>).</summary>
    internal void LateReady(uint peer, long readySequence)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecLateReady, 8 + 4 + 8)) return;
            WriteU64(_segment);
            WriteU32(peer);
            WriteU64((long)readySequence);
            EndRecord();
        }
    }

    /// <summary>RS-H05 — one console line as it entered the command channel
    /// (<c>Server.RequestConsoleCommand</c>). Consumed by
    /// <c>Server.ProcessConsoleCommands</c> → <c>ExecuteConsoleCommand</c>
    /// (Server.Console.cs).</summary>
    internal void ConsoleCommand(string line)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecConsoleCommand, 8 + 8 + StrBytes(line))) return;
            WriteU64(_segment);
            WriteU64(++_consoleOrdinal - 1);
            WriteString(line);
            EndRecord();
        }
    }

    /// <summary>RS-H05 — one lobby/directory HTTP exchange with its exact reply
    /// (or its loss/cancellation). The request body is carried as a SHA-256 so a
    /// replay can prove it sent the same bytes without a second copy of the DTO;
    /// the reply body is carried whole because it is what the replay serves.
    /// Consumed at LobbyHeartbeat's register POST (LobbyHeartbeat.cs:260), games
    /// GET (:353) and claim POST (:368); its reply by the status branches
    /// (:270-303, :369-376).</summary>
    internal void HttpExchange(byte method, string path, ReadOnlySpan<byte> request,
        byte outcome, ushort status, ReadOnlySpan<byte> response)
    {
        Span<byte> requestSha = stackalloc byte[32];
        SHA256.HashData(request, requestSha);
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecHttpExchange, 8 + 8 + 1 + StrBytes(path) + 4 + 32 + 1 + 2 + 4 + response.Length)) return;
            WriteU64(_segment);
            WriteU64(++_httpOrdinal - 1);
            WriteU8(method);
            WriteString(path);
            WriteU32((uint)request.Length);
            WriteBytes(requestSha);
            WriteU8(outcome);
            WriteU16(status);
            WriteU32((uint)response.Length);
            WriteBytes(response);
            EndRecord();
        }
    }

    /// <summary>RS-H05 — the transport writer's progress for one tick: packets and
    /// bytes handed to the publisher, its cumulative total and whether the tick's
    /// completion barrier was reached. Consumption point: the snapshot publisher
    /// (<c>Server.BroadcastSnapshot.cs</c> <c>PublishMemory</c>/<c>PublishBytes</c>)
    /// and its flush barrier (<c>FlushBroadcastSnapshots</c>).</summary>
    internal void WriterProgress(int packets, int bytes, long cumulative, bool flushed)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecWriterProgress, 8 + 8 + 4 + 4 + 8 + 1)) return;
            WriteU64(_segment);
            WriteU64(++_writerOrdinal - 1);
            WriteU32((uint)packets);
            WriteU32((uint)bytes);
            WriteU64(cumulative);
            WriteU8((byte)(flushed ? 1 : 0));
            EndRecord();
        }
    }

    /// <summary>RS-H05 — a completion barrier: the publisher drained its queue for
    /// this tick (<c>FlushBroadcastSnapshots</c>, Server.BroadcastSnapshot.cs).
    /// <paramref name="marker"/> is the tick, <paramref name="pendingBytes"/> the
    /// bytes still queued when the barrier was reached.</summary>
    internal void CompletionBarrier(ulong marker, long pendingBytes)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecCompletionBarrier, 8 + 8 + 8 + 8)) return;
            WriteU64(_segment);
            WriteU64(++_barrierOrdinal - 1);
            WriteU64((long)marker);
            WriteU64(pendingBytes);
            EndRecord();
        }
    }

    /// <summary>RS-H05 — a timer fire: which timer and the clock value it fired
    /// at. Consumed by <c>LobbyHeartbeat.Fire</c> → <c>PumpAsync</c>
    /// (LobbyHeartbeat.cs:184-194); the heartbeat's own timer (:173-174) is the
    /// production producer.</summary>
    internal void TimerFire(ushort timer, long valueBits)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecTimerFire, 8 + 8 + 2 + 8)) return;
            WriteU64(_segment);
            WriteU64(++_timerOrdinal - 1);
            WriteU16(timer);
            WriteU64(valueBits);
            EndRecord();
        }
    }

    /// <summary>RS-H05 — a cancellation that changed a code path: the source and
    /// the reason. Consumed by LobbyHeartbeat's <c>TaskCanceledException</c>
    /// branches (LobbyHeartbeat.cs:263, :380) and the console reader's stop test
    /// (Server.Console.cs:69).</summary>
    internal void Cancellation(ushort source, byte reason)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecCancellation, 8 + 8 + 2 + 1)) return;
            WriteU64(_segment);
            WriteU64(++_cancelOrdinal - 1);
            WriteU16(source);
            WriteU8(reason);
            EndRecord();
        }
    }
}
