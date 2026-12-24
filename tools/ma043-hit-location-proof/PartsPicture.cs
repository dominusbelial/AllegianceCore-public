using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Vec = Allegiance.Core.Collision.Vector3;

/// <summary>Draws the collision parts of a hull on its own mesh, with the contact points of a log.
/// One hull is two rows of three views (from above with the nose up, from the right with the nose to
/// the right, from behind): first the drawn ship, each pixel in the colour of the nearest part and the
/// logged hits as white dots; then the collision parts the server tests, over a faint ship. All in
/// the ship's frame: front -Z, right +X, up +Y.</summary>
internal static class PartsPicture
{
    private const int Margin = 26, LegendWidth = 60;
    private static int Cell = 420;

    private static readonly (byte R, byte G, byte B)[] Palette =
    [
        (230, 85, 60), (60, 140, 230), (90, 190, 90), (240, 190, 50), (165, 95, 205), (60, 200, 200),
        (240, 130, 190), (150, 110, 70), (170, 200, 60), (120, 130, 220), (250, 150, 90),
    ];

    private static readonly Func<Vec, (float X, float Y, float Depth)>[] Views =
    [
        p => (p.X, -p.Z, p.Y),
        p => (-p.Z, p.Y, p.X),
        p => (p.X, p.Y, p.Z),
        p => (-p.X, -p.Z, -p.Y),                                    // MA044B, SixSides only: from below, from the left, from the front
        p => (p.Z, p.Y, -p.X),
        p => (-p.X, p.Y, -p.Z),
    ];

    private readonly record struct Triangle(Vec A, Vec B, Vec C, int Part);

