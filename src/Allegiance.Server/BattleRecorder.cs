using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Recording;
using Allegiance.Core.Sim;
using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.Server;

/// <summary>
/// SB1 — copies one mission into its battle log. Runs on the simulation thread and only reads: it draws no id and no
/// random number, sends nothing and waits for nothing. Lists and frames are used again, so a tick allocates nothing once
/// warm. Which moments mean what is in <c>docs/BATTLE_LOG.md</c>.
/// </summary>
internal sealed class BattleRecorder : IBattleObserver
{
    private const int SlowTicks = 20;               // rocks' ore, once a second

    private readonly Mission _mission;
    private readonly BattleLogWriter _writer;
    private readonly Func<double> _now;
    private readonly double _start;
    private readonly long _wallStart = Environment.TickCount64;
    private readonly List<Ship> _ships = new(512);
    private readonly List<Station> _stationList = new(64);
    private readonly Dictionary<object, int> _serials = new(1024, ReferenceEqualityComparer.Instance);
    private readonly List<(Missile Missile, int Serial)> _missiles = new(256);
    private readonly List<EndedMissile> _ended = new(64);
    private readonly Dictionary<short, StationState> _stations = [];
    private readonly List<short> _gone = [];
    private readonly List<(Sector Sector, long Revision)> _terrain = [];
    private readonly Dictionary<Asteroid, RockState> _rocks = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ResolvedWarp, short> _alephs = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<short> _exploded = [];
    private readonly Dictionary<short, (short Rock, int Tick)> _mining = new(64);
    private readonly List<short> _doneMining = new(16);
    private readonly List<int> _dead = new(16);       // killed in this tick
    private object? _round, _target;
    private Vector3 _point;
    private double _contactTime, _lastTime;
    private int _serial, _tick;

    private struct StationState { public short Side, Type, Sector; public int Hull, Shield, Seen; public Vector3 Center; }
    private struct RockState { public short Sector; public int Ore; }
    private struct EndedMissile
    {
        public Missile Missile;
        public int Serial;
        public double Time;
        public BattleLogThing Hit;
        public int HitId;
        public short HitSide;
        public Vector3 Point;
    }

    internal BattleRecorder(Mission mission, Func<BattleLogMap, BattleLogWriter> open, BattleLogMap head, Func<double> now)
    {
        _mission = mission;
        _now = now;
        _start = _lastTime = now();
        FillMap(head);
        _writer = open(head);
        foreach (var sector in mission.Sectors)
            foreach (var model in sector.Models) ModelAdded(sector, model);
    }

    internal Mission Mission => _mission;
    internal BattleLogWriter Writer => _writer;

    private double Ms(double time) => (time - _start) * 1000;
    private double NowMs => Ms(_now());

    private void FillMap(BattleLogMap map)
    {
        map.ServerSeconds = _start;
        foreach (var side in _mission.Sides.OrderBy(s => s.Id))
            // The side's own name may have been typed by a player in the lobby (CFSMission::SetSideName,
            // FedSrv/fsmission.cpp:1564-1600), so the file has the name every side starts with (:23-32).
            map.Sides.Add(new(side.Id, $"Team {side.Id + 1}", side.Civilization.CivilizationId, side.Civilization.Name ?? "",
                side.ColorR, side.ColorG, side.ColorB));
        foreach (var sector in _mission.Sectors)
        {
            map.Sectors.Add(new(sector.Id, sector.Name ?? ""));
            _terrain.Add((sector, sector.TerrainRevision));
            foreach (var rock in sector.Mineable)
            {
                var turn = rock.Data.Rotation is { Length: >= 4 } r ? r : [0f, 0f, 1f, 0f];
                map.Rocks.Add(new(rock.Data.AsteroidId, sector.Id, rock.Data.ModelName ?? "", Place(rock.Data.Position),
                    rock.Orientation.GetForward(), rock.Orientation.GetUp(), new(turn[0], turn[1], turn[2]), turn[3], rock.Radius, rock.OreFraction));
                _rocks[rock] = new() { Sector = sector.Id, Ore = Ore(rock) };
            }
            foreach (var warp in sector.Warps)
            {
                map.Alephs.Add(new(warp.Warp.WarpId, sector.Id, warp.Warp.DestinationId, warp.Destination?.Id ?? -1, warp.Position, warp.Radius));
                _alephs[warp] = sector.Id;
            }
        }
        foreach (var station in _mission.GetStations())
        {
            map.Stations.Add(new(station.StationId, station.ClusterId, station.SideId, station.Type.StationTypeId,
                station.Type.ModelName ?? "", station.Center, station.Orientation.GetForward(), station.Orientation.GetUp(),
                station.Radius, station.ArmorFraction, station.ShieldFraction));
            _stations[station.StationId] = StateOf(station);
        }
    }

