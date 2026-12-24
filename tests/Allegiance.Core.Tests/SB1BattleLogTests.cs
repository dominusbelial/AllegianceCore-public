using Allegiance.Core.Model;
using Allegiance.Core.Recording;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.TestInfra;
using RsOracle.State;
using Allegiance.ClientCore.MonoGame.Tests;
using Vector3 = Allegiance.Core.Collision.Vector3;
using Srv = Allegiance.Server.Server;

namespace Allegiance.Core.Tests;

/// <summary>SB1 — the server's battle log: the file, what is in it, and that the match does not notice it.</summary>
// The scenario sets ALLEGIANCE_INBOUND_JOURNAL for the whole process: no other server may boot beside it.
[Collection("LiveNetwork")]
public sealed class SB1BattleLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sb1-").FullName;
    private readonly List<string> _said = [];
    public void Dispose() => Directory.Delete(_dir, true);
    private void Say(string line) { lock (_said) _said.Add(line); }

    private static BattleLogMap Map()
    {
        var map = new BattleLogMap { StartedUtc = "2026-12-24T12:00:00Z", Map = "Test", Core = "core", FirstTick = 1 };
        map.Sides.Add(new(0, "Team 1", 3, "Race", 1, 0.5f, 0));
        map.Sectors.Add(new(7, "Home"));
        map.Stations.Add(new(4, 7, 0, 12, "base", new(1, 2, 3), new(0, 0, -1), new(0, 1, 0), 100, 1, 1));
        map.Rocks.Add(new(5, 7, "rock", new(9, 8, 7), new(0, 0, -1), new(0, 1, 0), new(0, 1, 0), .25f, 40, .5f));
        map.Alephs.Add(new(6, 7, 9, 8, new(5, 5, 5), 30));
        return map;
    }

    /// <summary>One tick with <paramref name="ships"/> ships on slow curves.</summary>
    private static void Tick(BattleLogWriter log, int tick, int ships, short sector = 7)
    {
        double t = tick * 0.05;
        var frame = log.Current;
        frame.Tick = new((uint)tick, t * 1000, tick * 50, 1);
        for (int i = 0; i < ships; i++)
        {
            ref var row = ref frame.AddPose();
            (row.Thing, row.Id, row.Side, row.Type, row.Sector, row.Station) = (BattleLogThing.Ship, 10 + i, 0, 2, sector, BattleLogPose.InSpace);
            (row.Position, row.Velocity) = Course(i, t);
            float turn = (float)(t * .3 + i);
            (row.Forward, row.Up) = (new(MathF.Sin(turn), 0, -MathF.Cos(turn)), new(0, 1, 0));
            (row.Throttle, row.Hull, row.Shield) = (.5f, 1 - tick / 10000f, .25f);
        }
        log.Commit();
    }

    private static (Vector3, Vector3) Course(int ship, double t) =>
        (new((float)(1000 * Math.Sin(t * .1 + ship)), ship * 20, (float)(100 * t)), new((float)(100 * Math.Cos(t * .1 + ship)), 0, 100));

    private string Written(int ticks, int ships)
    {
        string path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + BattleLogFormat.Extension);
        var log = new BattleLogWriter(() => File.Create(path), Map(), long.MaxValue, Say);
        for (int i = 1; i <= ticks; i++) { Slowly(log); Tick(log, i, ships); }
        log.Dispose();
        return path;
    }

    /// <summary>These tests make ticks faster than any disk; a match makes one in 50 ms.</summary>
    private static void Slowly(BattleLogWriter log) { while (log.TestWaiting > 32 && !log.Stopped) Thread.Sleep(1); }

    private static List<BattleLogEvent> Events(BattleLogReader log)
    {
        var all = new List<BattleLogEvent>();
        foreach (var block in log.Blocks) if (block.Kind == BattleLogBlockKind.Events) log.ReadEvents(block, all);
        return all;
    }

    private static int CheckPoses(BattleLogReader log)
    {
        int ticks = 0;
        foreach (var block in log.Blocks)
        {
            if (block.Kind != BattleLogBlockKind.Poses) continue;
            var poses = log.ReadPoses(block);
            foreach (var run in poses.Runs)
                for (int i = 0; i < run.Samples.Length; i++)
                {
                    double t = poses.Ticks[run.Start + i].TimeMs / 1000;
                    var (position, velocity) = Course(run.Id - 10, t);
                    var s = run.Samples[i];
                    Assert.True((s.Position - position).Length() < .02f);
                    Assert.True((s.Velocity - velocity).Length() < .02f);
                    float turn = (float)(t * .3 + run.Id - 10);
                    var nose = System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitZ, s.Attitude);
                    Assert.InRange(nose.X, MathF.Sin(turn) - .0005f, MathF.Sin(turn) + .0005f);
                    Assert.InRange(nose.Z, -MathF.Cos(turn) - .0005f, -MathF.Cos(turn) + .0005f);
                }
            ticks += poses.Ticks.Count;
        }
        return ticks;
    }

    [Fact]
    public void What_was_written_is_read_back()
    {
        string path = Written(205, 12);
        using var log = new BattleLogReader(path);
        Assert.Equal((BattleLogStatus.Closed, false, 0u), (log.Status, log.CutOff, log.MissedTicks));
        Assert.Equal(205, CheckPoses(log));
        Assert.Equal(Map().ToJson(), log.Map.ToJson());
        Assert.Equal(12, Events(log).Count(e => e.Kind == BattleLogEventKind.ShipNew));
        Assert.Contains("closed", Assert.Single(_said));
    }

    [Fact]
    public void Every_field_of_a_moment_survives()
    {
        var e = new BattleLogEvent
        {
            Kind = BattleLogEventKind.Blast, TimeMs = 1234.56, Serial = 70000, Id = 9, Sector = -1, Side = 3, Type = 211,
            Other = BattleLogThing.Probe, OtherId = -5, OtherSide = 2, Ending = BattleLogEnding.Hit, Position = new(-1.25f, 2, 3000.5f),
            Velocity = new(0, -7.5f, 0), Forward = new(0, 0, -1), Up = new(0, 1, 0), Value = .125f, Value2 = -4,
        };
        var bytes = new Packer();
        long time = 0;
        BattleLogFormat.PutEvent(bytes, e, ref time);
        BattleLogFormat.PutEvent(bytes, new() { Kind = BattleLogEventKind.ShipGone, TimeMs = 1200, Position = new(float.NaN, 0, 0) }, ref time);
        var from = new Unpacker(bytes.Written);
        time = 0;
        Assert.Equal(e, BattleLogFormat.TakeEvent(ref from, ref time));
        Assert.Equal(1200, BattleLogFormat.TakeEvent(ref from, ref time).TimeMs);
        Assert.True(from.AtEnd);
    }

    [Fact]
    public void A_file_without_its_last_thousand_bytes_keeps_the_rest()
    {
        string path = Written(400, 20);
        long whole = new FileInfo(path).Length;
        using (var file = File.OpenWrite(path)) file.SetLength(whole - 1000);
        using var log = new BattleLogReader(path);
        Assert.True(log.CutOff);
        int ticks = CheckPoses(log);
        Assert.InRange(ticks, 320, 399);
        Assert.Equal(ticks, log.EndMs / 50, 3);
    }

    [Fact]
    public void A_file_cut_exactly_between_two_blocks_is_not_called_whole()
    {
        string path = Written(400, 20);
        long last;
        using (var log = new BattleLogReader(path)) { Assert.False(log.CutOff); last = log.Blocks[^1].Offset; }
        using (var file = File.OpenWrite(path)) file.SetLength(last);
        using var cut = new BattleLogReader(path);
        Assert.Equal(0, cut.BytesLost);
        Assert.True(cut.CutOff);
    }

    [Fact]
    public void A_killed_server_leaves_all_but_the_last_seconds()
    {
        string path = Path.Combine(_dir, "killed.albl");
        using var log = new BattleLogWriter(() => new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 0), Map(), long.MaxValue, Say);
        for (int i = 1; i <= 130; i++) { Slowly(log); Tick(log, i, 3); }
        using var read = Eventually(() =>
        {
            var now = new BattleLogReader(path);              // the writer still has the file open, as when it dies
            if (now.EndMs >= 6000) return now;
            now.Dispose();
            return null;
        });
        Assert.True(read.CutOff);
        Assert.Equal(120, CheckPoses(read));                  // three whole blocks of two seconds
    }

    private static T Eventually<T>(Func<T?> get) where T : class
    {
        for (int i = 0; i < 500; i++) { try { if (get() is { } value) return value; } catch (Exception e) when (e is IOException or InvalidDataException) { } Thread.Sleep(10); }
        throw new TimeoutException();
    }

    [Fact]
    public void A_full_disk_ends_the_file_once_and_says_so_in_it()
    {
        var disk = new SmallDisk(20_000);
        var log = new BattleLogWriter(() => disk, Map(), long.MaxValue, Say);
        for (int i = 1; i <= 2000 && !log.Stopped; i++) { Slowly(log); Tick(log, i, 40); }
        Assert.True(SpinWait.SpinUntil(() => log.Stopped, 5000));
        for (int i = 0; i < 200; i++) Tick(log, 3000 + i, 40);     // the match goes on
        log.Dispose();
        using var read = new BattleLogReader(new MemoryStream(disk.Left!));
        Assert.Equal(BattleLogStatus.DiskError, read.Status);
        Assert.Equal(0, read.BytesLost);
        Assert.True(CheckPoses(read) >= 40);
        Assert.Contains("no space", Assert.Single(_said));
    }

    [Fact]
    public void The_size_limit_ends_the_file_and_says_so_in_it()
    {
        string path = Path.Combine(_dir, "limit.albl");
        using (var log = new BattleLogWriter(() => File.Create(path), Map(), 30_000, Say))
            for (int i = 1; i <= 2000 && !log.Stopped; i++) { Slowly(log); Tick(log, i, 40); }
        Assert.InRange(new FileInfo(path).Length, 10_000, 30_000);
        using var read = new BattleLogReader(path);
        Assert.Equal(BattleLogStatus.SizeLimit, read.Status);
        Assert.Contains("size limit", Assert.Single(_said));
    }

    [Fact]
    public void A_stuck_disk_costs_ticks_but_no_moment_and_never_holds_the_match()
    {
        using var stuck = new ManualResetEventSlim();
        string path = Path.Combine(_dir, "stuck.albl");
        var log = new BattleLogWriter(() => { stuck.Wait(); return File.Create(path); }, Map(), long.MaxValue, Say, frames: 8);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 1; i <= 100; i++)
        {
            log.Current.AddEvent(BattleLogEventKind.Blast, i * 50).Id = i;
            Tick(log, i, 5);
        }
        Assert.True(clock.ElapsedMilliseconds < 2000);
        stuck.Set();
        SpinWait.SpinUntil(() => log.TestWaiting == 0, 5000);
        Tick(log, 101, 5);
        log.Dispose();
        using var read = new BattleLogReader(path);
        Assert.Equal(92u, read.MissedTicks);
        var events = Events(read);
        Assert.Equal(Enumerable.Range(1, 100), events.Where(e => e.Kind == BattleLogEventKind.Blast).Select(e => e.Id));
        Assert.Equal(92, Assert.Single(events, e => e.Kind == BattleLogEventKind.TicksMissed).Id);
        Assert.Equal(9, CheckPoses(read));
    }

    [Fact]
    public void Changes_of_a_ship_become_moments()
    {
        string path = Path.Combine(_dir, "changes.albl");
        using (var log = new BattleLogWriter(() => File.Create(path), Map(), long.MaxValue, Say))
        {
            void Ship(int tick, short station, short sector = 7, short hull = 2, bool dies = false)
            {
                log.Current.Tick = new((uint)tick, tick * 50, tick * 50, 1);
                if (dies) { ref var e = ref log.Current.AddEvent(BattleLogEventKind.ShipLost, tick * 50); e.Id = 1; e.Ending = BattleLogEnding.Destroyed; }
                ref var row = ref log.Current.AddPose();
                (row.Thing, row.Id, row.Station, row.Sector, row.Type) = (BattleLogThing.Ship, 1, station, sector, hull);
                log.Commit();
            }
            Ship(1, 4); Ship(2, BattleLogPose.InSpace); Ship(3, BattleLogPose.InSpace, 8); Ship(4, BattleLogPose.InSpace, 8, 3);
            Ship(5, 4, 8, 3); Ship(6, BattleLogPose.InSpace, 8, 3); Ship(7, 4, 7, 9, dies: true);
            log.Commit();
        }
        using var read = new BattleLogReader(path);
        BattleLogEventKind[] expected = [BattleLogEventKind.ShipNew, BattleLogEventKind.ShipLaunch, BattleLogEventKind.ShipSector,
            BattleLogEventKind.ShipHull, BattleLogEventKind.ShipDock, BattleLogEventKind.ShipLaunch, BattleLogEventKind.ShipLost,
            BattleLogEventKind.ShipHull, BattleLogEventKind.ShipGone];
        Assert.Equal(expected, Events(read).Select(e => e.Kind));
    }

    [Theory]
    [InlineData(false, null, null, null)]
    [InlineData(true, null, null, "battle-logs")]
    [InlineData(true, "/logs", "", "/logs")]
    [InlineData(false, "/logs", "1", "/logs")]
    [InlineData(true, "/logs", "off", null)]
    [InlineData(false, null, "/else", "/else")]
    public void The_option_is_off_by_default_and_the_environment_wins(bool enabled, string? folder, string? environment, string? expected)
    {
        Assert.Null(Srv.ResolveBattleLogFolder(null, null));
        Assert.Null(new ServerConfig().BattleLog);
        Assert.Equal(expected, Srv.ResolveBattleLogFolder(new() { Enabled = enabled, Folder = folder }, environment));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Tick_hashes_and_published_packets_are_identical_with_the_log_on()
    {
        Require.Artwork();
        // TF14 — both runs wait for the publisher after every tick, or the packet sets would measure the scheduler.
        var off = StateHashScenario.Run(new() { DrainPerTick = true, Ticks = 100 }, Path.Combine(_dir, "off.alj"));
        var on = StateHashScenario.Run(new() { DrainPerTick = true, Ticks = 100, BattleLogFolder = _dir }, Path.Combine(_dir, "on.alj"));
        Assert.True(off.StateRecords > 0 && off.OfferRecords > 0);
        Assert.Equal(off.HashRecords, on.HashRecords);
        Assert.Equal((off.CaptureDigest, off.WorldDigest), (on.CaptureDigest, on.WorldDigest));
        using var log = new BattleLogReader(Assert.Single(Directory.GetFiles(_dir, "*.albl")));
        Assert.Equal((BattleLogStatus.Closed, 0u), (log.Status, log.MissedTicks));
        Assert.Equal(100, log.Blocks.Where(b => b.Kind == BattleLogBlockKind.Poses).Sum(b => log.ReadPoses(b).Ticks.Count));
        Assert.True(Events(log).Count(e => e.Kind == BattleLogEventKind.ShipNew) >= 64);
        Assert.NotEmpty(log.Map.Stations);
        Assert.NotEmpty(log.Map.Rocks);
        Assert.Equal(["Team 1", "Team 2"], log.Map.Sides.Select(s => s.Name));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_pod_killed_twice_in_one_tick_dies_once_and_a_mine_has_its_own_radius()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(1) };
        server.Boot(StateHashScenario.Config());
        var mission = server.TestMission!;
        var hull = mission.Core.HullTypes.Values.Where(h => h.HitPoints > 0).OrderBy(h => h.HullId).First();
        var pod = new Ship(1000, hull, new(7, 8, 9), Vector3.Zero, Orientation.Identity) { SideId = 1 };
        mission.PlaceShip(pod, mission.Sectors[0]);
        mission.Stage = MissionStage.Started;
        string path = Path.Combine(_dir, "twice.albl");
        var battle = new BattleRecorder(mission, map => new(() => File.Create(path), map, long.MaxValue, Say, 300), new(), () => 1);
        battle.EndTick(1, 1);
        battle.ShipLost(pod, null, killed: true, quiet: false);
        battle.ShipLost(pod, null, killed: true, quiet: false);
        var type = mission.Core.MineTypes.Values.First(m => m.MineRadius > 0);
        mission.Battle = battle;
        mission.Sectors[0].Add(new Mine(mission.NextObjectId(), mission.Sectors[0], type, Vector3.Zero, 1));
        battle.Finish(null);
        battle.Writer.Dispose();
        using var log = new BattleLogReader(path);
        var events = new List<BattleLogEvent>();
        foreach (var block in log.Blocks.Where(b => b.Kind == BattleLogBlockKind.Events)) log.ReadEvents(block, events);
        Assert.Equal(new Vector3(7, 8, 9), Assert.Single(events, e => e.Kind == BattleLogEventKind.ShipLost).Position);
        Assert.Equal(type.MineRadius, Assert.Single(events, e => e.Kind == BattleLogEventKind.MineSet).Value, .01f);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Mining_is_noted_when_it_starts_changes_rock_and_stops()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(1) };
        server.Boot(StateHashScenario.Config());
        var mission = server.TestMission!;
        var hull = mission.Core.HullTypes.Values.Where(h => h.HitPoints > 0).OrderBy(h => h.HullId).First();
        var sector = mission.Sectors.First(s => s.Mineable.Count > 1);
        var miner = new Ship(1000, hull, new(7, 8, 9), Vector3.Zero, Orientation.Identity) { SideId = 1 };
        mission.PlaceShip(miner, sector);
        mission.Stage = MissionStage.Started;
        string path = Path.Combine(_dir, "mining.albl");
        double now = 0;
        var battle = new BattleRecorder(mission, map => new(() => File.Create(path), map, long.MaxValue, Say, 300), new(), () => now);
        var (first, second) = (sector.Mineable[0], sector.Mineable[1]);
        uint tick = 0;
        foreach (var rock in new[] { null, first, first, second, null, null, first })
        {
            miner.MiningAsteroid = rock;
            miner.StateM = rock is null ? 0 : ShipControlState.MiningMask;
            now += .05;
            battle.EndTick(++tick, 1);
        }
        mission.DeleteShip(miner);      // gone while its state bit is still set
        now += .05;
        battle.EndTick(++tick, 1);
        battle.Finish(null);
        battle.Writer.Dispose();
        using var log = new BattleLogReader(path);
        var events = new List<BattleLogEvent>();
        foreach (var block in log.Blocks.Where(b => b.Kind == BattleLogBlockKind.Events)) log.ReadEvents(block, events);
        int a = first.Data.AsteroidId, b = second.Data.AsteroidId;
        Assert.Equal([(100, a), (200, b), (250, -1), (350, a), (400, -1)],
            events.Where(e => e.Kind == BattleLogEventKind.ShipMining)
                .Select(e => ((int)Math.Round(e.TimeMs), e.Other == BattleLogThing.Rock ? e.OtherId : -1)));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void A_warm_tick_allocates_nothing()
    {
        Require.Artwork();
        using var server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(1) };
        server.Boot(StateHashScenario.Config());
        var mission = server.TestMission!;
        var hull = mission.Core.HullTypes.Values.Where(h => h.HitPoints > 0).OrderBy(h => h.HullId).First();
        for (short i = 0; i < 100; i++)
            mission.PlaceShip(new Ship((short)(1000 + i), hull, new(i * 100, 0, 0), new(5, 0, 0), Orientation.Identity) { SideId = (short)(i % 2) }, mission.Sectors[0]);
        mission.Stage = MissionStage.Started;
        double now = 0;
        var battle = new BattleRecorder(mission, map => new(() => new MemoryStream(), map, long.MaxValue, Say, 300), new(), () => now);
        long before = 0;
        for (uint tick = 1; tick <= 400; tick++)
        {
            if (tick == 201) before = GC.GetAllocatedBytesForCurrentThread();
            now += .05;
            battle.EndTick(tick, 1);
            Slowly(battle.Writer);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        battle.Finish(null);
        battle.Writer.Dispose();
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void No_name_reaches_the_file()
    {
        Require.Artwork();
        StateHashScenario.Run(new() { DrainPerTick = true, Ticks = 60, BattleLogFolder = _dir, Journal = false }, null);
        using var log = new BattleLogReader(Assert.Single(Directory.GetFiles(_dir, "*.albl")));
        string map = System.Text.Encoding.UTF8.GetString(log.Map.ToJson());
        // The scenario's pilots are P700..P703, its sides Alpha and Bravo, which a player could have typed.
        foreach (string name in new[] { "P700", "P701", "Late bird", "Alpha", "Bravo", StateHashScenario.Config().Games[0].Name })
            Assert.DoesNotContain(name, map);
        Assert.DoesNotContain("Alpha", Directory.GetFiles(_dir, "*.albl")[0]);
    }

    /// <summary>A disk with room for so many bytes; bytes already written can still be replaced.</summary>
    private sealed class SmallDisk(int room) : MemoryStream
    {
        public byte[]? Left;
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            int fits = (int)Math.Min(bytes.Length, room - Position);
            base.Write(bytes.ToArray(), 0, Math.Max(0, fits));
            if (fits < bytes.Length) throw new IOException("no space left on device");
        }
        protected override void Dispose(bool disposing) { Left ??= ToArray(); base.Dispose(disposing); }
    }
}
