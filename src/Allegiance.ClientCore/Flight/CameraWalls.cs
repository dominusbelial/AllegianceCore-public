using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.Flight;

/// <summary>
/// LV1 — what a camera beside the own ship must not go through: the stations and rocks near a launch, and the carrier the ship left.
/// The shapes and the contact test are those of the game (<see cref="CollisionShapes"/>, <see cref="NarrowPhase"/>), so the opening of
/// a launch bay is open here too. Unlike <see cref="OwnShipContacts"/> it knows every station, also those the ship may enter.
/// </summary>
/// <remarks>Filled under the session gate (<c>ClientWorld.FillCameraWalls</c>). <see cref="Clear"/> allocates nothing while
/// its radius stays the same. A body whose
/// shape is not read yet is not here; the list is made again when it arrives.</remarks>
public sealed class CameraWalls
{
    private readonly record struct Body(Collider Collider, Orientation Facing, Vector3 Axis, float Rate, double Since);

    private readonly List<Body> _bodies = [];
    private Collider _eye = Ball(1f);
    private Collider? _ship;

    /// <summary>Bodies the camera can meet.</summary>
    public int Count => _bodies.Count + (_ship is null ? 0 : 1);

    /// <summary>Forget the stations and rocks, not the carrier.</summary>
    public void Reset() => _bodies.Clear();

    public void Add(Vector3 position, Orientation facing, float radius, CvhFile? shape, Vector3 axis = default, float rate = 0f, double since = 0)
    {
        if (shape is not null)
            _bodies.Add(new(new(null, position, Vector3.Zero, new Orientation(facing), shape, radius, isStatic: true), facing, axis, rate, since));
    }

    /// <summary>The carrier. It flies on, so <see cref="MoveShip"/> follows.</summary>
    public void SetShip(CvhFile? shape, float radius)
        => _ship = shape is null ? null : new(null, Vector3.Zero, Vector3.Zero, new Orientation(), shape, radius, isStatic: true);

    public void MoveShip(Vector3 position, Orientation facing)
    {
        if (_ship is null) return;
        _ship.Position = position;
        _ship.Orientation.Set(facing.GetForward(), facing.GetUp());
    }

    /// <summary>Turn the rocks to where they are at <paramref name="clock"/> (the rock clock). Once a picture.</summary>
    public void TurnTo(double clock)
    {
        foreach (var body in _bodies)
        {
            if (body.Rate == 0f) continue;
            var now = body.Collider.Orientation;
            now.Set(body.Facing.GetForward(), body.Facing.GetUp());
            now.PostRotate(body.Axis, (float)Math.IEEERemainder(body.Rate * (clock - body.Since), 2 * Math.PI));
        }
    }

    /// <summary>How far a ball of <paramref name="radius"/> gets from <paramref name="from"/> to <paramref name="to"/>: 1 is all the way,
    /// 0 is not at all. Starting in a wall is 0.</summary>
    public float Clear(Vector3 from, Vector3 to, float radius)
    {
        var way = to - from;
        if (!(way.LengthSquared() > 1e-6f)) return 1f;
        if (_eye.EffectiveRadius != radius) _eye = Ball(radius);
        (_eye.Position, _eye.Velocity) = (from, way);
        float free = 1f;
        foreach (var body in _bodies) free = Hit(body.Collider, free);
        return _ship is null ? free : Hit(_ship, free);
    }

    private static Collider Ball(float radius) => new(null, Vector3.Zero, Vector3.Zero, new Orientation(), null, radius, isStatic: false);

    private float Hit(Collider body, float free)
    {
        var test = NarrowPhase.TestPair(_eye, body, 1f);
        return test.Found ? MathF.Min(free, MathF.Max(0f, test.TCollision)) : free;
    }
}
