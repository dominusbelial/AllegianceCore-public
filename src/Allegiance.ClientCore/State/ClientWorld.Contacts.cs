using Allegiance.ClientCore.Flight;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.State;

public sealed partial class ClientWorld
{
    /// <summary>What an <see cref="OwnShipContacts"/> rock list was made from.</summary>
    public readonly record struct ContactKey(short Sector, short Hull, long Exports, int Rocks, int Building, int Shapes);

    /// <summary>An enemy can board below <c>c_fcidDownedShield</c>. The client's figure is up to a second old, so the
    /// shield only counts as up this far above it.</summary>
    private const float ShieldMargin = 0.1f;

    /// <summary>
    /// OS2 — list what the own ship can bounce off in <paramref name="sector"/>: the rocks and stations this client knows
    /// of. Left out are a rock with a building effect on it, which turns into a station at a moment only the server
    /// knows, and anything reported destroyed. Under the session gate. The rocks are listed again only when
    /// <paramref name="key"/> changes, the stations every time: side, shield and hull of those change.
    /// </summary>
    public void FillOwnShipContacts(OwnShipContacts contacts, ref ContactKey key, short sector, in DataHullTypeIGC hull,
        CollisionShapes shapes, IReadOnlyDictionary<short, DataStationTypeIGC> types, float downedShield)
    {
        contacts.SetShip(hull, shapes.Get(hull.ModelName));

        int building = 17;
        foreach (var id in _buildingEffects.Keys) building = building * 31 + id;
        var now = new ContactKey(sector, hull.HullId, AsteroidExports, _asteroids.Count, building, shapes.Version);
        if (now != key)
        {
            key = now;
            contacts.ClearRocks();
            foreach (var (id, rock) in _asteroids)
                if (rock.ClusterId == sector && !_buildingEffects.ContainsKey(id)
                    && _asteroidExportSeconds.TryGetValue(id, out double since))
                    contacts.AddRock(rock, shapes.Get(rock.ModelName), since);
        }

        contacts.ClearStations();
        // Until this client knows its own side, its own station would look like an enemy's.
        if (MySideId is { } mine) foreach (var (id, station) in _stations)
        {
            if (station.ClusterId != sector || !types.TryGetValue(station.StationTypeId, out var type)) continue;
            bool known = _stationLive.TryGetValue(id, out var live);
            if (known && live.HullFraction <= 0f) continue;      // a corpse is flown through (shipIGC.cpp:912)
            bool friendly = station.SideId == mine || AreAllied(mine, station.SideId);
            contacts.AddStation(station, type, shapes.Get(type.ModelName), friendly,
                shieldsUp: known && live.ShieldFraction > downedShield + ShieldMargin);
        }
        contacts.Commit(RockClockSeconds());
    }

    /// <summary>LV1 — the stations and rocks within <paramref name="range"/> of <paramref name="centre"/>, for a camera that must not go
    /// through them. Under the session gate.</summary>
    public void FillCameraWalls(CameraWalls walls, short sector, Vector3 centre, float range,
        CollisionShapes shapes, IReadOnlyDictionary<short, DataStationTypeIGC> types)
    {
        static Orientation Facing(float[]? forward, float[]? up)
        {
            var facing = new Orientation();
            if (forward is { Length: 3 } f && up is { Length: 3 } u) facing.Set(new(f[0], f[1], f[2]), new(u[0], u[1], u[2]));
            return facing;
        }
        bool Near(float[]? p, float radius, out Vector3 at)
        {
            at = p is { Length: 3 } ? new(p[0], p[1], p[2]) : default;
            return p is { Length: 3 } && (at - centre).Length() < range + radius;
        }
        walls.Reset();
        foreach (var station in _stations.Values)
            if (station.ClusterId == sector && types.TryGetValue(station.StationTypeId, out var type) && Near(station.Position, type.Radius, out var at))
                walls.Add(at, Facing(station.Forward, station.Up), type.Radius, shapes.Get(type.ModelName));
        foreach (var (id, rock) in _asteroids)
            if (rock.ClusterId == sector && Near(rock.Position, rock.Radius, out var at))
            {
                var turn = rock.Rotation is { Length: >= 4 } r ? r : null;
                walls.Add(at, Facing(rock.Forward, rock.Up), rock.Radius, shapes.Get(rock.ModelName),
                    turn is null ? default : new(turn[0], turn[1], turn[2]), turn?[3] ?? 0f, _asteroidExportSeconds.GetValueOrDefault(id));
            }
    }

    /// <summary>LV1 — the clock the rocks turn by.</summary>
    public double CameraWallClock => RockClockSeconds();
}
