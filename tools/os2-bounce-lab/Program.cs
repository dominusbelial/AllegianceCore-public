using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.Flight;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using MA041MovementProof;
using OS2BounceLab;

// os2-bounce-lab walls    straight into an own station, an enemy station and a rock
// os2-bounce-lab scenes   ten seconds along a wall, a spinning rock, a corner
// os2-bounce-lab docks    at every door of every station shape, in the middle and beside it (one-way delay in seconds)
// os2-bounce-lab odd      a wrong client clock, and the server's other collision mode
// os2-bounce-lab glide    how the picture leaves the wall (OS4): largest move between two pictures, before and after
// os2-bounce-lab cost     what a step costs with many bodies around
// os2-bounce-lab trace    one pilot, tick by tick (speed, delay, "off" without the prediction)
// -v prints every bounce. -p:BeforeOS2=true builds it against sources from before OS2.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
// The server's own log lines are not wanted here.
var print = Console.Out;
Console.SetOut(TextWriter.Null);
float[] stackZero = new float[3];
string mode = args.ElementAtOrDefault(0) ?? "walls";
(string Name, double OneWay, double Loss)[] lines = [("0 ms", 0, 0), ("60 ms", .06, 0), ("150 ms, 5 % loss", .15, .05)];

Action<string>? note = args.Contains("-v") ? Console.Error.WriteLine : null;
LabLink Link(double oneWay, double loss, int seed) => new(oneWay, 0, loss, seed);
DataHullTypeIGC Hull(BounceLab lab, float speed) => lab.Lab.Fighter with { Speed = speed };
DataStationTypeIGC Garrison(BounceLab lab) => lab.Lab.Mission.Core.StationTypes.Values.OrderBy(t => t.StationTypeId)
    .First(t => t.HasCapability(DataStationTypeIGC.SabmLand) && t.HasCapability(DataStationTypeIGC.SabmRestart) && lab.Shape(t.ModelName) is not null);
string RockModel(BounceLab _) => "bgrnd03";
// A rounder one, for the wall and the corner.
string RoundRock(BounceLab lab) => lab.Lab.Mission.Sectors.SelectMany(s => s.Mineable).Select(r => r.Data.ModelName).First(m => lab.Shape(m) is not null);
// The wall farthest from every door.
Vector3 AwayFromDoors(BounceLab lab, DataStationTypeIGC type, Station st)
{
    var doors = HullLandingBay.ReconstructStation(lab.Shape(type.ModelName)!, type.Radius).LandSlots.Select(s => s.Planes[0].Direction * st.Orientation).ToArray();
    int[] r = [-1, 0, 1];
    return (from x in r from y in r from z in r where x != 0 || y != 0 || z != 0 select new Vector3(x, y, z).Normalize()).MinBy(d => doors.Max(o => d * o));
}
string Row(IEnumerable<BouncePilot> all)
{
    var p = all.ToArray();
    double Mid(Func<BouncePilot, double> f) { var v = p.Select(f).Where(x => !double.IsNaN(x)).Order().ToArray(); return v.Length == 0 ? double.NaN : v[v.Length / 2]; }
    return $"turn {Mid(x => x.TurnedBack - x.FirstTouch),5:0.00} s, max {p.Max(x => x.TurnedBack - x.FirstTouch),5:0.00} | in {Mid(x => x.Deepest),5:0.0} m, max {p.Max(x => x.Deepest),5:0.0} | "
        + $"correction max {p.Max(x => x.LargestCorrection),5:0.0} m, ships corrected {p.Count(x => x.Corrections > 0)}/{p.Length} | server bounces {p.Average(x => x.ServerBounces),4:0.0} client {p.Average(x => x.Predicted),4:0.0} sounds {p.Average(x => x.Sounds),4:0.0} | "
        + $"damage {p.Average(x => (1 - x.Ship.Fraction) * x.Ship.HullType.HitPoints),6:0}";
}

