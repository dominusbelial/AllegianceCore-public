using System.Collections.Concurrent;
using System.Diagnostics;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using PF1PreLockProof;

string art = Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH") ?? throw new InvalidOperationException("set ALLEGIANCE_ARTWORK_PATH");
var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
var shapes = new ConcurrentDictionary<string, CvhFile?>();
CvhFile? Shape(string model) => shapes.GetOrAdd(model, m =>
    m.Length > 0 && Path.Combine(art, m + ".cvh") is var f && File.Exists(f) ? CvhReader.Parse(File.ReadAllText(f)) : null);

if (args is ["pictures", var outDir])
{
    using var pictures = new Pictures(outDir, art, withPreLock: true);
    pictures.Run();
}

if (args is ["cost"])
{
    // What a picture pays: the whole flight, at most once in 0.05 s, for the most expensive question of each kind.
    var garrison = core.StationTypes.Values.First(s => s.ModelName == "ss27");
    var facing = new Orientation(); facing.Set(new(0, 0, 1), new(0, 1, 0));
    foreach (short id in new short[] { 35, 78, 74 })
        foreach (var (what, factor) in new[] { ("just within reach", 1.1f), ("just out of reach", 1.35f), ("far away", 4f) })
        {
            var type = core.MissileTypes.Values.First(m => m.ExpendableTypeId == id);
            var at = new Vector3(0, 0, -MissileReach.RestingRange(type) * factor);
            bool atBase = id != 35;
            var hull = atBase ? new Collider(null, at, Vector3.Zero, facing, Shape(garrison.ModelName)!, garrison.Radius, isStatic: true) : null;
            var shot = new MissileShot(type, 1f, Vector3.Zero, new(0, 0, atBase ? -60 : -100), new(0, 0, -1), at, Vector3.Zero, atBase ? garrison.Radius : 10f);
            var reach = new MissileReach();
            float answer = 0;
            for (int i = 0; i < 2000; i++) answer = reach.TouchTime(shot, hull);
            Thread.Sleep(200);
            long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            const int rounds = 5000;
            for (int i = 0; i < rounds; i++) answer = reach.TouchTime(shot, hull);
            double micro = Stopwatch.GetElapsedTime(start).TotalMicroseconds / rounds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Console.WriteLine($"{type.LauncherName}, {what}: {micro:0.0} us, touch after {answer:0.0} s, {bytes} bytes in {rounds} calls");
        }
}

if (args is ["types"])
{
    foreach (var m in core.MissileTypes.Values.OrderBy(m => m.ExpendableTypeId))
        Console.WriteLine($"{m.ExpendableTypeId} {m.LauncherName}: v={m.InitialSpeed} a={m.Acceleration} life={m.Lifespan} turn={m.TurnRate:0.##} lockAngle={m.LockAngle:0.##} lockTime={m.LockTime} maxLock={m.MaxLock} scatter={m.Dispersion} resting={MissileReach.RestingRange(m):0} mask={m.LauncherPartMask} dmg={m.DamageType}");
    foreach (var h in core.HullTypes.Values.Where(h => h.Speed > 0).OrderBy(h => h.Name))
        Console.WriteLine($"hull {h.HullId} {h.Name} speed={h.Speed} length={h.Length} magazine={(h.PmEquipment is { Length: > 1 } p ? string.Join('/', p) : "")}");
}

// Nearest and farthest of ten launches with their own scatter: the largest distance at which each still hits.
(float Least, float Most) Measured(ReachLab lab, ReachLab.Run run, float far)
{
    var edges = Enumerable.Range(1, 10).Select(seed => ReachLab.Edge(d => lab.Hits(run, d, seed), 50 + (run.Base?.Radius ?? 0), far)).ToArray();
    return (edges.Min(), edges.Max());
}

if (args is ["reach"])
{
    DataMissileTypeIGC Missile(short id) => core.MissileTypes.Values.First(m => m.ExpendableTypeId == id);
    DataHullTypeIGC Hull(string name) => core.HullTypes.Values.OrderBy(h => h.HullId).First(h => h.Name == name && Shape(h.ModelName) is not null);
    var garrison = core.StationTypes.Values.First(s => s.ModelName == "ss27");
    var cells = new List<(string Name, float Speed, ReachLab.Run Run)>();
    void Add(short id, string carrier, bool atBase, Vector3 drift, string how, float offNose = 0)
    {
        var type = Missile(id); var hull = Hull(carrier);
        foreach (float throttle in new[] { 0f, .5f, 1f })
        {
            float speed = throttle * hull.Speed;
            // A missile that cannot steer is pointed where it meets the ship that crosses.
            float off = type.Acceleration > 0 || drift.X == 0 ? offNose : MathF.Asin(drift.X / (type.InitialSpeed + speed));
            var nose = new Vector3(MathF.Sin(off), 0, -MathF.Cos(off));
            cells.Add(($"{type.LauncherName} ({id}), {carrier}, {how}", speed, new(type, nose * speed, nose,
                atBase ? garrison : null, atBase ? null : Hull("Fighter"), drift)));
        }
    }
    foreach (short id in new short[] { 78, 39, 74, 8, 14 }) Add(id, "Bomber", true, default, "at a Garrison");
    foreach (short id in new short[] { 35, 37, 20, 32, 81 })
    {
        Add(id, "Fighter", false, default, "at a ship at rest");
        Add(id, "Fighter", false, new(0, 0, -60), "ship flies away at 60");
        Add(id, "Fighter", false, new(60, 0, 0), "ship crosses at 60");
    }
    foreach (int off in new[] { 20, 45 })
        foreach (short id in new short[] { 78, 39 }) Add(id, "Bomber", true, default, $"at a Garrison, nose {off} degrees off", MathF.PI * off / 180);
    foreach (short id in new short[] { 35, 37 }) Add(id, "Fighter", false, default, "at a ship at rest, nose at the edge of the lock cone", Missile(id).LockAngle * .98f);
    var lines = new string[cells.Count];
    var watch = Stopwatch.StartNew();
    Parallel.For(0, cells.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) }, i =>
    {
        var lab = new ReachLab(core, Shape);
        var (name, speed, run) = cells[i];
        float far = 1.2f * MissileReach.RestingRange(run.Type) + speed * run.Type.Lifespan + run.TargetVelocity.Length() * run.Type.Lifespan + 600;
        float computed = ReachLab.Edge(d => lab.Touch(run, d) < MissileReach.Never, 50 + (run.Base?.Radius ?? 0), far);
        var (least, most) = Measured(lab, run, far);
        string In(float f) => computed > 0 ? $"{Enumerable.Range(20, 10).Count(seed => lab.Hits(run, computed * f, seed))}/10" : "-";
        lines[i] = $"| {name} | {speed:0} | {MissileReach.RestingRange(run.Type):0} | {computed:0} | {least:0}-{most:0} | {In(.95f)} | {In(1.05f)} |";
    });
    Console.WriteLine("| Missile, carrier, target | ship speed | flower today | computed reach | measured reach, 10 launches | hits 5 % inside | hits 5 % outside |");
    Console.WriteLine("| --- | --- | --- | --- | --- | --- | --- |");
    foreach (string line in lines) Console.WriteLine(line);
    Console.WriteLine($"Distances to the centre. {watch.Elapsed.TotalSeconds:0} s");
}
