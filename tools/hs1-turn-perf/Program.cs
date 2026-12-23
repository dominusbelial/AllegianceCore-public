// HS1 — how long a full simulation tick (Mission.Update, 0.05 s) takes with ships close to turned stations
// and spinning rocks. Every ship is put back on a fixed path before each tick, so two builds do the same
// work and only the hit shapes differ. Build it in both trees and alternate the runs:
//
//   dotnet run -c Release --project tools/hs1-turn-perf [-- ticks]
//
// One line per ship count: median, 95th percentile and mean, in milliseconds.
using System.Diagnostics;
using System.Globalization;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
int ticks = args.Length > 0 ? int.Parse(args[0]) : 1500;
string root = ExternalPaths.Require(ExternalResourceKind.Artwork);
var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));
var hulls = new Dictionary<string, CvhFile?>();
CvhFile? Hull(string name)
{
    if (hulls.TryGetValue(name, out var known)) return known;
    string path = Path.Combine(root, name + ".cvh");
    return hulls[name] = File.Exists(path) ? CvhReader.Parse(File.ReadAllText(path)) : null;
}

foreach (int count in (int[])[1, 40, 200]) Measure(count, count == 200 ? ticks / 3 : ticks);
return 0;

void Measure(int count, int measured)
{
    short civ = core.Civilizations.Keys.Min();
    var cluster = DataClusterIGC.Decode(new byte[DataClusterIGC.Size]) with { ClusterId = 1, Name = "HS1" };
    using var mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []),
        [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new NullIgcSite());
    mission.Stage = MissionStage.Started;
    var sector = mission.Sectors[0];
    sector.CollisionHulls = new(Hull);
    var random = new Random(1);
    var bodies = new List<(Vector3 At, float Radius)>();
    // Two stations as generated maps turn them, eight rocks as they place and spin them (common.cpp:2847-2871).
    foreach (string model in (string[])["ss301", "ss27"])
    {
        var type = core.StationTypes.Values.First(t => t.ModelName == model);
        var at = new Vector3(bodies.Count * 3000f - 1500f, 0f, 0f);
        mission.PlaceStation(new Station(new([at.X, at.Y, at.Z], [1, 0, 0], [0, 0, 1], [0, 0, 1, 0], 1, (short)bodies.Count, (short)(bodies.Count + 1),
            type.StationTypeId, 1, 1, type.Name), type), sector);
        bodies.Add((at, type.Radius));
    }
    string[] rocks = ["bgrnd03", "bgrnd05", "bgrnd51", "bgrnd55"];
    for (short i = 0; i < 8; i++)
    {
        var at = new Vector3(i % 4 * 1500f - 2250f, i < 4 ? 2000f : -2000f, 0f);
        float radius = 150 + 50 * (i % 4);
        var forward = Direction();
        var up = Vector3.CrossProduct(forward, new Vector3(1, 0, 0)).Normalize();
        mission.PlaceAsteroid(new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
        {
            AsteroidId = i, ClusterId = 1, Position = [at.X, at.Y, at.Z], Radius = (short)radius, HitPoints = 32000, ModelName = rocks[i % 4],
            Forward = [forward.X, forward.Y, forward.Z], Up = [up.X, up.Y, up.Z], Rotation = [forward.X, forward.Y, forward.Z, 20f / radius],
        }), sector);
        bodies.Add((at, radius));
    }
    var types = core.HullTypes.Values.Where(h => h.MaxFixedWeapons > 0 && Hull(h.ModelName) is not null).OrderBy(h => h.HullId).Take(12).ToArray();
    var gun = core.PartTypes.Values.Select(p => p.Type).OfType<DataPartTypeIGC.Weapon>()
        .Where(w => core.ProjectileTypes[w.ProjectileTypeId].Power > 0 && w.DtimeBurst > 0).OrderBy(w => w.ProjectileTypeId).First() with { EnergyPerShot = 0, CAmmoPerShot = 0, DtimeBurst = .3f };
    var paths = new (Ship Ship, Vector3 Centre, Vector3 U, Vector3 V, float R, float Rate)[count];
    for (int i = 0; i < count; i++)
    {
        var (at, radius) = bodies[i % bodies.Count];
        Vector3 u = Direction(), v = Vector3.CrossProduct(u, Direction()).Normalize();
        float r = radius * (.65f + .5f * (float)random.NextDouble());
        var ship = new Ship((short)(100 + i), types[i % types.Length] with { HitPoints = 1e9f }, at + u * r, Vector3.Zero, Orientation.Identity) { SideId = (short)(i / bodies.Count % 2) };
        mission.PlaceShip(ship, sector);
        if (i % 2 == 0) { ship.MountWeapon(gun, 0); ship.StateM = ShipControlState.AllWeapons; }
        paths[i] = (ship, at, u, v, r, 80f / r);
    }
    var times = new double[measured];
    const int warm = 200;
    for (int tick = 1; tick <= warm + measured; tick++)
    {
        double now = tick * .05;
        foreach (var p in paths)
        {
            var (sin, cos) = MathF.SinCos(p.Rate * (float)now);
            p.Ship.Position = p.Centre + p.U * (p.R * cos) + p.V * (p.R * sin);
            p.Ship.Velocity = (p.V * cos - p.U * sin) * 80f;
            p.Ship.SetFraction(1f);
            p.Ship.Orientation.Set(p.Ship.Velocity, p.U * cos + p.V * sin);
        }
        long start = Stopwatch.GetTimestamp();
        mission.Update(now);
        if (tick > warm) times[tick - warm - 1] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    Array.Sort(times);
    Console.WriteLine($"ships={count} median={times[measured / 2]:F4} p95={times[measured * 95 / 100]:F4} mean={times.Average():F4} alive={paths.Count(p => !p.Ship.Dead)}");

    Vector3 Direction()
    {
        while (true)
        {
            var d = new Vector3((float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 2 - 1);
            if (d.LengthSquared() is > .1f and < 1f && d.X * d.X < .8f * d.LengthSquared()) return d.Normalize();
        }
    }
}
