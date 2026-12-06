using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace Allegiance.Server;

/// <summary>
/// RS-H05 — the test-only seams the differential replay driver uses. Every seam is
/// inert unless a harness sets it: the production paths are unchanged, and with the
/// journal off each seam is one null test on an existing field.
/// </summary>
public sealed partial class Server
{
    /// <summary>RS-H05b — the config-boot replay host boots the real server config but
    /// must not accept a connection: every event comes from the tape, so a real peer
    /// would be an untaped input. True only in the differential replay harness (default
    /// false); the transport is marked as the server half without binding a socket.
    /// </summary>
    internal bool TestReplayNoListener { get; set; }

    /// <summary>RS-H05 — install an RS-H03 playback clock before <see cref="Boot"/>
    /// (the differential child replays the recorded time samples instead of reading
    /// the OS clock). Null = the production <c>RecordingClock</c> when the journal is
    /// on, or no clock at all when it is off.</summary>
    internal IClockSource? TestClockPlayback { get; set; }

    /// <summary>The journal's current drain segment (0 before the first drain).</summary>
    internal long TestCurrentSegment => _host?.Journal?.Segments ?? 0;

    /// <summary>RS-H05 — enqueue a receive whose predecode has not completed yet: the
    /// next drain sees it pending (late-ready) and carries its lane. The harness
    /// completes it with <see cref="TestCompletePendingReceive"/> after that drain.</summary>
    internal ReceivedEvt TestQueuePendingReceive(ConnectionId from, byte[] body)
        => _host!.TestQueuePendingReceive(from, body);

    /// <summary>RS-H05 — complete a pending receive and record the late-ready event at
    /// the current segment. The next drain selects it.</summary>
    internal void TestCompletePendingReceive(ReceivedEvt evt) => _host!.TestCompletePendingReceive(evt);

    /// <summary>RS-H05 — record one tick's writer progress in the journal.</summary>
    internal void TestWriteWriterProgress(int packets, int bytes, long cumulative, bool flushed)
        => _host?.Journal?.WriterProgress(packets, bytes, cumulative, flushed);

    /// <summary>RS-H05 — record the tick's publisher completion barrier.</summary>
    internal void TestWriteCompletionBarrier(ulong marker) => _host?.Journal?.CompletionBarrier(marker, 0);

    /// <summary>RS-H05 — record a timer fire.</summary>
    internal void TestWriteTimerFire(ushort timer, long valueBits) => _host?.Journal?.TimerFire(timer, valueBits);

    /// <summary>RS-H05 — record a cancellation outcome.</summary>
    internal void TestWriteCancellation(ushort source, byte reason) => _host?.Journal?.Cancellation(source, reason);

    /// <summary>RS-H05 — flush the opt-in full-offer-bytes side file, so the driver
    /// can diff a divergent tick's packets while the hosts are still alive.</summary>
    internal void TestFlushOfferBytes() => _tickHashes?.Flush();

    /// <summary>RS-H05 — the completed snapshot's offer shape this tick (packets and
    /// byte lengths over every recipient), the deterministic writer-progress input.</summary>
    internal (int Packets, int Bytes) TestOfferShape => _tickHashes is { } hashes
        ? (hashes.LastOfferPackets, hashes.LastOfferBytes) : (0, 0);

    /// <summary>RS-H05 — the per-stream RNG positions the mission family hashes
    /// (RS-H03 ordinals), exposed for a checkpoint.</summary>
    internal long[] TestStreamOrdinals() => StreamOrdinals();

    /// <summary>RS-H05 — an explicit journal byte budget for a long differential tape
    /// (the recorder's default 64 MiB ends the tape with a Stop marker). Null keeps the
    /// production default.</summary>
    internal long? TestJournalMaxBytes { get; set; }

    /// <summary>RS-H05 — the selected-event-only replay: skip the host's drain (the
    /// harness applies the recorded selection directly) so a differential run isolates
    /// the simulation from the scheduler. False on every production and ordinary
    /// replay path.</summary>
    internal bool TestSkipDrain { get; set; }

