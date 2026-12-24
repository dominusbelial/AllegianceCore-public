using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Recording;
using Allegiance.Core.Sim;
using Allegiance.Core.Visual;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// SB1 — the export of <see cref="BattleExport"/> from the server's own battle log: the same six files with the same
/// fields in the same order, for the whole battle instead of one player's view, and new fields after the old ones
/// (<c>docs/BATTLE_EXPORT.md</c>, "From a server's battle log").
/// <para>The log is read once, block by block. Poses go through a temporary file beside the output, so memory does not
/// grow with the length of the match.</para>
/// </summary>
internal sealed class BattleLogExport : IDisposable
{
    private const int BurstGapMs = 250;
    private const double Margin = 1000;             // a moment may be written a tick or two after it happened

    private readonly BattleExport.Options _options;
    private readonly BattleLogReader _log;
    private readonly StaticCore? _core;
    private readonly double _from, _to;
    private readonly short? _only;
    private readonly SampleFile _samples;

    private readonly Dictionary<int, Shot> _shots = [];
    private readonly Queue<Shot> _shotOrder = [];
    private readonly Dictionary<(BattleLogThing, int), Burst> _bursts = [];
    private readonly Dictionary<int, Missile> _missiles = [];
    private readonly List<BattleLogEvent> _blasts = [];
    private readonly List<Moment> _moments = [];
    private readonly List<BattleLogEvent> _ejects = [];
    private readonly Dictionary<int, List<BattleLogEvent>> _shipEnds = [];
    private readonly Dictionary<int, List<(double From, double To, int Rock)>> _mining = [];
    private readonly Dictionary<short, StationLife> _stations = [];
    private readonly List<StationLife> _allStations = [];
    private readonly Dictionary<short, RockLife> _rocks = [];
    private readonly List<RockLife> _allRocks = [];
    private readonly Dictionary<int, Placed> _placed = [];
    private readonly List<BattleLogMap.Aleph> _alephs;
    private readonly List<(double Ms, short Side)> _matchEnd = [];
    private readonly List<(int Second, short Sector, int Ships)> _shipsPerSecond = [];
    private readonly Dictionary<short, HashSet<int>> _second = [];
    private readonly List<BattleLogTick> _clock = [];
    private readonly List<BattleLogTick> _scales = [];
    private int _secondAt = -1, _missed;

    private readonly Dictionary<int, Life> _alive = [];
    private readonly List<Life> _lives = [];
    private readonly Dictionary<int, int> _lifeCount = [];

    private int _shotCount, _flyingAtFrom, _missileCount, _blastCount, _shipCount;
    private long _frames, _sampleCount;
    private double _longestGap;

    private sealed class Shot { public BattleLogEvent Start, End; public bool Ended; }
    private struct Burst { public BattleLogEvent First; public double Last; public int Count; }
    private sealed class Missile { public BattleLogEvent Start, End; public bool Ended; public readonly SampleFile.Track Track = new(); }
    private readonly record struct Moment(double Ms, short Sector, string Kind, float Strength, Vector3 Position, short Side, int Id)
    {
        public int LengthMs { get; init; }
        public int Count { get; init; }
        public BattleLogThing By { get; init; }
        public int ById { get; init; }
        public short BySide { get; init; }
        public int Ship { get; init; }
        public int FromSector { get; init; }
    }
    private sealed class Life
    {
        public int Id, Index, StartMs, EndMs, LastMs;
        public short Side, Hull;
        public string Ending = "end";
        public BattleLogEvent? Lost;
        public readonly SampleFile.Track Track = new();
        public readonly List<(int From, int To)> Gaps = [];
        public readonly List<(int Ms, int Share)> Shield = [];
    }
    private sealed class StationLife
    {
        public short Id, Sector, Type, Side;
        public Vector3 Position, Forward, Up;
        public double? BuiltMs, GoneMs;
        public BattleLogEvent Gone;
        public float Hull, Shield;
        public readonly List<(double Ms, float Hull, float Shield)> Health = [];
        public readonly List<(double Ms, short Side, int By)> Owners = [];
    }
    private sealed class RockLife
    {
        public required BattleLogMap.Rock Rock;
        public double? NewMs, GoneMs;
        public BattleLogEvent Gone;
        public readonly List<(double Ms, float Ore)> Ore = [];
    }
    private sealed class Placed { public BattleLogEvent Set, Gone; public bool Ended; }

    private BattleLogExport(BattleExport.Options options)
    {
        _options = options;
        _log = new(options.Source);
        _from = Math.Clamp(options.FromSeconds * 1000, 0, _log.EndMs);
        _to = Math.Clamp(options.ToSeconds * 1000 ?? _log.EndMs, _from, _log.EndMs);
        _only = options.SectorId;
        _core = _log.Map.Core.Length == 0 ? null : (options.CoreResolver ?? ClientMissionCoreCache.Resolve)(_log.Map.Core);
        _alephs = [.. _log.Map.Alephs];
        _samples = new(Path.Combine(options.OutputFolder, "samples.tmp"));
        foreach (var s in _log.Map.Stations)
            AddStation(new()
            {
                Id = s.Id, Sector = s.SectorId, Type = s.Type, Side = s.SideId, Position = s.Position, Forward = s.Forward, Up = s.Up,
                Hull = s.Hull, Shield = s.Shield, Health = { (0, s.Hull, s.Shield) }, Owners = { (0, s.SideId, -1) },
            });
        foreach (var r in _log.Map.Rocks) AddRock(new() { Rock = r, Ore = { (0, r.Ore) } });
    }

    public void Dispose() { _log.Dispose(); _samples.Dispose(); }

    public static BattleExport.Result Write(BattleExport.Options options)
    {
        using var export = new BattleLogExport(options);
        return export.Run();
    }

    private BattleExport.Result Run()
    {
        string File(string name) => Path.Combine(_options.OutputFolder, name);
        using (var gzip = new GzipLines(File("shots.ndjson.gz"))) ReadMoments(gzip);
        ReadPoses();
        WriteShips(File("ships.ndjson.gz"));
        WriteMissiles(File("missiles.ndjson.gz"));
        WriteBlasts(File("explosions.ndjson.gz"));
        int events = WriteEvents(File("events.json"));
        WriteBattle(File("battle.json"));
        string[] files = [File("battle.json"), File("ships.ndjson.gz"), File("shots.ndjson.gz"), File("missiles.ndjson.gz"), File("explosions.ndjson.gz"), File("events.json")];
        return new(files[0], files[1], (_to - _from) / 1000, _options.Rate, _frames, _shipCount, _lives.Count, _sampleCount,
            files.Sum(f => new FileInfo(f).Length), _longestGap, files[2], files[3], files[4], files[5], _shotCount, _missileCount, _blastCount,
            events, _flyingAtFrom, System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64);
    }

