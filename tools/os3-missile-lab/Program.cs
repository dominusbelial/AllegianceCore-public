using System.Collections.Concurrent;
using System.Diagnostics;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using OS3MissileLab;
using SimModel = Allegiance.Core.Sim.Model;

// OS3 — rounds against solid things, counted. Needs ALLEGIANCE_ARTWORK_PATH.
//   types | trace | shots [starts] | shapes | inside | ships | cost | cores <files>
string art = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH") ?? throw new InvalidOperationException("set ALLEGIANCE_ARTWORK_PATH");
var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
var shapes = new ConcurrentDictionary<string, CvhFile?>();
CvhFile? Shape(string model) => shapes.GetOrAdd(model, m =>
    m.Length > 0 && Path.Combine(art, m + ".cvh") is var f && File.Exists(f) ? CvhReader.Parse(File.ReadAllText(f)) : null);
DataMissileTypeIGC Missile(short id) => core.MissileTypes.Values.First(m => m.ExpendableTypeId == id);
string fighter = core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name.Contains("Scout") && Shape(h.ModelName) is not null).ModelName;
int workers = Math.Clamp(Environment.ProcessorCount / 3, 1, 6);     // the machine is shared

if (args is ["types"])
{
    foreach (var m in core.MissileTypes.Values.OrderBy(m => m.ExpendableTypeId))
        Console.WriteLine($"{m.ExpendableTypeId} {m.LauncherName} r={m.Radius} v={m.InitialSpeed} a={m.Acceleration} ready={m.ReadyTime} life={m.Lifespan} turn={m.TurnRate} power={m.Power} blast={m.BlastPower}/{m.BlastRadius} eabm={m.EabmCapabilities}");
    foreach (var s in core.StationTypes.Values.OrderBy(s => s.Radius))
        Console.WriteLine($"station {s.StationTypeId} {s.Name} model={s.ModelName} r={s.Radius} shape={(Shape(s.ModelName) is { } c ? c.Hulls.Count + " hulls" : "none")}");
    Console.WriteLine($"projectiles: speed {core.ProjectileTypes.Values.Min(p => p.Speed)}..{core.ProjectileTypes.Values.Max(p => p.Speed)}, radius {core.ProjectileTypes.Values.Min(p => p.Radius)}..{core.ProjectileTypes.Values.Max(p => p.Radius)}");
}

// The straight shot whose start moves over the length of one step: `count` starts, spread evenly.
IEnumerable<Shot> Row(ShotLab lab, DataMissileTypeIGC type, Vector3 heading, Vector3 aside, float run, int count, SimModel? target = null)
{
    float step = MathF.Sqrt(type.InitialSpeed * type.InitialSpeed + 2 * type.Acceleration * run) * (float)ShotLab.Tick;
    for (int i = 0; i < count; i++)
        yield return lab.Fire(type, aside - heading * (lab.Radius + type.Radius + run + step * i / count), heading, target);
}

if (args is ["trace"])
{
    // TF12's shot: type 8 at a plain sphere of 40, until one is lost.
    var lab = new ShotLab(core, Shape, TargetKind.Station, 40);
    var type = Missile(8);
    for (int i = 0; i < 400; i++)
    {
        var lines = new List<string>();
        float sum = 40 + type.Radius; Vector3 last = default; float swept = 0;
        lab.Note = (tick, at, v, flying) =>
        {
            float gap = at.Length() - sum, flown = (at - last).Length();
            if (MathF.Abs(gap) < 12) lines.Add($"  step {tick,3}: speed {v.Length(),6:0.00}  surface {gap,8:0.000} ahead  flown {flown:0.000}, swept before {swept:0.000}  {(flying ? "" : "ENDS")}");
            (last, swept) = (at, v.Length() * (float)ShotLab.Tick);
        };
        var shot = lab.Fire(type, new Vector3(0, 0, sum + 40 + 5f * i / 400), new Vector3(0, 0, -1));
        if (shot.Hit) continue;
        Console.WriteLine($"start {i} of 400 is lost:"); lines.ForEach(Console.WriteLine);
        return;
    }
    Console.WriteLine("none of 400 is lost");
}

