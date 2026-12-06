using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;
using RsOracle.Journal;
using Srv = Allegiance.Server.Server;

namespace RsOracle.Runner;

public enum SideMode { Record, Replay }

/// <summary>RS-H05b — which world a differential child builds. <c>Synthetic</c> is
/// RS-H05's unit fixture (manifest + <c>PlaceCrowd</c>); <c>Config</c> boots the real
/// <c>server.json</c> and builds the world only from that config, the seed and the
/// taped inputs.</summary>
public enum WorldMode { Synthetic, Config }

/// <summary>RS-H05 — everything a differential child is started with.</summary>
public sealed record ScenarioOptions
{
    public required Manifest Manifest { get; init; }
    public required SideMode Mode { get; init; }
    /// <summary>RS-H05b — synthetic (default) or real-config boot.</summary>
    public WorldMode World { get; init; } = WorldMode.Synthetic;
    /// <summary>RS-H05b — the real <c>server.json</c> a config-boot child boots.</summary>
    public string ConfigPath { get; init; } = "";
    /// <summary>RS-H05b — the seed imposed on the config (imposed, then hashed into the
    /// world digest; the tape sidecar records the exact value).</summary>
    public int Seed { get; init; }
    /// <summary>RS-H05b — the record-side situation script (record only).</summary>
    public ConfigScript Script { get; init; } = ConfigScript.None;
    /// <summary>RS-H05b — how many real bot peers the recording connects.</summary>
    public int Bots { get; init; } = 3;
    /// <summary>Input tape for replay; output tape for record.</summary>
    public string TapePath { get; init; } = "";
    /// <summary>The side's own journal (the per-tick digests are read from it).</summary>
    public required string SideTapePath { get; init; }
    /// <summary>Controlled mismatch: drop the recorded draw at this stream/ordinal
    /// on the first tick that would serve it.</summary>
    public (ushort Stream, long Ordinal, int Tick)? SkipDraw { get; init; }
    /// <summary>Controlled mismatch: flip one float bit of ship 0's X at this tick.</summary>
    public int FlipPoseTick { get; init; } = -1;
    /// <summary>Controlled mismatch: flip one digest-only offer byte.</summary>
    public (int Tick, uint Peer, int Offset)? PerturbOffer { get; init; }
    public string? OfferBytesPath { get; init; }
    public string DumpDirectory { get; init; } = "";
    public int ThroughTick { get; init; } = -1;
    /// <summary>Selected-event-only replay: apply the recorded selection directly and
    /// skip the scheduler (isolates sim divergence from admission).</summary>
    public bool SelectedOnly { get; init; }
    /// <summary>RS-H12 — record mode only: collect the server→client framed packets
    /// (the existing P603 <c>_testSendCapture</c> seam) whose messages carry an fmid in
    /// 36..69, so the wire sheet's outbound rows can be replayed against the Rust
    /// decoder. Inert elsewhere.</summary>
    public bool CaptureSendFrames { get; init; }

    /// <summary>RS-H14 — the fmid range <c>CaptureSendFrames</c> keeps
    /// (inclusive); defaults to RS-H12's 36..69, and RS-H14's record runs pass
    /// 113..166. Additive: the seam and the sidecar shape are unchanged.</summary>
    public (int Lo, int Hi) CaptureSendFrameRange { get; init; } = (36, 69);

    /// <summary>RS-H05b — the digest every tick line and the READY banner carry: the
    /// manifest for the synthetic world, the config bytes + seed for a config-boot one.</summary>
    public string WorldDigest => World == WorldMode.Config
        ? ConfigBoot.DigestOf(ConfigPath, Seed)
        : Manifest.Digest;
}