    // ── the end of a tick ──

    internal void EndTick(uint tick, double timeScale)
    {
        double now = _now();
        if (now <= _lastTime && _tick > 0) return;      // the clock stands still: nothing moved
        double ms = Ms(now);
        FinishMissiles();
        Stations(ms);
        Terrain(ms);
        if (_tick++ % SlowTicks == 0) RockOre(ms);

        var frame = _writer.Current;
        frame.Tick = new(tick, ms, Environment.TickCount64 - _wallStart, (float)timeScale);
        _mission.CopyShips(_ships);
        foreach (var ship in _ships)
        {
            ref var row = ref frame.AddPose();
            row.Thing = BattleLogThing.Ship;
            row.Id = ship.Id;
            row.Side = ship.SideId ?? -1;
            row.Type = ship.HullType.HullId;
            row.Sector = ship.Sector?.Id ?? -1;
            row.Position = ship.Position;
            row.Station = ship.Dead ? BattleLogPose.Nowhere
                : ship.ParentShip is not null ? BattleLogPose.Aboard
                : ship.StationId is { } station ? station
                : ship.Sector is null ? BattleLogPose.Nowhere : BattleLogPose.InSpace;
            if (row.Station == BattleLogPose.Aboard) row.Carrier = ship.ParentShip!.Id;
            if (row.Station != BattleLogPose.InSpace) continue;
            row.Velocity = ship.Velocity;
            row.Forward = ship.Orientation.GetForward();
            row.Up = ship.Orientation.GetUp();
            row.Throttle = ship.Controls.Throttle;
            row.Hull = ship.Fraction;
            row.Shield = ship.ShieldFraction;
            if ((ship.StateM & ShipControlState.AfterburnerButton) != 0) row.Flags |= BattleLogPose.Booster;
            if (ship.LastStaticBounce.Time > _lastTime) row.Flags |= BattleLogPose.Kicked;
            // The state bit every client draws the mining beam from (WinTrek.cpp:8008-8013).
            if ((ship.StateM & ShipControlState.MiningMask) != 0 && ship.MiningAsteroid is { } rock) Mines(ship, rock.Data.AsteroidId, ms);
        }
        StopMining(ms);
        foreach (var (missile, serial) in _missiles)
        {
            ref var row = ref frame.AddPose();
            row.Thing = BattleLogThing.Missile;
            row.Id = serial;
            row.Side = BlastDamage.SideOf(missile) ?? -1;
            row.Type = missile.MissileType.ExpendableTypeId;
            row.Sector = missile.OwnerSector.Id;
            row.Station = BattleLogPose.InSpace;
            row.Position = missile.Position;
            row.Velocity = missile.Velocity;
            row.Forward = missile.Forward;
            // A missile has no up of its own that anybody sees; any right angle to its nose will do.
            row.Up = Across(missile.Forward);
            row.Hull = missile.Fraction;
        }
        _lastTime = now;
        _dead.Clear();
        _writer.Commit();
    }

