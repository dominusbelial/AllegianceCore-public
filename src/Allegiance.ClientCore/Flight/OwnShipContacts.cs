using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.Flight;

/// <summary>
/// OS2 — the own ship's bounce off stations and rocks, worked out at the contact on the player's own machine, as in
/// native: <c>CshipIGC::HandleCollision</c> (<c>Igc/shipIGC.cpp:719-1012</c>) runs in the client too. The shapes, the
/// contact test, the push out of the wall, the bounce and the bay test are the server's own code
/// (<see cref="NarrowPhase"/>, <see cref="Separate"/>, <see cref="HullLandingBayGeometry.Holds"/>).
/// </summary>
/// <remarks>
/// <para>It moves the ship and nothing else. Damage, docking, boarding, rescue and death stay the server's.</para>
/// <para><b>When in doubt there is no wall.</b> A body whose shape is not loaded is not here at all, nor is anything
/// the server may take the ship aboard of, let it pass, or be about to remove. The late correction is better than a
/// wall that is not there.</para>
/// <para>Filled under the session gate (<c>ClientWorld.FillOwnShipContacts</c>), used by
/// <see cref="OwnShipSimulator.Step"/> on the same thread. A step allocates nothing.</para>
/// </remarks>
public sealed class OwnShipContacts
{
    /// <summary>A bounce the client worked out. <paramref name="Position"/> is the ship's centre at the wall, the same
    /// point the server's <c>COLLISION_EVENT</c> carries.</summary>
    public readonly record struct Bounce(Vector3 Position, Vector3 Before, Vector3 After, bool Station, short BodyId)
    {
        /// <summary>The shake, by the server's own formula.</summary>
        public float Jiggle => Separate.ImpactJiggle(Before, After);
    }

    /// <summary>Bounces worked out in one step before the ship is left where it stands. A corner needs two or three.</summary>
    private const int MaxBouncesPerStep = 8;
    /// <summary>After the ship touched a bay, that station stays open to it this long past the last touch: the DOCKED
    /// message is on its way while the ship flies on into the hangar.</summary>
    private const float AboardSeconds = 2f;

    /// <summary>Flying along a wall the closing speed is zero but for rounding, and the server's sign is anybody's
    /// guess. Below this (m/s) the client leaves the bounce to the server.</summary>
    private const float LeastClosingSpeed = 0.05f;

    /// <summary>OS4 — the contact test is this coarse (metres; <c>c_maxDelta</c>, <c>_Utility/HitTest.cpp:1006</c>); the picture stays that far off.</summary>
    private const float Skin = 0.25f;
    /// <summary>OS4 — room kept free round the camera (metres): its near plane is 1 m ahead of it in the cockpit.</summary>
    private readonly Collider _eye = new(null, Vector3.Zero, Vector3.Zero, new Orientation(), null, 1.5f, isStatic: false);

    private sealed class Body
    {
        public required Collider Collider;
        public short Id;
        public bool Station;
        // Rocks: the exported attitude, and the turn since.
        public Orientation Facing = null!;
        public Vector3 Axis;
        public float Rate;
        public double Since;
        // Stations: the bay the ship may enter, and what it was built from.
        public HullLandingBayGeometry? Bay;
        public short TypeId;
        public CvhFile? Shape;
    }

    private readonly List<Body> _rocks = [], _stations = [];
    private readonly Dictionary<(short Type, CvhFile Shape), HullLandingBayGeometry?> _bays = [];
    // The centres and radii once more, side by side: every step looks at all of them and nearly always stops here.
    private float[] _x = [], _y = [], _z = [], _r = [];
    private Body[] _bodies = [];
    private int[] _near = [];
    private CollisionTest[] _tests = [];
    private int _count;

    private Collider? _ship;
    private CvhFile? _shipShape;
    private DataHullTypeIGC _hull;
    private float _shipRadius;
    private double _clock;

    private short _aboard = -1;
    private float _aboardLeft;

    private readonly Bounce[] _bounces = new Bounce[16];
    private int _bounceHead, _bounceCount;

    // OS4 — for the picture only.
    private BounceGlide _glide;
    private Vector3 _pushed;

    /// <summary>Bodies the ship can bounce off now (tests and the cost measurement).</summary>
    public int Count => _ship is null ? 0 : _count;