/// <summary>
/// RS-H05 — the shared differential scenario. Both sides boot the same deterministic
/// world (seeded mission stream, fixed 20 Hz clock, real CVH hulls, 16 ships and four
/// viewers in one sector of <c>XXV_simple.igc</c>), then step one logical tick at a
/// time. The record side also produces the tape; the replay side serves the recorded
/// mission-stream draws and clock samples from it (RS-H03 playback) and injects the
/// recorded externals (HTTP replies, console commands, late predecode-ready) at the
/// recorded segments.
/// </summary>
public sealed class DifferentialSession : IDisposable
{
    private readonly ScenarioOptions _options;
    private Srv _server = null!;
    private readonly Mission _mission;
    private readonly Sector _sector;
    private readonly List<Ship> _ships = [];
    private readonly List<(ConnectionId Conn, Ship Ship, Sector Sector)> _peers = [];
    // RS-H05b — a config-boot recording has real transport threads, and the journal's
    // record tap fires on whichever thread wrote the record (arrivals are recorded at
    // enqueue time). The tape must therefore be appended and snapshotted under a gate:
    // the sim thread builds a tick line WHILE receive workers append the next segment.
    private readonly List<byte> _tap = [];
    private readonly object _tapGate = new();
    private readonly RunnerPlayback? _playback;
    private readonly RunnerClock? _clockPlayback;
    private readonly List<ReceivedEvt> _pending = [];
    private LobbyHeartbeat? _heartbeat;
    private readonly FakeClock _clock = new();
    private readonly JournalFile? _input;
    private readonly Dictionary<ulong, List<Arrival>> _arrivalsBySegment = new();
    private readonly Dictionary<ulong, List<LateReadyRecord>> _lateBySegment = new();
    private readonly Dictionary<ulong, List<ConsoleRecord>> _consoleBySegment = new();
    private readonly Dictionary<ulong, List<TimerRecord>> _timerBySegment = new();
    private readonly Dictionary<ulong, List<WriterProgressRecord>> _writerBySegment = new();
    private readonly Dictionary<ulong, List<BarrierRecord>> _barrierBySegment = new();
    private readonly Dictionary<ulong, List<CancelRecord>> _cancelBySegment = new();
    private BotPopulation? _bots;
    private long _allocated;
    // RS-H12 — the config-boot record's outbound capture (peer, framed packet).
    private readonly List<(uint Peer, byte[] Packet)> _sendCaptures = [];
    private readonly object _sendCaptureGate = new();

    /// <summary>RS-H12 — the captured server→client frames (see
    /// <see cref="ScenarioOptions.CaptureSendFrames"/>).</summary>
    public IReadOnlyList<(uint Peer, byte[] Packet)> SendCaptures
    {
        get
        {
            lock (_sendCaptureGate) return _sendCaptures.ToArray();
        }
    }

    public DifferentialSession(ScenarioOptions options)
    {
        _options = options;
        _input = options.Mode == SideMode.Replay ? JournalFile.ReadFile(options.TapePath) : null;
        string? previous = Environment.GetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL");
        Environment.SetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL", options.SideTapePath);
        if (options.OfferBytesPath is { } offerPath)
            Environment.SetEnvironmentVariable("ALLEGIANCE_RSH04_OFFER_BYTES", offerPath);
        try
        {
            _playback = _input is null ? null : new RunnerPlayback(_input);
            _clockPlayback = _input is null ? null : new RunnerClock(RunnerClockSamples(_input));
            // Both sides boot with the same seeded generator: the boot-time draws are
            // deterministic and not taped (the journal wrapper is installed at Bind,
            // after the early boot draws). The replay side then swaps in RS-H03
            // playback for the tick-phase draws the tape actually carries.
            // P645 pins the PING reply throttle to the real wall clock; a differential
            // harness that pings every simulated tick must disable it, otherwise which
            // tick gets the echo depends on process timing (the first thing the two
            // fresh processes disagreed on was a throttled PING echo). Native clients
            // ping every ~6 s, so this changes nothing for a real client.
            ServerHost.MinPingReplyIntervalMs = 0;
            if (options.World == WorldMode.Config)
                BootConfig();
            else
                BootSynthetic();
            _mission = _server.TestMission ?? throw new InvalidOperationException("no mission booted");
            _sector = _server.TestSectors.Count > 0
                ? _server.TestSectors[0]
                : throw new InvalidOperationException("no sector booted");
            if (options.World == WorldMode.Synthetic)
            {
                _sector.CollisionHulls = new CollisionHullCache(name =>
                {
                    string path = Path.Combine(Config(options.Manifest).ArtPath, name + ".cvh");
                    return File.Exists(path) ? CvhReader.Parse(File.ReadAllText(path)) : null;
                });
                PlaceCrowd();
                SeedPeers();
                _mission.Stage = MissionStage.Started;
            }

            var journal = _server.TestJournal ?? throw new InvalidOperationException("the differential host needs the journal attached");
            journal.TestRecordTap = Tap;
            if (options.PerturbOffer is { } perturbation)
                _server.TestOfferPerturbation = ((uint)perturbation.Tick, perturbation.Peer, perturbation.Offset);

            if (options.World == WorldMode.Synthetic)
                BindHeartbeat(journal);

            if (_input is not null)
            {
                foreach (var arrival in _input.Arrivals)
                    Segment(_arrivalsBySegment, arrival.Tick).Add(arrival);
                foreach (var late in _input.LateReady)
                    Segment(_lateBySegment, late.Tick).Add(late);
                foreach (var console in _input.Consoles)
                    Segment(_consoleBySegment, console.Tick).Add(console);
                foreach (var timer in _input.Timers)
                    Segment(_timerBySegment, timer.Tick).Add(timer);
                foreach (var progress in _input.WriterProgress)
                    Segment(_writerBySegment, progress.Tick).Add(progress);
                foreach (var barrier in _input.Barriers)
                    Segment(_barrierBySegment, barrier.Tick).Add(barrier);
                foreach (var cancel in _input.Cancellations)
                    Segment(_cancelBySegment, cancel.Tick).Add(cancel);
            }

            if (options.World == WorldMode.Config && options.Mode == SideMode.Record)
                _bots = new BotPopulation(_server, options.Script, options.Bots);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL", previous);
        }
    }

