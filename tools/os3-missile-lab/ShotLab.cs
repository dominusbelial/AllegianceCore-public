using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using SimModel = Allegiance.Core.Sim.Model;

namespace OS3MissileLab;

/// <summary>What one round should have done and what it did. <see cref="Late"/>: how far past the true touch the round was
/// when it ended.</summary>
public readonly record struct Shot(bool ShouldHit, bool Hit, float Late, Vector3 End);

/// <summary>What to shoot at, all at rest at the origin.</summary>
public enum TargetKind { Station, Rock, Probe, Ship }

/// <summary>OS3 — the same round in two sectors at once, one with the target and one without. The stretches flown in the
/// empty one are tested against the target's own shape, so "should hit" does not rest on the pass under test.</summary>
public sealed class ShotLab
{
    public const double Tick = 0.05;
    /// <summary>Lengths of the next steps, in turn.</summary>
    public double[] Steps = [Tick];
    /// <summary>Told about every step of the round in the sector with the target: position, speed, still flying.</summary>
    public Action<int, Vector3, Vector3, bool>? Note;

    private sealed class Quiet : IIgcSite;

    private sealed class Field
    {
        public readonly Mission Mission;
        public readonly Sector Sector;
        public readonly Ship Shooter;
        public Ship? Decoy;

