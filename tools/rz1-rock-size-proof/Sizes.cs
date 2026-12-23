using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Vec = Allegiance.Core.Collision.Vector3;

/// <summary>Native's radius of a model is its farthest vertex from the origin, levels of detail included
/// (effect/thinggeo.cpp:1053, engine/geometry.cpp:408-418,1748-1758). It is written out here, so the table checks the client.</summary>
static class Sizes
{
    public static readonly string Art = ExternalPaths.Require(ExternalResourceKind.Artwork);
    public static string[] RockModels => [.. Directory.EnumerateFiles(Art, "*.cvh").Select(p => Path.GetFileNameWithoutExtension(p)!)
        .Where(n => Regex.IsMatch(n, "^(n?bgrnd[0-9]+|drgrock|tacrock)$")).Order(StringComparer.Ordinal)];
    public static MdlFile Model(string stem) => MdlFile.Parse(Path.Combine(Art, stem + ".mdl"));
    public static CvhFile Hull(string stem) => CvhReader.Parse(File.ReadAllText(Path.Combine(Art, stem + ".cvh")));

    public static double Reach(IEnumerable<MdlMesh> meshes)
    {
        double most = 0;
        foreach (var m in meshes)
            for (int i = 0; i + 2 < m.Positions.Length; i += 3)
                most = Math.Max(most, Math.Sqrt((double)m.Positions[i] * m.Positions[i] + (double)m.Positions[i + 1] * m.Positions[i + 1] + (double)m.Positions[i + 2] * m.Positions[i + 2]));
        return most;
    }
    public static double Native(MdlFile m) => Reach(m.Meshes.Concat(m.LodLevels.SelectMany(l => l.Meshes)));

    private sealed class Window(Func<Microsoft.Xna.Framework.Graphics.GraphicsDevice, int> body) : Game
    {
        public int Result = 1;
        private GraphicsDeviceManager? _manager;
        public Window Prepare() { _manager = new(this) { PreferredBackBufferWidth = 64, PreferredBackBufferHeight = 64 }; return this; }
        protected override void Initialize() { base.Initialize(); Result = body(GraphicsDevice); }
        protected override void Update(GameTime time) => Exit();
        protected override void Draw(GameTime time) { }
    }

    public static int Table(string? csv)
    {
        using var window = new Window(gd => Measure(gd, csv)).Prepare();
        window.Run();
        return window.Result;
    }

    private static int Measure(Microsoft.Xna.Framework.Graphics.GraphicsDevice gd, string? csv)
    {
        const double radius = 200;     // a plain rock
        using var rocks = new NativeAsteroidRenderer(gd, new DirectoryAssetSource(Art));
        List<string> rows = ["model,old_size,drawn_size,native_size,old_over_native,drawn_over_native,gap_old_mean_pct,gap_old_max_pct,gap_drawn_mean_pct,gap_drawn_max_pct,gap_native_mean_pct,hit_radius_over_native,closest_mesh_over_native,levels"];
        int off = 0;
        foreach (string stem in RockModels)
        {
            var mdl = Model(stem);
            var cvh = Hull(stem);
            double native = Native(mdl);
            double old = native / NativeShipResolver.MergedRadius(mdl.Meshes), drawn = native / rocks.MeshRadius(stem);
            if (Math.Abs(drawn - 1) > .0005) off++;
            var (was, wasMost) = Gap(mdl, cvh, old / native);
            var (now, nowMost) = Gap(mdl, cvh, drawn / native);
            var (must, _) = Gap(mdl, cvh, 1 / native);
            rows.Add(FormattableString.Invariant($"{stem},{old * radius:0.0},{drawn * radius:0.0},{radius:0.0},{old:0.000},{drawn:0.000},{was:0.0},{wasMost:0.0},{now:0.0},{nowMost:0.0},{must:0.0},{cvh.Radius / native:0.000},{Reach(mdl.Meshes) / native:0.000},{mdl.LodLevels.Count}"));
        }
        rows.ForEach(Console.WriteLine);
        if (csv is not null) File.WriteAllLines(csv, rows);
        Console.WriteLine($"RZ1_TABLE {rows.Count - 1} models, {off} not at native's size");
        return off == 0 ? 0 : 1;
    }

