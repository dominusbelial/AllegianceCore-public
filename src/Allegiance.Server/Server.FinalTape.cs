using System.Runtime.CompilerServices;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>
/// FS1/FS2 — keeps the last seconds of every sector in which the match can end now (<see cref="Server.WhereTheMatchCanEnd"/>). It has to run
/// before it is known which shot decides, and a client is only told what happens in its own sector: without this the final shot could not be
/// shown to a pilot who was elsewhere. Runs under the tick gate and only reads. Nothing of it leaves this process before the match is over.
/// </summary>
internal sealed class FinalTapeKeeper
{
    internal const double Before = 12, After = 6.5;
    private const double Step = 0.05, LookEvery = 0.5;
    /// <summary>More than this is never kept: the oldest moments go first. 400 ships in one battle, all shooting, take 41 MB.</summary>
    internal const long MostBytes = 96L << 20;

    private readonly record struct Moment(SectorTapeFrame Frame, StationsUpdateEntry[] Bases, int Bytes);
    private sealed class Reel(short sector)
    {
        public readonly short Sector = sector;
        public readonly Queue<Moment> Moments = new();
        public readonly List<ExplosionEvent> Blasts = [];
        public double Wanted;
    }

    private readonly Dictionary<short, Reel> _reels = [];
    private readonly Queue<(double At, short[] Kills)> _kills = new();
    private string _match = "";
    private double _next, _look, _at;
    private FinalEvent? _what;
    private bool _happened, _closed;
    private ExportStation? _base;

    /// <summary>About what the kept moments take in memory.</summary>
    internal long Bytes { get; private set; }
    internal int Sectors => _reels.Count;

    internal void Exploded(ExplosionEvent blast)
    {
        if (!_closed && _reels.TryGetValue(blast.ClusterId, out var reel) && reel.Blasts.Count < 4096) reel.Blasts.Add(blast);
    }

    /// <summary>The match is decided. Only the first event of a match counts.</summary>
    /// <param name="home">The base of the event as it was before it (one that was built: as it is).</param>
    /// <param name="last">The match ends in this moment: nothing can be recorded after it.</param>
    internal void Decided(Mission mission, FinalEvent what, ExportStation? home, bool last)
    {
        Begin(mission);
        if (_what is not null) return;
        _what = what;
        if (!_reels.TryGetValue(what.Sector, out var reel)) reel = new(what.Sector);
        _reels.Clear();                  // nothing else can decide it now
        _reels[what.Sector] = reel;
        Bytes = reel.Moments.Sum(m => (long)m.Bytes);
        // The clients draw a pilot's ejection from the ship they see; nobody saw this one (see Server.EndInfectedShip).
        if (what is { Ejected: true, Blast: > 0 })
            Exploded(new() { Type = what.Blast, ClusterId = what.Sector, Position = what.Position, Velocity = what.Velocity, Scale = what.Radius * 2 });
        _base = home;
        if (!last) return;
        if (mission.Sectors.FirstOrDefault(s => s.Id == what.Sector) is { } sector) Record(reel, sector, mission.LastUpdate);
        _closed = true;
    }

    private void Begin(Mission mission)
    {
        if (_match == mission.ResearchEpoch) return;
        _match = mission.ResearchEpoch;
        _reels.Clear(); _kills.Clear();
        _next = _look = Bytes = 0;
        _what = null; _base = null;
        _happened = _closed = false;
    }

    /// <param name="where">The sectors to watch, given how many kills a side made in the last seconds.</param>
    internal void Sample(Mission mission, Func<Mission, Func<Side, int>, IEnumerable<short>> where)
    {
        if (mission.Stage != MissionStage.Started) return;   // the tape stays until the next match runs: it is asked for after the end
        Begin(mission);
        if (_closed) return;
        double now = mission.LastUpdate;
        bool moment = _what is not null && !_happened;       // the moment of the event itself is never left out
        if (now < _next && !moment) return;
        _next = now + Step;
        if (_what is null && now >= _look) { _look = now + LookEvery; Look(mission, where, now); }
        if (_happened && now > _at + After) { _closed = true; return; }
        foreach (var reel in _reels.Values)
            if (mission.Sectors.FirstOrDefault(s => s.Id == reel.Sector) is { } sector) Record(reel, sector, now);
        if (_what is not null) return;
        foreach (var reel in _reels.Values)
            while (reel.Moments.TryPeek(out var old) && old.Frame.At < now - Before) Forget(reel);
    }

