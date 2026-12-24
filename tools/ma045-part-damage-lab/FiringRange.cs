using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Tools.McpSpawner;

namespace MA045PartDamageLab;

/// <summary>The stock core with every ship's collision file and engine frames.</summary>
internal sealed class Shapes
{
    public readonly string Art;
    public readonly StaticCore Core;
    public readonly DataClusterIGC Cluster;
    public readonly Dictionary<string, CvhFile?> Collision = [];
    public readonly Dictionary<short, HullPartPoints> Points = [];
    public readonly SortedDictionary<string, List<string>> Without = [];
    public int WithBoth;

    public Shapes(string art)
    {
        Art = art;
        Core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        Cluster = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, "XXV_simple.igc"))).Clusters[0];
        var engines = new Dictionary<string, Vector3[]?>();
        foreach (var hull in Core.HullTypes.Values)
        {
            string name = hull.ModelName;
            if (!Collision.ContainsKey(name))
            {
                string cvh = Path.Combine(art, name + ".cvh"), mdl = Path.Combine(art, name + ".mdl");
                Collision[name] = File.Exists(cvh) ? CvhReader.Parse(File.ReadAllText(cvh)) : null;
                engines[name] = File.Exists(mdl) ? MdlFile.Parse(mdl).Frames.Where(f => f.Name.Contains("thrust"))
                    .Select(f => new Vector3(f.Position[0], f.Position[1], f.Position[2])).ToArray() : null;
            }
            if (HullPartPoints.Create(hull, Collision[name], engines[name], out var problem) is { } points) Points[hull.HullId] = points;
            else
            {
                if (!Without.TryGetValue(problem!, out var list)) Without[problem!] = list = [];
                list.Add(hull.Name);
            }
        }
        WithBoth = Points.Count + (Without.TryGetValue("engines and guns too close together", out var close) ? close.Count : 0);
    }
}

