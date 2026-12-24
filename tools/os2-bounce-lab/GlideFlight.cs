#if !BEFORE_OS2
using Allegiance.ClientCore.Flight;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace OS2BounceLab;

/// <summary>OS4 — one ship flown by the client's own code, no server, drawn 60 times a second. A second ship flies the
/// same way and is never asked where to draw it: the numbers of the two must stay the same to the last bit.</summary>
public sealed class GlideFlight
{
    public const float Dt = 1f / 60;
    /// <summary>The chase camera sits this many ship radii back and up (<c>Game1.Lifecycle.cs</c>, <c>ChaseCamera</c>).</summary>
    private const float Behind = 350f / 95f, Above = 90f / 95f;
    /// <summary>Look from the cockpit, 14 m ahead of the centre (<c>CockpitCamera.cs</c>), instead.</summary>
    public bool Cockpit;

    public readonly OwnShipContacts Contacts = new(), PlainContacts = new();
    public readonly OwnShipSimulator Sim = new(), Plain = new();
    private readonly List<Collider> _bodies = [];
    private readonly DataHullTypeIGC _hull;
    private readonly CvhFile _shape;
    private short _id = 9000;

    public Vector3 Offset, Drawn;
    // Largest move between two pictures: of the ship as it is, and as it is drawn.
    public float RealStep, DrawnStep, LargestOffset, LargestPush;
    // Pictures in which hull or camera are inside something: as it is, and as it is drawn.
    public int Frames, Bounces, RealInside, DrawnInside, RealCameraInside, DrawnCameraInside, Swims;
    /// <summary>Times the drawn hull or camera went in where the real one is not in, during a glide.</summary>
    public int WentIn;
    private bool _hullWasIn, _eyeWasIn;
    public bool SameBits = true;
    /// <summary>Pictures drawn away from the ship, in the longest row.</summary>
    public int LongestRow;
    private int _row;
    /// <summary>For each picture after the last bounce: how far the gun line lies beside the drawn one, metres.</summary>
    public readonly float[] Beside = new float[13];
    private int _since = int.MaxValue;

    public GlideFlight(DataHullTypeIGC hull, CvhFile shape)
    {
        (_hull, _shape) = (hull, shape);
        foreach (var (sim, contacts) in new[] { (Sim, Contacts), (Plain, PlainContacts) })
        {
            sim.SetHull(ShipDeadReckoner.HullStats.FromHull(hull, 1, 1, 1, 1), 0f);
            sim.Contacts = contacts;
            contacts.SetShip(hull, shape);
        }
    }

    public Collider Rock(CvhFile shape, Vector3 at, short radius)
    {
        var rock = new DataAsteroidIGC(0, [at.X, at.Y, at.Z], [0, 1, 0], [0, 0, 1], [0, 1, 0, 0], 0, 0, 0, _id++, 100, radius, "", "", "", 1, "rock", 255);
        Contacts.AddRock(rock, shape, 0);
        PlainContacts.AddRock(rock, shape, 0);
        var facing = new Orientation(); facing.Set(new(0, 0, 1), new(0, 1, 0));
        return Keep(new(null, at, Vector3.Zero, facing, shape, radius, true));
    }

    public Collider Station(DataStationTypeIGC type, CvhFile shape, Vector3 at)
    {
        var station = new DataStationIGC([at.X, at.Y, at.Z], [0, 0, 1], [1, 0, 0], [0, 0, 1, 0], 1, 1, _id++, type.StationTypeId, 1, 1, "s");
        foreach (var contacts in new[] { Contacts, PlainContacts }) contacts.AddStation(station, type, shape, friendly: false, shieldsUp: true);
        var facing = new Orientation(); facing.Set(new(1, 0, 0), new(0, 0, 1));
        return Keep(new(null, at, Vector3.Zero, facing, shape, type.Radius, true));
    }

    private Collider Keep(Collider body)
    {
        _bodies.Add(body);
        Contacts.Commit(0);
        PlainContacts.Commit(0);
        return body;
    }

    public void Start(Vector3 at, Vector3 velocity, Vector3 nose)
    {
        var facing = new Orientation(); facing.Set(nose);
        foreach (var sim in new[] { Sim, Plain }) sim.Seed(at, velocity, facing, new float[3]);
        (Drawn, _since) = (at, int.MaxValue);
    }