    private bool Here(short sector) => _only is not { } id || id == sector;
    private bool Inside(double ms) => ms >= _from && ms <= _to;

    // ── moments ─────────────────────────────────────────────────────────────

    private void ReadMoments(GzipLines shots)
    {
        var events = new List<BattleLogEvent>();
        foreach (var block in _log.Blocks)
        {
            if (block.Kind != BattleLogBlockKind.Events || block.FromMs > _to + Margin) continue;
            events.Clear();
            _log.ReadEvents(block, events);
            foreach (var e in events) Take(e);
            WriteShots(shots, block.ToMs);
        }
        foreach (var burst in _bursts.Values) EndBurst(burst);
        _bursts.Clear();
        WriteShots(shots, double.PositiveInfinity);
    }

    private void Take(in BattleLogEvent e)
    {
        switch (e.Kind)
        {
            case BattleLogEventKind.ShotStart:
                if (e.TimeMs > _to || !Here(e.Sector)) return;
                var shot = new Shot { Start = e };
                _shots[e.Serial] = shot;
                _shotOrder.Enqueue(shot);
                if (e.TimeMs >= _from) AddToBurst(e);
                return;
            case BattleLogEventKind.ShotEnd:
                if (_shots.Remove(e.Serial, out var ended)) (ended.End, ended.Ended) = (e, true);
                return;
            case BattleLogEventKind.MissileStart:
                if (e.TimeMs > _to || !Here(e.Sector)) return;
                _missiles[e.Serial] = new() { Start = e };
                if (e.TimeMs >= _from) _moments.Add(new(e.TimeMs, e.Sector, "missile launch", .35f, e.Position, e.Side, e.Id));
                return;
            case BattleLogEventKind.MissileEnd:
                if (!_missiles.TryGetValue(e.Serial, out var missile)) return;
                if (e.TimeMs < _from) { _missiles.Remove(e.Serial); return; }
                if (e.TimeMs > _to) return;
                (missile.End, missile.Ended) = (e, true);
                if (e.Ending == BattleLogEnding.Hit)
                    _moments.Add(new(e.TimeMs, e.Sector, "missile hit", .6f, e.Position, missile.Start.Side, e.Id));
                return;
            case BattleLogEventKind.Blast:
                if (Inside(e.TimeMs) && Here(e.Sector) && ExplosionPresets.IsKnown(e.Id)) _blasts.Add(e);
                return;
            case BattleLogEventKind.TicksMissed:
                if (Inside(e.TimeMs)) _missed += e.Id;
                return;
        }
        if (e.TimeMs > _to) return;
        bool shown = e.TimeMs >= _from && Here(e.Sector);
        switch (e.Kind)
        {
            case BattleLogEventKind.ShipLaunch:
                if (shown) _moments.Add(new(e.TimeMs, e.Sector, "launch", .35f, e.Position, e.Side, e.Id));
                break;
            case BattleLogEventKind.ShipDock:
                EndOf(e);
                if (shown)
                    _moments.Add(new(e.TimeMs, e.Sector, "dock", .25f,
                        _stations.TryGetValue((short)e.OtherId, out var at) ? at.Position : e.Position, e.Side, e.OtherId) { Ship = e.Id });
                break;
            case BattleLogEventKind.ShipSector:
                if (shown) _moments.Add(new(e.TimeMs, e.Sector, "sector change", .3f, e.Position, e.Side, e.Id) { FromSector = e.OtherId });
                break;
            case BattleLogEventKind.ShipMining:
                if (!_mining.TryGetValue(e.Id, out var turns)) _mining[e.Id] = turns = [];
                if (turns.Count > 0 && double.IsPositiveInfinity(turns[^1].To)) turns[^1] = turns[^1] with { To = e.TimeMs };
                if (e.Other == BattleLogThing.Rock) turns.Add((e.TimeMs, double.PositiveInfinity, e.OtherId));
                break;
            case BattleLogEventKind.ShipHull or BattleLogEventKind.ShipGone or BattleLogEventKind.ShipBoard:
                EndOf(e);
                break;
            case BattleLogEventKind.ShipLost:
                EndOf(e);
                if (!shown) break;
                if (e.Ending == BattleLogEnding.Destroyed)
                    _moments.Add(new(e.TimeMs, e.Sector, "ship destroyed", .7f, e.Position, e.Side, e.Id) { By = e.Other, ById = e.OtherId, BySide = e.OtherSide });
                else if (e.Ending == BattleLogEnding.Ejected) _ejects.Add(e);
                break;
            case BattleLogEventKind.StationNew:
                AddStation(new()
                {
                    Id = (short)e.Id, Sector = e.Sector, Type = e.Type, Side = e.Side, Position = e.Position, Forward = e.Forward, Up = e.Up,
                    BuiltMs = e.TimeMs, Hull = e.Value, Shield = e.Value2, Health = { (e.TimeMs, e.Value, e.Value2) }, Owners = { (e.TimeMs, e.Side, -1) },
                });
                break;
            case BattleLogEventKind.StationHealth when _stations.TryGetValue((short)e.Id, out var station):
                (station.Hull, station.Shield) = (e.Value, e.Value2);
                station.Health.Add((e.TimeMs, e.Value, e.Value2));
                break;
            case BattleLogEventKind.StationType when _stations.TryGetValue((short)e.Id, out var station):
                station.Type = e.Type;
                break;
            case BattleLogEventKind.StationSide when _stations.TryGetValue((short)e.Id, out var station):
                station.Side = e.Side;
                station.Owners.Add((e.TimeMs, e.Side, e.Other == BattleLogThing.Ship ? e.OtherId : -1));
                if (shown && e.Ending == BattleLogEnding.Captured)
                    _moments.Add(new(e.TimeMs, e.Sector, "station captured", .5f, station.Position, e.Side, e.Id) { By = e.Other, ById = e.OtherId, BySide = e.Side });
                break;
            case BattleLogEventKind.StationGone when _stations.Remove((short)e.Id, out var station):
                (station.Gone, station.GoneMs) = (e, e.TimeMs);
                if (shown && e.Ending == BattleLogEnding.Destroyed)
                    _moments.Add(new(e.TimeMs, e.Sector, "station destroyed", 1, station.Position, e.Side, e.Id) { By = e.Other, ById = e.OtherId, BySide = e.OtherSide });
                break;
            case BattleLogEventKind.RockNew:
                AddRock(new() { Rock = new((short)e.Id, e.Sector, "", e.Position, e.Forward, e.Up, new(0, 0, 1), 0, e.Value, e.Value2), NewMs = e.TimeMs });
                break;
            case BattleLogEventKind.RockOre when _rocks.TryGetValue((short)e.Id, out var rock):
                rock.Ore.Add((e.TimeMs, e.Value));
                break;
            case BattleLogEventKind.RockGone when _rocks.Remove((short)e.Id, out var rock):
                (rock.Gone, rock.GoneMs) = (e, e.TimeMs);
                break;
            case BattleLogEventKind.AlephNew:
                _alephs.Add(new((short)e.Id, e.Sector, e.Type, (short)e.OtherId, e.Position, e.Value));
                break;
            case BattleLogEventKind.AlephGone:
                int gone = e.Id;
                _alephs.RemoveAll(a => a.Id == gone);
                break;
            case BattleLogEventKind.MineSet or BattleLogEventKind.ProbeSet:
                if (Here(e.Sector)) _placed[e.Serial] = new() { Set = e };
                break;
            case BattleLogEventKind.MineGone or BattleLogEventKind.ProbeGone:
                if (e.TimeMs < _from) _placed.Remove(e.Serial);
                else if (_placed.TryGetValue(e.Serial, out var placed)) (placed.Gone, placed.Ended) = (e, true);
                break;
            case BattleLogEventKind.MatchEnd:
                _matchEnd.Add((e.TimeMs, e.Side));
                break;
        }
    }