internal static class FiringRange
{
    public static void Hulls(Shapes shapes)
    {
        Console.WriteLine($"{shapes.Points.Count} of {shapes.Core.HullTypes.Count} hull types have part damage; {shapes.WithBoth} have engine and gun points");
        foreach (var (problem, names) in shapes.Without)
            Console.WriteLine($"{names.Count,4}  {problem}: {string.Join(", ", names.GroupBy(n => n).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} x{g.Count()}"))}");
    }

    private readonly record struct Fight(bool Died, double Seconds, double? Engine1, double? EngineFloor, double? Gun, int Rounds, int HullHits, int EngineHits, int GunHits);

    // Hull id, and how many Fighter/Bombers shoot at once.
    private static readonly (short Hull, string Name, int Shooters)[] Targets =
        [(210, "Scout", 1), (63, "Lt Interceptor", 1), (162, "Fighter/Bomber", 1), (124, "Bomber", 2), (144, "Devastator", 6)];

    public static void Shoot(Shapes shapes, int fights)
    {
        Console.WriteLine($"rules: zone {HullPartPoints.ZoneShare:P0} of the radius, engine step {PartDamageRules.EngineStepDamage:P0}, gun mount {PartDamageRules.GunMountDamage:P0} of the hull; {fights} fights per row");
        Console.WriteLine("| Ship | From | Shooters | Dies after (median) | Hull hits near an engine / a gun | Engines hurt before death | after | Engines at the floor | after | Gun offline | after |");
        Console.WriteLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var (hull, name, shooters) in Targets)
            foreach (string from in (string[])["all sides", "behind", "front"])
            {
                var all = new Fight[fights];
                // Half of this machine at most: something else runs beside us.
                Parallel.For(0, fights, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 3) },
                    i => all[i] = One(shapes, hull, shooters, from, 4500 + i));
                double hits = Math.Max(1, all.Sum(f => f.HullHits));
                string Share(Func<Fight, double?> when) => all.Count(f => when(f) is not null) is var n and > 0 ? $"{n / (double)fights:P0} | {Median(all.Select(when)):0.0} s" : "0 % | -";
                Console.WriteLine($"| {name} | {from} | {shooters} | {Median(all.Select(f => (double?)f.Seconds)):0.0} s | {all.Sum(f => f.EngineHits) / hits:P0} / {all.Sum(f => f.GunHits) / hits:P0} | {Share(f => f.Engine1)} | {Share(f => f.EngineFloor)} | {Share(f => f.Gun)} |"
                    + (all.All(f => f.Died) ? "" : $" {all.Count(f => !f.Died)} survived 10 minutes"));
            }
    }

    private static double Median(IEnumerable<double?> values)
    {
        var sorted = values.Where(v => v is not null).Select(v => v!.Value).Order().ToArray();
        return sorted.Length == 0 ? double.NaN : sorted[sorted.Length / 2];
    }

    /// <summary>One ship with its usual parts, shot at with the usual guns of a Fighter/Bomber until it dies. The shooters
    /// change their direction every two seconds and aim as wide as the ship.</summary>
    private static Fight One(Shapes shapes, short hullId, int shooters, string aspect, int seed)
    {
        const double tick = 0.05, turnEvery = 2;
        var random = new Random(seed);
        var core = shapes.Core;
        short civ = core.Civilizations.Keys.Min();
        var mission = Mission.Assemble(core, MissionMap.FromLists([shapes.Cluster], [], [], []),
            [new SideSpec(0, "Alpha", civ), new SideSpec(1, "Bravo", civ)], new NullIgcSite());
        mission.Stage = MissionStage.Started;
        var rules = mission.PartDamage = new PartDamage(shapes.Points);
        int engineHits = 0, gunHits = 0;
        rules.Counted = (_, part) => { if (part == HullPart.Engine) engineHits++; else gunHits++; };
        int hullHits = 0;
        mission.HitLocations = new(h => { if (h.Place == HitPlace.Part && h.HullDamage > 0) hullHits++; });
        var sector = mission.Sectors[0];
        sector.CollisionHulls = new(name => shapes.Collision.GetValueOrDefault(name));
        var hull = core.HullTypes[hullId];
        var target = new Ship(1, hull, Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = 1 };
        var attacker = new Ship(2, core.HullTypes[162], new Vector3(0, 9000, 0), Vector3.Zero, Orientation.Identity) { SideId = 0 };
        mission.PlaceShip(target, sector);
        mission.PlaceShip(attacker, sector);
        // The preferred loadout names parts without mounts (a server spreads them out at purchase): the shield and
        // afterburner as they are, and a gun on every hardpoint.
        var parts = Catalog.NativePreferredLoadout(hullId, hull.Name, 0).Parts
            .Where(p => core.PartTypes.ContainsKey(p.PartId)).Select(p => core.PartTypes[p.PartId]).ToArray();   // the rest are missiles, mines and chaff
        foreach (var part in parts.Where(p => p.Type is not DataPartTypeIGC.Weapon)) target.MountPart(part, 1, 0, 255);
        for (byte mount = 0; mount < hull.Hardpoints.Length; mount++)
            target.MountPart(parts.First(p => p.Type is DataPartTypeIGC.Weapon), 1, mount, 255);
        var guns = Catalog.NativePreferredLoadout(162, "Fighter/Bomber", 0).Parts
            .Select(p => core.PartTypes.TryGetValue(p.PartId, out var part) ? part.Type : null).OfType<DataPartTypeIGC.Weapon>()
            .Select(w => (Type: core.ProjectileTypes[w.ProjectileTypeId], Burst: (double)w.DtimeBurst)).ToArray();
        var due = new double[guns.Length * shooters];
        for (int i = 0; i < due.Length; i++) due[i] = random.NextDouble() * guns[i % guns.Length].Burst;
        var side = new Vector3[shooters];
        float radius = 0.5f * hull.Length;
        double turn = 0, now = 0;
        double? step = null, floor = null, gun = null;
        int rounds = 0;
        short id = 100;
        while (!target.Dead && now < 600)
        {
            if (now >= turn)
            {
                turn += turnEvery;
                for (int i = 0; i < shooters; i++)
                    do side[i] = Direction(random);   // the tail is +z
                    while (aspect == "behind" && side[i].Z < 0.7f || aspect == "front" && side[i].Z > -0.7f);
            }
            for (int i = 0; i < due.Length; i++)
                for (; due[i] <= now; due[i] += guns[i % guns.Length].Burst)
                {
                    var from = side[i / guns.Length];
                    Vector3 across = Cross(from, MathF.Abs(from.Y) < 0.9f ? new(0, 1, 0) : new(1, 0, 0)).Normalize();
                    Vector3 up = Cross(from, across);
                    float r = radius * MathF.Sqrt(random.NextSingle()), a = random.NextSingle() * MathF.Tau;
                    var type = guns[i % guns.Length].Type with { Lifespan = 5f };
                    sector.Add(new Projectile(id, sector, type, from * (radius + 100) + across * (r * MathF.Cos(a)) + up * (r * MathF.Sin(a)),
                        from * -type.Speed, from * -1f, now, attacker));
                    id = id == short.MaxValue ? (short)100 : (short)(id + 1);
                    rounds++;
                }
            now += tick;
            sector.Update(now);
            if (target.PartDamage is not { } state || target.Dead) continue;
            if (state.EngineStep >= 1) step ??= now;
            if (state.EngineStep == PartDamageRules.EngineSteps) floor ??= now;
            if (state.OfflineMount >= 0) gun ??= now;
        }
        return new(target.Dead, now, step, floor, gun, rounds, hullHits, engineHits, gunHits);
    }

    private static Vector3 Cross(Vector3 a, Vector3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    private static Vector3 Direction(Random random)
    {
        float z = 2 * random.NextSingle() - 1, a = random.NextSingle() * MathF.Tau, r = MathF.Sqrt(1 - z * z);
        return new(r * MathF.Cos(a), r * MathF.Sin(a), z);
    }
}
