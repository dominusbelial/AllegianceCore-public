using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Vec = Allegiance.Core.Collision.Vector3;

/// <summary>Drawn surfaces against each other in generated maps. A pair cuts when a triangle of one crosses a triangle of the
/// other at any of 12 moments of the rocks' spin. "new" is native's size, so it is also native's own count for the map.</summary>
static class Maps
{
    private sealed record Thing(string Kind, Vec At, double Radius, string Model, Orientation Facing, AsteroidSpin? Spin);
    private readonly record struct Triangle(Vec A, Vec B, Vec C);
    private static readonly Dictionary<string, (Triangle[] Mesh, double Old, double Native)> Loaded = [];

    public static int Run(int seeds)
    {
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(Sizes.Art, "PCore001.igc")));
        int maps = 0, sectors = 0, rocks = 0; double nearest = double.MaxValue;
        var close = new Dictionary<string, int[]>();
        foreach (var type in Enum.GetValues<MapGenType>())
            for (int seed = 1; seed <= seeds; seed++)
            {
                MissionMap map;
                try { map = MissionMapGenerator.Generate(new MapGenParams { Type = type, Teams = 2, CivIds = [1, 3], Seed = seed, PlayerSectorAsteroids = 20, NeutralSectorAsteroids = 20 }, core, 0); }
                catch (InvalidDataException) { continue; }
                maps++;
                foreach (var sector in map.Asteroids.GroupBy(a => a.ClusterId))
                {
                    sectors++;
                    var field = sector.Select(a => new Thing("rock", At(a.Position), a.Radius, a.ModelName, Facing(a.Forward, a.Up), AsteroidSpin.FromWire(a.Rotation))).ToArray();
                    rocks += field.Length;
                    var others = map.Stations.Where(s => s.ClusterId == sector.Key).Select(s => core.StationTypes[s.StationTypeId] is var t
                            ? new Thing("station", At(s.Position), t.Radius, t.ModelName.Trim(), Facing(s.Forward, s.Up), null) : null!)
                        .Concat(map.Warps.Where(w => w.ClusterId == sector.Key).Select(w => new Thing("aleph", At(w.Position!), w.Radius * WarpRenderer.VisualScaleMultiplier, "", new Orientation(), null)));
                    foreach (var (a, b) in field.SelectMany((r, i) => field.Skip(i + 1).Select(o => (r, o))).Concat(field.SelectMany(r => others.Select(o => (r, o)))))
                    {
                        double gap = (a.At - b.At).Length() - a.Radius - b.Radius;
                        nearest = Math.Min(nearest, gap);
                        if (!close.TryGetValue(b.Kind, out var n)) close[b.Kind] = n = new int[4];
                        n[0]++;
                        if (gap >= 0) continue;     // both lie inside these spheres at native's size
                        n[1]++;
                        if (Cuts(a, b, native: false)) n[2]++;
                        if (Cuts(a, b, native: true)) n[3]++;
                    }
                }
            }
        Console.WriteLine($"RZ1_MAPS {maps} maps, {sectors} sectors, {rocks} rocks; smallest free space between two spheres {nearest:0} units");
        foreach (var (kind, n) in close) Console.WriteLine($"  rock and {kind}: {n[0]} pairs, {n[1]} with overlapping spheres, {n[2]} cut at the old size, {n[3]} cut at native's size");
        return 0;
    }

    private static Vec At(float[] p) => new(p[0], p[1], p[2]);
    private static Orientation Facing(float[]? forward, float[]? up) { var o = new Orientation(); if (forward is { Length: 3 } && up is { Length: 3 }) o.Set(At(forward), At(up)); return o; }

    private static bool Cuts(Thing a, Thing b, bool native)
    {
        for (int step = 0; step < 12; step++)
        {
            var p = Placed(a, native, step);
            if (b.Model == "") { if (p.Any(t => Reaches(t, b))) return true; continue; }
            var q = Placed(b, native, step);
            foreach (var s in p) foreach (var t in q) if (Cross(s, t) || Cross(t, s)) return true;
        }
        return false;
    }

    /// <summary>An aleph is a disc-like funnel; its sphere is the generous test.</summary>
    private static bool Reaches(Triangle t, Thing aleph) => new[] { t.A, t.B, t.C, (t.A + t.B + t.C) * (1f / 3f) }.Any(v => (v - aleph.At).Length() < aleph.Radius);

    private static Triangle[] Placed(Thing thing, bool native, int step)
    {
        if (!Loaded.TryGetValue(thing.Model, out var model))
        {
            var mdl = Sizes.Model(thing.Model);
            var list = new List<Triangle>();
            foreach (var m in mdl.Meshes)
            {
                Vec Corner(int i) => new(-m.Positions[3 * i], m.Positions[3 * i + 1], -m.Positions[3 * i + 2]);
                for (int i = 0; i + 2 < m.Indices.Length; i += 3) list.Add(new(Corner(m.Indices[i]), Corner(m.Indices[i + 1]), Corner(m.Indices[i + 2])));
            }
            Loaded[thing.Model] = model = ([.. list], NativeShipResolver.MergedRadius(mdl.Meshes), Sizes.Native(mdl));
        }
        float scale = (float)(thing.Radius / (native || thing.Kind == "station" ? model.Native : model.Old));
        var facing = new Orientation(); facing.Set(thing.Facing.GetForward(), thing.Facing.GetUp());
        if (thing.Spin is { } spin) facing.PostRotate(spin.Axis, step * MathF.Tau / 12);
        Vec Put(Vec v) => v * scale * facing + thing.At;
        return [.. model.Mesh.Select(t => new Triangle(Put(t.A), Put(t.B), Put(t.C)))];
    }

    private static Vec Over(Vec a, Vec b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>Whether an edge of <paramref name="s"/> goes through <paramref name="t"/>.</summary>
    private static bool Cross(Triangle s, Triangle t)
    {
        Vec e1 = t.B - t.A, e2 = t.C - t.A;
        return Edge(s.A, s.B) || Edge(s.B, s.C) || Edge(s.C, s.A);
        bool Edge(Vec from, Vec to)
        {
            Vec d = to - from, h = Over(d, e2);
            float det = e1 * h;
            if (MathF.Abs(det) < 1e-9f) return false;
            Vec o = from - t.A; float u = (o * h) / det;
            if (u < 0 || u > 1) return false;
            Vec q = Over(o, e1); float v = (d * q) / det;
            if (v < 0 || u + v > 1) return false;
            float at = (e2 * q) / det;
            return at is >= 0 and <= 1;
        }
    }
}