    /// <summary>The hull that is flown, or no bounces at all while its shape is missing.</summary>
    public void SetShip(in DataHullTypeIGC hull, CvhFile? shape)
    {
        if (_ship is not null && ReferenceEquals(shape, _shipShape) && hull.HullId == _hull.HullId && hull.Length == _hull.Length) return;
        _hull = hull;
        _shipShape = shape;
        _shipRadius = 0.5f * hull.Length;
        _ship = shape is null ? null : new Collider(null, Vector3.Zero, Vector3.Zero, new Orientation(), shape, _shipRadius, isStatic: false);
    }

    /// <summary>Nothing to bounce off: docked, dead, between sectors.</summary>
    public void Clear() { _rocks.Clear(); ClearStations(); Commit(0); ClearGlide(); }

    /// <summary>A new pose came from the server: what the ship was touching no longer counts.</summary>
    public void Released() { _aboard = -1; _aboardLeft = 0; ClearGlide(); }

    private void ClearGlide() { _glide.Clear(); _pushed = Vector3.Zero; }

    public void ClearRocks() => _rocks.Clear();
    public void ClearStations() => _stationCount = 0;
    private int _stationCount;

    /// <summary>Add a rock at the attitude of its export; <paramref name="since"/> is that moment on the rock clock.</summary>
    public void AddRock(in DataAsteroidIGC rock, CvhFile? shape, double since)
    {
        if (shape is null || rock.Position is not { Length: 3 } p) return;
        // Both work at a rock the server lets them fly up to: a player's miner drills whatever ore it stops at
        // (Sector.ResolveMining), a constructor its building site (shipIGC.cpp:871-893).
        if (_hull.HasCapability(DataHullTypeIGC.HabmMiner) && rock.HasCapability(Asteroid.CapMineHe3)) return;
        if (_hull.HasCapability(DataHullTypeIGC.HabmBuilder)) return;

        var facing = new Orientation();
        if (rock.Forward is { Length: 3 } f && rock.Up is { Length: 3 } u) facing.Set(new(f[0], f[1], f[2]), new(u[0], u[1], u[2]));
        var turn = rock.Rotation is { Length: >= 4 } r ? r : null;
        _rocks.Add(new Body
        {
            Id = rock.AsteroidId, Facing = facing, Since = since,
            Axis = turn is null ? Vector3.Zero : new(turn[0], turn[1], turn[2]), Rate = turn?[3] ?? 0f,
            Collider = new(null, new(p[0], p[1], p[2]), Vector3.Zero, new Orientation(facing), shape, rock.Radius, isStatic: true),
        });
    }

    /// <summary>Add a station the ship can bounce off. Left out are those the server might take the ship aboard of or let
    /// through without a contact at the bay, in the order of <c>Sector.ResolveShipStationContact</c>.</summary>
    /// <param name="friendly">Own or allied side.</param>
    /// <param name="shieldsUp">Known to be well above the level at which an enemy can board.</param>
    public void AddStation(in DataStationIGC station, in DataStationTypeIGC type, CvhFile? shape, bool friendly, bool shieldsUp)
    {
        if (shape is null || station.Position is not { Length: 3 } p) return;
        HullLandingBayGeometry? bay = null;
        if (type.HasCapability(Station.LandingAbility(_hull)))
        {
            if (friendly || (_hull.HasCapability(DataHullTypeIGC.HabmBoard) && !shieldsUp))
            {
                bay = BayOf(type, shape);
                if (bay is null) return;                     // docks by distance and is flown through (OS1)
            }
        }
        else if (friendly && _hull.HasCapability(DataHullTypeIGC.HabmLifepod) && type.HasCapability(DataStationTypeIGC.SabmRescue))
            return;                                          // rescued at the first touch (shipIGC.cpp:861-867)

        var at = new Vector3(p[0], p[1], p[2]);
        if (_stationCount == _stations.Count) _stations.Add(null!);
        var body = _stations[_stationCount];
        if (body is null || body.Id != station.StationId || body.TypeId != type.StationTypeId || !ReferenceEquals(body.Shape, shape)
            || body.Collider.DesiredRadius != type.Radius || body.Collider.Position != at)
        {
            var facing = new Orientation();
            if (station.Forward is { Length: 3 } f && station.Up is { Length: 3 } u) facing.Set(new(f[0], f[1], f[2]), new(u[0], u[1], u[2]));
            _stations[_stationCount] = body = new Body
            {
                Id = station.StationId, Station = true, TypeId = type.StationTypeId, Shape = shape,
                Collider = new(null, at, Vector3.Zero, facing, shape, type.Radius, isStatic: true),
            };
        }
        body.Bay = bay;
        _stationCount++;
    }