    private void Look(Mission mission, Func<Mission, Func<Side, int>, IEnumerable<short>> where, double now)
    {
        _kills.Enqueue((now, mission.Sides.Select(s => s.Kills).ToArray()));
        while (_kills.Peek().At < now - Before) _kills.Dequeue();
        var then = _kills.Peek().Kills;
        foreach (short id in where(mission, side => mission.Sides.ToList().IndexOf(side) is >= 0 and var i && i < then.Length ? side.Kills - then[i] : 0))
        {
            if (!_reels.TryGetValue(id, out var reel)) _reels[id] = reel = new(id);
            reel.Wanted = now;
        }
        foreach (var reel in _reels.Values.Where(r => r.Wanted < now - Before).ToArray())   // a battle that comes back keeps its tape
        {
            _reels.Remove(reel.Sector);
            Bytes -= reel.Moments.Sum(m => (long)m.Bytes);
        }
    }

    private void Forget(Reel reel) => Bytes -= reel.Moments.Dequeue().Bytes;

    private void Record(Reel reel, Sector sector, double now)
    {
        if (_what is not null && !_happened)
        {
            _happened = true;
            _at = reel.Moments.Count > 0 ? Math.Max(now, reel.Moments.Last().Frame.At + 0.001) : now;
            now = _at;
        }
        var bases = sector.StationRuntimes.Where(s => !s.Dead).Select(StationsUpdateEntry.FromStation).ToArray();
        var frame = Take(sector, reel, now);
        int bytes = 160 + frame.Ships.Length * ShipBytes + frame.Missiles.Length * Unsafe.SizeOf<TapeMissile>() + frame.Rounds.Length * Unsafe.SizeOf<TapeRound>()
            + frame.Blasts.Length * 72 + bases.Length * Unsafe.SizeOf<StationsUpdateEntry>();
        reel.Moments.Enqueue(new(frame, bases, bytes));
        Bytes += bytes;
        while (Bytes > MostBytes && _reels.Values.MaxBy(r => r.Moments.Count) is { Moments.Count: > 1 } longest) Forget(longest);
    }

    /// <summary>One ship in one moment: its place in the list and its pose, two objects (232 measured, FS2FinalTapeCostTests).</summary>
    internal const int ShipBytes = 240;

    private static SectorTapeFrame Take(Sector sector, Reel reel, double now)
    {
        var ships = new List<(short Hull, short Side, ServerShipUpdate Pose)>();
        var missiles = new List<TapeMissile>();
        var rounds = new List<TapeRound>();
        uint tick = (uint)(now * 1000);
        foreach (var model in sector.Models)
            switch (model)
            {
                case Ship { Fraction: > 0, StationId: null, ParentShip: null } ship:
                    ships.Add((ship.HullType.HullId, ship.SideId ?? -1, ServerShipUpdate.CaptureModel(ship.Id, ship, tick)));
                    break;
                case Missile m:
                    missiles.Add(new(m.Id, m.MissileType.ExpendableTypeId, m.Launcher?.Id ?? -1, (sbyte)EquipmentTarget.TypeOf(m.Target), m.Target?.Id ?? -1,
                        m.Position, m.Forward, (float)(m.LastUpdate - (m.TimeExpire - m.MissileType.Lifespan))));
                    break;
                case Projectile p:
                    rounds.Add(new(p.ProjectileType.ProjectileTypeId, p.Launcher?.Id ?? -1, p.Position, p.Velocity, p.Forward, (float)Math.Max(0, p.TimeExpire - now)));
                    break;
            }
        var frame = new SectorTapeFrame(now, ships.ToArray(), missiles.ToArray(), rounds.ToArray(), reel.Blasts.ToArray(), null);
        reel.Blasts.Clear();
        return frame;
    }

    /// <summary>The seconds around the event that decided the match; null while there is none.</summary>
    internal FinalTape? Of()
    {
        if (_what is not { } what || !_happened || !_reels.TryGetValue(what.Sector, out var reel)) return null;
        bool based = what.Kind != FinalEventKind.ShipDestroyed;
        if (what.OfBase && _base is null) return null;
        return new(what, _at, _base, reel.Moments.Select(m => based && m.Bases.Where(b => b.StationId == what.Subject).ToArray() is [var health]
            ? m.Frame with { Health = health } : m.Frame).ToArray());
    }
}