    private void Mines(Ship ship, short rock, double ms)
    {
        if (!_mining.TryGetValue(ship.Id, out var was) || was.Rock != rock)
        {
            ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.ShipMining, ms);
            (e.Id, e.Side, e.Sector, e.Position) = (ship.Id, ship.SideId ?? -1, ship.Sector!.Id, ship.Position);
            (e.Other, e.OtherId) = (BattleLogThing.Rock, rock);
        }
        _mining[ship.Id] = (rock, _tick);
    }

    /// <summary>Whoever did not mine in this tick has stopped, or is gone.</summary>
    private void StopMining(double ms)
    {
        foreach (var (id, was) in _mining) if (was.Tick != _tick) _doneMining.Add(id);
        foreach (short id in _doneMining)
        {
            _mining.Remove(id);
            _writer.Current.AddEvent(BattleLogEventKind.ShipMining, ms).Id = id;
        }
        _doneMining.Clear();
    }

    /// <summary>The match is over: note who won and close the file in the background.</summary>
    internal void Finish(short? winner)
    {
        FinishMissiles();
        ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.MatchEnd, NowMs);
        e.Side = winner ?? -1;
        _writer.Finish();
    }

    private void Stations(double ms)
    {
        _mission.CopyStations(_stationList);
        foreach (var station in _stationList)
        {
            var now = StateOf(station);
            if (!_stations.TryGetValue(station.StationId, out var was))
            {
                ref var built = ref _writer.Current.AddEvent(BattleLogEventKind.StationNew, ms);
                Fill(ref built, station.StationId, now);
                (built.Forward, built.Up) = (station.Orientation.GetForward(), station.Orientation.GetUp());
                (built.Value, built.Value2) = (now.Hull / 1000f, now.Shield / 1000f);
                if (station.ConsumedAsteroid is { } rock) (built.Other, built.OtherId) = (BattleLogThing.Rock, rock.Data.AsteroidId);
            }
            else
            {
                if (was.Side != now.Side)
                {
                    ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.StationSide, ms);
                    Fill(ref e, station.StationId, now);
                    e.OtherSide = was.Side;
                }
                if (was.Type != now.Type) Fill(ref _writer.Current.AddEvent(BattleLogEventKind.StationType, ms), station.StationId, now);
                if (was.Hull != now.Hull || was.Shield != now.Shield)
                {
                    ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.StationHealth, ms);
                    (e.Id, e.Value, e.Value2) = (station.StationId, now.Hull / 1000f, now.Shield / 1000f);
                }
            }
            now.Seen = _tick + 1;
            _stations[station.StationId] = now;
        }
        foreach (var (id, state) in _stations) if (state.Seen != _tick + 1) _gone.Add(id);
        foreach (short id in _gone) StationGone(id, ms, BattleLogEnding.Removed);
        _gone.Clear();
    }

    private ref BattleLogEvent StationGone(short id, double ms, BattleLogEnding ending)
    {
        _stations.Remove(id, out var was);
        ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.StationGone, ms);
        Fill(ref e, id, was);
        e.Ending = ending;
        return ref e;
    }

    private static StationState StateOf(Station s) => new()
    {
        Side = s.SideId, Type = s.Type.StationTypeId, Sector = s.ClusterId, Center = s.Center,
        Hull = Thousandths(s.ArmorFraction), Shield = Thousandths(s.ShieldFraction),
    };

    private static void Fill(ref BattleLogEvent e, short id, in StationState s) =>
        (e.Id, e.Side, e.Type, e.Sector, e.Position) = (id, s.Side, s.Type, s.Sector, s.Center);

    /// <summary>Rocks and alephs that came or went. A sector counts such changes itself, so a quiet tick compares one
    /// number per sector.</summary>
    private void Terrain(double ms)
    {
        for (int i = 0; i < _terrain.Count; i++)
        {
            var (sector, revision) = _terrain[i];
            if (sector.TerrainRevision == revision) continue;
            _terrain[i] = (sector, sector.TerrainRevision);
            Terrain(sector, ms);
        }
        _exploded.Clear();
    }

    // Apart from the loop above: its closures would cost memory on every quiet tick.
    private void Terrain(Sector sector, double ms)
    {
        foreach (var rock in _rocks.Where(r => r.Value.Sector == sector.Id).Select(r => r.Key).Except(sector.Mineable).ToArray())
        {
            _rocks.Remove(rock);
            ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.RockGone, ms);
            (e.Id, e.Sector, e.Position) = (rock.Data.AsteroidId, sector.Id, Place(rock.Data.Position));
            e.Ending = rock.ConstructedStation is not null ? BattleLogEnding.BecameStation
                : _exploded.Contains(rock.Data.AsteroidId) || rock.Dead ? BattleLogEnding.Destroyed : BattleLogEnding.Removed;
            if (rock.ConstructedStation is { } station) (e.Other, e.OtherId) = (BattleLogThing.Station, station.StationId);
        }
        foreach (var rock in sector.Mineable)
            if (_rocks.TryAdd(rock, new() { Sector = sector.Id, Ore = Ore(rock) }))
            {
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.RockNew, ms);
                (e.Id, e.Sector, e.Position, e.Forward, e.Up, e.Value, e.Value2) = (rock.Data.AsteroidId, sector.Id,
                    Place(rock.Data.Position), rock.Orientation.GetForward(), rock.Orientation.GetUp(), rock.Radius, rock.OreFraction);
            }
        foreach (var warp in _alephs.Where(w => w.Value == sector.Id).Select(w => w.Key).Except(sector.Warps).ToArray())
        {
            _alephs.Remove(warp);
            ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.AlephGone, ms);
            (e.Id, e.Sector, e.Position) = (warp.Warp.WarpId, sector.Id, warp.Position);
        }
        foreach (var warp in sector.Warps)
            if (_alephs.TryAdd(warp, sector.Id))
            {
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.AlephNew, ms);
                (e.Id, e.Sector, e.Position, e.OtherId, e.Type, e.Value) =
                        (warp.Warp.WarpId, sector.Id, warp.Position, warp.Destination?.Id ?? -1, warp.Warp.DestinationId, warp.Radius);
            }
    }

    private void RockOre(double ms)
    {
        foreach (var (sector, _) in _terrain)
            for (int i = 0; i < sector.Mineable.Count; i++)
            {
                var rock = sector.Mineable[i];
                if (rock.OreMax <= 0) continue;
                int ore = Ore(rock);
                if (!_rocks.TryGetValue(rock, out var was) || was.Ore == ore) continue;
                _rocks[rock] = was with { Ore = ore };
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.RockOre, ms);
                (e.Id, e.Sector, e.Value) = (rock.Data.AsteroidId, sector.Id, ore / 100f);
                if (ore == 0) e.Ending = BattleLogEnding.UsedUp;
            }
    }

    // ── moments inside the tick ──

    public void ModelAdded(Sector sector, Model model)
    {
        switch (model)
        {
            case Projectile round:
            {
                int serial = _serials[round] = ++_serial;
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.ShotStart, Ms(round.TimeExpire - round.InitialLifespan));
                e.Serial = serial;
                (e.Other, e.OtherId, e.Side) = Identify(round.OriginProbe ?? round.Launcher);
                (e.Type, e.Sector, e.Position, e.Velocity, e.Value) =
                    (round.ProjectileType.ProjectileTypeId, sector.Id, round.LaunchPosition, round.Velocity, round.InitialLifespan);
                break;
            }
            case Missile missile:
            {
                int serial = _serials[missile] = ++_serial;
                _missiles.Add((missile, serial));
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.MissileStart, NowMs);
                (e.Serial, e.Id, e.Type, e.Sector) = (serial, missile.Id, missile.MissileType.ExpendableTypeId, sector.Id);
                (e.Position, e.Velocity) = (missile.LaunchPosition, missile.Velocity);
                e.Side = BlastDamage.SideOf(missile) ?? -1;
                e.Value = missile.Launcher?.Id ?? -1;
                (e.Other, e.OtherId, e.OtherSide) = Identify(missile.Target);
                break;
            }
            case Mine mine:
                Placed(BattleLogEventKind.MineSet, sector, mine, mine.MineType.ExpendableTypeId, mine.SideId, mine.Launcher, mine.MineType.MineRadius);
                break;
            case Probe probe:
                Placed(BattleLogEventKind.ProbeSet, sector, probe, probe.ProbeType.ExpendableTypeId, probe.SideId, probe.Launcher, probe.ProbeType.Radius);
                break;
        }
    }

    private void Placed(BattleLogEventKind kind, Sector sector, Model model, short type, short? side, Model? launcher, float radius)
    {
        int serial = _serials[model] = ++_serial;
        ref var e = ref _writer.Current.AddEvent(kind, NowMs);
        (e.Serial, e.Id, e.Type, e.Side, e.Sector, e.Position, e.Value) = (serial, model.Id, type, side ?? -1, sector.Id, model.Position, radius);
        (e.Other, e.OtherId, e.OtherSide) = Identify(launcher);
    }

    public void ModelRemoved(Sector sector, Model model)
    {
        if (!_serials.Remove(model, out int serial)) return;
        bool hit = ReferenceEquals(model, _round);
        switch (model)
        {
            case Projectile round:
            {
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.ShotEnd, 0);
                (e.Serial, e.Sector) = (serial, sector.Id);
                if (hit)
                {
                    (e.TimeMs, e.Position, e.Ending) = (Ms(_contactTime), _point, BattleLogEnding.Hit);
                    (e.Other, e.OtherId, e.OtherSide) = Identify(_target);
                }
                else if (_now() >= round.TimeExpire)
                    (e.TimeMs, e.Position, e.Ending) = (Ms(round.TimeExpire),
                        round.LaunchPosition + round.Velocity * round.InitialLifespan, BattleLogEnding.RanOut);
                else (e.TimeMs, e.Position, e.Ending) = (NowMs, round.Position, BattleLogEnding.Removed);
                break;
            }
            case Missile missile:
            {
                // Missile.EndReason is set after it has left its sector, so the ending is written at the end of the tick.
                var (thing, id, side) = hit ? Identify(_target) : default;
                _ended.Add(new()
                {
                    Missile = missile, Serial = serial, Time = hit ? _contactTime : _now(), Hit = thing, HitId = id, HitSide = side,
                    Point = hit ? _point : missile.Position,
                });
                for (int i = 0; i < _missiles.Count; i++)
                    if (_missiles[i].Serial == serial) { _missiles[i] = _missiles[^1]; _missiles.RemoveAt(_missiles.Count - 1); break; }
                break;
            }
            case Mine mine:
            {
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.MineGone, NowMs);
                (e.Serial, e.Id, e.Sector, e.Position) = (serial, mine.Id, sector.Id, mine.Position);
                e.Ending = mine.Fraction <= 0 ? BattleLogEnding.UsedUp : BattleLogEnding.RanOut;
                break;
            }
            case Probe probe:
            {
                ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.ProbeGone, NowMs);
                (e.Serial, e.Id, e.Sector, e.Position) = (serial, probe.Id, sector.Id, probe.Position);
                e.Ending = probe.Dead ? BattleLogEnding.Destroyed : BattleLogEnding.RanOut;
                // CprobeIGC::Terminate adds a c_etProbe explosion whatever ended it (Igc/probeigc.cpp:242).
                Blast(ExplosionType.SmallShip, sector.Id, probe.Position, default, probe.ProbeType.Radius,
                    BattleLogThing.Probe, probe.Id, probe.ProbeType.ExpendableTypeId);
                break;
            }
        }
    }

    public void Contact(object ordnance, object target, Vector3 point, double time) =>
        (_round, _target, _point, _contactTime) = (ordnance, target, point, time);

    public void ContactOver() => _round = _target = null;

    private void FinishMissiles()
    {
        foreach (var ended in _ended)
        {
            ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.MissileEnd, Ms(ended.Time));
            var missile = ended.Missile;
            (e.Serial, e.Id, e.Sector, e.Position, e.Velocity) = (ended.Serial, missile.Id, missile.OwnerSector.Id, ended.Point, missile.Velocity);
            (e.Other, e.OtherId, e.OtherSide) = (ended.Hit, ended.HitId, ended.HitSide);
            e.Ending = ended.Hit != BattleLogThing.None ? BattleLogEnding.Hit : missile.EndReason switch
            {
                "expired" => BattleLogEnding.RanOut, "shot down" => BattleLogEnding.ShotDown, _ => BattleLogEnding.Removed,
            };
            // Every ending is also an explosion where it ended (KillMissileEvent, FedSrv.CPP:12512-12529).
            Blast(ExplosionType.Missile, missile.OwnerSector.Id, ended.Point, missile.Velocity, missile.ExplosionScale,
                BattleLogThing.Missile, missile.Id, missile.MissileType.ExpendableTypeId, ended.Time);
        }
        _ended.Clear();
    }

    internal void Blast(int kind, short sector, Vector3 position, Vector3 velocity, float scale,
        BattleLogThing thing, int id, short type, double? time = null)
    {
        ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.Blast, time is { } at ? Ms(at) : NowMs);
        (e.Id, e.Sector, e.Position, e.Velocity, e.Value) = (kind, sector, position, velocity, scale);
        (e.Other, e.OtherId, e.Type) = (thing, id, type);
    }

    internal void ShipLost(Ship ship, Model? killer, bool killed, bool quiet)
    {
        // Two rounds can kill one pod in the same tick; by the second its pilot is already back at base.
        if (_dead.Contains(ship.Id)) return;
        if (killed) _dead.Add(ship.Id);
        ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.ShipLost, NowMs);
        (e.Id, e.Side, e.Type, e.Position, e.Velocity) = (ship.Id, ship.SideId ?? -1, ship.HullType.HullId, ship.Position, ship.Velocity);
        e.Sector = ship.Sector?.Id ?? -1;
        (e.Other, e.OtherId, e.OtherSide) = Identify(killer);
        e.Ending = quiet ? BattleLogEnding.Removed : killed ? BattleLogEnding.Destroyed : BattleLogEnding.Ejected;
        if (!quiet && ship.Sector is { } sector)
            Blast(ship.HullType.HasCapability(DataHullTypeIGC.HabmFighter) ? ExplosionType.SmallShip : ExplosionType.BigShip,
                sector.Id, ship.Position, ship.Velocity, ship.HullType.Length, BattleLogThing.Ship, ship.Id, ship.HullType.HullId);
    }

    internal void StationDestroyed(Station station, Model? killer, int blast)
    {
        if (!_stations.ContainsKey(station.StationId)) return;
        ref var e = ref StationGone(station.StationId, NowMs, BattleLogEnding.Destroyed);
        (e.Other, e.OtherId, e.OtherSide) = Identify(killer);
        Blast(blast, station.ClusterId, station.Center, default, station.Radius, BattleLogThing.Station, station.StationId, station.Type.StationTypeId);
    }

    internal void StationCaptured(Station station, Ship by)
    {
        if (!_stations.TryGetValue(station.StationId, out var was) || by.SideId is not { } side) return;
        ref var e = ref _writer.Current.AddEvent(BattleLogEventKind.StationSide, NowMs);
        Fill(ref e, station.StationId, was);
        (e.Side, e.OtherSide, e.Other, e.OtherId, e.Ending) = (side, was.Side, BattleLogThing.Ship, by.Id, BattleLogEnding.Captured);
        _stations[station.StationId] = was with { Side = side };
    }

    internal void RockExploded(Asteroid rock)
    {
        _exploded.Add(rock.Data.AsteroidId);
        Blast(ExplosionType.Asteroid, rock.Data.ClusterId, Place(rock.Data.Position), default, rock.Radius,
            BattleLogThing.Rock, rock.Data.AsteroidId, 0);
    }

    private static (BattleLogThing Thing, int Id, short Side) Identify(object? thing) => thing switch
    {
        EquipmentTarget t => Identify(t.Body),
        Ship s => (BattleLogThing.Ship, s.Id, s.SideId ?? -1),
        Station s => (BattleLogThing.Station, s.StationId, s.SideId),
        Asteroid a => (BattleLogThing.Rock, a.Data.AsteroidId, -1),
        ResolvedWarp w => (BattleLogThing.Aleph, w.Warp.WarpId, -1),
        Probe p => (BattleLogThing.Probe, p.Id, p.SideId ?? -1),
        Mine m => (BattleLogThing.Mine, m.Id, m.SideId ?? -1),
        Missile m => (BattleLogThing.Missile, m.Id, BlastDamage.SideOf(m) ?? -1),
        _ => (BattleLogThing.None, 0, -1),
    };

    private static Vector3 Across(Vector3 forward)
    {
        var up = MathF.Abs(forward.Y) < 0.9f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
        return (up - forward * (up * forward)).Normalize();
    }

    private static Vector3 Place(float[]? p) => p is { Length: >= 3 } ? new(p[0], p[1], p[2]) : Vector3.Zero;
    private static int Thousandths(float share) => (int)MathF.Round(share * 1000);
    private static int Ore(Asteroid rock) => rock.OreRemaining <= 0 ? 0 : Math.Max(1, (int)MathF.Round(rock.OreFraction * 100));
}