    private static readonly Vec[] Directions = [.. Enumerable.Range(0, 1000).Select(i =>
    {
        double y = 1 - 2 * (i + .5) / 1000, r = Math.Sqrt(1 - y * y), a = i * Math.PI * (3 - Math.Sqrt(5));
        return new Vec((float)(r * Math.Cos(a)), (float)y, (float)(r * Math.Sin(a)));
    })];

    /// <summary>Distance from the drawn surface to the surface of the hit shape, as % of the radius: mean and largest over the
    /// corners and the middle of every triangle. The hit shape is the collision code's own, for a thing of radius 1.</summary>
    public static (double Mean, double Most) Gap(MdlFile mdl, CvhFile cvh, double scale)
    {
        var body = new Collider(null, Vec.Zero, Vec.Zero, Orientation.Identity, cvh, 1f, true);
        var parts = Enumerable.Range(0, cvh.Hulls.Count).Select(k => Directions.Select(d => body.GetHullExtreme(k, d) * d).ToArray()).ToArray();
        double sum = 0, most = 0; int count = 0;
        foreach (var m in mdl.Meshes)
        {
            Vec At(int i) => new Vec(-m.Positions[3 * i], m.Positions[3 * i + 1], -m.Positions[3 * i + 2]) * (float)scale;   // turned half round, thinggeo.cpp:1501-1503
            for (int i = 0; i + 2 < m.Indices.Length; i += 3)
            {
                Vec a = At(m.Indices[i]), b = At(m.Indices[i + 1]), c = At(m.Indices[i + 2]);
                foreach (var p in new[] { a, b, c, (a + b + c) * (1f / 3f) })
                {
                    double gap = Math.Abs(parts.Min(part => { float best = float.MinValue; for (int k = 0; k < part.Length; k++) best = Math.Max(best, p * Directions[k] - part[k]); return best; }));
                    sum += gap; most = Math.Max(most, gap); count++;
                }
            }
        }
        return (100 * sum / count, 100 * most);
    }

    public static int Levels()
    {
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(Art, "PCore001.igc")));
        var users = core.HullTypes.Values.Select(h => (Model: h.ModelName.Trim(), Name: $"hull {h.HullId} {h.Name.Trim()}"))
            .Concat(core.StationTypes.Values.Select(s => (s.ModelName.Trim(), "station " + s.Name.Trim())))
            .Concat(core.ProbeTypes.Values.Select(p => (p.ModelName.Trim(), "probe"))).ToLookup(u => u.Item1, u => u.Item2, StringComparer.OrdinalIgnoreCase);
        var rows = Directory.EnumerateFiles(Art, "*.mdl").Where(p => !p.EndsWith("bmp.mdl")).AsParallel().WithDegreeOfParallelism(4).Select<string, (int Levels, string? Text)>(path =>
        {
            string stem = Path.GetFileNameWithoutExtension(path);
            MdlFile mdl;
            try { mdl = MdlFile.Parse(path); } catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException) { return (0, null); }
            if (mdl.LodLevels.Count == 0 || mdl.Meshes.Count == 0) return (0, null);
            double close = Reach(mdl.Meshes);
            var levels = mdl.LodLevels.Where(l => l.Meshes.Count > 0).Select(l => (l.PixelRadius, Ratio: Reach(l.Meshes) / close)).ToArray();
            if (!levels.Any(l => l.Ratio > 1.10)) return (1, null);
            string hull = Path.Combine(Art, stem + ".cvh");
            double hit = File.Exists(hull) ? Hull(stem).Radius / close : double.NaN;
            return (1, $"{stem}: levels {string.Join(", ", levels.Select(l => $"{l.Ratio:0.000} (under {l.PixelRadius:0.#} px)"))}; .cvh radius / closest mesh {hit:0.000}; "
                + $"native draws the closest mesh at {1 / levels.Max(l => l.Ratio):0.000}; used by: {(users[stem].Any() ? string.Join(" | ", users[stem]) : RockModels.Contains(stem) ? "rock" : "nothing in the stock core")}");
        }).ToArray();
        Console.WriteLine($"RZ1_LEVELS {rows.Count(r => r.Levels == 1)} models with levels of detail, {rows.Count(r => r.Text is not null)} with one over 10 % larger than the closest mesh");
        foreach (var row in rows.Where(r => r.Text is not null).OrderBy(r => r.Text, StringComparer.Ordinal)) Console.WriteLine("  " + row.Text);
        return 0;
    }
}
