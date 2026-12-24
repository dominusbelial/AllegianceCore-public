using Allegiance.ClientCore.Session;
using Allegiance.Core.Model;
using Allegiance.Core.Recording;
using Allegiance.Core.Wire;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// SB1 — where a moment of a player's recording lies in the server's battle log of the same match, and how well the two
/// agree. Every ship update on the wire carries the server's tick (<see cref="ServerShipUpdate.Time"/>), and the log
/// knows the match time of every tick, so each update the recording holds gives one difference:
/// match time in the log minus time in the recording. Match time and real time run apart when the server hurries or
/// lags (a second in four minutes was seen), so the difference is kept for every five seconds, not once for the match.
/// </summary>
public static class BattlePair
{
    /// <summary>Five seconds of the recording: their middle, and the middle of the offsets of their updates.</summary>
    public sealed record Piece(double RecordingSeconds, double OffsetMs, int Updates);
    private const int PieceMs = 5_000;

    /// <param name="OffsetMs">Add this to a time in the recording to get the time in the log: the middle of all updates.</param>
    /// <param name="LowMs">5 % of the updates lie further than this below the offset of their own moment (<see cref="OffsetAt"/>).</param>
    /// <param name="HighMs">5 % of the updates lie further than this above it.</param>
    /// <param name="AtTick">Distances between the ship in the update and in the log at the update's own tick.</param>
    /// <param name="Drawn">Distances between the ship as the player's screen drew it and the log at the same moment.</param>
    public sealed record Result(int Updates, double OffsetMs, double LowMs, double HighMs, IReadOnlyList<Piece> Pieces,
        Distances AtTick, Distances Drawn, Distances DrawnSteady, double DrawnDelayMs);

    public readonly record struct Distances(int Count, double Median, double P95, double P99, double Worst)
    {
        internal static Distances Of(List<float> values)
        {
            values.Sort();
            double At(double share) => values.Count == 0 ? 0 : values[(int)(share * (values.Count - 1))];
            return new(values.Count, At(.5), At(.95), At(.99), At(1));
        }
    }

    private readonly record struct Seen(short Ship, short Sector, double At, Vector3 Position);

    public static Result Compare(string battleLog, string recording, string gameVersion, Func<string, StaticCore?>? cores = null)
    {
        using var log = new BattleLogReader(battleLog);
        using var replay = new MatchReplay(recording, gameVersion);
        using var session = new ConnectionSession();
        var world = session.World;
        if (cores is not null) world.MissionCoreResolver = cores;
        world.ReckonOwnShip = true;
        world.RemoteShipHullResolver = (side, hull) => BattleExport.HullStats(world, side, hull);

        var track = new Track(log);
        var offsets = new List<(double At, double Offset)>();
        List<float> atTick = [], drawn = [], steady = [];
        var drawnSamples = new List<Seen>();
        var latest = new Dictionary<short, uint>();
        const long step = 5_000;                                   // the replay's own clock gives each arrival to 5 ms
        long frame = 0;
        for (long at = 0; at <= replay.DurationMicroseconds; at += step)
        {
            replay.AdvanceTo(session, at);
            double now = at / 1000.0;
            foreach (var ship in world.Ships.Values)
            {
                if (ship.Latest is not { } pose || ship.PoseSectorId is not { } sector || ship.LastUpdateTick == latest.GetValueOrDefault(ship.ShipId)) continue;
                latest[ship.ShipId] = ship.LastUpdateTick;
                double arrived = ship.LatestArrivalTime * 1000;
                if (now - arrived > 2 * step / 1000.0 || track.TimeOf(ship.LastUpdateTick) is not { } ms) continue;
                offsets.Add((arrived, ms - arrived));
                if (track.At(ship.ShipId, ship.LastUpdateTick) is { } truth && truth.Sector == sector)
                    atTick.Add((truth.Sample.Position - pose.Position).Length());
            }
            if (at < frame) continue;
            frame += 100_000;                                      // what the screen showed, ten times a second
            foreach (var ship in world.Ships.Values)
                if (ship.PoseSectorId is { } sector && ship.CanDrawInSector(sector) && at / 1e6 - ship.LatestArrivalTime <= BattleExport.FreshSeconds
                    && ship.Latest is not null && world.TryGetRenderPose(ship.ShipId, at / 1e6, out var position, out _))
                    drawnSamples.Add(new(ship.ShipId, sector, now, position));
        }
        if (offsets.Count == 0)
            throw new InvalidDataException("the recording and the battle log have no tick in common: they are not of the same match");

        var pieces = offsets.GroupBy(o => (int)(o.At / PieceMs)).OrderBy(g => g.Key).Select(g =>
        {
            var sorted = g.Select(o => o.Offset).Order().ToArray();
            return new Piece((g.Key + .5) * PieceMs / 1000, sorted[sorted.Length / 2], sorted.Length);
        }).ToList();
        var all = offsets.Select(o => o.Offset).Order().ToArray();
        var rest = offsets.Select(o => o.Offset - OffsetAt(pieces, o.At)).Order().ToArray();
        double Share(double share) => rest[(int)(share * (rest.Length - 1))];

        // The screen runs a little behind the server. The delay that fits best is part of the answer: with it, a moment
        // of a video is found in the log.
        using var again = new BattleLogReader(battleLog);
        double delay = 0, best = double.MaxValue;
        var probe = drawnSamples.Where((_, i) => i % Math.Max(1, drawnSamples.Count / 4000) == 0).ToList();
        var look = new Track(again);
        foreach (double tried in Enumerable.Range(-10, 41).Select(n => n * 10.0))
        {
            var found = new List<float>();
            foreach (var s in probe)
                if (look.Between(s.Ship, s.At + OffsetAt(pieces, s.At) - tried) is { } truth && truth.Sector == s.Sector) found.Add((truth.Position - s.Position).Length());
            var d = Distances.Of(found);
            if (found.Count > 0 && d.Median < best) (best, delay) = (d.Median, tried);
        }
        foreach (var s in drawnSamples)
        {
            if (look.Between(s.Ship, s.At + OffsetAt(pieces, s.At) - delay) is not { } truth || truth.Sector != s.Sector) continue;
            float off = (truth.Position - s.Position).Length();
            drawn.Add(off);
            if (truth.Steady) steady.Add(off);
        }
        return new(offsets.Count, all[all.Length / 2], Share(.05), Share(.95), pieces, Distances.Of(atTick), Distances.Of(drawn), Distances.Of(steady), delay);
    }

