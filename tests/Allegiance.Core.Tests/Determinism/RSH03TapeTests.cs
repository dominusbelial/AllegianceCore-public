using System.Globalization;
using System.Text;
using Allegiance.ClientCore.MonoGame.Tests;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.TestInfra;
using RsOracle.Journal;
using Xunit;

namespace Allegiance.Core.Tests.Determinism;

/// <summary>
/// RS-H03 — the time/RNG tape. One short scenario (seed → warp exits → weapon fire
/// with dispersion → treasure spawn → map generation → clock samples) is recorded
/// into the RS-H02 journal's typed <c>RngDraw</c> (0x0101) and <c>TimeSample</c>
/// (0x0100) records twice, replayed from the tape through the test-only playback
/// providers, and perturbed three ways (a skipped draw, an added draw, a rebound
/// draw) so each fails at the caller that diverged. The recorder-off hot path is
/// proved allocation-free and its draws are compared against a golden taken from
/// base <c>0c8624df</c> (<c>Fixtures/RSH03RngGolden.txt</c>).
/// </summary>
[Trait("Tier", "Fast")]
[Trait("Requires", "Artwork")]
[Collection(AllocationMeasurementCollection.Name)]
public sealed class RSH03TapeTests
{
    private const int Seed = 0x5EED;
    private const int WarpSeed = Seed ^ 0x57415250;

    // ── fixtures ────────────────────────────────────────────────────────────

    private static readonly Lazy<StaticCore> Core = new(MapGenTestCore.LoadRepresentative);

    private static readonly Lazy<MissionMap> SomeMap = new(() =>
    {
        foreach (var path in Corpus.Files)
        {
            IgcFile file;
            try { file = IgcReader.ParseFile(path); }
            catch { continue; }
            if (file.Wrapper != IgcWrapper.DataSize) continue;
            var map = MissionMap.Load(file);
            if (map.Clusters.Count > 0) return map;
        }
        throw new InvalidOperationException("no non-empty map found in corpus");
    });

    private static IReadOnlyList<SideSpec> SideSpecs() =>
        [new SideSpec(0, "Team 1", Core.Value.Civilizations.Values
            .OrderBy(c => c.CivilizationId).First().CivilizationId)];

    /// <summary>A hull with energy/ammo and a fixed mount 0 paired with a projectile
    /// weapon that actually disperses — the draw RS-H03 has to tape.</summary>
    private static readonly Lazy<(DataHullTypeIGC Hull, DataPartTypeIGC.Weapon Weapon)> Spread =
        new(() =>
        {
            var core = Core.Value;
            foreach (var hull in core.HullTypes.Values
                         .Where(h => h.MaxEnergy > 0 && h.MaxAmmo > 0 && h.Hardpoints.Length > 0 && h.Hardpoints[0].Fixed)
                         .OrderBy(h => h.HullId))
            {
                foreach (var p in core.PartTypes.Values.Where(p => p.EquipmentType == EquipmentType.Weapon)
                             .Select(p => (DataPartTypeIGC.Weapon)p.Type)
                             .Where(w => w.Dispersion > 0f && w.EnergyPerShot <= hull.MaxEnergy)
                             .OrderBy(w => w.ProjectileTypeId))
                {
                    if (core.ProjectileTypes.ContainsKey(p.ProjectileTypeId)) return (hull, p);
                }
            }
            throw new InvalidOperationException("no dispersing weapon in the representative core");
        });

    // ── the scenario ────────────────────────────────────────────────────────

    private sealed class Harness : IDisposable
    {
        private readonly MemoryStream _stream = new();
        internal readonly InboundJournal Journal;
        internal readonly Mission Mission;
        internal readonly IClockSource Clock;

        internal Harness(Func<Random>? playbackMission = null, Func<Random>? playbackWarp = null)
        {
            Journal = new InboundJournal(_stream,
                "rs-h03-test",
                InboundJournal.Digest(ServerHost.JournalConfig(decouple: false)),
                decouple: false, bufferBytes: 1 << 16, maxBytes: 1 << 24);
            Clock = new RecordingClock(Journal);
            var missionRandom = playbackMission?.Invoke()
                ?? new RecordingRandom(new Random(Seed), TapeStreams.Mission, Journal);
            Mission = Mission.Assemble(Core.Value, SomeMap.Value, SideSpecs(), new NullIgcSite(),
                initialTime: 0.0, random: missionRandom);
            Mission.Stage = MissionStage.Started;
            WarpRandom = playbackWarp?.Invoke()
                ?? new RecordingRandom(new Random(WarpSeed), TapeStreams.Warp, Journal);
        }