/// <summary>FS1/FS2 — the final shot for the clients of this server (port-only, <c>finalTape</c>, default off). After the end of a match a client
/// may ask for the seconds around the event that decided it. Bots never ask.</summary>
public sealed partial class Server
{
    // Two moments of 0.05 s make one on the network: as many as the clients get of ships in their own sector.
    private const int FinalTapeEveryNth = 2;

    private sealed class TapeOfMission
    {
        public readonly FinalTapeKeeper Keeper = new();
        public readonly Dictionary<byte, Task<byte[]>> Packed = [];   // by tape version
        public readonly HashSet<ConnectionId> Told = [];
    }

    private readonly ConditionalWeakTable<Mission, TapeOfMission> _finalTapes = new();
    private readonly List<(ConnectionId To, short Subject, Task<byte[]> Packed)> _finalTapesToSend = [];

    /// <summary>FS2 — one moment for this tape, on the simulation thread, after the tick.</summary>
    internal void SampleFinalTape(FinalTapeKeeper keeper, Mission mission) => keeper.Sample(mission, WhereTheMatchCanEnd);

    private void SampleFinalTapes()
    {
        foreach (var mission in Missions)
        {
            var tape = _finalTapes.GetOrCreateValue(mission);
            if (mission.Stage == MissionStage.Started && tape.Packed.Count + tape.Told.Count > 0) { tape.Packed.Clear(); tape.Told.Clear(); }
            SampleFinalTape(tape.Keeper, mission);
        }
        for (int i = _finalTapesToSend.Count - 1; i >= 0; i--)
        {
            var (to, subject, packed) = _finalTapesToSend[i];
            if (!packed.IsCompleted) continue;
            _finalTapesToSend.RemoveAt(i);
            if (_peerShips.ContainsKey(to) || _pendingSideSelect.ContainsKey(to)) SendFinalTape(to, subject, packed.IsCompletedSuccessfully ? packed.Result : []);
        }
    }

    private void TapeDecided(Mission mission, FinalEvent what, ExportStation? home, bool last) => _finalTapes.GetOrCreateValue(mission).Keeper.Decided(mission, what, home, last);

    /// <summary>The finished mission is replaced at once and its players move on, but they ask for the tape after that.</summary>
    private void KeepFinalTape(Mission finished, Mission fresh)
    {
        _lastBaseEvent = null;
        if (_config.FinalTape && _finalTapes.TryGetValue(finished, out var tape)) _finalTapes.AddOrUpdate(fresh, tape);
    }

    // Two games on one server can have the same sector numbers; then an explosion of the other game may be seen in the replay.
    private void TapeExplosion(ExplosionEvent blast)
    {
        foreach (var (_, tape) in _finalTapes) tape.Keeper.Exploded(blast);
    }

    private void HandleFinalTape(ConnectionId from, FinalTapePart asked)
    {
        byte version = asked.Version >= FinalTape.Version ? FinalTape.Version : (byte)1;
        if (!_config.FinalTape || ConnectionMission(from) is not { } mission || mission.Stage == MissionStage.Started
            || !_finalTapes.TryGetValue(mission, out var tape) || tape.Keeper.Of() is not { } seconds
            // A client from before FS2 asks for a base that fell and can show nothing else.
            || version == 1 && (seconds.What.Kind != FinalEventKind.BaseDestroyed || seconds.What.Subject != asked.Subject)
            || !tape.Told.Add(from))
        {
            SendFinalTape(from, asked.Subject, []);
            return;
        }
        if (!tape.Packed.TryGetValue(version, out var packed)) tape.Packed[version] = packed = Task.Run(() => seconds.Pack(FinalTapeEveryNth, version));
        _finalTapesToSend.Add((from, asked.Subject, packed));
    }

    private void SendFinalTape(ConnectionId to, short subject, byte[] bytes)
    {
        if (bytes.Length > FinalTape.MostPacked) bytes = [];
        for (int at = 0; at == 0 || at < bytes.Length; at += FinalTapePart.MostBytes)
            SendPeer(to, FedPacket.Pack([new FinalTapePart { Subject = subject, Total = bytes.Length, Offset = at,
                Part = bytes[at..Math.Min(bytes.Length, at + FinalTapePart.MostBytes)] }.Encode()]));
        Console.WriteLine($"[final-tape] event of {subject} -> {to}: {bytes.Length} bytes");
    }
}