    private sealed class Canvas(int width, int height)
    {
        public readonly int Width = width, Height = height;
        public readonly byte[] Pixels = Enumerable.Repeat((byte)24, width * height * 3).ToArray();
        public void Set(int x, int y, (byte R, byte G, byte B) c)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
            int i = (y * Width + x) * 3;
            (Pixels[i], Pixels[i + 1], Pixels[i + 2]) = c;
        }
    }

    internal static void Draw(string outPath, IReadOnlyList<short> hullIds, IReadOnlyList<string> logs)
    {
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));
        var canvas = new Canvas(3 * Cell + LegendWidth, 2 * Cell * hullIds.Count);
        for (int row = 0; row < hullIds.Count; row++)
        {
            var type = core.HullTypes[hullIds[row]];
            var cvh = CvhReader.Parse(File.ReadAllText(Path.Combine(root, type.ModelName + ".cvh")));
            var mesh = Mesh(Path.Combine(root, type.ModelName + ".mdl"));
            var tested = Tested(cvh);
            float scale = 0.5f * type.Length / cvh.Radius;
            var hits = Contacts(logs, type.HullId).Select(p => p * (1f / scale)).ToArray();
            Console.WriteLine($"[ma043] hull {type.HullId} {type.Name} ({type.ModelName}, {cvh.Hulls.Count} parts): mean gap mesh to parts "
                + $"as tested {Misfit(mesh, tested, cvh.Radius):F2}%, file x {Misfit(mesh, FromFile(cvh, 1f), cvh.Radius):F2}%, "
                + $"native x {Misfit(mesh, FromFile(cvh, -1f), cvh.Radius):F2}% of the radius; {hits.Length} contact points");
            for (int i = 0; i < cvh.Hulls.Count; i++)
            {
                var v = Corners(cvh.Hulls[i], -1f);
                Console.WriteLine($"[ma043]   part {i}: x {v.Min(p => p.X):F1}..{v.Max(p => p.X):F1}  y {v.Min(p => p.Y):F1}..{v.Max(p => p.Y):F1}  "
                    + $"z {v.Min(p => p.Z):F1}..{v.Max(p => p.Z):F1} (native x)");
            }
            var ship = mesh.Select(t => t with { Part = Nearest((t.A + t.B + t.C) * (1f / 3f), tested) }).ToArray();
            var parts = cvh.Hulls.SelectMany((h, i) => Faces(h, i)).ToArray();
            for (int view = 0; view < 3; view++)
            {
                Render(canvas, view, 2 * row, ship, cvh.Radius, solid: true, faint: false);
                foreach (var hit in hits) Dot(canvas, view, 2 * row, hit, cvh.Radius);
                Render(canvas, view, 2 * row + 1, ship, cvh.Radius, solid: false, faint: true);
                Render(canvas, view, 2 * row + 1, parts, cvh.Radius, solid: false, faint: false);
            }
            Legend(canvas, 2 * row, cvh.Hulls.Count);
        }
        WritePng(outPath, canvas);
    }

    /// <summary>MA044B — one hull on one sheet, from six sides, for naming its parts by eye: from above (nose up),
    /// from the right (nose right) and from behind; from below (nose up), from the left (nose left) and from the front.
    /// The first two rows are the drawn ship in the colour of the nearest part, the last two the parts themselves over
    /// a faint ship. Numbers sit on the visible pixels of a part. Without <paramref name="marks"/> nothing gives away
    /// where the engine points and weapon mounts are; with it they are drawn in, white and black.</summary>
    internal static void SixSides(string outPath, short hullId, bool marks)
    {
        Cell = 520;
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));
        var type = core.HullTypes[hullId];
        var cvh = CvhReader.Parse(File.ReadAllText(Path.Combine(root, type.ModelName + ".cvh")));
        var model = MdlFile.Parse(Path.Combine(root, type.ModelName + ".mdl"));
        var mesh = Mesh(model);
        var tested = Tested(cvh);
        var ship = mesh.Select(t => t with { Part = Nearest((t.A + t.B + t.C) * (1f / 3f), tested) }).ToArray();
        var parts = cvh.Hulls.SelectMany((h, i) => Faces(h, i)).ToArray();
        var canvas = new Canvas(3 * Cell + LegendWidth, 4 * Cell);
        for (int view = 0; view < 6; view++)
        {
            int column = view % 3, row = view / 3;
            Render(canvas, view, row, ship, cvh.Radius, solid: true, faint: false, column, numbers: true);
            Render(canvas, view, row + 2, ship, cvh.Radius, solid: false, faint: true, column);
            Render(canvas, view, row + 2, parts, cvh.Radius, solid: false, faint: false, column, numbers: true);
            if (!marks) continue;
            foreach (var at in Allegiance.Tools.HullParts.HullPartFacts.EnginePoints(model)) Dot(canvas, view, row + 2, at, cvh.Radius, column, size: 7);
            foreach (var at in Allegiance.Tools.HullParts.HullPartFacts.WeaponMounts(type, cvh)) Dot(canvas, view, row + 2, at.At, cvh.Radius, column, dark: true, size: 7);
        }
        Legend(canvas, 0, cvh.Hulls.Count);
        WritePng(outPath, canvas);
    }

    /// <summary>P1171 — how well the collision file fits the drawn mesh with the file's x and with
    /// native's negated x, for every ship, station and asteroid model, and which of the two the
    /// collision code tests.</summary>
    internal static void Mirror()
    {
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));
        Compare("ship", core.HullTypes.Values.Select(h => (h.ModelName, h.Name)));
        Compare("station", core.StationTypes.Values.Select(t => (t.ModelName, t.Name)));
        // Every rock mesh in the artwork; maps name their own, so the generator's table is not the whole list.
        Compare("asteroid", Directory.EnumerateFiles(root, "*.cvh").Select(p => Path.GetFileNameWithoutExtension(p)!)
            .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, "^(n?bgrnd[0-9]+|drgrock|tacrock)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(n => (n, "")));

        // Not the mirror, but it decides whether a station is hit where it is drawn: maps turn stations
        // (MissionMapGenerator.GenerateStarbase: forward +Z, up +X). Before HS1 the collision passes did not.
        var turned = new Orientation();
        turned.Set(new Vec(0, 0, 1), new Vec(1, 0, 0));
        var placed = core.StationTypes.Values.Select(t => t.ModelName).Distinct()
            .Where(n => File.Exists(Path.Combine(root, n + ".cvh")) && File.Exists(Path.Combine(root, n + ".mdl")))
            .AsParallel().WithDegreeOfParallelism(6).Select(n =>
            {
                var cvh = CvhReader.Parse(File.ReadAllText(Path.Combine(root, n + ".cvh")));
                var drawn = Mesh(Path.Combine(root, n + ".mdl")).Select(t => new Triangle(t.A * turned, t.B * turned, t.C * turned, 0)).ToArray();
                return (Model: n, File: Misfit(drawn, FromFile(cvh, 1f), cvh.Radius), Native: Misfit(drawn, FromFile(cvh, -1f), cvh.Radius),
                    Turned: Misfit(drawn, Tested(cvh, turned), cvh.Radius));
            }).ToArray();
        Console.WriteLine($"[p1171] station as generated maps turn it, collided unturned: mean gap file x {placed.Average(r => r.File):F3}%, "
            + $"native x {placed.Average(r => r.Native):F3}%; native x better on {placed.Count(r => r.File - r.Native >= 0.05)}, worse on {placed.Count(r => r.Native - r.File >= 0.05)}");
        Console.WriteLine($"[hs1] station as generated maps turn it, {placed.Length} models: mean gap collided unturned {placed.Average(r => r.Native):F3}%, "
            + $"turned with the station {placed.Average(r => r.Turned):F3}%; better on {placed.Count(r => r.Native - r.Turned >= 0.05)}, worse on {placed.Count(r => r.Turned - r.Native >= 0.05)}");
        foreach (var r in placed.Where(r => r.Turned - r.Native >= 0.05)) Console.WriteLine($"[hs1]   worse: {r.Model} {r.Native:F2}% -> {r.Turned:F2}%");

        // Rocks: any attitude, as common.cpp:2847-2871 places and spins them. Ten each.
        var random = new Random(1);
        var tumbling = new[] { "bgrnd03", "bgrnd05", "bgrnd51", "bgrnd52", "bgrnd53", "bgrnd55", "bgrnd56" }.SelectMany(n => Enumerable.Range(0, 10).Select(_ =>
        {
            var facing = new Orientation();
            facing.Set(new Vec((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f));
            return (n, facing);
        })).ToArray().Where(r => File.Exists(Path.Combine(root, r.n + ".cvh")) && File.Exists(Path.Combine(root, r.n + ".mdl")))
            .AsParallel().WithDegreeOfParallelism(6).Select(r =>
            {
                var cvh = CvhReader.Parse(File.ReadAllText(Path.Combine(root, r.n + ".cvh")));
                var drawn = Mesh(Path.Combine(root, r.n + ".mdl")).Select(t => new Triangle(t.A * r.facing, t.B * r.facing, t.C * r.facing, 0)).ToArray();
                return (Unturned: Misfit(drawn, Tested(cvh), cvh.Radius), Turned: Misfit(drawn, Tested(cvh, r.facing), cvh.Radius));
            }).ToArray();
        Console.WriteLine($"[hs1] rock as generated maps turn it, {tumbling.Length} attitudes: mean gap collided unturned {tumbling.Average(r => r.Unturned):F3}%, "
            + $"turned with the rock {tumbling.Average(r => r.Turned):F3}%; better in {tumbling.Count(r => r.Unturned - r.Turned >= 0.05)}, worse in {tumbling.Count(r => r.Turned - r.Unturned >= 0.05)}");

        void Compare(string kind, IEnumerable<(string Model, string Name)> types)
        {
            var rows = types.GroupBy(t => t.Model).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Where(g => File.Exists(Path.Combine(root, g.Key + ".cvh")) && File.Exists(Path.Combine(root, g.Key + ".mdl")))
                .AsParallel().AsOrdered().WithDegreeOfParallelism(6).Select(g =>
                {
                    var cvh = CvhReader.Parse(File.ReadAllText(Path.Combine(root, g.Key + ".cvh")));
                    var mesh = Mesh(Path.Combine(root, g.Key + ".mdl"));
                    return (Model: g.Key, g.First().Name, File: Misfit(mesh, FromFile(cvh, 1f), cvh.Radius),
                        Native: Misfit(mesh, FromFile(cvh, -1f), cvh.Radius), Tested: Misfit(mesh, Tested(cvh), cvh.Radius));
                }).ToArray();
            foreach (var r in rows.Where(r => Math.Abs(r.File - r.Native) >= 0.05))     // else even enough: no difference
                Console.WriteLine($"{kind,-9}{r.Model,-16} file x {r.File,6:F2}%  native x {r.Native,6:F2}%  tested {r.Tested,6:F2}%  {r.Name}");
            Console.WriteLine($"[p1171] {kind}: {rows.Length} models; native x fits the mesh better on {rows.Count(r => r.File - r.Native >= 0.05)}, "
                + $"worse on {rows.Count(r => r.Native - r.File >= 0.05)}, no difference on {rows.Count(r => Math.Abs(r.File - r.Native) < 0.05)}; "
                + $"mean gap file x {rows.Average(r => r.File):F3}%, native x {rows.Average(r => r.Native):F3}%, tested {rows.Average(r => r.Tested):F3}%");
        }
    }

    /// <summary>The mesh in the ship's frame: the .mdl turned half round, as the client draws it
    /// (NativeShipRenderer.NoseFlip) and as native's loader comment says (HitTest.cpp:735-737).</summary>
    private static Triangle[] Mesh(string path) => Mesh(MdlFile.Parse(path));

    private static Triangle[] Mesh(MdlFile model)
    {
        var triangles = new List<Triangle>();
        foreach (var mesh in model.Meshes)
        {
            Vec At(int i) => new(-mesh.Positions[3 * i], mesh.Positions[3 * i + 1], -mesh.Positions[3 * i + 2]);
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
                triangles.Add(new(At(mesh.Indices[i]), At(mesh.Indices[i + 1]), At(mesh.Indices[i + 2]), 0));
        }
        return [.. triangles];
    }

    private static readonly Vec[] Directions = Enumerable.Range(0, 400).Select(i =>
    {
        double y = 1 - 2 * (i + 0.5) / 400, r = Math.Sqrt(1 - y * y), a = i * Math.PI * (3 - Math.Sqrt(5));
        return new Vec((float)(r * Math.Cos(a)), (float)y, (float)(r * Math.Sin(a)));
    }).ToArray();

    /// <summary>Per part and direction, how far the part reaches: from the file's corners with x times
    /// <paramref name="side"/>, or from the collision code itself. File units; the mesh shares them.</summary>
    private static float[][] FromFile(CvhFile cvh, float side) => [.. cvh.Hulls.Select(h =>
    {
        var corners = Corners(h, side);
        return Directions.Select(d => corners.Max(v => v * d)).ToArray();
    })];

    /// <summary>The parts in the world, for a body in attitude <paramref name="facing"/> (the collider's own turn).</summary>
    private static float[][] Tested(CvhFile cvh, Orientation facing)
    {
        var body = new Collider(null, Vec.Zero, Vec.Zero, facing, cvh, cvh.Radius, false);
        return [.. Enumerable.Range(0, cvh.Hulls.Count).Select(k => Directions.Select(d => body.GetMinExtreme(k, Vec.Zero, facing, d * -1f) * d).ToArray())];
    }

    private static float[][] Tested(CvhFile cvh)
    {
        var body = new Collider(null, Vec.Zero, Vec.Zero, Orientation.Identity, cvh, cvh.Radius, false);
        return [.. Enumerable.Range(0, cvh.Hulls.Count).Select(k => Directions.Select(d => body.GetHullExtreme(k, d) * d).ToArray())];
    }

    private static Vec[] Corners(CvhHull hull, float side) => [.. hull.Vertices.Select(v => new Vec(v.Position.X * side, v.Position.Y, v.Position.Z))];

    // Largest separation over sampled directions: the distance outside a convex part, negative inside.
    private static float Distance(Vec p, float[] support)
    {
        float best = float.NegativeInfinity;
        for (int i = 0; i < Directions.Length; i++) best = Math.Max(best, p * Directions[i] - support[i]);
        return best;
    }

    private static int Nearest(Vec p, float[][] parts) => Enumerable.Range(0, parts.Length).MinBy(k => Distance(p, parts[k]));

    /// <summary>Mean distance of the mesh corners outside the parts, in percent of the radius.</summary>
    private static double Misfit(Triangle[] mesh, float[][] parts, float radius) => 100 / radius * mesh.SelectMany(t => (Vec[])[t.A, t.B, t.C])
        .Distinct().Average(p => Math.Max(0, parts.Min(part => Distance(p, part))));

    /// <summary>Every triangle of corners with the whole part on one side of it.</summary>
    private static IEnumerable<Triangle> Faces(CvhHull hull, int part)
    {
        var v = Corners(hull, -1f);                                 // ship frame, as native loads it and the server tests it
        for (int a = 0; a < v.Length; a++)
            for (int b = a + 1; b < v.Length; b++)
                for (int c = b + 1; c < v.Length; c++)
                {
                    var normal = Vec.CrossProduct(v[b] - v[a], v[c] - v[a]);
                    float length = normal.Length();
                    if (length < 1e-9f) continue;
                    normal *= 1f / length;
                    float lo = v.Min(p => (p - v[a]) * normal), hi = v.Max(p => (p - v[a]) * normal), slack = 1e-3f * (hi - lo);
                    if (lo >= -slack || hi <= slack) yield return new(v[a], v[b], v[c], part);
                }
    }

    private static IEnumerable<Vec> Contacts(IReadOnlyList<string> logs, short hullId)
    {
        foreach (string line in logs.SelectMany(File.ReadLines))
        {
            using var hit = JsonDocument.Parse(line);
            var e = hit.RootElement;
            if (e.GetProperty("hullId").GetInt32() != hullId || e.GetProperty("place").GetString() != "part") continue;
            var at = e.GetProperty("at").EnumerateArray().Select(x => x.GetSingle()).ToArray();
            yield return new(at[0], at[1], at[2]);
        }
    }

    private static (float X, float Y, float Depth) Project(int view, int row, Vec p, float radius, int column)
    {
        var (x, y, depth) = Views[view](p);
        float zoom = (Cell / 2f - Margin) / radius;
        return (column * Cell + Cell / 2f + x * zoom, row * Cell + Cell / 2f - y * zoom, depth);
    }

    private static void Render(Canvas canvas, int view, int row, Triangle[] triangles, float radius, bool solid, bool faint, int column = -1, bool numbers = false)
    {
        if (column < 0) column = view;
        var depth = new float[Cell * Cell];
        Array.Fill(depth, float.NegativeInfinity);
        var colour = new (byte, byte, byte)[Cell * Cell];
        var seen = new int[Cell * Cell];
        foreach (var t in triangles)
        {
            var (a, b, c) = (Project(view, row, t.A, radius, column), Project(view, row, t.B, radius, column), Project(view, row, t.C, radius, column));
            float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (Math.Abs(area) < 1e-6f) continue;
            float facing = Math.Abs(Views[view](Vec.CrossProduct(t.B - t.A, t.C - t.A).Normalize()).Depth);
            float shade = 0.4f + 0.6f * facing;
            var p = Palette[t.Part % Palette.Length];
            var lit = faint ? ((byte)70, (byte)74, (byte)80) : ((byte)(p.R * shade), (byte)(p.G * shade), (byte)(p.B * shade));
            for (int y = Math.Max(row * Cell, (int)Math.Min(a.Y, Math.Min(b.Y, c.Y))); y <= Math.Min((row + 1) * Cell - 1, (int)Math.Max(a.Y, Math.Max(b.Y, c.Y))); y++)
                for (int x = Math.Max(column * Cell, (int)Math.Min(a.X, Math.Min(b.X, c.X))); x <= Math.Min((column + 1) * Cell - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X))); x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                    float v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                    float w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;
                    float d = u * a.Depth + v * b.Depth + w * c.Depth;
                    int i = (y - row * Cell) * Cell + x - column * Cell;
                    if (d <= depth[i]) continue;
                    depth[i] = d;
                    colour[i] = lit;
                    seen[i] = t.Part;
                }
        }
        for (int i = 0; i < depth.Length; i++)
        {
            if (float.IsNegativeInfinity(depth[i])) continue;
            int x = column * Cell + i % Cell, y = row * Cell + i / Cell;
            if (solid || faint) { canvas.Set(x, y, colour[i]); continue; }
            int at = (y * canvas.Width + x) * 3;                    // parts: half see-through over the ship
            var (r, g, bl) = colour[i];
            canvas.Set(x, y, ((byte)((r * 2 + canvas.Pixels[at]) / 3), (byte)((g * 2 + canvas.Pixels[at + 1]) / 3), (byte)((bl * 2 + canvas.Pixels[at + 2]) / 3)));
        }
        if (!numbers) return;
        foreach (var part in Enumerable.Range(0, depth.Length).Where(i => !float.IsNegativeInfinity(depth[i])).GroupBy(i => seen[i]).Where(g => g.Count() >= 60))
        {
            double mx = part.Average(i => i % Cell), my = part.Average(i => i / Cell);
            int at = part.MinBy(i => Math.Pow(i % Cell - mx, 2) + Math.Pow(i / Cell - my, 2));     // on the part, even when its middle is hidden
            Number(canvas, part.Key, column * Cell + at % Cell - 7, row * Cell + at / Cell - 10);
        }
    }

    private static void Dot(Canvas canvas, int view, int row, Vec p, float radius, int column = -1, bool dark = false, int size = 3)
    {
        var (x, y, _) = Project(view, row, p, radius, column < 0 ? view : column);
        for (int dy = -size; dy <= size; dy++)
            for (int dx = -size; dx <= size; dx++)
                if (dx * dx + dy * dy <= size * size + 1) canvas.Set((int)x + dx, (int)y + dy, dx * dx + dy * dy <= (size - 1) * (size - 1) != dark ? ((byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0));
    }

    /// <summary>A 3x5 digit, one octal number per row.</summary>
    private static string Glyph(char c) => c switch
    {
        '0' => "75557", '1' => "26227", '2' => "71747", '3' => "71717", '4' => "55711",
        '5' => "74717", '6' => "74757", '7' => "71111", '8' => "75757", _ => "75717",
    };

    private static void Legend(Canvas canvas, int row, int parts)
    {
        for (int part = 0; part < parts; part++)
        {
            int top = row * Cell + 16 + part * 30, left = 3 * Cell;
            for (int y = 0; y < 20; y++) for (int x = 0; x < 20; x++) canvas.Set(left + x, top + y, Palette[part % Palette.Length]);
            Digits(canvas, part, left + 26, top + 3);
        }
    }

    private static void Number(Canvas canvas, int part, int left, int top)
    {
        int width = part.ToString(System.Globalization.CultureInfo.InvariantCulture).Length * 12 + 1;
        for (int y = 0; y < 21; y++) for (int x = 0; x < width + 2; x++) canvas.Set(left + x, top + y, (0, 0, 0));
        Digits(canvas, part, left + 3, top + 3);
    }

    private static void Digits(Canvas canvas, int part, int left, int top)
    {
        string text = part.ToString(System.Globalization.CultureInfo.InvariantCulture);
        for (int n = 0; n < text.Length; n++)
            for (int y = 0; y < 15; y++)
                for (int x = 0; x < 9; x++)
                    if (((Glyph(text[n])[y / 3] - '0') >> (2 - x / 3) & 1) != 0) canvas.Set(left + n * 12 + x, top + y, (235, 235, 235));
    }

    private static void WritePng(string path, Canvas canvas)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.SmallestSize, leaveOpen: true))
            for (int y = 0; y < canvas.Height; y++) { z.WriteByte(0); z.Write(canvas.Pixels, y * canvas.Width * 3, canvas.Width * 3); }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, canvas.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), canvas.Height);
        (header[8], header[9]) = (8, 2);
        Chunk("IHDR", header);
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);

        void Chunk(string name, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(name), .. data];
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            file.Write(number);
            file.Write(body);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            file.Write(number);
        }
    }
}