    private void AddStation(StationLife station) { _stations[station.Id] = station; _allStations.Add(station); }
    private void AddRock(RockLife rock) { _rocks[rock.Rock.Id] = rock; _allRocks.Add(rock); }

    private void EndOf(in BattleLogEvent e)
    {
        if (e.TimeMs < _from) return;
        if (!_shipEnds.TryGetValue(e.Id, out var ends)) _shipEnds[e.Id] = ends = [];
        ends.Add(e);
    }

    /// <summary>One shooter's rounds with less than 0.25 s between them are one event.</summary>
    private void AddToBurst(in BattleLogEvent shot)
    {
        var key = (shot.Other, shot.OtherId);
        if (_bursts.TryGetValue(key, out var burst))
        {
            if (shot.TimeMs - burst.Last < BurstGapMs && shot.Sector == burst.First.Sector)
            {
                (burst.Last, burst.Count) = (Math.Max(burst.Last, shot.TimeMs), burst.Count + 1);
                _bursts[key] = burst;
                return;
            }
            EndBurst(burst);
        }
        _bursts[key] = new() { First = shot, Last = shot.TimeMs, Count = 1 };
    }

    private void EndBurst(in Burst burst) =>
        _moments.Add(new(burst.First.TimeMs, burst.First.Sector, "shot", Math.Min(1f, burst.Count / 15f), burst.First.Position,
            burst.First.Side, burst.First.OtherId) { LengthMs = (int)burst.Last - (int)burst.First.TimeMs, Count = burst.Count });

    // ── poses ───────────────────────────────────────────────────────────────

    private readonly record struct State(BattleLogSample Sample, short Side, short Type, short Sector);

    private void ReadPoses()
    {
        var before = new Dictionary<(BattleLogThing, int), State>();
        var after = new Dictionary<(BattleLogThing, int), State>();
        double last = double.NaN;
        long frame = 0;
        long start = (long)Math.Round(_from * 1000), step = 1_000_000L / _options.Rate, end = (long)Math.Round(_to * 1000);
        int Frame(long n) => (int)((start + n * step) / 1000);
        long count = (end - start) / step + 1;
        // The tick before the window belongs to it: a frame lies between two ticks.
        var blocks = _log.Blocks.Where(b => b.Kind == BattleLogBlockKind.Poses).ToList();
        int first = Math.Max(0, blocks.FindLastIndex(b => b.FromMs <= _from));
        for (int b = first; b < blocks.Count && frame < count; b++)
        {
            var poses = _log.ReadPoses(blocks[b]);
            for (int i = 0; i < poses.Ticks.Count && frame < count; i++)
            {
                var tick = poses.Ticks[i];
                after.Clear();
                foreach (var run in poses.Runs)
                    if (i >= run.Start && i < run.Start + run.Samples.Length)
                        after[(run.Thing, run.Id)] = new(run.Samples[i - run.Start], run.Side, run.Type, run.Sector);
                NoteClock(tick);
                if (double.IsNaN(last)) while (frame < count && Frame(frame) < tick.TimeMs) frame++;   // before the file's first tick
                else if (tick.TimeMs > Frame(frame) || tick.TimeMs >= _from)
                {
                    long until = frame;
                    while (until < count && Frame(until) < tick.TimeMs) until++;
                    Between(before, after, last, tick.TimeMs, frame, until, Frame);
                    frame = until;
                }
                (before, after) = (after, before);
                last = tick.TimeMs;
            }
        }
        // The window's last moment may lie on the last tick or in the one that ended the match, which has deaths but no places.
        if (!double.IsNaN(last) && frame < count)
        {
            after.Clear();
            foreach (var (key, state) in before)
                if (key.Item1 == BattleLogThing.Ship && !(_shipEnds.TryGetValue(key.Item2, out var ends)
                    && ends.Exists(e => e.Kind == BattleLogEventKind.ShipLost && e.TimeMs > last))) after[key] = state;
            Between(before, after, last, Math.Max(last, _to), frame, count, Frame);
        }
        _frames = count;
        foreach (var life in _alive.Values) life.EndMs = (int)_to;
        CloseSecond(int.MaxValue);
        _lives.RemoveAll(l => l.Track.Count == 0);
        _shipCount = _lives.Select(l => l.Id).Distinct().Count();
    }

    private void NoteClock(in BattleLogTick tick)
    {
        if (tick.TimeMs < _from || tick.TimeMs > _to) return;
        if (_clock.Count == 0 || tick.TimeMs - _clock[^1].TimeMs >= 10_000) _clock.Add(tick);
        if (_scales.Count == 0 || Math.Abs(_scales[^1].TimeScale - tick.TimeScale) > .0005f) _scales.Add(tick);
    }

