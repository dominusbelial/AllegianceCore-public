using System.Security.Cryptography;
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

namespace RsOracle.State;

/// <summary>
/// RS-H04 — the shared state/offer hash scenario. Compiled into the proof runner
/// (<c>tools/rs-oracle/state-hash-runner</c>) and into the test project (the P895
/// fixture pattern), so the two fresh OS processes the test spawns run exactly the
/// same code as an in-process test.
/// </summary>
/// <remarks>
/// One seeded, crowded world (64 ships in one sector, two sides, real CVH collision
/// hulls), 32 recorded ticks at a fixed 20 Hz sim clock, a real transport join and a
/// real leave. Deterministic by construction: the mission RNG is the seeded
/// <c>benchmarkSeed</c> stream, the sim clock is injected, and every peer id is a
/// literal. The artwork corpus is required (the scenario loads the real static core
/// and hull geometry); the runner reports its absence instead of substituting data.
/// </remarks>
public static class StateHashScenario
{
    public const int Seed = 0x5EED;
    public const int DefaultTicks = 32;
    public const int Ships = 64;
    public const int Viewers = 4;

    /// <summary>Options that let the sensitivity proofs perturb exactly one thing.</summary>
    public sealed record Options
    {
        public int Ticks { get; init; } = DefaultTicks;
        /// <summary>Flip one float bit of ship 0's X position at this tick (1-based).</summary>
        public int PerturbPositionTick { get; init; } = -1;
        /// <summary>Flip one digest-only byte of a peer's offered packet at this tick.</summary>
        public (int Tick, uint Peer, int Offset)? PerturbOffer { get; init; }
        /// <summary>Two identical equal-time frames from peers A/B at this tick; the
        /// flag reverses their arrival order (a tie swap).</summary>
        public (int Tick, bool Reversed)? Tie { get; init; }
        /// <summary>Attach the journal recorder (false = the recorder-off control).</summary>
        public bool Journal { get; init; } = true;
        /// <summary>MA043 — write the developer hit log here; it must change nothing.</summary>
        public string? HitLocationLog { get; init; }
        /// <summary>SB1 — write the battle log into this folder; it must change nothing.</summary>
        public string? BattleLogFolder { get; init; }
        /// <summary>TF14 — wait for the publisher after every tick before the next one is
        /// simulated. The publisher sheds superseded keyed streams and coalesces snapshots
        /// when it falls behind (P608/P788c latest-wins), so without this the set of
        /// published packets depends on how much CPU the publishing thread got, not on the
        /// option under test. Costs timing only: the drain is excluded from the tick mean.</summary>
        public bool DrainPerTick { get; init; }
        /// <summary>MA041 — switch the movement report on; it must change nothing.</summary>
        public bool MovementReport { get; init; }
        /// <summary>Dump the boot-time static world (rocks/treasures) for field-level diffs.</summary>
        public bool DumpWorld { get; init; }
    }

    /// <summary>What one run produced: the parsed digest records in tape order plus a
    /// byte-exact digest of the packets actually published.</summary>
    public sealed record Result(
        IReadOnlyList<string> HashRecords,
        string CaptureDigest,
        string WorldDigest,
        int StateRecords,
        int OfferRecords,
        int CallbackRecords,
        int JoinRecords,
        int LeaveRecords,
        long TapeBytes,
        double TickMeanMs,
        long AllocatedPerTick)
    {
        public string Summary => string.Join("\n", HashRecords) + "\ncapture=" + CaptureDigest + "\nworld=" + WorldDigest
            + $"\ntickMeanMs={TickMeanMs:0.###} allocatedPerTick={AllocatedPerTick}";
    }

    private sealed record Captured(uint Peer, int Key, bool Guaranteed, byte[] Bytes);

    public static ServerConfig Config() => new()
    {
        ArtPath = ExternalPaths.Resolve(ExternalResourceKind.Artwork),
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        BenchmarkSeed = Seed,
        Broadcast = new() { ImmutableSnapshot = true, EncodeOnce = true, ShipUpdateModel = "native" },
        // Deterministic cadence: a fixed time scale (manual wins over auto), so the
        // measured tick cost can never change sim dt between processes.
        LiveSettings = new() { TimeScale = 1.0 },
        Games =
        [
            new()
            {
                Name = "RS-H04 crowded",
                Map = "XXV_simple.igc",
                Teams = 2,
                CivIds = [1, 3],
                SideNames = ["Alpha", "Bravo"],
            },
        ],
    };

    /// <summary>Run the scenario and return (tape bytes when recording, the parsed
    /// digest stream and the capture digest). The caller owns the tape file.</summary>
    public static Result Run(Options options, string? tapePath)
    {
        string? previous = Environment.GetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL");
        try
        {
            if (options.Journal)
                Environment.SetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL",
                    tapePath ?? throw new ArgumentNullException(nameof(tapePath)));
            else
                Environment.SetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL", null);

            return RunCore(options, tapePath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL", previous);
        }
    }