if (args is ["shots", ..])
{
    int count = args.Length > 1 ? int.Parse(args[1]) : 400;
    var cells = new List<(string Name, Func<(int Should, int Lost, int Extra, float Late)> Run)>();
    var ahead = new Vector3(0, 0, -1); var slanted = new Vector3(1, -2, -3).Normalize();
    void Add(string name, Func<ShotLab> make, short missile, Vector3 heading, float off = 0, float run = 60, bool homing = false, double[]? steps = null) =>
        cells.Add((name, () =>
        {
            var lab = make(); if (steps is not null) lab.Steps = steps;
            var type = Missile(missile);
            var side = off == 0 ? Vector3.Zero : (heading.Y == 0 ? new Vector3(0, 1, 0) : new Vector3(3, 0, 1).Normalize()) * ((lab.Radius + type.Radius) * off);
            int should = 0, lost = 0, extra = 0; float late = 0;
            // Homing: a ship at rest behind the target, a little off the line, so that the round turns as it flies.
            foreach (var shot in Row(lab, type, heading, side, run, count, homing ? lab.Decoy(heading * (lab.Radius * 3) + new Vector3(0, lab.Radius * .4f, 0)) : null))
            {
                if (shot.ShouldHit) should++;
                if (shot.ShouldHit && !shot.Hit) lost++;
                if (!shot.ShouldHit && shot.Hit) extra++;
                late = MathF.Max(late, shot.Late);
            }
            return (should, lost, extra, late);
        }));
    (string Name, short Type)[] missiles = [("Nerve Gas, slow (28)", 28), ("EMP (8)", 8), ("Dumbfire (32)", 32), ("Hunter 3, homing (24)", 24), ("Lightning, constant speed (81)", 81)];
    (string Name, string Model, float Radius)[] stations = [("sphere 40", "", 40), ("sphere 423", "", 423), ("Platform 25", "biosplat", 25), ("Garrison 423", "ss27", 423.5f)];
    foreach (bool queue in new[] { false, true })
        foreach (var st in stations)
            foreach (var m in missiles)
            {
                if (queue && m.Type is not (8 or 24)) continue;
                ShotLab Make() => new(core, Shape, TargetKind.Station, st.Radius, st.Model, queue);
                string name = $"{(queue ? "queue " : "")}station {st.Name}, {m.Name}";
                Add(name + ", straight", Make, m.Type, ahead, homing: m.Type == 24);
                Add(name + ", slanted", Make, m.Type, slanted, homing: m.Type == 24);
                if (!queue || m.Type == 8) Add(name + ", grazing", Make, m.Type, ahead, off: st.Model == "" ? .98f : .5f, homing: m.Type == 24);
            }
    Add("station sphere 40, shields up, EMP (8), straight", () => new(core, Shape, TargetKind.Station, 40, shieldsUp: true), 8, ahead);
    Add("station sphere 40, uneven steps, EMP (8), straight", () => new(core, Shape, TargetKind.Station, 40), 8, ahead, steps: [.05, .07, .04]);
    Add("station Garrison 423, uneven steps, EMP (8), straight", () => new(core, Shape, TargetKind.Station, 423.5f, "ss27"), 8, ahead, steps: [.05, .07, .04]);
    foreach (var m in missiles)
    {
        Add($"rock sphere 40, {m.Name}, straight", () => new(core, Shape, TargetKind.Rock, 40), m.Type, ahead);
        Add($"probe 3, {m.Name}, straight", () => new(core, Shape, TargetKind.Probe, 3), m.Type, ahead);
        Add($"ship sphere 5, {m.Name}, straight", () => new(core, Shape, TargetKind.Ship, 5), m.Type, ahead);
        Add($"ship sphere 5, {m.Name}, grazing", () => new(core, Shape, TargetKind.Ship, 5), m.Type, ahead, off: .98f);
        Add($"ship fig 5, {m.Name}, straight", () => new(core, Shape, TargetKind.Ship, 5, fighter), m.Type, ahead);
    }
    // The first stretch: a missile launched within one step of the surface.
    foreach (var m in new[] { missiles[1], missiles[4] })
    {
        Add($"close launch: station sphere 40, {m.Name}, straight", () => new(core, Shape, TargetKind.Station, 40), m.Type, ahead, run: 0);
        Add($"close launch: station Platform 25, {m.Name}, straight", () => new(core, Shape, TargetKind.Station, 25, "biosplat"), m.Type, ahead, run: 0);
        Add($"close launch: station Garrison 423, {m.Name}, straight", () => new(core, Shape, TargetKind.Station, 423.5f, "ss27"), m.Type, ahead, run: 0);
        Add($"close launch: probe 3, {m.Name}, straight", () => new(core, Shape, TargetKind.Probe, 3), m.Type, ahead, run: 0);
        Add($"close launch: ship fig 5, {m.Name}, straight", () => new(core, Shape, TargetKind.Ship, 5, fighter), m.Type, ahead, run: 0);
    }
    // Gun rounds fired somewhere inside a step, starting up to two steps of flight away, and from farther off.
    void Gun(string name, Func<ShotLab> make, float from, float to) => cells.Add((name, () =>
    {
        var lab = make(); var type = core.ProjectileTypes.Values.Where(p => p.BlastPower == 0 && p.Radius <= 2).OrderBy(p => MathF.Abs(p.Speed - 700)).ThenBy(p => p.ProjectileTypeId).First();
        int should = 0, lost = 0, extra = 0;
        for (int i = 0; i < count; i++)
        {
            float away = (from + (to - from) * i / count) * type.Speed * (float)ShotLab.Tick;
            var shot = lab.Fire(type, -ahead * (lab.Radius + type.Radius + away), ahead, ShotLab.Tick * ((i * 7 + .5) % 10) / 10);
            if (shot.ShouldHit) should++;
            if (shot.ShouldHit && !shot.Hit) lost++;
            if (!shot.ShouldHit && shot.Hit) extra++;
        }
        return (should, lost, extra, 0f);
    }));
    foreach (var (where, from, to) in new[] { ("within two steps", 0f, 2f), ("farther", 2f, 6f) })
    {
        Gun($"gun round, {where}: station sphere 40", () => new(core, Shape, TargetKind.Station, 40), from, to);
        Gun($"gun round, {where}: station Garrison 423", () => new(core, Shape, TargetKind.Station, 423.5f, "ss27"), from, to);
        Gun($"gun round, {where}: rock sphere 40", () => new(core, Shape, TargetKind.Rock, 40), from, to);
        Gun($"gun round, {where}: probe 3", () => new(core, Shape, TargetKind.Probe, 3), from, to);
        Gun($"gun round, {where}: ship fig 5", () => new(core, Shape, TargetKind.Ship, 5, fighter), from, to);
    }
    var results = new (int Should, int Lost, int Extra, float Late)[cells.Count];
    var watch = Stopwatch.StartNew();
    Parallel.For(0, cells.Count, new ParallelOptions { MaxDegreeOfParallelism = workers }, i => results[i] = cells[i].Run());
    Console.WriteLine($"| Shot ({count} starts over one step) | should hit | flew through | hit without a touch | ended past the touch, worst |");
    Console.WriteLine("| --- | --- | --- | --- | --- |");
    for (int i = 0; i < cells.Count; i++)
        Console.WriteLine($"| {cells[i].Name} | {results[i].Should} | {results[i].Lost} | {results[i].Extra} | {results[i].Late:0.00} |");
    Console.WriteLine($"{cells.Count} rows, {watch.Elapsed.TotalSeconds:0} s");
}