    /// <summary>The frames from <paramref name="frame"/> up to <paramref name="until"/>, which lie between two known ticks.</summary>
    private void Between(Dictionary<(BattleLogThing, int), State> before, Dictionary<(BattleLogThing, int), State> after,
        double beforeMs, double afterMs, long frame, long until, Func<long, int> time)
    {
        for (long n = frame; n < until; n++) StartSecond(time(n) / 1000);
        foreach (var (key, was) in before)
        {
            bool stays = after.TryGetValue(key, out var now);
            if (key.Item1 == BattleLogThing.Missile)
            {
                if (_missiles.TryGetValue(key.Item2, out var missile)) Fly(missile, was, stays ? now : null, beforeMs, afterMs, frame, until, time);
                continue;
            }
            if (key.Item1 != BattleLogThing.Ship) continue;
            bool same = stays && now.Type == was.Type;
            var ending = same ? null : FindEnd(key.Item2, afterMs);
            double stop = ending?.TimeMs ?? double.PositiveInfinity;
            _alive.TryGetValue(key.Item2, out var life);
            if (Here(was.Sector))
            {
                bool smooth = same && now.Sector == was.Sector && !Jumped(was.Sample, now.Sample, (afterMs - beforeMs) / 1000);
                // The last piece of a life leads to the place of the death, which is known.
                BattleLogSample? end = ending is { Kind: BattleLogEventKind.ShipLost } lost && lost.Sector == was.Sector && lost.TimeMs > beforeMs
                    ? was.Sample with { Position = lost.Position } : null;
                if (end is { } place && Jumped(was.Sample, place, (stop - beforeMs) / 1000)) end = null;
                for (long n = frame; n < until; n++)
                {
                    int ms = time(n);
                    if (ms >= stop && ms > beforeMs) break;
                    life ??= Begin(key.Item2, was, ms);
                    Add(life, ms, was.Sector, smooth ? Blend(was.Sample, now.Sample, beforeMs, afterMs, ms)
                        : end is { } there ? Blend(was.Sample, there, beforeMs, stop, ms) : was.Sample);
                }
            }
            if (!same && life is not null) End(life, ending, afterMs, stays);
        }
    }

    private Life Begin(int id, in State state, int ms)
    {
        var life = new Life { Id = id, Side = state.Side, Hull = state.Type, StartMs = ms, Index = _lifeCount.GetValueOrDefault(id) };
        _lifeCount[id] = life.Index + 1;
        _alive[id] = life;
        _lives.Add(life);
        return life;
    }

    private void End(Life life, BattleLogEvent? why, double ms, bool flies)
    {
        _alive.Remove(life.Id);
        life.EndMs = Math.Max(life.LastMs, (int)(why?.TimeMs ?? ms));
        life.Ending = why switch
        {
            { Kind: BattleLogEventKind.ShipLost, Ending: BattleLogEnding.Destroyed } => "destroyed",
            { Kind: BattleLogEventKind.ShipDock } => "docked",
            _ => flies ? "hull change" : "left view",
        };
        if (why is { Kind: BattleLogEventKind.ShipLost, Ending: BattleLogEnding.Destroyed or BattleLogEnding.Ejected }) life.Lost = why;
    }

    /// <summary>Why a ship is no longer the same at this tick: its death if there was one, else the last thing noted.</summary>
    private BattleLogEvent? FindEnd(int id, double untilMs)
    {
        if (!_shipEnds.TryGetValue(id, out var ends)) return null;
        BattleLogEvent? found = null;
        int used = 0;
        foreach (var e in ends)
        {
            if (e.TimeMs > untilMs + .02) break;
            used++;
            if (found is null || e.Kind == BattleLogEventKind.ShipLost || found.Value.Kind != BattleLogEventKind.ShipLost && e.Kind != BattleLogEventKind.ShipGone) found = e;
        }
        ends.RemoveRange(0, used);
        return found is { } f && f.TimeMs < untilMs - 1000 ? null : found;
    }

    /// <summary>The way between two ticks is the ship's speed over that time. More than that is a push off a rock or a
    /// station, a ripcord or a restart, and is shown as the jump it is.</summary>
    internal static bool Jumped(in BattleLogSample a, in BattleLogSample b, double seconds)
    {
        var mean = (a.Velocity + b.Velocity) * .5f;
        float off = (b.Position - a.Position - mean * (float)seconds).Length();
        float change = (b.Velocity - a.Velocity).Length() * (float)seconds;
        return off > ((b.Flags & BattleLogPose.Kicked) != 0 ? 2f : 10f) + change;
    }

    /// <summary>Between two neighbouring ticks the simulation moves in a straight line; over missed ticks a curve that
    /// has the known speed at both ends.</summary>
    internal static BattleLogSample Blend(in BattleLogSample a, in BattleLogSample b, double aMs, double bMs, double ms)
    {
        float t = bMs > aMs ? (float)Math.Clamp((ms - aMs) / (bMs - aMs), 0, 1) : 0;
        var position = a.Position + (b.Position - a.Position) * t;
        if (bMs - aMs > 120)
        {
            float s = (float)((bMs - aMs) / 1000), t2 = t * t, t3 = t2 * t;
            position = a.Position * (2 * t3 - 3 * t2 + 1) + a.Velocity * (s * (t3 - 2 * t2 + t))
                + b.Position * (3 * t2 - 2 * t3) + b.Velocity * (s * (t3 - t2));
        }
        return a with
        {
            Position = position, Velocity = a.Velocity + (b.Velocity - a.Velocity) * t, Attitude = Quaternion.Slerp(a.Attitude, b.Attitude, t),
        };
    }

    private void Add(Life life, int ms, short sector, in BattleLogSample s)
    {
        if (life.Track.Count > 0)
        {
            int step = (int)(1_000_000L / _options.Rate / 1000), missed = ms - life.LastMs;
            if (missed > step + 1)
            {
                life.Gaps.Add((life.LastMs + step, ms - step));
                _longestGap = Math.Max(_longestGap, (missed - step) / 1000.0);
            }
        }
        life.LastMs = ms;
        int shield = (int)MathF.Round(s.Shield * 100);
        if (life.Shield.Count == 0 || life.Shield[^1].Share != shield) life.Shield.Add((ms, shield));
        _samples.Add(life.Track, Row(ms, sector, s, s.Attitude.W, s.Attitude.X, s.Attitude.Y, s.Attitude.Z));
        _sampleCount++;
        if (!_second.TryGetValue(sector, out var ships)) _second[sector] = ships = [];
        ships.Add(life.Id);
    }

    private void Fly(Missile missile, in State was, State? now, double beforeMs, double afterMs, long frame, long until, Func<long, int> time)
    {
        if (!Here(was.Sector)) return;
        for (long n = frame; n < until; n++)
        {
            int ms = time(n);
            if (missile.Ended && ms > missile.End.TimeMs) break;
            // The last piece leads to the point of the hit, which is known.
            var s = now is { } next ? Blend(was.Sample, next.Sample, beforeMs, afterMs, ms)
                : missile.Ended && missile.End.TimeMs > beforeMs
                    ? was.Sample with { Position = was.Sample.Position + (missile.End.Position - was.Sample.Position) * (float)((ms - beforeMs) / (missile.End.TimeMs - beforeMs)) }
                    : was.Sample;
            var nose = System.Numerics.Vector3.Transform(-System.Numerics.Vector3.UnitZ, s.Attitude);
            _samples.Add(missile.Track, Row(ms, was.Sector, s, 0, nose.X, nose.Y, nose.Z));
        }
    }