        internal Random WarpRandom { get; }

        internal byte[] Finish()
        {
            Journal.Flush();
            return _stream.ToArray();
        }

        public void Dispose() => Journal.Dispose();
    }

    /// <summary>Runs the whole scenario and returns its tape plus a text digest of
    /// every sim output it produced (projectile pose, treasure pose/amount, warp
    /// pose and roll delta, map counts).</summary>
    private static (byte[] Tape, string Outputs) Run(
        Func<Random>? playbackMission = null, Func<Random>? playbackWarp = null)
    {
        using var h = new Harness(playbackMission, playbackWarp);
        var output = new StringBuilder();

        // 1. seed stream: the mission generator's own first draws.
        var rng = h.Mission.Random;
        output.Append("mission.next=").Append(Rng.Next(rng, TapeSites.ShipRoll, 1000)).Append(';');
        output.Append("mission.double=")
            .Append(Rng.NextDouble(rng, TapeSites.MissionRandomCreate).ToString("R", CultureInfo.InvariantCulture))
            .Append(';');

        // 2. warp exits: the five native draws (pitch, yaw, roll, up, right),
        //    fsship.cpp:113-132, on their own stream.
        for (int exit = 0; exit < 2; exit++)
        {
            var orientation = new Orientation();
            var result = AlephExit.Apply(orientation,
                new Vector3(10f, 0f, 0f), 50f,
                new Vector3(1000f, 20f, -30f), new Vector3(0f, 0f, -1f),
                new Vector3(5f, 0f, 0f), new Vector3(0f, 0f, -80f), 200f, 14f, 15f,
                h.WarpRandom);
            output.Append("warp.pos=").Append(Format(result.Position))
                .Append(" vel=").Append(Format(result.Velocity))
                .Append(" roll=").Append(result.RollRateDelta.ToString("R", CultureInfo.InvariantCulture)).Append(';');
        }

        // 3. weapon fire with dispersion through the real weapon tick
        //    (weaponIGC.cpp:262-267 draws `r` then `a` per shot).
        var (hull, weaponType) = Spread.Value;
        var ship = new Ship(9301, hull, new Vector3(10f, -20f, 30f), Vector3.Zero, Orientation.Identity);
        var sector = h.Mission.Sectors[0];
        h.Mission.PlaceShip(ship, sector);
        ship.StateM |= ShipControlState.AllWeapons;
        ship.Ammo = 1;
        var weapon = ship.MountWeapon(weaponType);
        weapon.Update(0.0);
        weapon.Update(weapon.GetDtBurst() + 0.002);
        var projectile = Assert.Single(sector.Models.OfType<Projectile>());
        output.Append("fire.pos=").Append(Format(projectile.Position))
            .Append(" vel=").Append(Format(projectile.Velocity)).Append(';');

        // 4. treasure spawn: weighted set choice + native placement (missionigc.cpp:4125-4214).
        short setId = Core.Value.TreasureSets.Keys.OrderBy(k => k).First();
        var treasure = h.Mission.GenerateTreasure(0.0, sector, setId, h.Mission.Random);
        output.Append("treasure=").Append(treasure is null ? "null"
            : Format(treasure.Position) + " amount=" + treasure.Amount).Append(';');

        // 5. a real map generation on its own seeded stream (common.cpp:3020-3079).
        var civIds = Core.Value.Civilizations.Values.OrderBy(c => c.CivilizationId)
            .Where(c => c.InitialStationTypeId != -1 && Core.Value.StationTypes.ContainsKey(c.InitialStationTypeId))
            .Take(2).Select(c => (int)c.CivilizationId).ToArray();
        var pmp = new MapGenParams { Type = MapGenType.SingleRing, Teams = 2, CivIds = civIds, Seed = 4242 };
        var map = MissionMapGenerator.Generate(pmp, Core.Value, 0.0, h.Journal);
        output.Append("map=").Append(map.Clusters.Count).Append('/').Append(map.Warps.Count)
            .Append('/').Append(map.Stations.Count).Append('/').Append(map.Asteroids.Count).Append(';');

        // 6. clock samples. The two the tick computes are recorded as computed values
        //    (identical in every run); the monotonic sample is a fixed value passed to
        //    the same helper the server's cadence site uses.
        _ = TapeClock.Sample(h.Clock, TimeSources.SimSeconds, TapeSites.SimDt, 0.05);
        _ = TapeClock.Sample(h.Clock, TimeSources.TimeScale, TapeSites.TimeScaleSample, 1.0);
        _ = TapeClock.SampleLong(h.Clock, TimeSources.MonotonicMilliseconds, TapeSites.CadenceClock, 1000L);

        return (h.Finish(), output.ToString());
    }