    private HullLandingBayGeometry? BayOf(in DataStationTypeIGC type, CvhFile shape)
    {
        if (_bays.TryGetValue((type.StationTypeId, shape), out var bay)) return bay;
        bay = HullLandingBay.ReconstructStation(shape, type.Radius);
        return _bays[(type.StationTypeId, shape)] = bay.LandSlots.Count > 0 ? bay : null;
    }

    /// <summary>The list is complete; <paramref name="clock"/> is the rock clock now.</summary>
    public void Commit(double clock)
    {
        _clock = clock;
        _count = _rocks.Count + _stationCount;
        if (_x.Length < _count)
        {
            int size = Math.Max(64, _count * 2);
            _x = new float[size]; _y = new float[size]; _z = new float[size]; _r = new float[size];
            _bodies = new Body[size]; _near = new int[size]; _tests = new CollisionTest[size];
        }
        for (int i = 0; i < _count; i++)
        {
            var body = i < _rocks.Count ? _rocks[i] : _stations[i - _rocks.Count];
            if (ReferenceEquals(_bodies[i], body)) continue;
            _bodies[i] = body;
            var c = body.Collider;
            (_x[i], _y[i], _z[i], _r[i]) = (c.Position.X, c.Position.Y, c.Position.Z, c.EffectiveRadius);
        }
    }

    /// <summary>Where the ship is after <paramref name="dt"/> seconds at <paramref name="velocity"/>, bounced off whatever is
    /// in the way. Every contact of the step is taken at its own time, and the rest of the step is flown from there
    /// (<c>Igc/clusterIGC.cpp:293-321,592-706</c>). Away from everything it is exactly
    /// <c>position + velocity * dt</c>.</summary>
    internal Vector3 Move(Vector3 position, ref Vector3 velocity, Orientation orientation, float dt)
    {
        _clock += dt;                                        // the server tests a tick at the attitude of its end (HS1)
        if (_aboardLeft > 0) _aboardLeft -= dt;
        if (_ship is null || _count == 0 || !(dt > 0)) return position + velocity * dt;

        float reach = _shipRadius + velocity.Length() * dt;
        int near = 0;
        for (int i = 0; i < _count; i++)
        {
            float dx = position.X - _x[i], dy = position.Y - _y[i], dz = position.Z - _z[i], r = _r[i] + reach;
            if (dx * dx + dy * dy + dz * dz < r * r) _near[near++] = i;
        }
        if (near == 0) return position + velocity * dt;

        for (int i = 0; i < near; i++) TurnToNow(_bodies[_near[i]]);

        _ship.Orientation = orientation;
        float left = dt;
        for (int bounces = 0; bounces < MaxBouncesPerStep; bounces++)
        {
            _ship.Position = position;
            _ship.Velocity = velocity;
            for (int i = 0; i < near; i++) _tests[i] = NarrowPhase.TestPair(_ship, _bodies[_near[i]].Collider, left);
            if (!TryBounce(near, left, ref position, ref velocity, out float at)) return position + velocity * left;
            left -= at;
            if (!(left > 0)) return position;
        }
        return position;                                     // wedged: wait here for the next step
    }

    private void TurnToNow(Body body)
    {
        if (body.Station || body.Rate == 0f) return;
        var now = body.Collider.Orientation;
        now.Set(body.Facing.GetForward(), body.Facing.GetUp());
        now.PostRotate(body.Axis, (float)Math.IEEERemainder(body.Rate * (_clock - body.Since), 2 * Math.PI));
    }