    private void StartSecond(int second)
    {
        if (second != _secondAt) CloseSecond(second);
    }

    private void CloseSecond(int next)
    {
        foreach (var (sector, ships) in _second.OrderBy(s => s.Key))
            if (ships.Count > 0) { _shipsPerSecond.Add((_secondAt, sector, ships.Count)); ships.Clear(); }
        _secondAt = next;
    }

    private static SampleFile.Row Row(int ms, short sector, in BattleLogSample s, float w, float x, float y, float z) => new()
    {
        Ms = ms, Sector = sector, X = s.Position.X, Y = s.Position.Y, Z = s.Position.Z, Qw = w, Qx = x, Qy = y, Qz = z,
        Vx = s.Velocity.X, Vy = s.Velocity.Y, Vz = s.Velocity.Z, Throttle = s.Throttle, Hull = s.Hull, Flags = s.Flags,
    };

    // ── the files ───────────────────────────────────────────────────────────

    private void WriteShots(GzipLines gzip, double read)
    {
        while (_shotOrder.TryPeek(out var shot))
        {
            var s = shot.Start;
            double runsOut = s.TimeMs + s.Value * 1000;
            // Its end is written a tick or two later at most; a file cut off in between leaves the end to its lifespan.
            if (!shot.Ended && read < Math.Min(runsOut, _to) + Margin && !double.IsInfinity(read)) return;
            _shotOrder.Dequeue();
            if (!shot.Ended) _shots.Remove(s.Serial);
            double end = shot.Ended ? shot.End.TimeMs : runsOut;
            if (end < _from) continue;
            bool before = s.TimeMs < _from;
            if (before) _flyingAtFrom++;
            _shotCount++;
            gzip.Line(json => WriteShot(json, shot, end, before));
        }
    }

    private void WriteShot(Utf8JsonWriter json, Shot shot, double end, bool before)
    {
        ref var s = ref shot.Start;
        var type = _core is not null && _core.ProjectileTypes.TryGetValue(s.Type, out var known) ? known : default;
        json.WriteStartObject();
        json.WriteNumber("startMs", (int)s.TimeMs);
        json.WriteNumber("sector", s.Sector);
        json.WriteNumber("shooter", s.OtherId);
        json.WriteString("shooterKind", s.Other == BattleLogThing.Probe ? "probe" : "ship");
        json.WriteNumber("side", s.Side);
        json.WriteNumber("type", s.Type);
        json.WriteString("model", type.ModelName ?? "");
        json.WriteString("texture", type.TextureName ?? "");
        var style = ProjectileStyle.For(s.Type, _core?.ProjectileTypes);
        Colour(json, "colour", style.R, style.G, style.B);
        json.WriteNumber("width", R3(style.Width));
        Point(json, "position", s.Position);
        Point(json, "velocity", s.Velocity);
        json.WriteNumber("life", s.Value);
        if (end <= _to)
        {
            bool hit = shot.Ended && shot.End.Ending == BattleLogEnding.Hit;
            json.WriteNumber("endMs", (int)end);
            json.WriteString("ended", hit ? "hit" : "ran out");
            Point(json, "endPosition", shot.Ended ? shot.End.Position : s.Position + s.Velocity * s.Value);
            if (before) json.WriteBoolean("flyingAtFrom", true);
            if (hit) Who(json, "hit", shot.End.Other, shot.End.OtherId, shot.End.OtherSide);
        }
        else
        {
            json.WriteString("ended", "flying");
            if (before) json.WriteBoolean("flyingAtFrom", true);
        }
        json.WriteEndObject();
    }

    private void WriteShips(string path)
    {
        using var gzip = new GzipLines(path);
        foreach (var life in _lives.OrderBy(l => l.Id).ThenBy(l => l.Index))
            gzip.Line(json =>
            {
                var hull = _core is not null && _core.HullTypes.TryGetValue(life.Hull, out var known) ? known : default;
                json.WriteStartObject();
                json.WriteNumber("id", life.Id);
                json.WriteString("name", "ship " + life.Id);
                json.WriteNumber("life", life.Index);
                json.WriteNumber("side", life.Side);
                json.WriteNumber("hull", life.Hull);
                json.WriteString("hullName", hull.Name ?? "");
                json.WriteString("model", hull.ModelName ?? "");
                json.WriteNumber("scale", R2(hull.Length));
                json.WriteNumber("startMs", life.StartMs);
                json.WriteNumber("endMs", life.EndMs);
                json.WriteString("ended", life.Ending);
                json.WriteStartArray("gaps");
                foreach (var (from, to) in life.Gaps) { json.WriteStartArray(); json.WriteNumberValue(from); json.WriteNumberValue(to); json.WriteEndArray(); }
                json.WriteEndArray();
                json.WriteStartArray("samples");
                _samples.Read(life.Track, rows =>
                {
                    foreach (ref readonly var s in rows)
                    {
                        json.WriteStartArray();
                        json.WriteNumberValue(s.Ms);
                        json.WriteNumberValue(s.Sector);
                        json.WriteNumberValue(R2(s.X)); json.WriteNumberValue(R2(s.Y)); json.WriteNumberValue(R2(s.Z));
                        json.WriteNumberValue(R4(s.Qw)); json.WriteNumberValue(R4(s.Qx)); json.WriteNumberValue(R4(s.Qy)); json.WriteNumberValue(R4(s.Qz));
                        json.WriteNumberValue(R2(s.Vx)); json.WriteNumberValue(R2(s.Vy)); json.WriteNumberValue(R2(s.Vz));
                        json.WriteNumberValue(R3(s.Throttle));
                        json.WriteNumberValue((s.Flags & BattleLogPose.Booster) != 0 ? 1 : 0);
                        json.WriteNumberValue(R3(s.Hull));
                        json.WriteEndArray();
                    }
                });
                json.WriteEndArray();
                json.WriteStartArray("shield");
                foreach (var (ms, share) in life.Shield) { json.WriteStartArray(); json.WriteNumberValue(ms); json.WriteNumberValue(share / 100m); json.WriteEndArray(); }
                json.WriteEndArray();
                json.WriteStartArray("mining");
                foreach (var (from, to, rock) in _mining.GetValueOrDefault(life.Id) ?? [])
                {
                    int start = (int)Math.Max(from, life.StartMs), stop = (int)Math.Min(to, life.EndMs);
                    if (stop <= start) continue;
                    json.WriteStartArray(); json.WriteNumberValue(start); json.WriteNumberValue(stop); json.WriteNumberValue(rock); json.WriteEndArray();
                }
                json.WriteEndArray();
                if (life.Lost is { } lost)
                {
                    if (lost.Ending == BattleLogEnding.Ejected) json.WriteBoolean("ejected", true);
                    json.WriteNumber("endSector", lost.Sector);
                    Point(json, "endPosition", lost.Position);
                    Who(json, "killedBy", lost.Other, lost.OtherId, lost.OtherSide);
                }
                json.WriteEndObject();
            });
    }

