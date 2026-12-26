using Allegiance.ClientCore.State;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.SinglePlayer;

/// <summary>FS1 — what happened around a side's last base in the seconds before and after it fell.</summary>
/// <param name="Fell">When the base fell, on the clock of <see cref="SectorTapeFrame.At"/>.</param>
public sealed record FinalTape(short Sector, short Station, double Fell, SectorTapeFrame[] Frames);

/// <summary>
/// FS1 — keeps the last seconds of every sector with a side's last base. A client is only told what happens in its own sector, so
/// without this the final shot could not be shown to a pilot who was elsewhere. Runs under the tick gate and only reads. Nothing of
/// it leaves this process, and the player sees it only when the match is over.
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
        var missiles = new List<MissileEntity>();
        var rounds = new List<ProjectileEntity>();
        uint tick = (uint)(now * 1000);
        foreach (var model in sector.Models)
            switch (model)
            {
                case Ship { Fraction: > 0, StationId: null, ParentShip: null } ship:
                    ships.Add((ship.HullType.HullId, ship.SideId ?? -1, ServerShipUpdate.CaptureModel(ship.Id, ship, tick)));
                    break;
                case Missile m:
                    missiles.Add(new()
                    {
                        MissileId = m.Id, TypeId = m.MissileType.ExpendableTypeId, ClusterId = sector.Id, LauncherId = m.Launcher?.Id ?? -1,
                        TargetType = EquipmentTarget.TypeOf(m.Target), TargetId = m.Target?.Id ?? -1,
                        Position = m.Position, Forward = m.Forward, SampledAgeSeconds = m.LastUpdate - (m.TimeExpire - m.MissileType.Lifespan),
                    });
                    break;
                case Projectile p:
                    rounds.Add(new()
                    {
                        ProjectileTypeId = p.ProjectileType.ProjectileTypeId, LauncherId = p.Launcher?.Id ?? -1, Position = p.Position,
                        Velocity = p.Velocity, Forward = p.Forward, Lifespan = (float)Math.Max(0, p.TimeExpire - now),
                    });
                    break;
            }
        var frame = new SectorTapeFrame(now, ships.ToArray(), missiles.ToArray(), rounds.ToArray(), reel.Blasts.ToArray(),
            station is null ? null : StationsUpdateEntry.FromStation(station), reel.Base);
        reel.Blasts.Clear();
        return frame;
    }

    internal FinalTape? Of(short station) => _reels.TryGetValue(station, out var reel) && !double.IsInfinity(reel.Fell)
        ? new(reel.Sector, station, reel.Fell, reel.Frames.ToArray()) : null;
}

public sealed partial class SkirmishHost
{
    private FinalTapeKeeper? _finalTape;

    /// <summary>FS1 — from now on keep the seconds around the fall of a last base.</summary>
    public void KeepFinalTape(bool keep)
    {
        lock (_simGate)
        {
            if (keep == _finalTape is not null) return;
            _finalTape = keep ? new() : null;
            _server.ExplosionSent = _finalTape is { } tape ? tape.Exploded : null;
        }
    }

    public FinalTape? FinalTapeOf(short station) { lock (_simGate) return _finalTape?.Of(station); }
}
