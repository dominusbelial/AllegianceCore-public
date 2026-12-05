using Allegiance.Core.Transport;
using Allegiance.Server;
using RsOracle.Journal;

namespace Allegiance.Core.Tests.Transport;

/// <summary>RS-H02 — record a tick-input journal with the real <see cref="ServerHost"/>
/// and replay it through the same admission/drain code
/// (<c>tools/rs-oracle/journal-replay/Replay.cs</c>, compiled in below).
/// The fixtures replay P1101's four captured frame bodies in both body modes, with
/// deferral across ticks and an empty final drain, then prove that one reordered or
/// dropped record fails at the segment it broke.</summary>
[Trait("Tier", "Fast")]
public sealed class RSH02JournalTests
{
    // P1101's captured bodies, byte-identical to the baseline host's receive event.
    private static readonly string[] Captured =
    [
        "10002300010000000000000000000000589BC3DF",
        "10002300020000000000000000000000A8495DA8",
        "10002300030000000000000000000000C705F833",
        "1000230004000000000000000000000048EC6047",
    ];

    private static byte[] Body(int index) => Convert.FromHexString(Captured[index]);

    private sealed class Recorder : IDisposable
    {
        private readonly MemoryStream _stream = new();
        private readonly long _budget;
        private readonly int _share;
        internal readonly ServerHost Host;
        internal readonly InboundJournal Journal;

        internal Recorder(bool decouple, long budget = 4, int share = 2)
        {
            _budget = ServerHost.DrainBudgetEvents;
            _share = ServerHost.DrainFairShareEvents;
            ServerHost.DrainBudgetEvents = budget;
            ServerHost.DrainFairShareEvents = share;
            Journal = new InboundJournal(_stream, InboundJournal.BuildVersion,
                InboundJournal.Digest(ServerHost.JournalConfig(decouple)), decouple,
                bufferBytes: 4096, maxBytes: 1 << 20);
            Host = new ServerHost
            {
                ReceiveDecouple = decouple,
                Journal = Journal,
                PeerOriginProbe = id => id.Value switch
                {
                    1 => PeerOrigin.Tcp("10.0.0.1:6073"),
                    2 => PeerOrigin.Udp("10.0.0.2:6073"),
                    _ => PeerOrigin.Ws("fd00::3"),
                },
            };
        }

        private ITransportSite Site => Host;
        internal void Join(uint id) => Site.OnPeerJoined(new(id), $"P{id}");
        internal void Leave(uint id) => Site.OnPeerLeft(new(id));
        internal void SendOwned(uint id, byte[] body) => Site.OnReceiveOwned(new(id), body);
        internal void SendBorrowed(uint id, byte[] body) => Site.OnReceive(new(id), body);
        internal int Drain() => Host.Drain(static _ => { });

        internal byte[] Finish()
        {
            Journal.Flush();
            return _stream.ToArray();
        }

        public void Dispose()
        {
            Journal.Dispose();
            ServerHost.DrainBudgetEvents = _budget;
            ServerHost.DrainFairShareEvents = _share;
        }
    }