    /// <summary>RS-H05 — the synthetic unit fixture: a fixed manifest world with the
    /// harness-placed crowd, the seeded tick draws and the scripted externals.</summary>
    private void BootSynthetic()
    {
        _server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(_options.Manifest.Seed) };
        // A 10k-tick V1 tape exceeds the production 64 MiB budget; give the
        // long differential run headroom (24 KB/tick, doubled).
        _server.TestJournalMaxBytes = Math.Max(64L * 1024 * 1024, (long)_options.Manifest.Ticks * 24 * 1024);
        if (_clockPlayback is not null) _server.TestClockPlayback = _clockPlayback;
        _server.Boot(Config(_options.Manifest));
        if (_playback is not null) _server.TestInstallTickPlayback(_playback, TapeStreams.Mission);
        if (_options.SelectedOnly) _server.TestSkipDrain = true;
    }

    /// <summary>
    /// RS-H05b — the real boot: the production <c>Server.Boot(config)</c> path (config
    /// load, artwork/core/map/CVH, sides, initial miners, rotation catalog), with the
    /// world's only other inputs being the seed and the tape. A replay host never binds
    /// a listener: every event arrives from the tape through the host seam.
    /// </summary>
    private void BootConfig()
    {
        // A config-boot world serves its draws from the seeded generator, not from tape
        // playback, so a --skip-draw could never fire: refuse it instead of passing silently.
        if (_options.SkipDraw is not null)
            throw new ArgumentException("--skip-draw needs tape draw playback, which a config-boot replay does not install; use --flip-pose or --perturb-offer");
        var config = ConfigBoot.Load(_options.ConfigPath, _options.Seed);
        // Every mission-stream draw (mission, warp-exit and the mission's own treasure/
        // weapon stream) comes from this one seeded generator on both sides, so the
        // world's draws are a function of the config + seed alone: Server.Lifecycle.cs:78
        // (_rand), :928 (WarpExitRandom) and Mission.Assemble's Random all take it.
        _server = new Srv { SimulationRandom = new Random(_options.Seed) };
        _server.TestJournalMaxBytes = Math.Max(64L * 1024 * 1024, (long)_options.Manifest.Ticks * 24 * 1024);
        if (_clockPlayback is not null) _server.TestClockPlayback = _clockPlayback;
        if (_options.Mode == SideMode.Replay) _server.TestReplayNoListener = true;
        // RS-H12 — the record side optionally keeps the outbound frames in 36..69
        // through the existing P603 seam (Server.cs:364); production code is untouched
        // and the hook is null (inert) everywhere else.
        if (_options.Mode == SideMode.Record && _options.CaptureSendFrames)
            _server._testSendCapture = CaptureSendFrame;
        _server.Boot(config);
        if (_options.SelectedOnly) _server.TestSkipDrain = true;
    }

    private void BindHeartbeat(InboundJournal journal)
    {
        var handler = _input is null
            ? (HttpMessageHandler)new RecordingDirectoryHandler(journal, RecordReplyScript)
            : new TapeDirectoryHandler(_input.Http, journal);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://directory.invalid/") };
        _heartbeat = new LobbyHeartbeat(http, LobbyConfig(), () => _server.LivePlayerCount,
            "RS-H05 replay", "PCore001.igc", "1.0.0", 0, _clock, startTimer: false);
    }

    /// <summary>The current drain segment (the tick about to run minus one).</summary>
    public long Tick { get; private set; }

    private static List<T> Segment<T>(Dictionary<ulong, List<T>> map, ulong tick)
    {
        if (!map.TryGetValue(tick, out var list)) map[tick] = list = [];
        return list;
    }

    public static ServerConfig Config(Manifest manifest) => new()
    {
        ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork),
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        BenchmarkSeed = manifest.Seed,
        // The performance baseline (parallel build) is used unchanged: H05 found the
        // offer-order nondeterminism came from the P645 PING reply throttle reading the
        // real wall clock (see the harness pin below), not from the parallel builder.
        Broadcast = new()
        {
            ImmutableSnapshot = true,
            EncodeOnce = true,
            ShipUpdateModel = "native",
        },
        LiveSettings = new() { TimeScale = 1.0 },
        Games =
        [
            new()
            {
                Name = "RS-H05 differential",
                Map = manifest.Map,
                Teams = manifest.Teams,
                CivIds = [1, 3],
                CivSeed = manifest.Seed,
                SideNames = ["Alpha", "Bravo"],
            },
        ],
    };

    private static LobbyConfig LobbyConfig() => new()
    {
        Url = "http://directory.invalid/",
        DisplayName = "RS-H05 replay host",
        PublicAddress = "replay.invalid",
        HeartbeatIntervalSeconds = 10,
    };

    private static IEnumerable<(byte Source, ushort Site, long Bits)> RunnerClockSamples(JournalFile tape)
        => tape.Times.Select(t => (t.Source, t.Site, t.Bits));

    private void Tap(ushort kind, ReadOnlySpan<byte> payload)
    {
        Span<byte> framing = stackalloc byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(framing, (uint)payload.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(framing[4..], kind);
        byte[] copy = payload.ToArray();
        lock (_tapGate)
        {
            _tap.AddRange(framing);
            _tap.AddRange(copy);
        }
        _allocated += payload.Length + 6;
    }

    /// <summary>RS-H12 — the P603 outbound seam's callback: keep only the framed
    /// packets whose messages carry an fmid in <c>CaptureSendFrameRange</c> (this
    /// session's wire range; RS-H12 defaults 36..69, RS-H14 passes 113..166);
    /// the rest of the outbound stream belongs to other sessions. The packet is the
    /// exact <c>FedPacket.Pack</c> output (messages + trailing CRC) the transport
    /// would send.</summary>
    private void CaptureSendFrame(ConnectionId peer, byte[] packet)
    {
        var (lo, hi) = _options.CaptureSendFrameRange;
        bool wanted = false;
        int at = 0;
        int limit = packet.Length - FedPacket.CrcWidth;
        while (at + 4 <= limit)
        {
            ushort cbmsg = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(at));
            ushort fmid = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(at + 2));
            if (cbmsg == 0 || at + cbmsg > limit) break;
            if (fmid >= lo && fmid <= hi) wanted = true;
            at += cbmsg;
        }
        if (!wanted) return;
        lock (_sendCaptureGate) _sendCaptures.Add((peer.Value, packet));
    }

    private void PlaceCrowd()
    {
        var hull = _mission.Core.HullTypes.Values
            .Where(h => h.HitPoints > 0 && h.MaxEnergy > 0)
            .OrderBy(h => h.HullId).First();
        for (short i = 0; i < _options.Manifest.Ships; i++)
        {
            var position = new Vector3((i / 2 % 8) * 60 + (i % 2) * 4 - 240, (i / 16 % 4) * 80 - 120,
                (i / 32) * 200 - 100);
            var ship = new Ship((short)(1000 + i), hull, position,
                new Vector3(i % 2 == 0 ? 6 : -6, 0, (i % 4) * 1.5f), Orientation.Identity)
            {
                SideId = (short)(i % 2),
                Controls = new(0, 0, 0, 1f),
                StateM = ShipControlState.CoastButton,
            };
            _mission.PlaceShip(ship, _sector);
            _ships.Add(ship);
        }
    }

    private void SeedPeers()
    {
        for (int i = 0; i < _options.Manifest.Viewers; i++)
            _peers.Add((new ConnectionId((uint)(700 + i)), _ships[i], _sector));
        _server.TestSeedPeers(_peers);
        foreach (var peer in _peers) peer.Ship.Name = "P" + peer.Conn.Value;
    }

    private ITransportSite Host => (ITransportSite)_server.TestHost;

    /// <summary>Step exactly one logical tick: apply the recorded (or scripted)
    /// external inputs, run the real SimPass, then complete a late predecode.</summary>
    public TickLine Step()
    {
        long tick = Tick + 1;
        lock (_tapGate) _tap.Clear();
        _pending.Clear();
        if (_playback is not null) _playback.CurrentTick = tick;
        if (_clockPlayback is not null) _clockPlayback.CurrentTick = tick;
        _clock.Now = _clock.Now.AddSeconds(1);

        if (_options.World == WorldMode.Config)
        {
            ConfigStep(tick);
            return BuildTickLine(tick);
        }

        if (_options.SkipDraw is { } skip && skip.Tick == tick && _playback is not null)
        {
            _playback.SkipStream = skip.Stream;
            _playback.SkipOrdinal = skip.Ordinal;
        }
        int draw = _server.TestTickDraw(TapeSites.ShipChatter);
        var pose = _ships[0].Position;
        _ships[0].Position = new Vector3(pose.X + (draw & 0xF) * 0.0005f, pose.Y, pose.Z);
        if (tick == _options.FlipPoseTick)
        {
            var current = _ships[0].Position;
            int bits = BitConverter.SingleToInt32Bits(current.X);
            _ships[0].Position = new Vector3(BitConverter.Int32BitsToSingle(bits ^ 1), current.Y, current.Z);
        }

        if (_options.SelectedOnly && _input is not null)
            ApplySelectedOnly(tick);
        else if (_input is null)
            ApplyRecordScript(tick);
        else
            ApplyReplayScript(tick);

        _server.TickSim();
        Tick = tick;

        foreach (var evt in _pending) _server.TestCompletePendingReceive(evt);

        // Writer progress and the completion barrier: the publisher's per-tick
        // progress and the flush that closes the tick.
        var shape = _server.TestOfferShape;
        _cumulativeBytes += shape.Bytes;
        _server.TestWriteWriterProgress(shape.Packets, shape.Bytes, _cumulativeBytes, flushed: false);
        _server.FlushBroadcastSnapshots();
        _server.TestWriteWriterProgress(0, 0, _cumulativeBytes, flushed: true);
        _server.TestWriteCompletionBarrier((ulong)tick);
        _server.TestFlushOfferBytes();

        return BuildTickLine(tick);
    }

    private long _cumulativeBytes;

    /// <summary>
    /// RS-H05b — one config-boot tick. The record side drives real bot clients (their
    /// frames are the taped inputs); the replay side injects exactly the recorded
    /// arrivals and externals through the same transport/host seams and nothing else.
    /// </summary>
    private void ConfigStep(long tick)
    {
        if (_options.Mode == SideMode.Record)
        {
            _bots?.BeforeTick(tick);
            Thread.Sleep(1);   // real peers on real sockets: give the I/O a tick of wall time
        }
        else
            ApplyConfigReplay(tick);
        if (tick == _options.FlipPoseTick) FlipConfigPose(tick);
        _server.TickSim();
        Tick = tick;
        foreach (var evt in _pending) _server.TestCompletePendingReceive(evt);
        _bots?.AfterTick(tick);
        _server.TestFlushOfferBytes();
    }

    /// <summary>The controlled pose mismatch in a config-boot world: flip the lowest
    /// mantissa bit of X on the lowest-id ship that is in a sector (the synthetic world
    /// flips its own placed ship instead). With no such ship the control could never
    /// fire, so it fails loudly instead of letting the negative control pass silently.
    /// </summary>
    private void FlipConfigPose(long tick)
    {
        Ship? target = null;
        foreach (var row in _server.Ships)
            if (row.Ship.Sector is not null && (target is null || row.Ship.Id < target.Id))
                target = row.Ship;
        if (target is null)
            throw new ArgumentException($"--flip-pose {tick}: no ship is in a sector at that tick, so the control cannot fire");
        var current = target.Position;
        int bits = BitConverter.SingleToInt32Bits(current.X);
        target.Position = new Vector3(BitConverter.Int32BitsToSingle(bits ^ 1), current.Y, current.Z);
    }

    /// <summary>The config-boot replay input: the recorded arrival order and the
    /// recorded externals, replayed at the segment they were written in.</summary>
    private void ApplyConfigReplay(long tick)
    {
        ulong segment = (ulong)(tick - 1);
        if (_input!.Http.Count > 0)
            throw new InvalidOperationException(
                "the tape carries lobby HTTP exchanges: a config-boot replay needs the same lobby " +
                "client, which the fixed V1 configs do not configure");
        if (_consoleBySegment.TryGetValue(segment, out var consoles))
            foreach (var console in consoles) _server.RequestConsoleCommand(console.Line);
        if (_writerBySegment.TryGetValue(segment, out var writers))
            foreach (var w in writers) _server.TestWriteWriterProgress(w.Packets, w.Bytes, w.Cumulative, w.Flushed);
        if (_barrierBySegment.TryGetValue(segment, out var barriers))
            foreach (var b in barriers) _server.TestWriteCompletionBarrier(b.Marker);
        if (_timerBySegment.TryGetValue(segment, out var timers))
            foreach (var t in timers) _server.TestWriteTimerFire(t.Timer, t.Bits);
        if (_cancelBySegment.TryGetValue(segment, out var cancels))
            foreach (var c in cancels) _server.TestWriteCancellation(c.Source, c.Reason);

        var latePeers = _lateBySegment.TryGetValue((ulong)tick, out var late)
            ? late.Select(l => l.Peer).ToHashSet()
            : [];
        if (_arrivalsBySegment.TryGetValue(segment, out var arrivals))
        {
            var lastPerPeer = arrivals.Where(a => a.Kind == 0).GroupBy(a => a.Peer)
                .ToDictionary(g => g.Key, g => g.Last());
            foreach (var arrival in arrivals)
            {
                switch (arrival.Kind)
                {
                    case 1: Host.OnPeerJoined(new ConnectionId(arrival.Peer), arrival.Name); break;
                    case 2: Host.OnPeerLeft(new ConnectionId(arrival.Peer)); break;
                    case 3: Host.OnSessionLost(); break;
                    default:
                        if (latePeers.Contains(arrival.Peer) && ReferenceEquals(arrival, lastPerPeer[arrival.Peer]))
                            _pending.Add(_server.TestQueuePendingReceive(new ConnectionId(arrival.Peer), arrival.Body!));
                        else if (arrival.BodyKind == 0) Host.OnReceiveOwned(new ConnectionId(arrival.Peer), arrival.Body!);
                        else Host.OnReceive(new ConnectionId(arrival.Peer), arrival.Body);
                        break;
                }
            }
        }
    }

    public BotPopulation? Bots => _bots;

    private void ApplyRecordScript(long tick)
    {
        if (tick == 5) _server.RequestConsoleCommand("status");
        if (tick == 6) _server.RequestConsoleCommand("players");
        if (tick == 40) Host.OnPeerJoined(new ConnectionId(900), "Late bird");
        if (tick == 120) Host.OnPeerLeft(new ConnectionId(900));

        bool lateFrame = tick == 25;
        foreach (var (conn, _, _) in _peers)
        {
            var body = PingBody(tick);
            if (lateFrame && conn.Value == 703)
                _pending.Add(_server.TestQueuePendingReceive(conn, body));
            else
                Host.OnReceiveOwned(conn, body);
            if (tick == 90 && conn.Value == 701)
            {
                Host.OnReceiveOwned(conn, PingBody(tick + 1));
                Host.OnReceiveOwned(conn, PingBody(tick + 2));
            }
        }

        _server.TestWriteTimerFire(1, _clock.Now.UtcTicks);
        _heartbeat?.PumpAsync(periodic: true).GetAwaiter().GetResult();
    }

    private void ApplyReplayScript(long tick)
    {
        ulong segment = (ulong)(tick - 1);
        _server.TestWriteTimerFire(1, _clock.Now.UtcTicks);
        _heartbeat?.PumpAsync(periodic: true).GetAwaiter().GetResult();

        if (_consoleBySegment.TryGetValue(segment, out var consoles))
            foreach (var console in consoles) _server.RequestConsoleCommand(console.Line);

        var latePeers = _lateBySegment.TryGetValue((ulong)tick, out var late)
            ? late.Select(l => l.Peer).ToHashSet()
            : [];
        if (_arrivalsBySegment.TryGetValue(segment, out var arrivals))
        {
            var lastPerPeer = arrivals.Where(a => a.Kind == 0).GroupBy(a => a.Peer)
                .ToDictionary(g => g.Key, g => g.Last());
            foreach (var arrival in arrivals)
            {
                switch (arrival.Kind)
                {
                    case 1: Host.OnPeerJoined(new ConnectionId(arrival.Peer), arrival.Name); break;
                    case 2: Host.OnPeerLeft(new ConnectionId(arrival.Peer)); break;
                    case 3: Host.OnSessionLost(); break;
                    default:
                        if (latePeers.Contains(arrival.Peer) && ReferenceEquals(arrival, lastPerPeer[arrival.Peer]))
                            _pending.Add(_server.TestQueuePendingReceive(new ConnectionId(arrival.Peer), arrival.Body!));
                        else if (arrival.BodyKind == 0) Host.OnReceiveOwned(new ConnectionId(arrival.Peer), arrival.Body!);
                        else Host.OnReceive(new ConnectionId(arrival.Peer), arrival.Body);
                        break;
                }
            }
        }
    }

    /// <summary>The selected-event-only side: dispatch the recorded selection through
    /// the same handler the drain would call, with no scheduler and no queue. The
    /// simulated world sees the identical ordered events, so a state divergence is a
    /// sim divergence, not an admission one.</summary>
    private void ApplySelectedOnly(long tick)
    {
        var segment = _input!.Segments.FirstOrDefault(s => (long)s.Begin.Tick == tick);
        if (segment?.Drain is null) return;
        var bodies = _input.Arrivals.Where(a => a.Kind == 0).ToDictionary(a => a.Ordinal, a => a.Body!);
        foreach (var entry in segment.Drain.Selected)
        {
            byte[]? body = entry.Kind == 0 && bodies.TryGetValue(entry.Ordinal, out var b) ? b : null;
            _server.TestHandleTransportEvent(entry.Kind, new ConnectionId(entry.Peer), body);
        }
    }

    private static byte[] PingBody(long tick)
        => FedPacket.Pack([new Ping { TimeServer = (uint)(tick * 1000) }.Encode()]);

    private static ScriptedReply RecordReplyScript(int ordinal) => ordinal switch
    {
        0 => ScriptedReply.Ok("{\"id\":\"listing-1\",\"token\":\"token-1\"}"),
        1 => ScriptedReply.Lost,                 // the lost HTTP reply
        2 => ScriptedReply.Ok("{\"id\":\"listing-1\",\"token\":\"token-1\"}"),
        3 => ScriptedReply.Cancelled,            // a cancelled request
        _ => ScriptedReply.Ok("{\"id\":\"listing-1\",\"token\":\"token-1\"}"),
    };

    private TickLine BuildTickLine(long tick)
    {
        byte[] tap = TapSnapshot();
        var bytes = new byte[13 + tap.Length];
        "ALJ1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 3);   // version 3
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 0);   // flags
        bytes[8] = 0;                                                   // oracle sha length
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(9), 0);   // config digest length
        tap.CopyTo(bytes, 13);
        var step = JournalFile.Parse(bytes);

        var segment = step.Segments.Count > 0 ? step.Segments[^1] : null;
        string admission = "", carry = "", charges = "", counts = "";
        var selected = new List<string>();
        if (segment is { Drain: { } drain, End: { } end })
        {
            var bodies = step.Arrivals.Where(a => a.Kind == 0).ToDictionary(a => a.Ordinal, a => Sha8(a.Body!));
            foreach (var entry in drain.Selected)
            {
                string body = entry.Kind == 0 && bodies.TryGetValue(entry.Ordinal, out var hash) ? hash : "";
                selected.Add($"{entry.Kind}:{entry.Peer}:{body}");
            }
            var admissionCanon = new StringBuilder();
            admissionCanon.Append($"{segment.Begin.Tick}|{segment.Begin.Snapshot}|{segment.Begin.Budget}|{segment.Begin.FairShare}|");
            foreach (string entry in selected) admissionCanon.Append(entry).Append(';');
            admission = Sha(admissionCanon.ToString());

            var carryCanon = new StringBuilder();
            foreach (var lane in drain.Lanes)
            {
                carryCanon.Append(lane.Peer).Append(':').Append(lane.Entries.Count).Append(':');
                foreach (var entry in lane.Entries)
                    carryCanon.Append(entry.Kind).Append(':').Append(entry.Peer).Append(':')
                        .Append(entry.Kind == 0 && bodies.TryGetValue(entry.Ordinal, out var hash) ? hash : "").Append(';');
            }
            carry = Sha(carryCanon.ToString());

            var chargeCanon = new StringBuilder();
            foreach (var arrival in step.Arrivals)
                if (arrival.Kind == 0) chargeCanon.Append("q:").Append(arrival.Peer).Append(':').Append(arrival.Charge).Append(':').Append(Sha8(arrival.Body!)).Append(';');
            foreach (var refusal in step.Refusals)
                chargeCanon.Append("r:").Append(refusal.Peer).Append(':').Append(refusal.Outcome).Append(':').Append(refusal.Charge).Append(';');
            charges = Sha(chargeCanon.ToString());
            counts = $"{segment.Begin.Snapshot},{end.Selected},{end.Deferred},{(end.Empty ? 1 : 0)}";
        }

        var state = new List<StateLine>();
        var callbacks = new List<string>();
        foreach (var record in step.StateHashes)
        {
            if (HashStages.Phase(record.Stage) == HashStages.Callbacks)
                callbacks.Add(record.Digest);
            else
                state.Add(new StateLine(record.Stage, HashStages.Name(record.Stage), record.Digest));
        }
        var offers = step.OfferHashes
            .Select(o => new OfferLine(o.Peer, o.Stage, HashStages.Name(o.Stage), o.Digest)).ToList();

        string rng, time;
        if (_playback is null)
        {
            rng = Sha(string.Join(";", step.Draws.Select(DrawCanon)));
            time = Sha(string.Join(";", step.Times.Select(t => $"{t.Source}:{t.Site}:{t.Bits}")));
        }
        else
        {
            rng = Sha(string.Join(";", _playback.Served.Where(s => s.Tick == tick).Select(s => DrawCanon(s.Record))));
            time = Sha(string.Join(";", _clockPlayback!.Served.Where(s => s.Tick == tick)
                .Select(s => $"{s.Source}:{s.Site}:{s.Bits}")));
        }

        var ext = new StringBuilder();
        var extDetail = new List<string>();
        foreach (var console in step.Consoles)
        {
            ext.Append("C").Append(console.Tick).Append(':').Append(console.Ordinal).Append(':').Append(console.Line).Append(';');
            extDetail.Add($"console {console.Tick}:{console.Ordinal} '{console.Line}'");
        }
        foreach (var http in step.Http)
        {
            ext.Append("H").Append(http.Tick).Append(':').Append(http.Ordinal).Append(':').Append(http.Method)
               .Append(':').Append(http.Path).Append(':').Append(Convert.ToHexString(http.RequestSha, 0, 4))
               .Append(':').Append(http.Outcome).Append(':').Append(http.Status).Append(':')
               .Append(Convert.ToHexString(SHA256.HashData(http.Response), 0, 4)).Append(';');
            extDetail.Add($"http {http.Tick}:{http.Ordinal} {http.Method} {http.Path} outcome={http.Outcome} status={http.Status}");
        }
        foreach (var progress in step.WriterProgress)
        {
            ext.Append("W").Append(progress.Tick).Append(':').Append(progress.Ordinal).Append(':')
               .Append(progress.Packets).Append(':').Append(progress.Bytes).Append(':')
               .Append(progress.Cumulative).Append(':').Append(progress.Flushed ? 1 : 0).Append(';');
            extDetail.Add($"writer {progress.Tick}:{progress.Ordinal} pkts={progress.Packets} bytes={progress.Bytes} cum={progress.Cumulative} flushed={progress.Flushed}");
        }
        foreach (var barrier in step.Barriers)
        {
            ext.Append("B").Append(barrier.Tick).Append(':').Append(barrier.Ordinal).Append(':')
               .Append(barrier.Marker).Append(':').Append(barrier.Pending).Append(';');
            extDetail.Add($"barrier {barrier.Tick}:{barrier.Ordinal} marker={barrier.Marker} pending={barrier.Pending}");
        }
        foreach (var timer in step.Timers)
        {
            ext.Append("T").Append(timer.Tick).Append(':').Append(timer.Ordinal).Append(':')
               .Append(timer.Timer).Append(':').Append(timer.Bits).Append(';');
            extDetail.Add($"timer {timer.Tick}:{timer.Ordinal} id={timer.Timer} at={timer.Bits}");
        }
        foreach (var cancel in step.Cancellations)
        {
            ext.Append("X").Append(cancel.Tick).Append(':').Append(cancel.Ordinal).Append(':')
               .Append(cancel.Source).Append(':').Append(cancel.Reason).Append(';');
            extDetail.Add($"cancel {cancel.Tick}:{cancel.Ordinal} source={cancel.Source} reason={cancel.Reason}");
        }
        foreach (var late in step.LateReady)
        {
            ext.Append("L").Append(late.Tick).Append(':').Append(late.Peer).Append(':').Append(late.Sequence).Append(';');
            extDetail.Add($"late-ready {late.Tick} peer={late.Peer} sequence={late.Sequence}");
        }

        return new TickLine((ulong)tick, "", admission, carry, charges, counts, selected, state, offers, callbacks,
            rng, time, Sha(ext.ToString()), _heartbeat?.TestStateSnapshot ?? "", extDetail);
    }

    private static string DrawCanon(RngDrawRecord draw) =>
        $"{draw.Stream}:{draw.Site}:{draw.Ordinal}:{draw.Operation}:{draw.ArgumentA}:{draw.ArgumentB}:{draw.ResultBits}";

    /// <summary>The records written since the last <see cref="Step"/> began, as an
    /// immutable snapshot (the tap is appended from receive threads too).</summary>
    private byte[] TapSnapshot()
    {
        lock (_tapGate) return _tap.ToArray();
    }

    private static string Sha8(byte[] body) => Convert.ToHexString(SHA256.HashData(body), 0, 8);

    private static string Sha(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>The checkpoint: tick, per-stream ordinals and the drain/whole digest.</summary>
    public Checkpoint Checkpoint()
    {
        var drain = LastStateDigest(HashStages.Compose(HashStages.Drain, HashFamilies.Whole));
        long[] ordinals = _server.TestStreamOrdinals();
        return new Checkpoint(Tick, ordinals[0], drain,
            _playback is null ? null : Enumerable.Range(1, 9).Select(s => _playback.Cursor((ushort)s)).ToArray(),
            _clockPlayback is null ? null : _clockPlayback.Served.Count);
    }

    private string LastStateDigest(byte stage)
    {
        byte[] tap = TapSnapshot();
        var bytes = new byte[13 + tap.Length];
        "ALJ1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 3);
        tap.CopyTo(bytes, 13);
        var step = JournalFile.Parse(bytes);
        var record = step.StateHashes.LastOrDefault(r => r.Stage == stage);
        return record?.Digest ?? "";
    }

    /// <summary>The field dump for the drill-down: writes the labelled canonical spans
    /// of one stage/family to <paramref name="path"/> and returns the canonical digest.</summary>
    public string Dump(byte stage, string path)
    {
        byte family = HashStages.Family(stage);
        return _server.TestDumpCanonical(stage, family, path);
    }

    public void Dispose()
    {
        _bots?.Dispose();
        _heartbeat?.Dispose();
        _server.Dispose();
    }
}