    private static Result RunCore(Options options, string? tapePath)
    {
        string captureDigest, worldDigest;
        double tickMeanMs;
        long allocatedPerTick;
        using (var server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(Seed) })
        {
            double now = 0;
            server.TestUpdateCadenceClock = () => now;
            var config = Config();
            config.HitLocationLog = options.HitLocationLog;
            config.MovementReport = options.MovementReport;
            if (options.BattleLogFolder is { } battles) config.BattleLog = new() { Enabled = true, Folder = battles };
            server.Boot(config);
            var mission = server.TestMission ?? throw new InvalidOperationException("no mission booted");
            var sector = server.TestSectors[0];
            // Real hull geometry: the crowded pairs below produce actual collisions.
            sector.CollisionHulls = new CollisionHullCache(name =>
            {
                string path = Path.Combine(Config().ArtPath, name + ".cvh");
                return File.Exists(path) ? CvhReader.Parse(File.ReadAllText(path)) : null;
            });

            if (options.DumpWorld) DumpStaticWorld(mission);
            var ships = PlaceCrowd(mission, sector);
            var peers = SeedPeers(server, ships);
            mission.Stage = MissionStage.Started;

            var captured = new List<Captured>();
            var gate = new object();
            server.TestPublicationCapture = (peer, bytes, key, guaranteed) =>
            {
                lock (gate) captured.Add(new Captured(peer.Value, key, guaranteed, bytes));
            };
            if (options.PerturbOffer is { } perturb)
                server.TestOfferPerturbation = ((uint)perturb.Tick, perturb.Peer, perturb.Offset);

            long allocStart = GC.GetAllocatedBytesForCurrentThread();
            var tickClock = System.Diagnostics.Stopwatch.StartNew();
            long drainTicks = 0;
            for (int tick = 0; tick < options.Ticks; tick++)
            {
                now = tick / 20d;
                if (tick == options.PerturbPositionTick)
                    FlipLowestMantissaBit(ships[0]);
                if (options.Tie is { } tie && tick == tie.Tick)
                    QueueTie(server, peers, tie.Reversed);
                if (tick == 10)
                    ((ITransportSite)server.TestHost).OnPeerJoined(new ConnectionId(900), "Late bird");
                if (tick == 20)
                    ((ITransportSite)server.TestHost).OnPeerLeft(new ConnectionId(900));
                server.TickSim();
                // TF14 — observation, not simulation: every frame of this tick reaches the
                // wire before the next tick exists, so no scheduler-dependent shedding or
                // coalescing can change what the caller compares.
                if (options.DrainPerTick)
                {
                    long drainStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    server.TestPublisher?.Flush();
                    drainTicks += System.Diagnostics.Stopwatch.GetTimestamp() - drainStart;
                }
            }
            tickClock.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocStart;
            server.FlushBroadcastSnapshots();
            tickMeanMs = Math.Max(0, tickClock.Elapsed.TotalMilliseconds
                - drainTicks * 1000d / System.Diagnostics.Stopwatch.Frequency) / Math.Max(1, options.Ticks);
            allocatedPerTick = allocated / Math.Max(1, options.Ticks);
            captureDigest = CaptureDigest(captured);
            // The same canonical world digest with the recorder ON or OFF: the hash
            // itself must never change the state it observes.
            var canon = new CanonicalBytes();
            StateCanon.WriteWorld(canon, StateCanon.OrderMissions([mission]), HashFamilies.Whole, null);
            var (w0, w1, w2, w3) = StateCanon.Digest(canon);
            worldDigest = $"{w0:x16}{w1:x16}{w2:x16}{w3:x16}";
        }
        if (!options.Journal)
            return new Result([], captureDigest, worldDigest, 0, 0, 0, 0, 0, 0, tickMeanMs, allocatedPerTick);
        var tape = JournalFile.ReadFile(tapePath!);
        var records = new List<string>();
        foreach (var record in tape.StateHashes)
            records.Add($"S {record.Tick} {HashStages.Name(record.Stage)} {record.Digest}");
        foreach (var record in tape.OfferHashes)
            records.Add($"O {record.Tick} {record.Peer} {HashStages.Name(record.Stage)} {record.Digest}");
        return new Result(records, captureDigest, worldDigest,
            tape.StateHashes.Count, tape.OfferHashes.Count,
            tape.StateHashes.Count(r => HashStages.Phase(r.Stage) == HashStages.Callbacks),
            tape.Arrivals.Count(a => a.Kind == 1), tape.Arrivals.Count(a => a.Kind == 2),
            new FileInfo(tapePath!).Length, tickMeanMs, allocatedPerTick);
    }

    private static void DumpStaticWorld(Mission mission)
    {
        foreach (var sector in mission.Sectors.OrderBy(s => s.Id))
        {
            Console.WriteLine($"W sector {sector.Id} rocks={sector.Mineable.Count} treasures={sector.Models.OfType<Treasure>().Count()}");
            foreach (var rock in sector.Mineable.OrderBy(r => r.Data.AsteroidId))
                Console.WriteLine($"W rock {rock.Data.AsteroidId} pos={rock.Data.Position[0]:R},{rock.Data.Position[1]:R},{rock.Data.Position[2]:R} " +
                    $"ore={rock.OreRemaining:R} max={rock.OreMax:R} frac={rock.Fraction:R}");
            foreach (var treasure in sector.Models.OfType<Treasure>().OrderBy(t => t.Id))
                Console.WriteLine($"W treasure {treasure.Id} pos={BitConverter.SingleToInt32Bits(treasure.Position.X):X} " +
                    $"created={treasure.CreatedAt:R} expire={treasure.ExpireAt:R} amount={treasure.Amount}");
        }
    }

    /// <summary>64 ships in two overlapping clouds inside the one sector. Fixed ids,
    /// positions and velocities (no random placement), so the run is reproducible.</summary>
    private static List<Ship> PlaceCrowd(Mission mission, Sector sector)
    {
        var hull = mission.Core.HullTypes.Values
            .Where(h => h.HitPoints > 0 && h.MaxEnergy > 0)
            .OrderBy(h => h.HullId).First();
        var ships = new List<Ship>();
        for (short i = 0; i < Ships; i++)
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
            mission.PlaceShip(ship, sector);
            ships.Add(ship);
        }
        return ships;
    }

    private static List<(ConnectionId Conn, Ship Ship, Sector Sector)> SeedPeers(Srv server, List<Ship> ships)
    {
        var sector = server.TestSectors[0];
        var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>();
        for (int i = 0; i < Viewers; i++) peers.Add((new ConnectionId((uint)(700 + i)), ships[i], sector));
        server.TestSeedPeers(peers);
        foreach (var peer in peers) peer.Ship.Name = "P" + peer.Conn.Value;
        return peers;
    }

    /// <summary>Two identical PING frames from two different peers in one drain: equal
    /// dispatch time, and the reversed flag swaps their arrival (queue) order.</summary>
    private static void QueueTie(Srv server, List<(ConnectionId Conn, Ship Ship, Sector Sector)> peers, bool reversed)
    {
        byte[] body = FedPacket.Pack([new Ping { TimeServer = 20_000 }.Encode()]);
        var host = (ITransportSite)server.TestHost;
        uint first = reversed ? peers[1].Conn.Value : peers[0].Conn.Value;
        uint second = reversed ? peers[0].Conn.Value : peers[1].Conn.Value;
        host.OnReceiveOwned(new ConnectionId(first), body);
        host.OnReceiveOwned(new ConnectionId(second), body);
    }

    private static void FlipLowestMantissaBit(Ship ship)
    {
        int bits = BitConverter.SingleToInt32Bits(ship.Position.X);
        ship.Position = new Vector3(BitConverter.Int32BitsToSingle(bits ^ 1), ship.Position.Y, ship.Position.Z);
    }

    /// <summary>Order-independent, byte-exact digest of every published packet: sort the
    /// captured frames by (peer, key, guarantee, bytes) then hash peer/key/flags/bytes.</summary>
    private static string CaptureDigest(List<Captured> captured)
    {
        var ordered = captured
            .OrderBy(c => c.Peer).ThenBy(c => c.Key).ThenBy(c => c.Guaranteed)
            .ThenBy(c => Convert.ToHexString(SHA256.HashData(c.Bytes)), StringComparer.Ordinal)
            .ToList();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[13];
        foreach (var frame in ordered)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header, frame.Peer);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header[4..], frame.Key);
            header[8] = (byte)(frame.Guaranteed ? 1 : 0);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(header[9..], (uint)frame.Bytes.Length);
            hash.AppendData(header);
            hash.AppendData(frame.Bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>The first differing record between two runs: index, both records and the
    /// composed stage/tick parsed out of them. Used by the sensitivity proofs.</summary>
    public static int FirstDifference(Result a, Result b, out string expected, out string actual)
    {
        int count = Math.Min(a.HashRecords.Count, b.HashRecords.Count);
        for (int i = 0; i < count; i++)
        {
            if (a.HashRecords[i] != b.HashRecords[i])
            {
                expected = a.HashRecords[i];
                actual = b.HashRecords[i];
                return i;
            }
        }
        expected = count < a.HashRecords.Count ? a.HashRecords[count] : "(end)";
        actual = count < b.HashRecords.Count ? b.HashRecords[count] : "(end)";
        return count;
    }
}