if (args is ["inside"])
{
    // Rounds that start inside a station's sphere, in every direction. Prints a line per case and one number for all ends.
    foreach (bool queue in new[] { false, true })
        foreach (var (name, model, radius) in new[] { ("sphere 40", "", 40f), ("sphere 423", "", 423f), ("Platform 25", "biosplat", 25f), ("Garrison 423", "ss27", 423.5f) })
            foreach (short side in new short[] { 0, 1 })
            {
                var lab = new ShotLab(core, Shape, TargetKind.Station, radius, model, queue, side);
                var random = new Random(7); int hits = 0, shots = 0; ulong sum = 14695981039346656037;
                Vector3 Any() { while (true) { var v = new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1); if (v.LengthSquared() is > .01f and <= 1) return v; } }
                void Count(Shot s) { shots++; if (s.Hit) hits++; foreach (float f in new[] { s.End.X, s.End.Y, s.End.Z }) sum = (sum ^ BitConverter.SingleToUInt32Bits(f)) * 1099511628211; }
                var gun = core.ProjectileTypes.Values.Where(p => p.BlastPower == 0 && p.Radius <= 2).OrderBy(p => MathF.Abs(p.Speed - 700)).ThenBy(p => p.ProjectileTypeId).First();
                foreach (short type in new short[] { 8, 28, 32, 24, 81 })
                    for (int i = 0; i < 100; i++) Count(lab.Fire(Missile(type), Any() * (radius * .99f), Any().Normalize()));
                for (int i = 0; i < 100; i++) Count(lab.Fire(gun, Any() * (radius * .99f), Any().Normalize(), ShotLab.Tick * (i % 10) / 10));
                Console.WriteLine($"{(queue ? "queue " : "")}{name}, {(side == 1 ? "own" : "enemy")} station: {shots} rounds from inside, {hits} hit it, ends {sum:X16}");
            }
}

if (args is ["cores", ..])
    foreach (string file in args.Skip(1))
    {
        var c = StaticCore.Load(IgcReader.ParseFile(file));
        var without = c.StationTypes.Values.Where(t => Shape(t.ModelName) is null).Select(t => $"{t.Name}={t.ModelName}").ToArray();
        Console.WriteLine($"{Path.GetFileName(file)}: {c.StationTypes.Count} station types, {without.Length} without a shape {string.Join(", ", without)}");
    }