    /// <summary>Three peers join in descending id order and each sends the four
    /// captured bodies — the P1101 shape, all recorded before the first drain.</summary>
    private static void RecordBurst(Recorder recorder, bool owned)
    {
        foreach (uint id in new uint[] { 3, 1, 2 })
        {
            recorder.Join(id);
            for (int i = 0; i < Captured.Length; i++)
            {
                if (owned) recorder.SendOwned(id, Body(i));
                else recorder.SendBorrowed(id, Body(i));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Replay_reproduces_the_selected_stream_for_owned_and_borrowed_bodies(bool decouple)
    {
        foreach (bool owned in new[] { true, false })
        {
            using var recorder = new Recorder(decouple);
            RecordBurst(recorder, owned);

            // One tick pulls four events (budget) with two per peer (share); the
            // rest is carried across the next ticks. Two more frames land between
            // ticks, then the peers leave, then one explicit empty drain closes.
            int first = recorder.Drain();
            Assert.Equal(4, first);
            Assert.True(recorder.Host.EventsDeferred >= 4);
            if (owned) recorder.SendOwned(1, Body(0));
            else recorder.SendBorrowed(1, Body(0));
            if (owned) recorder.SendOwned(2, Body(1));
            else recorder.SendBorrowed(2, Body(1));
            int guard = 0;
            while (recorder.Drain() != 0 && ++guard < 32) { }
            recorder.Leave(3);
            recorder.Leave(1);
            recorder.Leave(2);
            while (recorder.Drain() != 0 && ++guard < 64) { }
            int emptyFinal = recorder.Drain();   // the empty final drain marker
            Assert.Equal(0, emptyFinal);
            Assert.Empty(recorder.Host.PendingLaneSnapshot());   // every lane fully served
            byte[] tape = recorder.Finish();

            var journal = JournalFile.Parse(tape);
            // RS-H03 bumped the format to v2 (typed TimeSample/RngDraw carry a site);
            // every RS-H02 record in this tape keeps its v1 layout, so the replay below is
            // still an exact v1/v2-compatible check of the same bytes.
            Assert.Equal((ushort)2, journal.Header.FormatVersion);
            Assert.Equal(decouple, journal.Header.Decouple);
            Assert.Equal(3 + 12 + 2 + 3, journal.Arrivals.Count);
            // The peer/transport map is in the join records.
            var joins = journal.Arrivals.Where(a => a.Kind == 1).ToArray();
            Assert.Equal(new uint[] { 3, 1, 2 }, joins.Select(j => j.Peer).ToArray());
            Assert.Equal((byte)3, joins[0].Transport);   // peer 3: WS
            Assert.Equal("fd00::3", joins[0].Source);
            Assert.Equal((byte)1, joins[1].Transport);   // peer 1: TCP
            Assert.Equal("10.0.0.1:6073", joins[1].Source);
            Assert.Equal((byte)2, joins[2].Transport);   // peer 2: UDP
            Assert.Equal(joinedPackets(journal),
                journal.Segments.Sum(s => s.Drain!.Selected.Count(e => e.Kind == 0)));
            Assert.True(journal.Segments[^1].End!.Empty, "tape must end with the empty-drain marker");

            var result = DrainReplay.Verify(journal);
            Assert.True(result.Ok, result.First?.ToString());
            Assert.Equal(journal.Segments.Count, result.Segments);
            Assert.True(result.SelectedChecks > 0);
            Assert.True(result.CarryChecks > 0, "deferral must have carried work across a tick");
            Assert.True(result.EmptyDrains >= 1);
            Assert.True(result.OraclesMatch);
        }
    }

    private static int joinedPackets(JournalFile journal) => journal.Arrivals.Count(a => a.Kind == 0);

    [Theory]
    [InlineData(null, null, null, false, InboundJournal.DefaultTapePath)]      // nothing set: off
    [InlineData(true, null, null, true, InboundJournal.DefaultTapePath)]      // config enable, default tape
    [InlineData(true, "tape-a.alj", null, true, "tape-a.alj")]                // config path
    [InlineData(false, "tape-a.alj", "1", true, InboundJournal.DefaultTapePath)]   // env overrides off
    [InlineData(true, "tape-a.alj", "off", false, InboundJournal.DefaultTapePath)] // env disables
    [InlineData(null, null, "custom.alj", true, "custom.alj")]                // env path
    [InlineData(null, null, "", false, InboundJournal.DefaultTapePath)]       // blank env ignored
    [InlineData(null, null, "true", true, InboundJournal.DefaultTapePath)]    // env bare enable
    public void Journal_switch_resolves_config_then_environment(bool? enabled, string? path,
        string? environment, bool expectEnabled, string expectPath)
    {
        var config = enabled is null && path is null
            ? null
            : new JournalConfig { Enabled = enabled == true, Path = path };
        var (on, tape) = InboundJournal.ResolveSwitch(config, environment);
        Assert.Equal(expectEnabled, on);
        Assert.Equal(expectPath, tape);
    }

    [Fact]
    public void Journal_config_binds_through_the_source_generated_context_and_defaults_off()
    {
        // Default off, and an absent section keeps the recorder off.
        var absent = System.Text.Json.JsonSerializer.Deserialize("{}", ServerJsonContext.Default.ServerConfig)!;
        Assert.Null(absent.Journal);
        var (absentOn, absentPath) = InboundJournal.ResolveSwitch(absent.Journal, null);
        Assert.False(absentOn);
        Assert.Equal(InboundJournal.DefaultTapePath, absentPath);

        // The opt-in section survives the AOT-safe source-generated context.
        var configured = System.Text.Json.JsonSerializer.Deserialize(
            """{"journal":{"enabled":true,"path":"tapes/run.alj"}}""",
            ServerJsonContext.Default.ServerConfig)!;
        Assert.True(configured.Journal!.Enabled);
        Assert.Equal("tapes/run.alj", configured.Journal.Path);
        var resolved = InboundJournal.ResolveSwitch(configured.Journal, null);
        Assert.True(resolved.Enabled);
        Assert.Equal("tapes/run.alj", resolved.Path);

        // And it round-trips back out (the resolved dump a later row compares).
        string json = System.Text.Json.JsonSerializer.Serialize(configured, ServerJsonContext.Default.ServerConfig);
        Assert.Contains("\"journal\"", json);
    }

    [Fact]
    public void Recorder_off_allocates_only_the_pre_existing_event_object_per_admitted_packet()
    {
        var host = new ServerHost();
        Assert.Null(host.Journal);   // default off
        ITransportSite site = host;
        byte[] body = Body(0);

        // Warm: the peer's accounting entries, the queue's segments, the drain scratch.
        site.OnPeerJoined(new(1), "P1");
        host.Drain(static _ => { });
        for (int i = 0; i < 1024; i++) site.OnReceiveOwned(new(1), body);
        host.Drain(static _ => { });

        // Warm drain with the recorder off: the recorder contributes nothing (the
        // only residue is the pre-existing drain scratch the P1101 test bounds the
        // same way; the base build measures the same figure — see the report).
        long warm = 0;
        for (int tick = 0; tick < 24; tick++)
        {
            for (int i = 0; i < 8; i++) site.OnReceiveOwned(new(1), body);
            long start = GC.GetAllocatedBytesForCurrentThread();
            host.Drain(static _ => { });
            if (tick > 0) warm += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Assert.True(warm <= 24 * 256, $"warm drain allocated {warm} bytes across 23 ticks with the recorder off");

        // Admission with the recorder off: the only per-packet object is the queue's
        // own ReceivedEvt (the hook is a null test). Nothing the recorder would write
        // exists while the field is null.
        const int packets = 1024;
        long admission = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < packets; i++) site.OnReceiveOwned(new(1), body);
        admission = GC.GetAllocatedBytesForCurrentThread() - admission;
        host.Drain(static _ => { });
        Assert.True(admission / packets <= 64,
            $"off path allocated {admission / packets} B per admitted packet (the pre-existing ReceivedEvt only)");

        // Sensitivity of the measurement: the same admission with the recorder ON
        // allocates strictly more, so the off figure is not a floor of the runtime.
        using var sink = new MemoryStream();
        var journal = new InboundJournal(sink, "measure", InboundJournal.Digest(ServerHost.JournalConfig(false)),
            false, bufferBytes: 64 * 1024, maxBytes: 8 << 20);
        var recorded = new ServerHost { Journal = journal };
        ITransportSite recordedSite = recorded;
        recordedSite.OnPeerJoined(new(1), "P1");
        recorded.Drain(static _ => { });
        for (int i = 0; i < 64; i++) recordedSite.OnReceiveOwned(new(1), body);
        recorded.Drain(static _ => { });
        long withJournal = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < packets; i++) recordedSite.OnReceiveOwned(new(1), body);
        withJournal = GC.GetAllocatedBytesForCurrentThread() - withJournal;
        recorded.Drain(static _ => { });
        journal.Dispose();
        Assert.True(withJournal > admission + packets * 16,
            $"on path {withJournal / packets} B/packet must exceed the off path {admission / packets} B/packet measurably");
    }

    [Fact]
    public void One_reordered_record_fails_at_the_segment_whose_selection_changed()
    {
        var journal = BuildTape(out _);
        // Swap two of one peer's adjacent packets: the snapshot counts still agree,
        // but that peer's lane now serves the other body first, so the recorded
        // stream and the replayed stream differ where it is first examined.
        var packets = journal.Arrivals.Where(a => a.Kind == 0).ToArray();
        int left = journal.Arrivals.IndexOf(packets[0]);
        int right = journal.Arrivals.IndexOf(packets[1]);
        (journal.Arrivals[left], journal.Arrivals[right]) = (journal.Arrivals[right], journal.Arrivals[left]);
        var swapped = new[] { packets[0].Ordinal, packets[1].Ordinal };
        ulong expectedTick = journal.Segments
            .First(s => s.Drain!.Selected.Concat(s.Drain.Lanes.SelectMany(l => l.Entries))
                .Any(e => swapped.Contains(e.Ordinal)))
            .Begin.Tick;

        var result = DrainReplay.Verify(journal);
        Assert.False(result.Ok);
        Assert.Equal(expectedTick, result.First!.Tick);
        Assert.Contains(".body", result.First.Field);
        Assert.True(result.First.Field.StartsWith("selected[") || result.First.Field.StartsWith("carry["),
            result.First.Field);
    }

    [Fact]
    public void One_dropped_record_fails_at_the_segment_short_of_its_snapshot()
    {
        var journal = BuildTape(out _);
        var packet = journal.Arrivals.First(a => a.Kind == 0 && a.Tick == 0);
        ulong expectedTick = packet.Tick + 1;
        journal.Arrivals.Remove(packet);

        var result = DrainReplay.Verify(journal);
        Assert.False(result.Ok);
        Assert.Equal((long)expectedTick, (long)result.First!.Tick);
        Assert.Equal("tick.events", result.First.Field);
    }

    private static JournalFile BuildTape(out byte[] tape)
    {
        using var recorder = new Recorder(false);
        RecordBurst(recorder, owned: true);
        int guard = 0;
        while (recorder.Drain() != 0 && ++guard < 32) { }
        recorder.Leave(3);
        recorder.Leave(1);
        recorder.Leave(2);
        while (recorder.Drain() != 0 && ++guard < 64) { }
        recorder.Drain();
        tape = recorder.Finish();
        return JournalFile.Parse(tape);
    }
}
