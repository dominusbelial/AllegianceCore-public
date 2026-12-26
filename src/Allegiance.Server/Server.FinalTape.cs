using System.Runtime.CompilerServices;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>
/// FS1 — keeps the last seconds of every sector with a side's last base. A client is only told what happens in its own sector, so
/// without this the final shot could not be shown to a pilot who was elsewhere. Runs under the tick gate and only reads. Nothing of
/// it leaves this process before the match is over.
/// </summary>
internal sealed class FinalTapeKeeper
{
    private const double Before = 12, After = 6.5, Step = 0.05;
    private sealed class Reel
    {
        public readonly Queue<SectorTapeFrame> Frames = new();
        public readonly List<ExplosionEvent> Blasts = [];
        public ExportStation Base = null!;
        public short Sector;
        public double Fell = double.PositiveInfinity;
    }

    private readonly Dictionary<short, Reel> _reels = [];   // by base
    private string _match = "";
    private double _next;

    internal void Exploded(ExplosionEvent blast)
    {
        foreach (var reel in _reels.Values)
            if (reel.Sector == blast.ClusterId && reel.Blasts.Count < 4096) reel.Blasts.Add(blast);
    }

    internal void Sample(Mission mission)
    {
        if (mission.Stage != MissionStage.Started) return;   // the tape stays until the next match runs: it is asked for after the end
        if (_match != mission.ResearchEpoch) { _match = mission.ResearchEpoch; _reels.Clear(); _next = 0; }
        double now = mission.LastUpdate;
        if (now < _next) return;
        _next = now + Step;
        foreach (var station in mission.LastRestartBases())
        {
            _reels.TryAdd(station.StationId, new() { Sector = station.Data.ClusterId, Base = ExportStation.FromStation(station.Data) });
        }
        foreach (var (id, reel) in _reels)
        {
            if (now > reel.Fell + After || mission.Sectors.FirstOrDefault(s => s.Id == reel.Sector) is not { } sector) continue;
            var station = sector.StationRuntimes.FirstOrDefault(s => s.StationId == id && !s.Dead);
            if (station is null && double.IsInfinity(reel.Fell)) reel.Fell = now;
            reel.Frames.Enqueue(Take(sector, reel, station, now));
            if (double.IsInfinity(reel.Fell)) while (reel.Frames.Peek().At < now - Before) reel.Frames.Dequeue();
        }
    }

    private static SectorTapeFrame Take(Sector sector, Reel reel, Station? station, double now)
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
        var frame = new SectorTapeFrame(now, ships.ToArray(), missiles.ToArray(), rounds.ToArray(), reel.Blasts.ToArray(),
            station is null ? null : StationsUpdateEntry.FromStation(station));
        reel.Blasts.Clear();
        return frame;
    }

    internal FinalTape? Of(short station) => _reels.TryGetValue(station, out var reel) && !double.IsInfinity(reel.Fell)
        ? new(reel.Sector, station, reel.Fell, reel.Base, reel.Frames.ToArray()) : null;
}

/// <summary>FS1 — the final shot for the clients of this server (port-only, <c>finalTape</c>, default off). After the end of a match a client
/// may ask for the seconds around the base that fell. Bots never ask.</summary>
public sealed partial class Server
{
    // Two moments of 0.05 s make one on the network: as many as the clients get of ships in their own sector.
    private const int FinalTapeEveryNth = 2;

    private sealed class TapeOfMission
    {
        public readonly FinalTapeKeeper Keeper = new();
        public readonly Dictionary<short, Task<byte[]>> Packed = [];
        public readonly HashSet<(ConnectionId, short)> Told = [];
    }

    private readonly ConditionalWeakTable<Mission, TapeOfMission> _finalTapes = new();
    private readonly List<(ConnectionId To, short Station, Task<byte[]> Packed)> _finalTapesToSend = [];

    private void SampleFinalTapes()
    {
        foreach (var mission in Missions)
        {
            var tape = _finalTapes.GetOrCreateValue(mission);
            if (mission.Stage == MissionStage.Started && tape.Packed.Count + tape.Told.Count > 0) { tape.Packed.Clear(); tape.Told.Clear(); }
            tape.Keeper.Sample(mission);
        }
        for (int i = _finalTapesToSend.Count - 1; i >= 0; i--)
        {
            var (to, station, packed) = _finalTapesToSend[i];
            if (!packed.IsCompleted) continue;
            _finalTapesToSend.RemoveAt(i);
            if (_peerShips.ContainsKey(to)) SendFinalTape(to, station, packed.IsCompletedSuccessfully ? packed.Result : []);
        }
    }

    // Two games on one server can have the same sector numbers; then an explosion of the other game may be seen in the replay.
    private void TapeExplosion(ExplosionEvent blast)
    {
        foreach (var (_, tape) in _finalTapes) tape.Keeper.Exploded(blast);
    }

    private void HandleFinalTape(ConnectionId from, short station)
    {
        if (!_config.FinalTape || ConnectionMission(from) is not { } mission || mission.Stage == MissionStage.Started
            || !_finalTapes.TryGetValue(mission, out var tape) || !tape.Told.Add((from, station)) || tape.Keeper.Of(station) is not { } seconds)
        {
            SendFinalTape(from, station, []);
            return;
        }
        if (!tape.Packed.TryGetValue(station, out var packed)) tape.Packed[station] = packed = Task.Run(() => seconds.Pack(FinalTapeEveryNth));
        _finalTapesToSend.Add((from, station, packed));
    }

    private void SendFinalTape(ConnectionId to, short station, byte[] bytes)
    {
        if (bytes.Length > FinalTape.MostPacked) bytes = [];
        for (int at = 0; at == 0 || at < bytes.Length; at += FinalTapePart.MostBytes)
            SendPeer(to, FedPacket.Pack([new FinalTapePart { StationId = station, Total = bytes.Length, Offset = at,
                Part = bytes[at..Math.Min(bytes.Length, at + FinalTapePart.MostBytes)] }.Encode()]));
        Console.WriteLine($"[final-tape] base {station} -> {to}: {bytes.Length} bytes");
    }
}