if (args is ["shapes"])
{
    // Every station shape of the core, from 26 sides, ten starts over one step, three missiles.
    var models = core.StationTypes.Values.GroupBy(t => t.ModelName).Select(g => g.OrderBy(t => t.StationTypeId).First()).ToArray();
    var around = (from x in new[] { -1, 0, 1 } from y in new[] { -1, 0, 1 } from z in new[] { -1, 0, 1 } where (x, y, z) != (0, 0, 0) select new Vector3(x, y, z).Normalize()).ToArray();
    int should = 0, lost = 0, extra = 0;
    Parallel.ForEach(models, new ParallelOptions { MaxDegreeOfParallelism = workers }, t =>
    {
        var lab = new ShotLab(core, Shape, TargetKind.Station, t.Radius, t.ModelName);
        foreach (short m in new short[] { 8, 32, 81 })
            foreach (var d in around)
                foreach (var shot in Row(lab, Missile(m), d, Vector3.Zero, 60, 10))
                {
                    if (shot.ShouldHit) Interlocked.Increment(ref should);
                    if (shot.ShouldHit && !shot.Hit) Interlocked.Increment(ref lost);
                    if (!shot.ShouldHit && shot.Hit) Interlocked.Increment(ref extra);
                }
    });
    Console.WriteLine($"{models.Length} station shapes: {should} shots should hit, {lost} flew through, {extra} hit without a touch");
}

if (args is ["ships"])
{
    var hull = core.HullTypes.Values.First(h => h.ModelName == fighter) with { HitPoints = 1e9f };
    var ahead = new Vector3(0, 0, -1);
    var rows = new (string Name, TargetKind Kind, float Radius, string Model)[]
    {
        ("station sphere 40", TargetKind.Station, 40, ""), ("station Platform 25", TargetKind.Station, 25, "biosplat"),
        ("station Garrison 423", TargetKind.Station, 423.5f, "ss27"), ("rock sphere 40", TargetKind.Rock, 40, ""), ("rock 100, shape bgrnd03", TargetKind.Rock, 100, "bgrnd03"),
    };
    var lines = new string[rows.Length];
    Parallel.For(0, rows.Length, new ParallelOptions { MaxDegreeOfParallelism = workers }, r =>
    {
        var lab = new ShotLab(core, Shape, rows[r].Kind, rows[r].Radius, rows[r].Model);
        int back = 0, through = 0; float deepest = 0;
        for (int i = 0; i < 400; i++)
        {
            var (d, b, t) = lab.Ram(hull, -ahead * (lab.Radius + hull.Length + 60 + 5f * i / 400), ahead);
            if (b) back++; if (t) through++; deepest = MathF.Max(deepest, d);
        }
        lines[r] = $"| {rows[r].Name}{(rows[r].Model.Length > 0 && Shape(rows[r].Model) is null ? " (NO SHAPE)" : "")} | 400 | {back} | {through} | {(rows[r].Model.Length > 0 ? "-" : deepest.ToString("0.00"))} |";
    });
    Console.WriteLine("| Ship from rest at full throttle | runs | turned back | got to the middle | deepest past the surface |\n| --- | --- | --- | --- | --- |");
    foreach (string line in lines) Console.WriteLine(line);
}

if (args is ["cost"])
{
    // 200 missiles in one sector with a real station: time and memory of one step. Rounds never touch anything.
    foreach (var (name, model, radius, spot) in new[] { ("in the open", "ss27", 423.5f, 3000f), ("inside a sphere station", "", 20000f, 2000f) })
    {
        var lab = new ShotLab(core, Shape, TargetKind.Station, radius, model);
        var type = Missile(8) with { Lifespan = 1e6f, Acceleration = 0, InitialSpeed = .01f };
        for (int i = 0; i < 200; i++)
            lab.Sector.Add(new Missile((short)(1000 + i), lab.Sector, type, new Vector3(spot + i % 20 * 30, i / 20 * 30, 0), new Vector3(0, 0, .01f), new Vector3(0, 0, 1), lab.Sector.LastUpdate, lab.Shooter));
        void Step(int n) { for (int i = 0; i < n; i++) lab.Sector.Update(lab.Sector.LastUpdate + ShotLab.Tick); }
        Step(2000);
        double best = double.MaxValue; long bytes = long.MaxValue;
        for (int round = 0; round < 25; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            Step(200);
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMicroseconds / 200);
            bytes = Math.Min(bytes, (GC.GetAllocatedBytesForCurrentThread() - before) / 200);
        }
        Console.WriteLine($"200 missiles {name}: {best:0.0} us a step (best of 25), {bytes} bytes a step, {lab.Sector.Models.OfType<Missile>().Count()} still flying");
    }
}