        public Field(StaticCore core, Func<string, CvhFile?> shapes, bool queue)
        {
            short civ = core.Civilizations.Keys.Min();
            var cluster = new DataClusterIGC(0, [0, 1, 0], 0, 0, 0, 0, 0, 0, "lab", "", "", 0, 0, 0, true, true);
            Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
                [new SideSpec(0, "Owner", civ), new SideSpec(1, "Enemy", civ)], new Quiet());
            Mission.Stage = MissionStage.Started;
            Mission.NativeCollisionQueueEnabled = queue;
            Mission.Random = new Random(1);
            Sector = Mission.Sectors[0];
            Sector.CollisionHulls = new(shapes);
            Shooter = new Ship(900, core.HullTypes.Values.OrderBy(h => h.HullId).First(), new Vector3(0, 90000, 0),
                Vector3.Zero, Orientation.Identity) { SideId = 1 };
            Mission.PlaceShip(Shooter, Sector);
        }
    }

    private readonly Field _with, _without;
    private readonly Collider _shape;
    /// <summary>The target, for looking at its damage.</summary>
    public readonly object Target;
    private int _step;
    private short _nextId = 20000;

    public Sector Sector => _with.Sector;
    public Mission Mission => _with.Mission;
    public Ship Shooter => _with.Shooter;
    /// <summary>The bounding radius of the target.</summary>
    public float Radius => _shape.EffectiveRadius;

    /// <param name="model">Shape file of the target; empty: a plain sphere.</param>
    public ShotLab(StaticCore core, Func<string, CvhFile?> shapes, TargetKind kind, float radius, string model = "", bool queue = false,
        short side = 0, bool shieldsUp = false)
    {
        _with = new(core, shapes, queue);
        _without = new(core, shapes, queue);
        object body;
        var attitude = Orientation.Identity;
        switch (kind)
        {
            case TargetKind.Station:
                var type = core.StationTypes.Values.OrderBy(t => t.StationTypeId).First() with
                {
                    ModelName = model, Radius = (short)radius, MaxArmorHitPoints = 1e9f, MaxShieldHitPoints = shieldsUp ? 1e9f : 1f,
                    ShieldRegeneration = 0, ArmorRegeneration = 0,
                };
                var station = new Station(new([0, 0, 0], [0, 0, 1], [1, 0, 0], [0, 0, 1, 0], Sector.Id, side, 7000, type.StationTypeId, 1, 1, "lab"), type);
                Mission.PlaceStation(station, Sector);
                (body, attitude, radius) = (station, station.Orientation, station.Radius);
                break;
            case TargetKind.Rock:
                var rock = new Asteroid(new(0, [0, 0, 0], [0, 1, 0], [0, 0, 1], [0, 1, 0, 0], 0, 0, 0, 9000, 1e9f, (short)radius, model, "", "",
                    Sector.Id, "rock", 255));
                Mission.PlaceAsteroid(rock, Sector);
                (body, attitude, radius) = (rock, rock.Orientation, rock.Radius);
                break;
            case TargetKind.Probe:
                var probeType = core.ProbeTypes.Values.First() with { Radius = radius, HitPoints = 1e9f, Lifespan = 1e9f };
                body = new Probe(7001, Sector, probeType, Vector3.Zero, 0, side);
                Sector.Add((Probe)body);
                break;
            default:
                var hull = core.HullTypes.Values.OrderBy(h => h.HullId).First() with { ModelName = model, Length = radius * 2, HitPoints = 1e9f };
                var ship = new Ship(901, hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = side, StateM = ShipControlState.CoastButton };
                Mission.PlaceShip(ship, Sector);
                body = ship;
                break;
        }
        Target = body;
        _shape = new(body, Vector3.Zero, Vector3.Zero, attitude, model.Length == 0 ? null : shapes(model), radius, true);
    }

    /// <summary>A ship at rest for homing rounds to chase, the same in both sectors.</summary>
    public SimModel Decoy(Vector3 at)
    {
        foreach (var f in (Field[])[_with, _without])
        {
            f.Decoy = new Ship(902, f.Shooter.HullType, at, Vector3.Zero, Orientation.Identity) { SideId = 0, StateM = ShipControlState.CoastButton };
            f.Mission.PlaceShip(f.Decoy, f.Sector);
        }
        return _with.Decoy!;
    }

    /// <summary>Fire one round between two ticks, as the server does for a player, and fly it to its end.</summary>
    public Shot Fire(DataMissileTypeIGC type, Vector3 from, Vector3 heading, SimModel? target = null)
        => Fly(f => new Missile(_nextId, f.Sector, type, from, heading * type.InitialSpeed, heading, f.Sector.LastUpdate,
            f.Shooter, target is null ? null : f.Decoy), type.Radius);

    /// <summary>Fire one gun round inside the next tick, <paramref name="age"/> seconds before its end, as a gun does.</summary>
    public Shot Fire(DataProjectileTypeIGC type, Vector3 from, Vector3 heading, double age)
    {
        double now = _with.Sector.LastUpdate + Steps[_step++ % Steps.Length];
        SimModel real = null!, ghost = null!;
        foreach (var f in (Field[])[_with, _without])
        {
            var round = new Projectile(_nextId, f.Sector, type, from, heading * type.Speed, heading, now - age, f.Shooter);
            if (f == _with) real = round; else ghost = round;
            var gun = new Gun(f.Sector, round, f.Sector.LastUpdate);
            f.Sector.Add(gun);
            f.Sector.Update(now);
            f.Sector.Remove(gun);
        }
        _nextId++;
        if (_with.Sector.Models.Contains(real)) return Follow(real, ghost, type.Radius, age);
        _without.Sector.Remove(ghost);
        return new(true, true, 0, real.Position);
    }

    /// <summary>A ship at full throttle straight at the target, from rest. Returns how deep its bounding sphere went past a
    /// plain sphere's surface (0 for a shaped target), whether it turned back, and whether it ever got to the middle.</summary>
    public (float Deepest, bool TurnedBack, bool Through) Ram(DataHullTypeIGC hull, Vector3 from, Vector3 heading, short side = 1)
    {
        var ship = new Ship(_nextId++, hull, from, Vector3.Zero, Orientation.Identity) { SideId = side, Controls = new(0, 0, 0, 1f) };
        ship.Orientation.Set(heading);
        _with.Mission.PlaceShip(ship, _with.Sector);
        ship.InitClock(_with.Sector.LastUpdate);     // only the sector's clock runs here
        float deepest = 0; bool back = false, through = false;
        for (int tick = 0; tick < 1200 && !back && !through; tick++)
        {
            _with.Sector.Update(_with.Sector.LastUpdate + Steps[_step++ % Steps.Length]);
            if (_shape.Hull is null) deepest = MathF.Max(deepest, Radius + hull.Length * .5f - ship.Position.Length());
            back = tick > 5 && ship.Velocity * heading < 0;
            through = ship.Position * heading > 0;
        }
        _with.Sector.Remove(ship);
        return (deepest, back, through);
    }

    /// <summary>Puts a round into the sector while the models are being moved.</summary>
    private sealed class Gun : SimModel
    {
        private readonly Sector _sector; private readonly SimModel _round;
        public Gun(Sector sector, SimModel round, double now) : base(19999, new Vector3(0, -90000, 0)) { (_sector, _round) = (sector, round); InitClock(now); }
        protected override void OnUpdate(double now, double dt) => _sector.Add(_round);
    }

    private Shot Fly(Func<Field, SimModel> make, float radius)
    {
        var real = make(_with); var ghost = make(_without);
        _nextId++;
        _with.Sector.Add(real); _without.Sector.Add(ghost);
        return Follow(real, ghost, radius, 0);
    }

    private Shot Follow(SimModel real, SimModel ghost, float radius, double age)
    {
        bool should = false;
        Vector3 touch = default, heading = default;
        for (int tick = 0; ; tick++)
        {
            double dt = Steps[_step++ % Steps.Length];
            var before = ghost.Position;
            var lastReal = real.Position;
            double now = _with.Sector.LastUpdate + dt;
            _with.Sector.Update(now); _without.Sector.Update(now);
            bool flying = _with.Sector.Models.Contains(real), ghostFlying = _without.Sector.Models.Contains(ghost);
            Note?.Invoke(tick, real.Position, real.CollisionVelocity, flying);
            if (ghostFlying && !should)
            {
                float step = (float)(dt + age); age = 0;
                var velocity = (ghost.Position - before) * (1f / step);
                var test = NarrowPhase.TestPair(new Collider(null, before, velocity, Orientation.Identity, null, radius, false), _shape, step);
                if (test.Found && test.TCollision <= step)
                {
                    should = true;
                    touch = before + velocity * test.TCollision;
                    heading = velocity.Normalize();
                }
            }
            if (!flying || !ghostFlying)
            {
                bool hit = !flying && ghostFlying;
                if (!flying && !ghostFlying) return new(should, false, 0, real.Position);
                if (ghostFlying) _without.Sector.Remove(ghost);
                if (flying) _with.Sector.Remove(real);
                // A round that ends a step ahead of its touch has not got there in the empty sector yet.
                return new(should || hit, hit, hit && should ? MathF.Max(0, (real.Position - touch) * heading) : 0, real.Position);
            }
        }
    }
}