    /// <summary>The offset at a moment of the recording, straight between the middles of the pieces.</summary>
    public static double OffsetAt(IReadOnlyList<Piece> pieces, double recordingMs)
    {
        double at = recordingMs / 1000;
        int low = 0, high = pieces.Count;
        while (low < high) { int mid = (low + high) / 2; if (pieces[mid].RecordingSeconds <= at) low = mid + 1; else high = mid; }
        if (low == 0) return pieces[0].OffsetMs;
        if (low == pieces.Count) return pieces[^1].OffsetMs;
        var (a, b) = (pieces[low - 1], pieces[low]);
        return a.OffsetMs + (b.OffsetMs - a.OffsetMs) * (at - a.RecordingSeconds) / (b.RecordingSeconds - a.RecordingSeconds);
    }

    /// <summary>Ships of a battle log by tick or time; keeps the last few blocks read.</summary>
    private sealed class Track(BattleLogReader log)
    {
        private readonly BattleLogBlock[] _blocks = [.. log.Blocks.Where(b => b.Kind == BattleLogBlockKind.Poses)];
        private readonly Dictionary<int, (BattleLogPoses Poses, Dictionary<int, List<BattleLogRun>> Ships)> _read = [];
        private readonly Queue<int> _order = [];

        private (BattleLogPoses Poses, Dictionary<int, List<BattleLogRun>> Ships) Block(int index)
        {
            if (_read.TryGetValue(index, out var known)) return known;
            if (_order.Count == 64) _read.Remove(_order.Dequeue());
            var poses = log.ReadPoses(_blocks[index]);
            var ships = poses.Runs.Where(r => r.Thing == BattleLogThing.Ship).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.ToList());
            _order.Enqueue(index);
            return _read[index] = (poses, ships);
        }

        private int Search(Func<BattleLogBlock, bool> before)
        {
            int low = 0, high = _blocks.Length;
            while (low < high) { int mid = (low + high) / 2; if (before(_blocks[mid])) low = mid + 1; else high = mid; }
            return low;
        }

        private static (BattleLogRun Run, BattleLogSample Sample)? In(Dictionary<int, List<BattleLogRun>> ships, int ship, int index)
        {
            if (!ships.TryGetValue(ship, out var runs)) return null;
            foreach (var run in runs) if (index >= run.Start && index < run.Start + run.Samples.Length) return (run, run.Samples[index - run.Start]);
            return null;
        }

        private (int Block, int Index)? Find(uint tick)
        {
            int block = Search(b => b.LastTick < tick);
            if (block == _blocks.Length || _blocks[block].FirstTick > tick) return null;
            var ticks = Block(block).Poses.Ticks;
            for (int i = 0; i < ticks.Count; i++) if (ticks[i].Tick == tick) return (block, i);
            return null;
        }

        public double? TimeOf(uint tick) => Find(tick) is var (block, index) ? Block(block).Poses.Ticks[index].TimeMs : null;

        public (short Sector, BattleLogSample Sample)? At(int ship, uint tick) =>
            Find(tick) is var (block, index) && In(Block(block).Ships, ship, index) is var (run, sample) ? (run.Sector, sample) : null;

        /// <summary>The ship's place at a match time. Steady: no hard turn, no push and no change of speed at that moment.</summary>
        public (short Sector, Vector3 Position, bool Steady)? Between(int ship, double ms)
        {
            int block = Search(b => b.ToMs < ms);
            if (block == _blocks.Length || _blocks[block].FromMs > ms) return null;     // also the 50 ms between two blocks
            var (poses, ships) = Block(block);
            int after = 0;
            while (after < poses.Ticks.Count && poses.Ticks[after].TimeMs < ms) after++;
            int before = Math.Max(0, after - 1);
            if (after >= poses.Ticks.Count || In(ships, ship, before) is not var (a, x) || In(ships, ship, after) is not var (b, y) || a.Sector != b.Sector) return null;
            double seconds = (poses.Ticks[after].TimeMs - poses.Ticks[before].TimeMs) / 1000;
            if (BattleLogExport.Jumped(x, y, seconds)) return null;
            var s = BattleLogExport.Blend(x, y, poses.Ticks[before].TimeMs, poses.Ticks[after].TimeMs, ms);
            bool steady = (y.Velocity - x.Velocity).Length() < .5f && Math.Abs(Quaternion.Dot(x.Attitude, y.Attitude)) > .99999f;
            return (a.Sector, s.Position, steady);
        }
    }
}