if (mode == "walls")
{
    foreach (float speed in new[] { 30f, 120f, 250f })
        foreach (var (name, oneWay, loss) in lines)
            foreach (string kind in new[] { "own station", "enemy station", "rock" })
            {
                using var lab = new BounceLab();
                for (int i = 0; i < 8; i++)
                {
                    var at = lab.Place(i, 4000);
                    object target; Vector3 from; float radius;
                    if (kind == "rock") { var rock = lab.AddRock(RockModel(lab), at, 200, .05f); (target, from, radius) = (rock, new(1, 0, 0), rock.Radius); }
                    else { var st = lab.AddStation(Garrison(lab), at, (short)(kind == "own station" ? 0 : 1)); (target, from, radius) = (st, AwayFromDoors(lab, st.Type, st), st.Radius); }
                    var hull = Hull(lab, speed);
                    // Every pilot starts a little farther out, so the touch falls at another point of the report rhythm.
                    var pilot = lab.Add($"p{i}", at + from * (radius + hull.Length + speed * (.5f + i * .023f)), -from, speed, hull, up: Link(oneWay, loss, 100 + i), down: Link(oneWay, loss, 200 + i));
                    pilot.Target = target;
                }
                lab.Note = note;
            lab.Seat();
                lab.Run(Math.Max(5, 2 + 300 / speed * .4));
                print.WriteLine($"{speed,3:0} m/s, {name,-16} {kind,-13} {Row(lab.Pilots)}");
            }
}
else if (mode == "scenes")
{
    foreach (var (name, oneWay, loss) in lines)
    {
        using (var lab = new BounceLab())
        {
            for (int i = 0; i < 4; i++)
            {
                var at = lab.Place(i, 9000);
                short size = new short[] { 300, 600, 1000, 1500 }[i];
                var rock = lab.AddRock(RoundRock(lab), at, size, 0f);
                var hull = Hull(lab, 80);
                var nose = new Vector3(-.5f, .85f, 0).Normalize();
                // Just off the skin, so it scrapes and does not leap.
                var probe = new Collider(null, at + new Vector3(size + 200, 0, 0), new(-100, 0, 0), Orientation.Identity, lab.Shape(hull.ModelName), hull.Length * .5f, false);
                var skin = NarrowPhase.TestPair(probe, new(null, at, Vector3.Zero, rock.Orientation, lab.Shape(rock.Data.ModelName), rock.Radius, true), 10f);
                var pilot = lab.Add($"p{i}", at + new Vector3(size + 200 - 100 * skin.TCollision + 6, 0, 0), nose, 10, hull, up: Link(oneWay, loss, 100 + i), down: Link(oneWay, loss, 200 + i));
                pilot.Target = rock;
                // Keep pressing against the wall while going round it.
                pilot.Steer = (p, _) =>
                {
                    var up = (p.Sim.Position - at).Normalize();
                    var along = Vector3.CrossProduct(new(0, 0, 1), up).Normalize();
                    return AutopilotSteering.Pursue(p.Sim.Position, p.Sim.Orientation, p.Sim.Position + along * 200 - up * 200);
                };
            }
            lab.Note = note;
            lab.Seat();
            lab.Run(12);
            print.WriteLine($"along a wall    {name,-16} {Row(lab.Pilots)} drift {lab.Pilots.Max(p => p.LargestDrift):0.0} m");
        }
        using (var lab = new BounceLab())
        {
            for (int i = 0; i < 8; i++)
            {
                var at = lab.Place(i, 4000);
                var rock = lab.AddRock(RockModel(lab), at, 400, .2f);
                var hull = Hull(lab, 120);
                var side = new Vector3(1, .1f * i, .1f * i).Normalize();
                lab.Add($"p{i}", at + side * (400 + 30 + 120 * (3 + i * .3f)), -side, 120, hull, up: Link(oneWay, loss, 100 + i), down: Link(oneWay, loss, 200 + i)).Target = rock;
            }
            lab.Note = note;
            lab.Seat();
            lab.Run(9);
            print.WriteLine($"spinning rock   {name,-16} {Row(lab.Pilots)}");
        }
        using (var lab = new BounceLab())
        {
            for (int i = 0; i < 8; i++)
            {
                var at = lab.Place(i, 4000);
                lab.AddRock(RoundRock(lab), at + new Vector3(0, 330, 0), 400);
                var rock = lab.AddRock(RoundRock(lab), at - new Vector3(0, 330, 0), 400);
                var hull = Hull(lab, 120);
                lab.Add($"p{i}", at + new Vector3(700 + 5 * i, 6 * i - 20, 0), new(-1, 0, 0), 120, hull, up: Link(oneWay, loss, 100 + i), down: Link(oneWay, loss, 200 + i)).Target = rock;
            }
            lab.Note = note;
            lab.Seat();
            lab.Run(10);
            print.WriteLine($"into a corner   {name,-16} {Row(lab.Pilots)}");
        }
    }
}
else if (mode == "docks")
{
    foreach (double oneWay in args.Skip(1).Take(1).Select(double.Parse).DefaultIfEmpty(.06))
        foreach (float speed in new[] { 30f, 120f, 250f })
        {
            int landed = 0, all = 0, bouncedFirst = 0, corrected = 0;
            // One small lab for each offset: hundreds of stations in one sector would only slow the server down.
            foreach (var (across, along) in new[] { (0f, 0f), (.6f, 0f), (-.6f, 0f), (0f, .6f), (0f, -.6f), (1.2f, 0f), (0f, 1.2f) })
            {
            using var lab = new BounceLab();
            var types = lab.Lab.Mission.Core.StationTypes.Values.Where(t => t.HasCapability(DataStationTypeIGC.SabmLand) && lab.Shape(t.ModelName) is not null)
                .GroupBy(t => t.ModelName).Select(g => g.MinBy(t => t.StationTypeId)).OrderBy(t => t.StationTypeId).ToArray();
            int n = 0;
            foreach (var type in types)
                foreach (var slot in HullLandingBay.ReconstructStation(lab.Shape(type.ModelName)!, type.Radius).LandSlots)
                {
                    var at = lab.Place(n++, 5000);
                    var st = lab.AddStation(type, at);
                    var door = slot.Planes[0];
                    var outward = (door.Direction * st.Orientation).Normalize();
                    var hull = Hull(lab, speed);
                    var side = Vector3.CrossProduct(outward, MathF.Abs(outward.Y) > .9f ? new(1, 0, 0) : new(0, 1, 0)).Normalize();
                    var off = (side * across + Vector3.CrossProduct(outward, side) * along) * hull.Length;
                    lab.Add($"d{n}", at + door.Position * st.Orientation + off + outward * (st.Radius + hull.Length), -outward, speed, hull, up: Link(oneWay, 0, n), down: Link(oneWay, 0, 500 + n)).Target = st;
                }
            // "docks 0.06 120 0.6 0 d62" follows that one approach and nothing else.
            if (args.Length > 5)
            {
                if (speed != float.Parse(args[2]) || across != float.Parse(args[3]) || along != float.Parse(args[4])) continue;
                lab.Note = line => { if (line.Contains($" {args[5]} ")) Console.Error.WriteLine(line); };
            }
            lab.Seat();
            lab.Run(speed < 60 ? 45 : 14);
            if (args.Length > 5) return 0;
            all += lab.Pilots.Count;
            landed += lab.Pilots.Count(p => !double.IsNaN(p.DockedAt));
            bouncedFirst += lab.Pilots.Count(p => p.Predicted > 0);
            corrected += lab.Pilots.Count(p => p.Corrections > 0);
            foreach (var p in lab.Pilots)
                Console.Error.WriteLine($"DOCK {oneWay} {speed} {across} {along} {p.Seat.Name} {((Station)p.Target!).Type.ModelName} landed={!double.IsNaN(p.DockedAt)} own={p.Predicted} server={p.ServerBounces} corrected={p.Corrections} {p.LargestCorrection:0}");
            }
            print.WriteLine($"{speed,3:0} m/s, {oneWay * 1000,3:0} ms: landed {landed} of {all}, bounced {bouncedFirst}, corrected {corrected}");
        }
}
else if (mode == "odd")
{
    // A clock that is wrong, and the server's other collision mode.
    foreach (var (name, clock, queue) in new[] { ("clock 50 ms fast", .05, false), ("clock 50 ms slow", -.05, false), ("clock 150 ms slow", -.15, false), ("collision queue", 0, true) })
        foreach (float speed in new[] { 30f, 120f, 250f })
        {
            using var lab = new BounceLab(queue);
            for (int i = 0; i < 8; i++)
            {
                var at = lab.Place(i, 4000);
                var st = lab.AddStation(Garrison(lab), at, 1);
                var from = AwayFromDoors(lab, st.Type, st);
                var hull = Hull(lab, speed);
                var pilot = lab.Add($"p{i}", at + from * (st.Radius + hull.Length + speed * (.5f + i * .023f)), -from, speed, hull, up: Link(.06, 0, i), down: Link(.06, 0, 200 + i));
                (pilot.Target, pilot.ClockError) = (st, clock);
            }
            lab.Note = note;
            lab.Seat();
            lab.Run(5);
            print.WriteLine($"{name,-18} {speed,3:0} m/s {Row(lab.Pilots)}");
        }
}
#if !BEFORE_OS2
else if (mode == "glide")
{
    using var lab = new BounceLab();
    CvhFile bad = lab.Shape("bgrnd03")!, round = lab.Shape(RoundRock(lab))!;
    var garrison = Garrison(lab);
    float[] speeds = args.Length > 1 ? [float.Parse(args[1])] : [30f, 120f, 250f];
    // Towards the middle from every side, a little off it, nose first.
    Vector3[] sides = [.. Enumerable.Range(0, 40).Select(i => { float z = 1 - (i + .5f) / 20, a = i * 2.39996f, r = MathF.Sqrt(1 - z * z); return new Vector3(r * MathF.Cos(a), r * MathF.Sin(a), z); })];
    void Show(string what, float speed, List<GlideFlight> all)
    {
        float Most(Func<GlideFlight, float> f) => all.Max(f);
        string beside = string.Join(" ", new[] { 0, 3, 6, 9, 12 }.Select(i => $"{MathF.Atan(Most(f => f.Beside[i]) / 600) * 180 / MathF.PI:0.00}"));
        print.WriteLine($"{speed,3:0} m/s {(all[0].Cockpit ? "cockpit" : "chase"),-7} {what,-18} largest step {Most(f => f.RealStep),5:0.0} -> {Most(f => f.DrawnStep),5:0.0} m | offset {Most(f => f.LargestOffset),5:0.0} of push {Most(f => f.LargestPush),5:0.0} m, "
            + $"drawn away {all.Max(f => f.LongestRow),3} pictures in a row, grows alone {all.Sum(f => f.Swims)} | hull inside {all.Sum(f => f.RealInside)} -> {all.Sum(f => f.DrawnInside)}, camera inside {all.Sum(f => f.RealCameraInside)} -> {all.Sum(f => f.DrawnCameraInside)} of {all.Sum(f => f.Frames)}, went in on the way {all.Sum(f => f.WentIn)} | "
            + $"gun line at 600 m, 0/50/100/150/200 ms: {beside} deg | bounces {all.Average(f => f.Bounces):0.0}, same bits {all.All(f => f.SameBits)}");
    }
    foreach (bool cockpit in new[] { false, true })
    foreach (float speed in speeds)
    {
        var hull = Hull(lab, speed);
        GlideFlight New() => new(hull, lab.Shape(hull.ModelName)!) { Cockpit = cockpit };
        foreach (var (name, shape, size) in new[] { ("rock 100 m", bad, 100), ("rock 200 m", bad, 200), ("rock 500 m", bad, 500), ("round rock 500 m", round, 500), ("rock 1500 m", bad, 1500), ("station", null, 0) })
        {
            var all = new List<GlideFlight>();
            foreach (var side in sides)
            {
                var f = New();
                float radius = shape is null ? garrison.Radius : size;
                if (shape is null) f.Station(garrison, lab.Shape(garrison.ModelName)!, Vector3.Zero); else f.Rock(shape, Vector3.Zero, (short)size);
                var way = (side * -1f + new Vector3(side.Y, side.Z, side.X) * .2f).Normalize();
                f.Start(f.JustBefore(side * (radius * 1.5f + 100), way, speed * .3f), way * speed, way);
                f.Fly(1.5f);
                all.Add(f);
            }
            Show(name, speed, all);
        }
        var walls = new List<GlideFlight>();
        foreach (short size in new short[] { 300, 600, 1000, 1500 })
        {
            var f = New();
            f.Rock(round, Vector3.Zero, size);
            f.Start(f.JustBefore(new(size + 200, 0, 0), new(-1, 0, 0), 6), Vector3.Zero, new Vector3(-.5f, .85f, 0).Normalize());
            f.Fly(12, () =>
            {
                var up = f.Sim.Position.Normalize();
                var along = Vector3.CrossProduct(new(0, 0, 1), up).Normalize();
                return AutopilotSteering.Pursue(f.Sim.Position, f.Sim.Orientation, f.Sim.Position + along * 200 - up * 200);
            });
            walls.Add(f);
        }
        Show("12 s along a wall", speed, walls);
        var corners = new List<GlideFlight>();
        for (int i = 0; i < 16; i++)
        {
            var f = New();
            f.Rock(round, new(0, 330, 0), 400);
            f.Rock(round, new(0, -330, 0), 400);
            f.Start(new(500 + 5 * i, 6 * i - 45, 0), new(-speed, 0, 0), new(-1, 0, 0));
            f.Fly(2 + 700 / speed);
            corners.Add(f);
        }
        Show("into a corner", speed, corners);
    }
}
else if (mode == "cost")
{
    using var lab = new BounceLab();
    var hull = Hull(lab, 120);
    var stats = ShipDeadReckoner.HullStats.FromHull(hull, 1, 1, 1, 1);
    var types = lab.Lab.Mission.Core.StationTypes.Values.Where(t => lab.Shape(t.ModelName) is not null).ToArray();
    foreach (var (rocks, stations) in new[] { (0, 0), (40, 4), (134, 2), (400, 20) })
        foreach (string where in new[] { "in the open", "beside a rock" })
        {
            var contacts = new OwnShipContacts();
            contacts.SetShip(hull, lab.Shape(hull.ModelName));
            var random = new Random(7);
            Vector3 Somewhere() => new((float)(random.NextDouble() - .5) * 12000, (float)(random.NextDouble() - .5) * 12000, 3000 + (float)random.NextDouble() * 6000);
            for (int i = 0; i < rocks; i++)
            {
                var at = i == 0 ? new Vector3(0, 205, 0) : Somewhere();
                contacts.AddRock(new(0, [at.X, at.Y, at.Z], [0, 1, 0], [0, 0, 1], [0, 1, 0, .05f], 0, 0, 0, (short)(9000 + i), 1e8f, 200, RockModel(lab), "", "", 1, "rock", 255), lab.Shape(RockModel(lab)), 0);
            }
            for (int i = 0; i < stations; i++)
            {
                var at = Somewhere();
                contacts.AddStation(new([at.X, at.Y, at.Z], [0, 0, 1], [1, 0, 0], [0, 0, 1, 0], 1, 0, (short)(7000 + i), types[i % types.Length].StationTypeId, 1, 1, "s"), types[i % types.Length], lab.Shape(types[i % types.Length].ModelName), i % 2 == 0, true);
            }
            contacts.Commit(0);
            var start = where == "in the open" ? new Vector3(0, -3000, 0) : new Vector3(0, 0, 0);
            double Time(OwnShipContacts? c, out long bytes)
            {
                var sim = new OwnShipSimulator { Contacts = c };
                sim.SetHull(stats, 0f);
                const int n = 200_000;
                double best = double.MaxValue; bytes = 0;
                for (int round = 0; round < 6; round++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(), t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < n; i++)
                    {
                        if (i % 60 == 0) sim.Seed(start, new(0, 0, 30), Orientation.Identity, stackZero);
                        sim.Step(1f / 60, new(0, 0, 0, 0f), 0);
                    }
                    best = Math.Min(best, Stopwatch.GetElapsedTime(t0).TotalNanoseconds / n);
                    bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                }
                return best;
            }
            double without = Time(null, out long b0), with = Time(contacts, out long b1);
            print.WriteLine($"{rocks,3} rocks {stations,2} stations, {where,-13}: step {without:0} ns -> {with:0} ns (+{with - without:0} ns), extra bytes per step {(b1 - b0) / 200_000.0:0.000}");
        }
}
#endif
else if (mode == "maps")
{
    // The fullest sector of the maps in the artwork folder, as the map files have them.
    var all = new List<(int Rocks, int Stations, string Map)>();
    foreach (string file in Directory.GetFiles(ExternalPaths.Resolve(ExternalResourceKind.Artwork), "*.igc"))
        try
        {
            var map = MissionMap.Load(IgcReader.ParseFile(file));
            foreach (var c in map.Clusters)
                all.Add((map.Asteroids.Count(a => a.ClusterId == c.ClusterId), map.Stations.Count(a => a.ClusterId == c.ClusterId), Path.GetFileName(file)));
        }
        catch (Exception) { }                            // a core, not a map
    foreach (var x in all.OrderByDescending(x => x.Rocks + x.Stations).Take(4)) print.WriteLine($"{x.Map}: {x.Rocks} rocks, {x.Stations} stations in one sector ({all.Select(m => m.Map).Distinct().Count()} maps)");
}
else if (mode == "trace")
{
    // One pilot, line by line.
    float speed = float.Parse(args.ElementAtOrDefault(1) ?? "120");
    double oneWay = double.Parse(args.ElementAtOrDefault(2) ?? "0.06");
    using var lab = new BounceLab { Predict = args.ElementAtOrDefault(3) != "off" };
    var rock = lab.AddRock(RockModel(lab), new(0, 0, 500), 400);
    var hull = Hull(lab, speed);
    var pilot = lab.Add("p", new(400 + speed * 1.2f, 10, 500), new(-1, 0, 0), speed, hull, up: Link(oneWay, 0, 1), down: Link(oneWay, 0, 2));
    pilot.Target = rock;
    lab.Seat();
    for (int i = 0; i < 80; i++)
    {
        lab.Run(MovementLab.Tick);
        print.WriteLine($"{lab.Now:0.00} client {pilot.Sim.Position.X,7:0.0} v {pilot.Sim.Velocity.X,6:0.0} | server {pilot.Ship.Position.X,7:0.0} v {pilot.Ship.Velocity.X,6:0.0} | bounces {pilot.ServerBounces}/{pilot.Predicted} corrections {pilot.Corrections} | {lab.Reports(pilot)}");
    }
    print.WriteLine($"touch {pilot.FirstTouch:0.000} back {pilot.TurnedBack:0.000} in {pilot.Deepest:0.0}");
}
else return 2;
return 0;