    private void WriteMissiles(string path)
    {
        using var gzip = new GzipLines(path);
        foreach (var missile in _missiles.Values.OrderBy(m => m.Start.Id).ThenBy(m => m.Start.Serial))
        {
            _missileCount++;
            gzip.Line(json =>
            {
                var (s, e) = (missile.Start, missile.End);
                json.WriteStartObject();
                json.WriteNumber("id", s.Id);
                json.WriteNumber("launcher", (int)s.Value);
                json.WriteNumber("target", s.Other == BattleLogThing.None ? -1 : s.OtherId);
                json.WriteNumber("targetType", s.Other switch
                {
                    BattleLogThing.Ship => (int)IgcObjectType.Ship, BattleLogThing.Station => (int)IgcObjectType.Station,
                    BattleLogThing.Rock => (int)IgcObjectType.Asteroid, BattleLogThing.Aleph => (int)IgcObjectType.Warp,
                    BattleLogThing.Probe => (int)IgcObjectType.Probe, BattleLogThing.Mine => (int)IgcObjectType.Mine, _ => -1,
                });
                json.WriteNumber("side", s.Side);
                json.WriteNumber("type", s.Type);
                json.WriteString("model", _core is not null && _core.MissileTypes.TryGetValue(s.Type, out var type) ? type.ModelName : "");
                json.WriteNumber("sector", s.Sector);
                json.WriteNumber("startMs", (int)s.TimeMs);
                json.WriteNumber("endMs", missile.Ended ? (int)e.TimeMs : -1);
                json.WriteString("ended", !missile.Ended ? "flying" : e.Ending == BattleLogEnding.Hit ? "hit" : "expired");
                Point(json, "start", s.Position);
                if (missile.Ended) Point(json, "end", e.Position);
                json.WriteStartArray("samples");
                _samples.Read(missile.Track, rows =>
                {
                    foreach (ref readonly var r in rows)
                    {
                        json.WriteStartArray();
                        json.WriteNumberValue(r.Ms);
                        json.WriteNumberValue(r.Sector);
                        json.WriteNumberValue(R2(r.X)); json.WriteNumberValue(R2(r.Y)); json.WriteNumberValue(R2(r.Z));
                        json.WriteNumberValue(R3(r.Qx)); json.WriteNumberValue(R3(r.Qy)); json.WriteNumberValue(R3(r.Qz));
                        json.WriteEndArray();
                    }
                });
                json.WriteEndArray();
                if (s.TimeMs < _from) json.WriteBoolean("flyingAtFrom", true);
                if (missile.Ended && e.Ending == BattleLogEnding.Hit) Who(json, "hit", e.Other, e.OtherId, e.OtherSide);
                if (missile.Ended && e.Ending == BattleLogEnding.ShotDown) json.WriteBoolean("shotDown", true);
                json.WriteEndObject();
            });
        }
    }

    private void WriteBlasts(string path)
    {
        using var gzip = new GzipLines(path);
        foreach (var blast in _blasts.OrderBy(b => b.TimeMs))
        {
            _blastCount++;
            gzip.Line(json =>
            {
                var preset = ExplosionPresets.For(blast.Id);
                string what = blast.Other switch
                {
                    BattleLogThing.Ship => "ship", BattleLogThing.Station => "station", BattleLogThing.Missile => "missile",
                    BattleLogThing.Mine => "mine", BattleLogThing.Rock => "asteroid", BattleLogThing.Probe => "probe",
                    BattleLogThing.Aleph => "unknown", _ => "projectile",
                };
                json.WriteStartObject();
                json.WriteNumber("timeMs", (int)blast.TimeMs);
                json.WriteNumber("sector", blast.Sector);
                Point(json, "position", blast.Position);
                json.WriteNumber("size", R2(preset.RadiusExplosion));
                json.WriteNumber("shockRadius", R2(preset.RadiusShockWave));
                json.WriteString("kind", BattleExport.Category(blast.Id));
                json.WriteString("blewUp", what);
                json.WriteNumber("id", what is "projectile" or "unknown" ? -1 : blast.OtherId);
                json.WriteNumber("type", blast.Id);
                if (blast.Other == BattleLogThing.Aleph) json.WriteNumber("aleph", blast.OtherId);
                Point(json, "velocity", blast.Velocity);
                json.WriteNumber("radius", R2(blast.Value));
                json.WriteEndObject();
            });
        }
    }