    /// <summary>RS-H05 — apply one recorded selection entry to the sim thread exactly
    /// as the drain would have (the selected-event-only side of the proof).</summary>
    internal void TestHandleTransportEvent(byte kind, ConnectionId peer, byte[]? body, string name = "")
    {
        switch (kind)
        {
            case 1: HandleTransportEvent(new PeerJoinedEvt(peer, name)); break;
            case 2: HandleTransportEvent(new PeerLeftEvt(peer)); break;
            case 3: HandleTransportEvent(new SessionLostEvt()); break;
            default: HandleTransportEvent(new ReceivedEvt(peer, body ?? [])); break;
        }
    }

    /// <summary>RS-H05 — install RS-H03 playback for the tick-phase mission stream after
    /// Boot (the boot-time draws are the same deterministic seed on both sides; the
    /// tick draws are the recorded ones). The hash recorder still sees a
    /// <see cref="TapedSource"/>, so the ordinal positions stay comparable.</summary>
    internal void TestInstallTickPlayback(IDrawSource source, ushort stream)
    {
        _rand = new PlaybackRandom(source, stream);
        if (_host is not null) _host.WarpExitRandom = _rand;
    }

    /// <summary>RS-H05 — one deterministic per-tick draw through the taped mission
    /// stream (recorded when the journal is on, served by playback in a replay). The
    /// scenario feeds the value into a hashed ship field, so a skipped draw is visible
    /// both at the caller and in the state hash.</summary>
    internal int TestTickDraw(ushort site) => Rng.Next(_rand!, site);

    /// <summary>RS-H05 — the canonical field dump for one (phase, family) of the
    /// world as it stands now. Writes the labelled spans to <paramref name="path"/>
    /// and returns the canonical digest so the caller can check it against the
    /// recorded <c>StateHash</c>. Only called on a divergence drill-down.</summary>
    internal string TestDumpCanonical(byte stage, byte family, string path)
    {
        var mission = TestMission ?? throw new InvalidOperationException("no mission booted");
        var missions = StateCanon.OrderMissions(_missions);
        byte phase = HashStages.Phase(stage);
        long[] ordinals = StreamOrdinals();
        var entries = new List<TraceEntry>(1024);
        (ulong A, ulong B, ulong C, ulong D) digest;
        using (var output = new StreamWriter(path))
        {
            output.WriteLine($"# stage={HashStages.Name(stage)} family={family} phase={phase}");
            if (phase is HashStages.Drain or HashStages.Visibility or HashStages.Encode)
            {
                entries.AddRange(StateTrace.World(missions, family, ordinals, out digest));
                output.WriteLine($"# missionCount={missions.Count} digest={digest.A:x16}{digest.B:x16}{digest.C:x16}{digest.D:x16}");
            }
            else if (phase == HashStages.Rules)
            {
                digest = (0, 0, 0, 0);
                foreach (var m in missions)
                {
                    entries.AddRange(StateTrace.Mission(m, family, ordinals, out digest));
                    output.WriteLine($"# mission={m.Cookie} digest={digest.A:x16}{digest.B:x16}{digest.C:x16}{digest.D:x16}");
                }
            }
            else
            {
                digest = (0, 0, 0, 0);
                foreach (var sector in mission.Sectors.OrderBy(s => s.Id))
                {
                    var sectorEntries = StateTrace.Sector(sector, family, mission.Sides.Count, out digest);
                    entries.AddRange(sectorEntries.Select(e => e with { Name = $"sector={sector.Id}/{e.Name}" }));
                    output.WriteLine($"# sector={sector.Id} digest={digest.A:x16}{digest.B:x16}{digest.C:x16}{digest.D:x16}");
                }
            }
            foreach (var entry in entries)
                output.WriteLine($"{entry.Name}\t{entry.Offset}\t{entry.Length}\t{entry.Hex}");
            output.WriteLine($"# digest={digest.A:x16}{digest.B:x16}{digest.C:x16}{digest.D:x16}");
        }
        return $"{digest.A:x16}{digest.B:x16}{digest.C:x16}{digest.D:x16}";
    }
}
