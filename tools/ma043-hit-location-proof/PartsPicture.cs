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
    private const int Cell = 420, Margin = 26, LegendWidth = 60;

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
            // File units, scale 1: the mesh and the .cvh share them.
            var asTested = new Collider(null, Vec.Zero, Vec.Zero, Orientation.Identity, cvh, cvh.Radius, false);
            var mesh = Mesh(Path.Combine(root, type.ModelName + ".mdl"));
            double tested = Misfit(mesh, asTested, 1f), native = Misfit(mesh, asTested, -1f);
            // Colour the ship by whichever way round fits it, so the names of the places are right.
            float side = native < tested ? -1f : 1f;
            float scale = 0.5f * type.Length / cvh.Radius;
            var hits = Contacts(logs, type.HullId).Select(p => p * (1f / scale)).ToArray();
            Console.WriteLine($"[ma043] hull {type.HullId} {type.Name} ({type.ModelName}, {cvh.Hulls.Count} parts): mean gap mesh to parts "
                + $"as tested {tested:F2}%, x mirrored like native {native:F2}% of the radius; {hits.Length} contact points");
            for (int i = 0; i < cvh.Hulls.Count; i++)
            {
                var v = cvh.Hulls[i].Vertices.Select(x => x.Position).ToArray();
                Console.WriteLine($"[ma043]   part {i}: x {v.Min(p => p.X):F1}..{v.Max(p => p.X):F1}  y {v.Min(p => p.Y):F1}..{v.Max(p => p.Y):F1}  "
                    + $"z {v.Min(p => p.Z):F1}..{v.Max(p => p.Z):F1} (as tested)");
            }
            var ship = mesh.Select(t => t with { Part = Nearest((t.A + t.B + t.C) * (1f / 3f), asTested, side) }).ToArray();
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

    /// <summary>Print which hulls are lopsided, so a mirrored collision hull is off for them.</summary>
    internal static void Mirror()
    {
        string root = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(root, "PCore001.igc")));
        int models = 0, better = 0, worse = 0;
        foreach (var group in core.HullTypes.Values.GroupBy(h => h.ModelName).OrderBy(g => g.Key))
        {
            string cvhPath = Path.Combine(root, group.Key + ".cvh"), mdlPath = Path.Combine(root, group.Key + ".mdl");
            if (!File.Exists(cvhPath) || !File.Exists(mdlPath)) continue;
            var cvh = CvhReader.Parse(File.ReadAllText(cvhPath));
            var collider = new Collider(null, Vec.Zero, Vec.Zero, Orientation.Identity, cvh, cvh.Radius, false);
            var mesh = Mesh(mdlPath);
            double tested = Misfit(mesh, collider, 1f), native = Misfit(mesh, collider, -1f);
            models++;
            if (Math.Abs(tested - native) < 0.05) continue;         // symmetric enough: no difference either way
            if (native < tested) better++; else worse++;
            Console.WriteLine($"{group.Key,-16} as tested {tested,6:F2}%  mirrored like native {native,6:F2}%  {group.First().Name}");
        }
        Console.WriteLine($"[ma043] {models} models; the native mirroring fits the mesh better on {better}, worse on {worse}, no difference on the rest");
    }

    /// <summary>The mesh in the ship's frame: the .mdl turned half round, as the client draws it
    /// (NativeShipRenderer.NoseFlip) and as native's loader comment says (HitTest.cpp:733-735).</summary>
    private static Triangle[] Mesh(string path)
    {
        var triangles = new List<Triangle>();
        foreach (var mesh in MdlFile.Parse(path).Meshes)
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

    // Largest separation over sampled directions: the distance outside a convex part, negative inside.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Collider, float[][]> Supports = new();
    private static float Distance(Vec p, Collider hull, int part)
    {
        var support = Supports.GetValue(hull, h => [.. Enumerable.Range(0, h.Hull!.Hulls.Count)
            .Select(k => Directions.Select(d => h.GetHullExtreme(k, d) * d).ToArray())])[part];
        float best = float.NegativeInfinity;
        for (int i = 0; i < Directions.Length; i++) best = Math.Max(best, p * Directions[i] - support[i]);
        return best;
    }

    private static int Nearest(Vec p, Collider hull, float side) => Enumerable.Range(0, hull.Hull!.Hulls.Count)
        .MinBy(k => Distance(new(p.X * side, p.Y, p.Z), hull, k));

    /// <summary>Mean distance of the mesh corners outside the parts, in percent of the radius.</summary>
    private static double Misfit(Triangle[] mesh, Collider hull, float side) => 100 / hull.OriginalRadius * mesh.SelectMany(t => (Vec[])[t.A, t.B, t.C])
        .Distinct().Average(p => Math.Max(0, Enumerable.Range(0, hull.Hull!.Hulls.Count).Min(k => Distance(new(p.X * side, p.Y, p.Z), hull, k))));

    /// <summary>Every triangle of corners with the whole part on one side of it.</summary>
    private static IEnumerable<Triangle> Faces(CvhHull hull, int part)
    {
        var v = hull.Vertices.Select(x => x.Position).ToArray();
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

    private static (float X, float Y, float Depth) Project(int view, int row, Vec p, float radius)
    {
        var (x, y, depth) = Views[view](p);
        float zoom = (Cell / 2f - Margin) / radius;
        return (view * Cell + Cell / 2f + x * zoom, row * Cell + Cell / 2f - y * zoom, depth);
    }

    private static void Render(Canvas canvas, int view, int row, Triangle[] triangles, float radius, bool solid, bool faint)
    {
        var depth = new float[Cell * Cell];
        Array.Fill(depth, float.NegativeInfinity);
        var colour = new (byte, byte, byte)[Cell * Cell];
        foreach (var t in triangles)
        {
            var (a, b, c) = (Project(view, row, t.A, radius), Project(view, row, t.B, radius), Project(view, row, t.C, radius));
            float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (Math.Abs(area) < 1e-6f) continue;
            float facing = Math.Abs(Views[view](Vec.CrossProduct(t.B - t.A, t.C - t.A).Normalize()).Depth);
            float shade = 0.4f + 0.6f * facing;
            var p = Palette[t.Part % Palette.Length];
            var lit = faint ? ((byte)70, (byte)74, (byte)80) : ((byte)(p.R * shade), (byte)(p.G * shade), (byte)(p.B * shade));
            for (int y = Math.Max(row * Cell, (int)Math.Min(a.Y, Math.Min(b.Y, c.Y))); y <= Math.Min((row + 1) * Cell - 1, (int)Math.Max(a.Y, Math.Max(b.Y, c.Y))); y++)
                for (int x = Math.Max(view * Cell, (int)Math.Min(a.X, Math.Min(b.X, c.X))); x <= Math.Min((view + 1) * Cell - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X))); x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                    float v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                    float w = 1 - u - v;
                    if (u < 0 || v < 0 || w < 0) continue;
                    float d = u * a.Depth + v * b.Depth + w * c.Depth;
                    int i = (y - row * Cell) * Cell + x - view * Cell;
                    if (d <= depth[i]) continue;
                    depth[i] = d;
                    colour[i] = lit;
                }
        }
        for (int i = 0; i < depth.Length; i++)
        {
            if (float.IsNegativeInfinity(depth[i])) continue;
            int x = view * Cell + i % Cell, y = row * Cell + i / Cell;
            if (solid || faint) { canvas.Set(x, y, colour[i]); continue; }
            int at = (y * canvas.Width + x) * 3;                    // parts: half see-through over the ship
            var (r, g, bl) = colour[i];
            canvas.Set(x, y, ((byte)((r * 2 + canvas.Pixels[at]) / 3), (byte)((g * 2 + canvas.Pixels[at + 1]) / 3), (byte)((bl * 2 + canvas.Pixels[at + 2]) / 3)));
        }
    }

    private static void Dot(Canvas canvas, int view, int row, Vec p, float radius)
    {
        var (x, y, _) = Project(view, row, p, radius);
        for (int dy = -3; dy <= 3; dy++)
            for (int dx = -3; dx <= 3; dx++)
                if (dx * dx + dy * dy <= 10) canvas.Set((int)x + dx, (int)y + dy, dx * dx + dy * dy <= 4 ? ((byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0));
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
            string text = part.ToString(System.Globalization.CultureInfo.InvariantCulture);
            for (int n = 0; n < text.Length; n++)
                for (int y = 0; y < 15; y++)
                    for (int x = 0; x < 9; x++)
                        if (((Glyph(text[n])[y / 3] - '0') >> (2 - x / 3) & 1) != 0) canvas.Set(left + 26 + n * 12 + x, top + 3 + y, (235, 235, 235));
        }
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