    private int WriteEvents(string path)
    {
        var moments = _moments.OrderBy(m => m.Ms).ToList();
        var counts = new Dictionary<int, Dictionary<string, int>>();
        foreach (var m in moments)
        {
            int second = (int)m.Ms / 1000;
            if (!counts.TryGetValue(second, out var row)) counts[second] = row = [];
            row[m.Kind] = row.GetValueOrDefault(m.Kind) + 1;
        }
        using var file = File.Create(path);
        using var json = new Utf8JsonWriter(file, Readable);
        json.WriteStartObject();
        BattleExport.WriteEventsHead(json, _options.Rate, (int)_from / 1000.0, (int)_to / 1000.0);
        json.WriteStartArray("events");
        foreach (var m in moments)
        {
            json.WriteStartObject();
            json.WriteNumber("timeMs", (int)m.Ms);
            json.WriteNumber("sector", m.Sector);
            json.WriteString("kind", m.Kind);
            json.WriteNumber("strength", R3(m.Strength));
            Point(json, "position", m.Position);
            json.WriteNumber("side", m.Side);
            json.WriteNumber("id", m.Id);
            switch (m.Kind)
            {
                case "shot": json.WriteNumber("lengthMs", m.LengthMs); json.WriteNumber("count", m.Count); break;
                case "dock": json.WriteNumber("ship", m.Ship); break;
                case "sector change": json.WriteNumber("fromSector", m.FromSector); break;
                case "ship destroyed" or "station destroyed" or "station captured": Who(json, "by", m.By, m.ById, m.BySide); break;
            }
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("perSecond");
        int at = 0;
        for (int second = (int)_from / 1000; second <= (int)_to / 1000; second++)
        {
            json.WriteStartObject();
            json.WriteNumber("second", second);
            json.WriteStartObject("counts");
            var row = counts.GetValueOrDefault(second);
            foreach (string kind in BattleExport.EventKinds) json.WriteNumber(kind.Replace(' ', '_'), row?.GetValueOrDefault(kind) ?? 0);
            json.WriteEndObject();
            json.WriteStartArray("shipsInSector");
            for (; at < _shipsPerSecond.Count && _shipsPerSecond[at].Second <= second; at++)
            {
                json.WriteStartObject();
                json.WriteNumber("sector", _shipsPerSecond[at].Sector);
                json.WriteNumber("ships", _shipsPerSecond[at].Ships);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("ejects");
        foreach (var e in _ejects)
        {
            json.WriteStartObject();
            json.WriteNumber("timeMs", (int)e.TimeMs);
            json.WriteNumber("sector", e.Sector);
            Point(json, "position", e.Position);
            json.WriteNumber("side", e.Side);
            json.WriteNumber("id", e.Id);
            Who(json, "by", e.Other, e.OtherId, e.OtherSide);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
        return moments.Count;
    }

    private void WriteBattle(string path)
    {
        var map = _log.Map;
        using var file = File.Create(path);
        using var json = new Utf8JsonWriter(file, Readable);
        json.WriteStartObject();
        BattleExport.WriteBattleHead(json, map.Map, map.Server, _options.Rate, _from / 1000, _to / 1000, _log.EndMs / 1000);
        json.WriteStartArray("sides");
        foreach (var side in map.Sides)
        {
            json.WriteStartObject();
            json.WriteNumber("id", side.Id);
            json.WriteNumber("race", side.Race);
            json.WriteString("raceName", side.RaceName);
            Colour(json, "colour", side.Red, side.Green, side.Blue);
            json.WriteString("name", side.Name);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("sectors");
        foreach (var sector in map.Sectors.Where(s => Here(s.Id)).OrderBy(s => s.Id))
        {
            json.WriteStartObject();
            json.WriteNumber("id", sector.Id);
            json.WriteString("name", sector.Name);
            var stations = _allStations.Where(s => s.Sector == sector.Id).OrderBy(s => s.Id).ToList();
            var rocks = _allRocks.Where(r => r.Rock.SectorId == sector.Id).OrderBy(r => r.Rock.Id).ToList();
            Stations(json, "stations", stations.Where(s => s.GoneMs is null));
            Rocks(json, "asteroids", rocks.Where(r => r.GoneMs is null));
            json.WriteStartArray("alephs");
            foreach (var aleph in _alephs.Where(a => a.SectorId == sector.Id).OrderBy(a => a.Id))
            {
                json.WriteStartObject();
                json.WriteNumber("id", aleph.Id);
                json.WriteNumber("target", aleph.Target);
                Point(json, "position", aleph.Position);
                json.WriteNumber("radius", aleph.Radius);
                json.WriteNumber("targetSector", aleph.TargetSector);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            // Gone before the window's end. The lists above are the end's, as they always were.
            Stations(json, "removedStations", stations.Where(s => s.GoneMs is not null));
            Rocks(json, "removedAsteroids", rocks.Where(r => r.GoneMs is not null));
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteString("source", BattleExport.FromServer);
        json.WriteString("core", map.Core);
        json.WriteString("startedUtc", map.StartedUtc);
        json.WriteStartObject("log");
        json.WriteString("status", _log.Status switch
        {
            BattleLogStatus.Closed when !_log.CutOff => "whole", BattleLogStatus.DiskError => "ended by a disk error", BattleLogStatus.SizeLimit => "ended at its size limit", _ => "cut off",
        });
        json.WriteNumber("ticksMissed", _missed);
        json.WriteEndObject();
        json.WriteStartArray("clock");
        foreach (var t in _clock)
        {
            json.WriteStartObject();
            json.WriteNumber("timeMs", (int)t.TimeMs); json.WriteNumber("wallMs", t.WallMs); json.WriteNumber("tick", t.Tick);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteStartArray("timeScale");
        foreach (var t in _scales) { json.WriteStartArray(); json.WriteNumberValue((int)t.TimeMs); json.WriteNumberValue(R3(t.TimeScale)); json.WriteEndArray(); }
        json.WriteEndArray();
        if (_matchEnd.Count > 0)
        {
            json.WriteStartObject("matchEnd");
            json.WriteNumber("timeMs", (int)_matchEnd[0].Ms);
            json.WriteNumber("winner", _matchEnd[0].Side);
            json.WriteEndObject();
        }
        PlacedThings(json, "mines", BattleLogEventKind.MineSet, type => _core is not null && _core.MineTypes.TryGetValue(type, out var m) ? m.TextureName : "", "texture");
        PlacedThings(json, "probes", BattleLogEventKind.ProbeSet, type => _core is not null && _core.ProbeTypes.TryGetValue(type, out var p) ? p.ModelName : "", "model");
        json.WriteEndObject();
    }

    private void PlacedThings(Utf8JsonWriter json, string name, BattleLogEventKind kind, Func<short, string> look, string lookName)
    {
        json.WriteStartArray(name);
        foreach (var p in _placed.Values.Where(p => p.Set.Kind == kind).OrderBy(p => p.Set.Serial))
        {
            json.WriteStartObject();
            json.WriteNumber("id", p.Set.Id);
            json.WriteNumber("side", p.Set.Side);
            json.WriteNumber("type", p.Set.Type);
            json.WriteString(lookName, look(p.Set.Type));
            json.WriteNumber("sector", p.Set.Sector);
            Point(json, "position", p.Set.Position);
            json.WriteNumber("radius", R2(p.Set.Value));
            json.WriteNumber("startMs", (int)p.Set.TimeMs);
            json.WriteNumber("endMs", p.Ended ? (int)p.Gone.TimeMs : -1);
            json.WriteString("ended", !p.Ended ? "still there" : p.Gone.Ending switch
            {
                BattleLogEnding.Destroyed => "destroyed", BattleLogEnding.UsedUp => "used up", _ => "expired",
            });
            Who(json, "setBy", p.Set.Other, p.Set.OtherId, p.Set.OtherSide);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private void Stations(Utf8JsonWriter json, string name, IEnumerable<StationLife> stations)
    {
        json.WriteStartArray(name);
        foreach (var s in stations)
        {
            DataStationTypeIGC? type = _core is not null && _core.StationTypes.TryGetValue(s.Type, out var known) ? known : null;
            json.WriteStartObject();
            json.WriteNumber("id", s.Id);
            json.WriteNumber("side", s.Side);
            json.WriteString("model", type?.ModelName ?? _log.Map.Stations.FirstOrDefault(m => m.Id == s.Id)?.Model ?? "");
            Point(json, "position", s.Position);
            Attitude(json, "orientation", s.Forward, s.Up);
            json.WriteNumber("radius", R2(type?.Radius ?? _log.Map.Stations.FirstOrDefault(m => m.Id == s.Id)?.Radius ?? 0));
            if (s.BuiltMs is { } built) json.WriteNumber("builtMs", (int)built);
            if (s.GoneMs is { } gone)
            {
                json.WriteNumber("endMs", (int)gone);
                json.WriteString("ended", s.Gone.Ending == BattleLogEnding.Destroyed ? "destroyed" : "removed");
                if (s.Gone.Other != BattleLogThing.None) Who(json, "by", s.Gone.Other, s.Gone.OtherId, s.Gone.OtherSide);
            }
            json.WriteStartArray("health");         // [timeMs, hull share, shield share], one row per change
            foreach (var (ms, hull, shield) in s.Health)
            { json.WriteStartArray(); json.WriteNumberValue((int)ms); json.WriteNumberValue(R3(hull)); json.WriteNumberValue(R3(shield)); json.WriteEndArray(); }
            json.WriteEndArray();
            json.WriteStartArray("owners");         // [timeMs, side, capturing ship or -1]
            foreach (var (ms, side, by) in s.Owners)
            { json.WriteStartArray(); json.WriteNumberValue((int)ms); json.WriteNumberValue(side); json.WriteNumberValue(by); json.WriteEndArray(); }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private static void Rocks(Utf8JsonWriter json, string name, IEnumerable<RockLife> rocks)
    {
        json.WriteStartArray(name);
        foreach (var r in rocks)
        {
            var rock = r.Rock;
            json.WriteStartObject();
            json.WriteNumber("id", rock.Id);
            json.WriteString("model", rock.Model);
            Point(json, "position", rock.Position);
            Attitude(json, "orientation", rock.Forward, rock.Up);
            json.WriteStartObject("spin");
            float length = rock.Axis.Length();
            var axis = length > 1e-6f ? rock.Axis * (1 / length) : new(0, 0, 1);
            json.WriteStartArray("axis");
            json.WriteNumberValue(R4(axis.X)); json.WriteNumberValue(R4(axis.Y)); json.WriteNumberValue(R4(axis.Z));
            json.WriteEndArray();
            json.WriteNumber("rate", R4(rock.Rate));
            json.WriteNumber("atMs", (int)(r.NewMs ?? 0));
            json.WriteEndObject();
            json.WriteNumber("radius", rock.Radius);
            if (r.NewMs is { } born) json.WriteNumber("builtMs", (int)born);
            if (r.GoneMs is { } gone)
            {
                json.WriteNumber("endMs", (int)gone);
                json.WriteString("ended", r.Gone.Ending switch
                {
                    BattleLogEnding.BecameStation => "became a station", BattleLogEnding.Destroyed => "destroyed", _ => "removed",
                });
                if (r.Gone.Other == BattleLogThing.Station) json.WriteNumber("station", r.Gone.OtherId);
            }
            if (r.Ore.Count > 1)
            {
                json.WriteStartArray("ore");        // [timeMs, share left], at most one row a second
                foreach (var (ms, ore) in r.Ore) { json.WriteStartArray(); json.WriteNumberValue((int)ms); json.WriteNumberValue(R2(ore)); json.WriteEndArray(); }
                json.WriteEndArray();
            }
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private static readonly JsonWriterOptions Readable = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static void Who(Utf8JsonWriter json, string name, BattleLogThing thing, int id, short side)
    {
        json.WriteStartObject(name);
        json.WriteString("kind", thing switch
        {
            BattleLogThing.None => "none", BattleLogThing.Rock => "asteroid", _ => thing.ToString().ToLowerInvariant(),
        });
        json.WriteNumber("id", thing == BattleLogThing.None ? -1 : id);
        json.WriteNumber("side", thing == BattleLogThing.None ? -1 : side);
        json.WriteEndObject();
    }

    private static void Point(Utf8JsonWriter json, string name, Vector3 v)
    {
        json.WriteStartArray(name);
        json.WriteNumberValue(R2(v.X)); json.WriteNumberValue(R2(v.Y)); json.WriteNumberValue(R2(v.Z));
        json.WriteEndArray();
    }

    private static void Colour(Utf8JsonWriter json, string name, float r, float g, float b)
    {
        json.WriteStartArray(name);
        json.WriteNumberValue(R3(r)); json.WriteNumberValue(R3(g)); json.WriteNumberValue(R3(b));
        json.WriteEndArray();
    }

    private static void Attitude(Utf8JsonWriter json, string name, Vector3 forward, Vector3 up)
    {
        var q = BattleLogFormat.Attitude(forward, up);
        json.WriteStartArray(name);
        json.WriteNumberValue(R4(q.W)); json.WriteNumberValue(R4(q.X)); json.WriteNumberValue(R4(q.Y)); json.WriteNumberValue(R4(q.Z));
        json.WriteEndArray();
    }

    private static float R2(float v) => float.IsFinite(v) ? MathF.Round(v, 2) : 0;
    private static float R3(float v) => float.IsFinite(v) ? MathF.Round(v, 3) : 0;
    private static float R4(float v) => float.IsFinite(v) ? MathF.Round(v, 4) : 0;
}

/// <summary>SB1 — pose rows of many ships in one temporary file: each track keeps a small buffer in memory and knows where
/// its pieces lie. The file goes away with the object.</summary>
internal sealed class SampleFile(string path) : IDisposable
{
    private const int Buffered = 64;
    private readonly FileStream _file = new(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20, FileOptions.DeleteOnClose);
    private long _length;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Row
    {
        public int Ms;
        public short Sector;
        public float X, Y, Z, Qw, Qx, Qy, Qz, Vx, Vy, Vz, Throttle, Hull;
        public byte Flags;
    }

    public sealed class Track
    {
        internal Row[]? Rows;
        internal int InRows;
        internal readonly List<(long At, int Rows)> Pieces = [];
        public int Count { get; internal set; }
    }

    public void Add(Track track, in Row row)
    {
        track.Rows ??= new Row[Buffered];
        track.Rows[track.InRows++] = row;
        track.Count++;
        if (track.InRows == Buffered) Spill(track);
    }

    private void Spill(Track track)
    {
        var bytes = MemoryMarshal.AsBytes(track.Rows.AsSpan(0, track.InRows));
        _file.Position = _length;
        _file.Write(bytes);
        track.Pieces.Add((_length, track.InRows));
        _length += bytes.Length;
        track.InRows = 0;
    }

    public delegate void Reader(ReadOnlySpan<Row> rows);

    /// <summary>All rows of one track in order; the track can be read once.</summary>
    public void Read(Track track, Reader read)
    {
        var rows = new Row[Buffered];
        foreach (var (at, count) in track.Pieces)
        {
            _file.Position = at;
            _file.ReadExactly(MemoryMarshal.AsBytes(rows.AsSpan(0, count)));
            read(rows.AsSpan(0, count));
        }
        if (track.InRows > 0) read(track.Rows.AsSpan(0, track.InRows));
        track.Rows = null;
    }

    public void Dispose() => _file.Dispose();
}