    /// <summary>Take the contacts found in the order they happen, up to the first that turns the ship.</summary>
    private bool TryBounce(int near, float left, ref Vector3 position, ref Vector3 velocity, out float at)
    {
        while (true)
        {
            int first = -1;
            for (int i = 0; i < near; i++)
                // The native test looks 1/128 s past the end; that contact belongs to the next step.
                if (_tests[i].Found && _tests[i].TCollision <= left && (first < 0 || _tests[i].TCollision < _tests[first].TCollision)) first = i;
            at = 0;
            if (first < 0) return false;
            var test = _tests[first];
            _tests[first] = CollisionTest.Miss;
            var body = _bodies[_near[first]];
            if (TakenAboard(body, position + velocity * test.TCollision)) continue;

            var sep = Separate.SeparateColliders(_ship!, body.Collider, test.TCollision, fEqualBounce: false, test.HtsA, test.HtsB);
            if (velocity * sep.Normal >= -LeastClosingSpeed) continue;   // only an approaching ship bounces, as on the server
            var before = velocity;
            _pushed += sep.Position1 - (position + velocity * test.TCollision);
            position = sep.Position1;
            velocity = Separate.Bounce(before, sep.Normal);
            at = test.TCollision;
            _bounces[(_bounceHead + _bounceCount) % _bounces.Length] = new(position, before, velocity, body.Station, body.Id);
            if (_bounceCount < _bounces.Length) _bounceCount++; else _bounceHead = (_bounceHead + 1) % _bounces.Length;
            return true;
        }
    }

    /// <summary>In front of a bay the server docks or boards (<c>shipIGC.cpp:843-858</c>). Whether it really will is its
    /// decision: a refusal (two seconds after a launch, for one) comes as a correction.</summary>
    private bool TakenAboard(Body body, Vector3 contact)
    {
        if (body.Bay is null) return false;
        if ((_aboard != body.Id || _aboardLeft <= 0)
            && !body.Bay.Holds(_ship!, contact - body.Collider.Position, body.Collider.Orientation, _hull.HasCapability(DataHullTypeIGC.HabmFighter)))
            return false;
        _aboard = body.Id;
        _aboardLeft = AboardSeconds;
        return true;
    }

    /// <summary>OS4 — how far the ship at <paramref name="position"/> is ahead of its picture: draw it at
    /// <c>position - DrawnBehind(...)</c>. Once for each picture, after the steps. Zero unless a bounce has just pushed the
    /// ship a visible way (<see cref="BounceGlide"/>). The picture never goes into a rock or a station: the glide is cut
    /// where the hull, or the camera that hangs on it, would touch one on the way back from the real place.</summary>
    /// <param name="eye">The camera, seen from the ship's centre; zero when it does not hang on the ship.</param>
    /// <param name="seconds">Time since the last picture on the player's clock, not the game's.</param>
    public Vector3 DrawnBehind(Vector3 position, Orientation orientation, Vector3 eye, float seconds)
    {
        _glide.Advance(seconds, _pushed);
        _pushed = Vector3.Zero;
        if (!_glide.Active) return Vector3.Zero;
        var offset = _glide.Offset;
        if (_ship is null || _count == 0 || !(offset.LengthSquared() > 1e-6f)) return offset;

        // The same contact test as a step, flown from the ship to its picture in one unit of time.
        (_ship.Position, _ship.Velocity, _ship.Orientation) = (position, -offset, orientation);
        (_eye.Position, _eye.Velocity) = (position + eye, -offset);
        bool hasEye = eye != Vector3.Zero;
        float length = offset.Length(), skin = Skin / length, share = 1f;
        float reach = MathF.Max(_shipRadius, eye.Length() + _eye.EffectiveRadius) + length;
        for (int i = 0; i < _count; i++)
        {
            float dx = position.X - _x[i], dy = position.Y - _y[i], dz = position.Z - _z[i], r = _r[i] + reach;
            if (dx * dx + dy * dy + dz * dz >= r * r) continue;
            var body = _bodies[i];
            if (body.Station && body.Id == _aboard && _aboardLeft > 0) continue;
            TurnToNow(body);
            var test = NarrowPhase.TestPair(_ship, body.Collider, 1f);
            if (test.Found) share = MathF.Min(share, test.TCollision - skin);
            if (!hasEye) continue;
            test = NarrowPhase.TestPair(_eye, body.Collider, 1f);
            // An eye that is in the wall even at the real place gains nothing from a jump.
            if (test.Found && test.TCollision > skin) share = MathF.Min(share, test.TCollision - skin);
        }
        if (share < 1f) _glide.Cut(MathF.Max(0f, share));
        return _glide.Offset;
    }

    /// <summary>The next bounce nobody has shown yet, oldest first.</summary>
    public bool TryTakeBounce(out Bounce bounce)
    {
        bounce = default;
        if (_bounceCount == 0) return false;
        bounce = _bounces[_bounceHead];
        _bounceHead = (_bounceHead + 1) % _bounces.Length;
        _bounceCount--;
        return true;
    }
}