    private static int HeaderLength(byte[] bytes)
    {
        int pos = 8;
        int sha = bytes[pos++];
        pos += sha;
        uint digest = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos));
        return pos + 4 + (int)digest;
    }

    /// <summary>Zeroes the argument/result bytes of every cookie-stream GUID record
    /// (operation 8) so the byte comparison covers everything except OS entropy.</summary>
    private static byte[] MaskGuids(byte[] bytes)
    {
        var copy = (byte[])bytes.Clone();
        int pos = HeaderLength(copy);
        while (pos + 6 <= copy.Length)
        {
            uint length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(pos));
            ushort kind = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(pos + 4));
            int payload = pos + 6;
            if (kind == 0x0101 && payload + 48 <= copy.Length
                && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(payload + 20)) == RngOperations.Guid)
            {
                copy.AsSpan(payload + 24, 24).Clear();
            }
            pos = payload + (int)length;
        }
        return copy;
    }

    private static string Format(Vector3 v) => string.Create(CultureInfo.InvariantCulture,
        $"{v.X:R},{v.Y:R},{v.Z:R}");

    // ── 1. two runs record identical typed streams ──────────────────────────

    [SkippableFact]
    public void Two_runs_record_byte_identical_draw_and_timestamp_streams()
    {
        Require.Artwork();
        var a = Run();
        var b = Run();
        var dump = Environment.GetEnvironmentVariable("ALLEGIANCE_RSH03_TAPE_DUMP");
        if (!string.IsNullOrWhiteSpace(dump)) File.WriteAllBytes(dump, a.Tape);
        Assert.Equal(a.Outputs, b.Outputs);
        // Byte for byte, except the 24 argument/result bytes of a cookie-stream GUID:
        // that value is OS entropy by design (Guid.NewGuid), so it is the one record a
        // replay serves from the tape instead of regenerating. Everything else - every
        // numeric draw, its stream/site/ordinal/operation/bounds, every timestamp - is
        // identical.
        Assert.Equal(MaskGuids(a.Tape), MaskGuids(b.Tape));

        var tape = JournalFile.Parse(a.Tape);
        // RS-H05 bumped the format to v3 (injected externals); the RS-H03 records it
        // replays here keep their v2 layout.
        Assert.Equal(3, tape.Header.FormatVersion);
        Assert.NotEmpty(tape.Draws);
        Assert.NotEmpty(tape.Times);
        Assert.Contains(tape.Draws, d => d.Stream == TapeStreams.Mission && d.Site == TapeSites.WeaponSpread);
        Assert.Contains(tape.Draws, d => d.Stream == TapeStreams.Warp && d.Site == TapeSites.WarpExitSeed);
        Assert.Contains(tape.Draws, d => d.Stream == TapeStreams.Map);
        Assert.Contains(tape.Draws, d => d.Stream == TapeStreams.Mission && d.Site == TapeSites.TreasureChoice);
        Assert.Contains(tape.Times, t => t.Source == TimeSources.SimSeconds && t.Site == TapeSites.SimDt);
        Assert.Contains(tape.Times, t => t.Source == TimeSources.TimeScale && t.Site == TapeSites.TimeScaleSample);
        Assert.Contains(tape.Times, t => t.Source == TimeSources.MonotonicMilliseconds && t.Site == TapeSites.CadenceClock);
        // Ordinals are contiguous per stream: no draw was added, skipped or reordered.
        foreach (var group in tape.Draws.GroupBy(d => d.Stream))
            Assert.Equal(group.Select(d => d.Ordinal), Enumerable.Range(0, group.Count()).Select(i => (long)i));
        // RS-H04 item 0 — the full short scenario records ZERO catch-all draws: every
        // draw it makes names its caller through the seam.
        Assert.DoesNotContain(tape.Draws, d => d.Site == TapeSites.Unrouted);
    }

    /// <summary>RS-H04 item 0 — the whole RS-H03 scenario (seed, warp exits, weapon
    /// dispersion, treasure spawn, a map generation, clock samples) leaves no draw on
    /// the <see cref="TapeSites.Unrouted"/> catch-all: every receiver it draws from is
    /// routed through <see cref="Rng"/> with a named site.</summary>
    [SkippableFact]
    public void Full_short_scenario_records_zero_unrouted_draws()
    {
        Require.Artwork();
        var (tapeBytes, _) = Run();
        var tape = JournalFile.Parse(tapeBytes);
        Assert.NotEmpty(tape.Draws);
        Assert.DoesNotContain(tape.Draws, d => d.Site == TapeSites.Unrouted);
        // Every draw names a real site code (0 is not a site: ids start at 1).
        Assert.All(tape.Draws, d => Assert.NotEqual(0, (int)d.Site));
    }

    // ── 2. playback reproduces the same sim outputs ─────────────────────────

    [SkippableFact]
    public void Replaying_the_tape_reproduces_the_sim_outputs()
    {
        Require.Artwork();
        var recorded = Run();
        var tape = JournalFile.Parse(recorded.Tape);
        var playback = new TapePlayback(tape);

        var replayed = Run(
            playbackMission: () => new PlaybackRandom(playback, TapeStreams.Mission),
            playbackWarp: () => new PlaybackRandom(playback, TapeStreams.Warp));

        Assert.Equal(recorded.Outputs, replayed.Outputs);
    }

    // ── 3. sensitivity: each perturbation fails at its caller ───────────────

    /// <summary>A five-draw sequence on two streams: weapon draw, weapon draw,
    /// treasure bound draw, treasure double, warp single. Recorded at the same sites
    /// the scenario uses, so a perturbation is compared against a real tape.</summary>
    private static byte[] RecordMiniSequence()
    {
        using var stream = new MemoryStream();
        using var journal = new InboundJournal(stream, "rs-h03-sensitivity",
            InboundJournal.Digest(ServerHost.JournalConfig(decouple: false)), decouple: false,
            bufferBytes: 4096, maxBytes: 1 << 20);
        var mission = new RecordingRandom(new Random(Seed), TapeStreams.Mission, journal);
        var warp = new RecordingRandom(new Random(WarpSeed), TapeStreams.Warp, journal);
        _ = Rng.NextDouble(mission, TapeSites.WeaponSpread);
        _ = Rng.NextDouble(mission, TapeSites.WeaponSpread);
        _ = Rng.Next(mission, TapeSites.TreasureChoice, 1, 100);
        _ = Rng.NextDouble(mission, TapeSites.TreasurePositionZ);
        _ = Rng.NextSingle(warp, TapeSites.WarpExitSeed);
        journal.Flush();
        return stream.ToArray();
    }

    private static void ReplayMiniSequence(IDrawSource source,
        bool skipSecondDraw = false, bool addDraw = false, int rebound = 100)
    {
        var mission = new PlaybackRandom(source, TapeStreams.Mission);
        var warp = new PlaybackRandom(source, TapeStreams.Warp);
        _ = Rng.NextDouble(mission, TapeSites.WeaponSpread);
        if (!skipSecondDraw) _ = Rng.NextDouble(mission, TapeSites.WeaponSpread);
        if (addDraw) _ = Rng.NextDouble(mission, TapeSites.WeaponSpread);
        _ = Rng.Next(mission, TapeSites.TreasureChoice, 1, rebound);
        _ = Rng.NextDouble(mission, TapeSites.TreasurePositionZ);
        _ = Rng.NextSingle(warp, TapeSites.WarpExitSeed);
    }

    [Fact]
    public void Skipping_one_draw_fails_at_the_next_caller_with_its_ordinal()
    {
        var playback = new TapePlayback(JournalFile.Parse(RecordMiniSequence()));
        var error = Assert.Throws<TapeDivergenceException>(() => ReplayMiniSequence(playback,
            skipSecondDraw: true));
        Assert.Equal(TapeStreams.Mission, error.Stream);
        Assert.Equal(TapeSites.TreasureChoice, error.Site);   // the next mission-stream caller
        Assert.Equal(1, error.Ordinal);                       // it asked for ordinal 1 ...
        Assert.Contains("site=5 ordinal=1", error.Expected);   // ... the tape's next draw is the skipped one
        Assert.Contains("RngDraw mismatch", error.Message);
    }

    [Fact]
    public void Adding_one_draw_fails_at_the_added_caller()
    {
        var playback = new TapePlayback(JournalFile.Parse(RecordMiniSequence()));
        var error = Assert.Throws<TapeDivergenceException>(() => ReplayMiniSequence(playback,
            addDraw: true));
        Assert.Equal(TapeStreams.Mission, error.Stream);
        Assert.Equal(TapeSites.WeaponSpread, error.Site);     // the extra draw's caller
        Assert.Equal(2, error.Ordinal);                       // it asked for ordinal 2 ...
        Assert.Contains("site=6 ordinal=2", error.Expected);   // ... the tape's next draw is the treasure bound
    }

    [Fact]
    public void Changing_a_draws_bound_fails_at_that_caller()
    {
        var playback = new TapePlayback(JournalFile.Parse(RecordMiniSequence()));
        var error = Assert.Throws<TapeDivergenceException>(() => ReplayMiniSequence(playback,
            rebound: 101));
        Assert.Equal(TapeStreams.Mission, error.Stream);
        Assert.Equal(TapeSites.TreasureChoice, error.Site);
        Assert.Contains("args=(1,101)", error.Actual);        // the rebound bound the code asked for
        Assert.Contains("args=(1,100)", error.Expected);      // the recorded bound
    }

    // ── 4. recorder off: zero allocations, identical to base ────────────────

    [Fact]
    public void Recorder_off_costs_no_allocation_on_the_weapon_draw_path()
    {
        var rng = new Random(Seed);
        double sink = 0;
        for (int i = 0; i < 64; i++) sink += Rng.NextDouble(rng, TapeSites.WeaponSpread);   // warm up
        long allocated;
        using (new NoGcAllocationWindow())
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4096; i++) sink += Rng.NextDouble(rng, TapeSites.WeaponSpread);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, allocated);
        Assert.True(sink > 0);
    }

    [Fact]
    public void Monotonic_clock_read_records_the_value_it_returned()
    {
        using var stream = new MemoryStream();
        using var journal = new InboundJournal(stream, "rs-h03-clock",
            InboundJournal.Digest(ServerHost.JournalConfig(decouple: false)), decouple: false,
            bufferBytes: 4096, maxBytes: 1 << 20);
        var clock = new RecordingClock(journal);
        long first = TapeClock.Monotonic(clock, TapeSites.CadenceClock);
        journal.Flush();
        var tape = JournalFile.Parse(stream.ToArray());
        var sample = Assert.Single(tape.Times);
        Assert.Equal(TimeSources.MonotonicTicks, sample.Source);
        Assert.Equal(TapeSites.CadenceClock, sample.Site);
        Assert.Equal(first, sample.Bits);
        Assert.True(first > 0);
    }

    [Fact]
    public void Draws_match_the_golden_taken_from_base_0c8624df()
    {
        var golden = Golden.Parse(ReadFixture("RSH03RngGolden.txt"));
        var mission = new Random(Seed);
        AssertGoldenDouble(golden, "mission.double", 8, () => mission.NextDouble());
        AssertGoldenSingle(golden, "mission.single", 8, () => mission.NextSingle());
        AssertGoldenInt(golden, "mission.range", 8, () => mission.Next(1, 1000));
        var warp = new Random(WarpSeed);
        AssertGoldenSingle(golden, "warp.single", 8, () => warp.NextSingle());
        var map = new Random(4242);
        AssertGoldenInt(golden, "map.range", 8, () => map.Next(0, 1000));
    }

    private static void AssertGoldenDouble(Golden golden, string key, int count, Func<double> draw)
    {
        var expected = golden[key];
        Assert.True(expected.Count >= count, $"{key}: golden has {expected.Count} values");
        for (int i = 0; i < count; i++)
        {
            double want = double.Parse(expected[i], CultureInfo.InvariantCulture);
            Assert.Equal(BitConverter.DoubleToInt64Bits(want), BitConverter.DoubleToInt64Bits(draw()));
        }
    }

    private static void AssertGoldenSingle(Golden golden, string key, int count, Func<float> draw)
    {
        var expected = golden[key];
        Assert.True(expected.Count >= count, $"{key}: golden has {expected.Count} values");
        for (int i = 0; i < count; i++)
        {
            float want = float.Parse(expected[i], CultureInfo.InvariantCulture);
            Assert.Equal(BitConverter.SingleToInt32Bits(want), BitConverter.SingleToInt32Bits(draw()));
        }
    }

    private static void AssertGoldenInt(Golden golden, string key, int count, Func<int> draw)
    {
        var expected = golden[key];
        Assert.True(expected.Count >= count, $"{key}: golden has {expected.Count} values");
        for (int i = 0; i < count; i++)
            Assert.Equal(long.Parse(expected[i], CultureInfo.InvariantCulture), draw());
    }

    private static string ReadFixture(string name)
    {
        var assembly = typeof(RSH03TapeTests).Assembly;
        using var stream = assembly.GetManifestResourceStream(
            assembly.GetManifestResourceNames().Single(n => n.EndsWith(name, StringComparison.Ordinal)))
            ?? throw new InvalidOperationException($"fixture {name} not embedded");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed class Golden
    {
        private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);

        public static Golden Parse(string text)
        {
            var golden = new Golden();
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
                int space = trimmed.IndexOf(' ');
                golden._values[trimmed[..space]] =
                    trimmed[(space + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            }
            return golden;
        }

        public List<string> this[string key] => _values[key];
    }
}