    /// <summary>From <paramref name="at"/> along <paramref name="way"/> to the first touch of the last body added, less
    /// <paramref name="gap"/>.</summary>
    public Vector3 JustBefore(Vector3 at, Vector3 way, float gap)
    {
        var facing = new Orientation(); facing.Set(way);
        var hit = NarrowPhase.TestPair(new(null, at, way * 100f, facing, _shape, _hull.Length * .5f, false), _bodies[^1], 100f);
        return hit.Found ? at + way * MathF.Max(0f, 100f * hit.TCollision - gap) : at;
    }

    public void Fly(float seconds, Func<ControlData>? steer = null)
    {
        for (int n = (int)(seconds / Dt); n > 0; n--)
        {
            var controls = steer?.Invoke() ?? new ControlData(0, 0, 0, 1f);
            var (was, wasDrawn) = (Sim.Position, Drawn);
            Sim.Step(Dt, controls, 0);
            Plain.Step(Dt, controls, 0);
            var facing = Sim.Orientation;
            float before = Offset.Length();
            var eye = Cockpit ? facing.GetForward() * 14f : (facing.GetUp() * Above - facing.GetForward() * Behind) * (_hull.Length * .5f);
            Offset = Contacts.DrawnBehind(Sim.Position, facing, eye, Dt);
            Drawn = Sim.Position - Offset;
            SameBits &= Bits(Sim.Position) == Bits(Plain.Position) && Bits(Sim.Velocity) == Bits(Plain.Velocity)
                && Bits(facing.GetForward()) == Bits(Plain.Orientation.GetForward());

            bool bounced = false;
            while (Contacts.TryTakeBounce(out _)) { bounced = true; Bounces++; }
            Frames++;
            RealStep = MathF.Max(RealStep, (Sim.Position - was).Length());
            DrawnStep = MathF.Max(DrawnStep, (Drawn - wasDrawn).Length());
            LargestOffset = MathF.Max(LargestOffset, Offset.Length());
            if (bounced) LargestPush = MathF.Max(LargestPush, (Sim.Position - was).Length() - Sim.Velocity.Length() * Dt);
            if (!bounced && Offset.Length() > before + .01f) Swims++;
            _row = Offset.Length() > .01f ? _row + 1 : 0;
            LongestRow = Math.Max(LongestRow, _row);
            _since = bounced ? 0 : _since == int.MaxValue ? _since : _since + 1;
            if (_since < Beside.Length)
            {
                var nose = facing.GetForward();
                Beside[_since] = MathF.Max(Beside[_since], (Offset - nose * (Offset * nose)).Length());
            }
            bool hullIn = Inside(Drawn, facing), realIn = Inside(Sim.Position, facing);
            if (realIn) RealInside++;
            if (hullIn) DrawnInside++;
            bool eyeIn = PointInside(Drawn + eye), realEyeIn = PointInside(Sim.Position + eye);
            if (realEyeIn) RealCameraInside++;
            if (eyeIn) DrawnCameraInside++;
            if (Offset != Vector3.Zero && ((hullIn && !_hullWasIn && !realIn) || (eyeIn && !_eyeWasIn && !realEyeIn))) WentIn++;
            (_hullWasIn, _eyeWasIn) = (hullIn, eyeIn);
        }
    }

    private static (int, int, int) Bits(Vector3 v) =>
        (BitConverter.SingleToInt32Bits(v.X), BitConverter.SingleToInt32Bits(v.Y), BitConverter.SingleToInt32Bits(v.Z));

    /// <summary>More than a skin deep: the ship made half a metre smaller all round still overlaps something.</summary>
    private bool Inside(Vector3 at, Orientation facing) =>
        Overlaps(new(null, at, Vector3.Zero, facing, _shape, _hull.Length * .5f - .5f, false));
    private bool PointInside(Vector3 at) => Overlaps(new(null, at, Vector3.Zero, new Orientation(), null, .1f, false));
    private bool Overlaps(Collider what)
    {
        foreach (var body in _bodies)
            if (NarrowPhase.TestPair(what, body, 1e-3f).Found) return true;
        return false;
    }
}
#endif
